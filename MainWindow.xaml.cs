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
    private static AppSettings _settings = new();
    private static readonly string _settingsFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlexibleWindowCaptureApp", "settings.json");
    private static bool _settingsLoaded;
    private static string? _primaryWindowId;

    // 共有キャプチャリソース（メインでキャプチャ、全ウィンドウで共有）
    private static WriteableBitmap? _sharedBitmap;
    private static Bitmap? _sharedCachedBitmap;
    private static Graphics? _sharedCachedGraphics;
    private static int _sharedCachedWidth;
    private static int _sharedCachedHeight;
    private static byte[]? _sharedCaptureBuffer;
    private static bool _sharedIsCapturing;
    private static IntPtr _sharedTargetWindow = IntPtr.Zero;
    private static readonly List<MainWindow> _allWindows = new();

    private readonly DispatcherTimer _captureTimer;
    private readonly DispatcherTimer _saveTimer;
    private bool _restoringBounds = false;
    private string _windowId;
    private int _frameCount;
    private DateTime _fpsSampleStart = DateTime.Now;

    public MainWindow() : this(string.Empty)
    {
    }

    public MainWindow(string windowId)
    {
        InitializeComponent();
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsFilePath)!);
        EnsureSettingsLoaded();

        _windowId = string.IsNullOrWhiteSpace(windowId)
            ? Guid.NewGuid().ToString()
            : windowId;

        if (_primaryWindowId == null)
        {
            if (_settings.OpenWindowIds.Count == 0 || _settings.OpenWindowIds[0] == _windowId)
            {
                _primaryWindowId = _windowId;
            }
        }

        SourceInitialized += MainWindow_SourceInitialized;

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
        _allWindows.Add(this);
        ApplySettingsToControls();
        RestoreWindowBoundsFromProfile();
        UpdateControlMode();
        LocationChanged += Window_LocationOrSizeChanged;
        SizeChanged += Window_LocationOrSizeChanged;
        StateChanged += Window_StateChanged;

        if (IsPrimaryWindow)
        {
            RefreshWindowList();
            UpdateStatus("停止中", false);
        }
        else
        {
            // サブウィンドウ: キャプチャコントロールを無効化
            StartCaptureButton.Visibility = Visibility.Collapsed;
            StopCaptureButton.Visibility = Visibility.Collapsed;
            WindowsComboBox.Visibility = Visibility.Collapsed;
            SelectedWindowLabel.Text = "メインで選択";
            CaptureStatusLabel.Text = "共有表示";
            FpsLabel.Visibility = Visibility.Collapsed;
            // 共有Bitmapがあれば表示
            if (_sharedBitmap != null)
            {
                PreviewImage.Source = _sharedBitmap;
            }
        }
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        if (!IsPrimaryWindow)
        {
            RemoveSystemCloseButton();
        }
    }

    private void RemoveSystemCloseButton()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var menu = GetSystemMenu(handle, false);
        if (menu != IntPtr.Zero)
        {
            const uint SC_CLOSE = 0xF060;
            const uint MF_BYCOMMAND = 0x00000000;
            RemoveMenu(menu, SC_CLOSE, MF_BYCOMMAND);
            DrawMenuBar(handle);
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _allWindows.Remove(this);
        SaveWindowBoundsToProfile();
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

    private void Window_LocationOrSizeChanged(object? sender, EventArgs e)
    {
        if (_restoringBounds) return;
        if (!IsLoaded) return;
        SaveWindowBoundsToProfile();
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (_restoringBounds) return;
        if (!IsLoaded) return;
        var profile = GetCurrentWindowSettings();
        profile.IsMaximized = (WindowState == WindowState.Maximized);
        ScheduleSettingsSave();
    }

    private void SaveWindowBoundsToProfile()
    {
        var profile = GetCurrentWindowSettings();

        if (WindowState == WindowState.Normal)
        {
            profile.Left = Left;
            profile.Top = Top;
            profile.Width = Width;
            profile.Height = Height;
            profile.IsMaximized = false;
        }
        else if (WindowState == WindowState.Maximized)
        {
            var rb = RestoreBounds;
            profile.Left = rb.Left;
            profile.Top = rb.Top;
            profile.Width = rb.Width;
            profile.Height = rb.Height;
            profile.IsMaximized = true;
        }

        SaveMonitorInfo(profile);
        ScheduleSettingsSave();
    }

    private void RestoreWindowBoundsFromProfile()
    {
        var profile = GetCurrentWindowSettings();
        if (profile.Width > 0 && profile.Height > 0)
        {
            _restoringBounds = true;
            try
            {
                if (profile.IsFullscreen || profile.IsMaximized)
                {
                    if (TryGetSavedMonitorRect(profile, out var monitorRect))
                    {
                        WindowState = WindowState.Normal;
                        Left = monitorRect.Left;
                        Top = monitorRect.Top;
                        Width = monitorRect.Width;
                        Height = monitorRect.Height;
                        EnsureWindowIsOnScreen();

                        WindowState = WindowState.Maximized;
                    }
                    else
                    {
                        WindowState = WindowState.Normal;
                        Width = profile.Width;
                        Height = profile.Height;
                        Left = profile.Left;
                        Top = profile.Top;
                        EnsureWindowIsOnScreen();
                        WindowState = WindowState.Maximized;
                    }
                }
                else
                {
                    Width = profile.Width;
                    Height = profile.Height;
                    Left = profile.Left;
                    Top = profile.Top;
                    EnsureWindowIsOnScreen();
                }
            }
            finally
            {
                _restoringBounds = false;
            }
        }
    }

    private void EnsureWindowIsOnScreen()
    {
        var screenLeft = SystemParameters.VirtualScreenLeft;
        var screenTop = SystemParameters.VirtualScreenTop;
        var screenWidth = SystemParameters.VirtualScreenWidth;
        var screenHeight = SystemParameters.VirtualScreenHeight;

        // If window would be mostly off-screen, move it into the primary virtual area
        if (Left + Width < screenLeft + 50 || Left > screenLeft + screenWidth - 50)
        {
            Left = screenLeft + 100;
        }

        if (Top + Height < screenTop + 50 || Top > screenTop + screenHeight - 50)
        {
            Top = screenTop + 100;
        }
    }

    public static void EnsureSettingsLoaded()
    {
        if (_settingsLoaded)
            return;

        if (!File.Exists(_settingsFilePath))
        {
            _settings = new AppSettings();
            _settingsLoaded = true;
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

        _settingsLoaded = true;
    }

    public static IReadOnlyList<string> GetSavedWindowIds() => _settings.OpenWindowIds;

    public static void SaveSettingsStatic()
    {
        try
        {
            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);
        }
        catch
        {
            // Ignore static save failures here.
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

    private WindowProfile GetCurrentWindowSettings()
    {
        if (!_settings.WindowProfiles.TryGetValue(_windowId, out var profile))
        {
            profile = new WindowProfile();
            _settings.WindowProfiles[_windowId] = profile;
        }

        return profile;
    }

    private void RegisterWindow()
    {
        if (!_settings.OpenWindowIds.Contains(_windowId))
        {
            _settings.OpenWindowIds.Add(_windowId);
        }
    }

    private void UpdateWindowNumber()
    {
        var index = _settings.OpenWindowIds.IndexOf(_windowId);
        if (index >= 0)
        {
            WindowNumberLabel.Text = index == 0 ? $"ウィンドウ #{index + 1} (Main)" : $"ウィンドウ #{index + 1}";
        }
        else
        {
            WindowNumberLabel.Text = "ウィンドウ";
        }
    }

    private void ApplySettingsToControls()
    {
        RegisterWindow();

        var profile = GetCurrentWindowSettings();
        ScaleXSlider.Value = profile.ScaleX;
        ScaleYSlider.Value = profile.ScaleY;
        OffsetXSlider.Value = profile.OffsetX;
        OffsetYSlider.Value = profile.OffsetY;
        if (profile.IsFullscreen)
        {
            WindowStyle = WindowStyle.None;
            // Position and maximize on the saved monitor in RestoreWindowBoundsFromProfile.
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            if (profile.IsMaximized)
            {
                WindowState = WindowState.Maximized;
            }
            else if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }
        }

        UpdateWindowNumber();
        UpdateControlMode();
        UpdateTransform();
    }

    private void RefreshWindowList()
    {
        var windows = GetTopLevelWindows().Where(w => !string.IsNullOrWhiteSpace(w.Title)).ToList();
        WindowsComboBox.ItemsSource = windows;
        var currentTitle = GetCurrentWindowSettings().SelectedWindowTitle;
        if (!string.IsNullOrEmpty(currentTitle))
        {
            var match = windows.FirstOrDefault(w => w.Title == currentTitle);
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
        if (_sharedTargetWindow == IntPtr.Zero)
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

    private async void CaptureTimer_Tick(object? sender, EventArgs e)
    {
        if (_sharedIsCapturing) return; // 前のキャプチャが完了していない場合はスキップ
        _sharedIsCapturing = true;

        try
        {
            var hwnd = _sharedTargetWindow;
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            {
                _sharedIsCapturing = false;
                return;
            }

            if (!GetWindowRect(hwnd, out var rect))
            {
                _sharedIsCapturing = false;
                return;
            }

            var width = rect.Width;
            var height = rect.Height;
            if (width <= 0 || height <= 0)
            {
                _sharedIsCapturing = false;
                return;
            }

            // サイズが変わった場合のみ再作成
            if (_sharedCachedBitmap == null || width != _sharedCachedWidth || height != _sharedCachedHeight)
            {
                _sharedCachedGraphics?.Dispose();
                _sharedCachedBitmap?.Dispose();
                _sharedCachedBitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                _sharedCachedGraphics = Graphics.FromImage(_sharedCachedBitmap);
                _sharedBitmap = new WriteableBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
                _sharedCaptureBuffer = new byte[width * height * 4];
                _sharedCachedWidth = width;
                _sharedCachedHeight = height;
                // 全ウィンドウに共有Bitmapを設定
                foreach (var win in _allWindows)
                {
                    win.PreviewImage.Source = _sharedBitmap;
                }
            }

            var bitmap = _sharedCachedBitmap;
            var graphics = _sharedCachedGraphics;
            var buffer = _sharedCaptureBuffer;

            //  別スレッドでキャプチャ実行
            await Task.Run(() =>
            {
                var hdc = graphics.GetHdc();
                var success = PrintWindow(hwnd, hdc, 0);
                graphics.ReleaseHdc(hdc);

                if (!success)
                {
                    graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, new System.Drawing.Size(width, height), System.Drawing.CopyPixelOperation.SourceCopy);
                }

                var bitmapData = bitmap.LockBits(
                    new Rectangle(0, 0, width, height),
                    ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    Marshal.Copy(bitmapData.Scan0, buffer, 0, buffer.Length);
                }
                finally
                {
                    bitmap.UnlockBits(bitmapData);
                }
            });

            // UIスレッドでWriteableBitmapに書き込み
            _sharedBitmap.Lock();
            Marshal.Copy(buffer, 0, _sharedBitmap.BackBuffer, buffer.Length);
            _sharedBitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
            _sharedBitmap.Unlock();

            UpdateFps();
        }
        finally
        {
            _sharedIsCapturing = false;
        }
    }

    private void WindowsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WindowsComboBox.SelectedItem is WindowInfo info)
        {
            _sharedTargetWindow = info.Handle;
            var profile = GetCurrentWindowSettings();
            profile.SelectedWindowTitle = info.Title;
            SelectedWindowLabel.Text = $"{info.Title} ({info.Handle})";
            ApplySettingsToControls();
            ScheduleSettingsSave();
        }
        else
        {
            _sharedTargetWindow = IntPtr.Zero;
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
        var profile = GetCurrentWindowSettings();
        profile.ScaleX = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void OpenNewWindowButton_Click(object sender, RoutedEventArgs e)
    {
        var newWindow = new MainWindow(Guid.NewGuid().ToString());
        newWindow.Show();
    }

    private void ScaleYSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        var profile = GetCurrentWindowSettings();
        profile.ScaleY = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void OffsetXSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        var profile = GetCurrentWindowSettings();
        profile.OffsetX = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void OffsetYSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        var profile = GetCurrentWindowSettings();
        profile.OffsetY = e.NewValue;
        UpdateTransform();
        ScheduleSettingsSave();
    }

    private void ToggleFullscreenButton_Click(object sender, RoutedEventArgs e)
    {
        var profile = GetCurrentWindowSettings();

        if (WindowStyle == WindowStyle.None && WindowState == WindowState.Maximized)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = WindowState.Normal;
            profile.IsFullscreen = false;
        }
        else
        {
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            profile.IsFullscreen = true;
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
        var profile = GetCurrentWindowSettings();
        ImageScale.ScaleX = profile.ScaleX;
        ImageScale.ScaleY = profile.ScaleY;
        ImageTranslate.X = profile.OffsetX;
        ImageTranslate.Y = profile.OffsetY;
        ScaleXTextBox.Text = profile.ScaleX.ToString("0.00");
        ScaleYTextBox.Text = profile.ScaleY.ToString("0.00");
        OffsetXTextBox.Text = profile.OffsetX.ToString("0");
        OffsetYTextBox.Text = profile.OffsetY.ToString("0");
    }

    private void ScaleXTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(ScaleXTextBox.Text, out var value))
        {
            value = Math.Clamp(value, ScaleXSlider.Minimum, ScaleXSlider.Maximum);
            ScaleXSlider.Value = value;
        }
        else
        {
            ScaleXTextBox.Text = GetCurrentWindowSettings().ScaleX.ToString("0.00");
        }
    }

    private void ScaleXTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            ScaleXTextBox_LostFocus(sender, e);
            e.Handled = true;
        }
    }

    private void ScaleYTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(ScaleYTextBox.Text, out var value))
        {
            value = Math.Clamp(value, ScaleYSlider.Minimum, ScaleYSlider.Maximum);
            ScaleYSlider.Value = value;
        }
        else
        {
            ScaleYTextBox.Text = GetCurrentWindowSettings().ScaleY.ToString("0.00");
        }
    }

    private void ScaleYTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            ScaleYTextBox_LostFocus(sender, e);
            e.Handled = true;
        }
    }

    private void OffsetXTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(OffsetXTextBox.Text, out var value))
        {
            value = Math.Clamp(value, OffsetXSlider.Minimum, OffsetXSlider.Maximum);
            OffsetXSlider.Value = value;
        }
        else
        {
            OffsetXTextBox.Text = OffsetXSlider.Value.ToString("0");
        }
    }

    private void OffsetXTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            OffsetXTextBox_LostFocus(sender, e);
            e.Handled = true;
        }
    }

    private void OffsetYTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(OffsetYTextBox.Text, out var value))
        {
            value = Math.Clamp(value, OffsetYSlider.Minimum, OffsetYSlider.Maximum);
            OffsetYSlider.Value = value;
        }
        else
        {
            OffsetYTextBox.Text = OffsetYSlider.Value.ToString("0");
        }
    }

    private void OffsetYTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            OffsetYTextBox_LostFocus(sender, e);
            e.Handled = true;
        }
    }

    private void ResetPositionButton_Click(object sender, RoutedEventArgs e)
    {
        ScaleXSlider.Value = 1.0;
        ScaleYSlider.Value = 1.0;
        OffsetXSlider.Value = 0.0;
        OffsetYSlider.Value = 0.0;
    }

    private bool IsPrimaryWindow => _primaryWindowId == _windowId;

    private void UpdateControlMode()
    {
        if (DeleteOrExitButton == null)
            return;

        DeleteOrExitButton.Visibility = Visibility.Visible;
        DeleteOrExitButton.Content = IsPrimaryWindow ? "アプリ終了" : "ウィンドウ削除";
    }

    private void SaveMonitorInfo(WindowProfile profile)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;

        var monitor = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
            return;

        var info = new MONITORINFOEX();
        info.cbSize = Marshal.SizeOf<MONITORINFOEX>();
        if (GetMonitorInfo(monitor, ref info))
        {
            profile.MonitorLeft = info.rcMonitor.Left;
            profile.MonitorTop = info.rcMonitor.Top;
            profile.MonitorWidth = info.rcMonitor.Right - info.rcMonitor.Left;
            profile.MonitorHeight = info.rcMonitor.Bottom - info.rcMonitor.Top;
            profile.MonitorDeviceName = info.szDevice.TrimEnd('\0');
        }
    }

    private bool TryGetSavedMonitorRect(WindowProfile profile, out RECT monitorRect)
    {
        monitorRect = default;
        if (profile.MonitorWidth <= 0 || profile.MonitorHeight <= 0)
            return false;

        var point = new POINT { X = profile.MonitorLeft + 1, Y = profile.MonitorTop + 1 };
        var monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
            return false;

        var info = new MONITORINFOEX();
        info.cbSize = Marshal.SizeOf<MONITORINFOEX>();
        if (!GetMonitorInfo(monitor, ref info))
            return false;

        monitorRect = info.rcMonitor;
        return true;
    }

    private void DeleteOrExitButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsPrimaryWindow)
        {
            ExitApplication();
        }
        else
        {
            RemoveCurrentWindow();
        }
    }

    private void RemoveCurrentWindow()
    {
        _settings.OpenWindowIds.Remove(_windowId);
        _settings.WindowProfiles.Remove(_windowId);
        SaveSettings();

        Close();
    }

    private void ExitApplication()
    {
        Application.Current.Shutdown();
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

    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    private static extern void CopyMemory(IntPtr dest, IntPtr src, uint count);

    [DllImport("user32.dll")]
    private static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);

    [DllImport("user32.dll")]
    private static extern bool RemoveMenu(IntPtr hMenu, uint uPosition, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DrawMenuBar(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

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
