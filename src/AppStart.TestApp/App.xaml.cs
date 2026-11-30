using System.Windows;
using AppStart.Probes;
using AppStart.TestApp.Services;
using AppStart.TestApp.ViewModels;

namespace AppStart.TestApp;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Headless probe mode for the e2e suite (spec test-applications "Headless probe mode"): no window,
        // no admin check, because the probes run as operator too; result in the JSON file, exit code 0, 2 or 3.
        if (ProbeCommandLine.IsProbeRequest(e.Args))
        {
            var result = ProbeProgram.Run(ProbePrograms.TestApp, e.Args, ProbeEnvironment.ForSystem(AppContext.BaseDirectory));
            Shutdown(result.ExitCode);
            return;
        }

        var env = new TestEnvironment();

        // The manifest already demands elevation. This check also covers bypasses such as
        // __COMPAT_LAYER=RunAsInvoker: without admin rights the app stops, like the real fat clients.
        if (!env.IsElevatedAdministrator)
        {
            MessageBox.Show(Texts.NoAdminMessage, Texts.NoAdminTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var window = new MainWindow { DataContext = new MainViewModel(env, new ProbeService()) };
        MainWindow = window;
        window.Show();
    }
}
