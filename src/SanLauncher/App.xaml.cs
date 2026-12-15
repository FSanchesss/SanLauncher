using System.Windows;
using System.Windows.Threading;

namespace SanLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnError;
        Core.SelfUpdate.AfterStart(e.Args);
        base.OnStartup(e);
    }

    static void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "SanLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
