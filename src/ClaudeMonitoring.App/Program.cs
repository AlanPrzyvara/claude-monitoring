using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ClaudeMonitoring.App;

/// <summary>Custom entry point so a second launch is redirected to the running instance.</summary>
public static class Program
{
    public const string InstanceKey = "ClaudeMonitoring.Main";

    /// <summary>Passed by App.Restart: wait for the old instance to exit instead of redirecting to it.</summary>
    public const string RestartedArg = "--restarted";

    [STAThread]
    private static int Main(string[] args)
    {
        // Velopack: must run first (handles install/update/uninstall hooks and exits when invoked by the installer)
        Velopack.VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Services.InstallMaintenance.BeforeUninstall())
            .Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();

        if (args.Contains(RestartedArg)) WaitForPreviousInstance();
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

    private static void WaitForPreviousInstance()
    {
        var until = DateTime.UtcNow.AddSeconds(45);
        try
        {
            while (DateTime.UtcNow < until)
            {
                var instance = AppInstance.FindOrRegisterForKey(InstanceKey);
                if (instance.IsCurrent) return; // registered: RedirectToExistingInstance finds itself and wires activation
                Thread.Sleep(250);
            }
        }
        catch (Exception ex)
        {
            Core.Log.Error("restart wait failed", ex);
        }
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
