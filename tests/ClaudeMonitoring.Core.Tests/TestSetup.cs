using System.Runtime.CompilerServices;

namespace ClaudeMonitoring.Core.Tests;

internal static class TestSetup
{
    /// <summary>Keeps test logs (and any file the Core writes) out of the user's real data folder.</summary>
    [ModuleInitializer]
    internal static void Init()
    {
        AppPaths.DataDir = Path.Combine(Path.GetTempPath(), "claude-monitoring-tests");
    }
}
