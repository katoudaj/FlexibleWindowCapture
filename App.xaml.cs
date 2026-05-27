using System.Configuration;
using System.Data;
using System.Windows;

namespace FlexibleWindowCaptureApp;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        global::FlexibleWindowCaptureApp.MainWindow.EnsureSettingsLoaded();

        var savedIds = global::FlexibleWindowCaptureApp.MainWindow.GetSavedWindowIds();
        if (savedIds.Count == 0)
        {
            var main = new MainWindow();
            MainWindow = main;
            main.Show();
            return;
        }

        MainWindow? mainWindow = null;
        for (var i = 0; i < savedIds.Count; i++)
        {
            var window = new MainWindow(savedIds[i]);
            if (i == 0)
            {
                mainWindow = window;
            }
            window.Show();
        }

        if (mainWindow != null)
        {
            MainWindow = mainWindow;
        }
    }
}


