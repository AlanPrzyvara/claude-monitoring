using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ClaudeMonitoring.App;

/// <summary>Custom entry point so a second launch is redirected to the running instance.</summary>
public static class Program
{
    public const string InstanceKey = "ClaudeMonitoring.Main";

    [STAThread]
    private static int Main(string[] args)
    {
        // Velopack: must run first (handles install/update/uninstall hooks and exits when invoked by the installer)
        Velopack.VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Services.InstallMaintenance.BeforeUninstall())
            .Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();

        if (RedirectToExistingInstance())
        {
            return 0;
        }

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }

    private static bool RedirectToExistingInstance()
    {
        try
        {
            var instance = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (instance.IsCurrent)
            {
                instance.Activated += (_, _) => App.Current?.OnRedirectedActivation();
                return false;
            }
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // must not block the STA thread on the async call itself
            Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask()).Wait(TimeSpan.FromSeconds(5));
            return true;
        }
        catch (Exception ex)
        {
            Core.Log.Error("single-instance check failed", ex);
            return false;
        }
    }
}
