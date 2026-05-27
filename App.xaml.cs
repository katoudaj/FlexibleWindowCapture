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
        global::FlexibleWindowCaptureApp.MainWindow.EnsureSettingsLoaded();

        var savedIds = global::FlexibleWindowCaptureApp.MainWindow.GetSavedWindowIds();
        if (savedIds.Count == 0)
        {
            new MainWindow().Show();
            return;
        }

        foreach (var id in savedIds)
        {
            new MainWindow(id).Show();
        }
    }
}


