using ClaudeMonitoring.Core.Hours;

namespace ClaudeMonitoring.Core.Tests;

public class InstallTests
{
    [Fact]
    public void DataFolderIsNotTheInstallFolder()
    {
        Assert.NotEqual("ClaudeMonitoring", AppPaths.PackId, StringComparer.OrdinalIgnoreCase);
        Assert.False(AppPaths.DataInsideInstall(AppPaths.DefaultDataDir, AppPaths.InstallRoot));
        Assert.NotEqual(Path.GetFullPath(AppPaths.DefaultDataDir), Path.GetFullPath(AppPaths.InstallRoot), StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"C:\a\ClaudeMonitoring", @"C:\a\ClaudeMonitoring.App", false)]
    [InlineData(@"C:\a\ClaudeMonitoring", @"C:\a\ClaudeMonitoring", true)]
    [InlineData(@"C:\a\X\data", @"C:\a\X", true)]
    [InlineData(@"C:\a\X", @"C:\a\X\app", true)]
    public void DetectsOverlap(string data, string install, bool overlap) => Assert.Equal(overlap, AppPaths.DataInsideInstall(data, install));

    [Fact]
    public void DetectsHooksPointingToAnOldExe()
    {
        var oldExe = @"C:\dist\ClaudeMonitoring\ClaudeMonitoring.Hook.exe";
        var newExe = @"C:\Users\u\AppData\Local\ClaudeMonitoring.App\current\ClaudeMonitoring.Hook.exe";
        var settings = HooksInstaller.Install(HooksInstaller.Parse("{}"), HooksInstaller.BuildCommand(oldExe, "Pessoal"));
        Assert.True(HooksInstaller.PointsTo(settings, oldExe));
        Assert.False(HooksInstaller.PointsTo(settings, newExe));
        var repointed = HooksInstaller.Install(settings, HooksInstaller.BuildCommand(newExe, "Pessoal"));
        Assert.True(HooksInstaller.PointsTo(repointed, newExe));
        Assert.All(HooksInstaller.OurCommands(repointed), c => Assert.DoesNotContain(@"C:\dist", c));
        Assert.False(HooksInstaller.PointsTo(HooksInstaller.Parse("{}"), newExe));
    }
}
