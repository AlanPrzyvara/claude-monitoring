using Microsoft.UI.Dispatching;

namespace ClaudeMonitoring.App.Views;

internal static class TimerExtensions
{
    /// <summary>
    /// Subscribes <paramref name="tick"/> holding <paramref name="owner"/> only weakly. A DispatcherQueueTimer is not a
    /// XAML object, so a Tick handler capturing the page that owns the timer forms a native/managed cycle the GC never
    /// frees, and through the page the whole window leaks. Pass a static lambda.
    /// </summary>
    public static void OnTick<T>(this DispatcherQueueTimer timer, T owner, Action<T> tick) where T : class
    {
        var weak = new WeakReference<T>(owner);
        timer.Tick += (_, _) =>
        {
            if (weak.TryGetTarget(out var o)) tick(o);
        };
    }
}
