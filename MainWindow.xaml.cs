using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FlexibleWindowCaptureApp;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _captureTimer;
    private readonly DispatcherTimer _saveTimer;
    private readonly string _settingsFilePath;
    private AppSettings _settings = new();
    private IntPtr _targetWindow = IntPtr.Zero;
    private int _frameCount;
    private DateTime _fpsSampleStart = DateTime.Now;

    public MainWindow()
    {
        InitializeComponent();
        _settingsFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlexibleWindowCaptureApp", "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsFilePath)!);

        _captureTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _captureTimer.Tick += CaptureTimer_Tick;

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _saveTimer.Tick += SaveTimer_Tick;

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        LoadSettings();
        ApplySettingsToControls();
        RefreshWindowList();
        UpdateStatus("停止中", false);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveSettings();
    }

    private void SaveTimer_Tick(object? sender, EventArgs e)
    {
        _saveTimer.Stop();
        SaveSettings();
    }

    private void ScheduleSettingsSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void LoadSettings()
    {
        if (!File.Exists(_settingsFilePath))
        {
            _settings = new AppSettings();
            return;
        }

        try
        {
            var json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            _settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            _settings = new AppSettings();
        }
    }

    private void SaveSettings()
    {
        try
        {
            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"設定の保存に失敗しました: {ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ApplySettingsToControls()
    {
        ScaleXSlider.Value = _settings.ScaleX;
        ScaleYSlider.Value = _settings.ScaleY;
        OffsetXSlider.Value = _settings.OffsetX;
        OffsetYSlider.Value = _settings.OffsetY;
        UpdateTransform();
    }

    private void RefreshWindowList()
    {
        var windows = GetTopLevelWindows().Where(w => !string.IsNullOrWhiteSpace(w.Title)).ToList();
        WindowsComboBox.ItemsSource = windows;

        if (!string.IsNullOrEmpty(_settings.SelectedWindowTitle))
        {
            var match = windows.FirstOrDefault(w => w.Title == _settings.SelectedWindowTitle);
            if (match != null)
            {
                WindowsComboBox.SelectedItem = match;
                return;
            }
        }

        if (WindowsComboBox.Items.Count > 0)
        {
            WindowsComboBox.SelectedIndex = 0;
        }
    }

    private void StartCaptureButton_Click(object sender, RoutedEventArgs e)
    {
        if (_targetWindow == IntPtr.Zero)
        {
            MessageBox.Show(this, "先にキャプチャ対象のウィンドウを選択してください。", "注意", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _captureTimer.Start();
        StartCaptureButton.IsEnabled = false;
        StopCaptureButton.IsEnabled = true;
        UpdateStatus("キャプチャ中", true);
    }

    private void StopCaptureButton_Click(object sender, RoutedEventArgs e)
    {
        _captureTimer.Stop();
        StartCaptureButton.IsEnabled = true;
        StopCaptureButton.IsEnabled = false;
        UpdateStatus("停止中", false);
    }

    private void CaptureTimer_Tick(object? sender, EventArgs e)
    {
        var source = CaptureWindowBitmap(_targetWindow);
        if (source != null)
        {
            PreviewImage.Source = source;
        }
        UpdateFps();
    }

    private void WindowsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WindowsComboBox.SelectedItem is WindowInfo info)
        {
            _targetWindow = info.Handle;
            _settings.SelectedWindowTitle = info.Title;
            SelectedWindowLabel.Text = $"{info.Title} ({info.Handle})";
            ScheduleSettingsSave();
        }
        else
        {
            _targetWindow = IntPtr.Zero;
            SelectedWindowLabel.Text = "なし";
        }
    }

    private void WindowsComboBox_DropDownOpened(object sender, EventArgs e)
    {
        RefreshWindowList();
    }

    private void ScaleXSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _settings.ScaleX = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void ScaleYSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _settings.ScaleY = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void OffsetXSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _settings.OffsetX = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void OffsetYSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _settings.OffsetY = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void ToggleFullscreenButton_Click(object sender, RoutedEventArgs e)
    {
        if (WindowStyle == WindowStyle.None && WindowState == WindowState.Maximized)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = WindowState.Normal;
            _settings.IsFullscreen = false;
        }
        else
        {
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            _settings.IsFullscreen = true;
        }

        ScheduleSettingsSave();
    }

    private void ToggleControlsButton_Click(object sender, RoutedEventArgs e)
    {
        if (ControlsOverlay.Visibility == Visibility.Visible)
        {
            ControlsOverlay.Visibility = Visibility.Collapsed;
            ToggleControlsButton.Content = "メニュー";
        }
        else
        {
            ControlsOverlay.Visibility = Visibility.Visible;
            ToggleControlsButton.Content = "閉じる";
        }
    }

    private void UpdateTransform()
    {
        ImageScale.ScaleX = _settings.ScaleX;
        ImageScale.ScaleY = _settings.ScaleY;
        ImageTranslate.X = _settings.OffsetX;
        ImageTranslate.Y = _settings.OffsetY;
        ScaleXText.Text = _settings.ScaleX.ToString("0.00");
        ScaleYText.Text = _settings.ScaleY.ToString("0.00");
        OffsetXText.Text = _settings.OffsetX.ToString("0");
        OffsetYText.Text = _settings.OffsetY.ToString("0");
    }

    private void UpdateStatus(string message, bool running)
    {
        CaptureStatusLabel.Text = message;
        CaptureStatusLabel.Foreground = running ? System.Windows.Media.Brushes.LightGreen : System.Windows.Media.Brushes.LightGray;
    }

    private void UpdateFps()
    {
        _frameCount++;
        var now = DateTime.Now;
        var elapsed = now - _fpsSampleStart;
        if (elapsed.TotalSeconds >= 1)
        {
            FpsLabel.Text = $"FPS: {_frameCount}";
            _frameCount = 0;
            _fpsSampleStart = now;
        }
    }

    private BitmapSource? CaptureWindowBitmap(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            return null;

        if (!GetWindowRect(hwnd, out var rect))
            return null;

        var width = rect.Width;
        var height = rect.Height;
        if (width <= 0 || height <= 0)
            return null;

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var hdc = graphics.GetHdc();
            var success = PrintWindow(hwnd, hdc, 0);
            graphics.ReleaseHdc(hdc);

            if (!success)
            {
                using var fallback = Graphics.FromImage(bitmap);
                fallback.CopyFromScreen(rect.Left, rect.Top, 0, 0, new System.Drawing.Size(width, height), System.Drawing.CopyPixelOperation.SourceCopy);
            }
        }

        var hBitmap = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    private IEnumerable<WindowInfo> GetTopLevelWindows()
    {
        var windows = new List<WindowInfo>();
        var ownHandle = new WindowInteropHelper(this).Handle;

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || hwnd == ownHandle)
                return true;

            var length = GetWindowTextLength(hwnd);
            if (length == 0)
                return true;

            var sb = new StringBuilder(length + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            var title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title))
                return true;

            windows.Add(new WindowInfo(hwnd, title));
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, int nFlags);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }
}
