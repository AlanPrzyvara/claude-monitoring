using System.Text.Json.Nodes;
using ClaudeMonitoring.Core.Hours;

namespace ClaudeMonitoring.Core.Tests;

public class HooksInstallerTests
{
    private const string Cmd = "\"C:\\app\\ClaudeMonitoring.Hook.exe\" --account Pessoal";

    [Fact]
    public void InstallAddsAllEventsAndKeepsOtherHooks()
    {
        var settings = HooksInstaller.Parse("""
        {
          "model": "x",
          "hooks": { "Stop": [ { "matcher": "", "hooks": [ { "type": "command", "command": "other.exe" } ] } ] }
        }
        """);
        var installed = HooksInstaller.Install(settings, Cmd);
        Assert.True(HooksInstaller.IsInstalled(installed));
        Assert.False(HooksInstaller.IsInstalled(settings)); // input not mutated
        var hooks = installed["hooks"]!.AsObject();
        Assert.Equal(HookEventNames.All.Length, hooks.Count);
        Assert.Equal(2, hooks["Stop"]!.AsArray().Count);
        Assert.Equal("x", installed["model"]!.GetValue<string>());
    }

    [Fact]
    public void InstallIsIdempotent()
    {
        var once = HooksInstaller.Install(new JsonObject(), Cmd);
        var twice = HooksInstaller.Install(once, Cmd);
        Assert.Single(twice["hooks"]!["UserPromptSubmit"]!.AsArray());
    }

    [Fact]
    public void UninstallRemovesOnlyOurEntries()
    {
        var settings = HooksInstaller.Parse("""
        { "hooks": { "Stop": [ { "matcher": "", "hooks": [ { "type": "command", "command": "other.exe" } ] } ] } }
        """);
        var removed = HooksInstaller.Uninstall(HooksInstaller.Install(settings, Cmd));
        Assert.False(HooksInstaller.IsInstalled(removed));
        var hooks = removed["hooks"]!.AsObject();
        Assert.Single(hooks);
        Assert.Equal("other.exe", hooks["Stop"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Null(HooksInstaller.Uninstall(HooksInstaller.Install(new JsonObject(), Cmd))["hooks"]);
    }

    [Fact]
    public void CommandQuotesLabelsWithSpaces()
    {
        Assert.Equal("\"C:\\a b\\ClaudeMonitoring.Hook.exe\" --account \"Minha conta\"", HooksInstaller.BuildCommand(@"C:\a b\ClaudeMonitoring.Hook.exe", "Minha conta"));
        Assert.Equal("\"C:\\x.exe\" --account Pessoal", HooksInstaller.BuildCommand(@"C:\x.exe", "Pessoal"));
    }

    [Fact]
    public void ParsesHookEventLines()
    {
        var e = HoursService.ParseEventLine("""{"ts":1700000000000,"event":"Stop","session_id":"s","cwd":"C:\\x","tool_name":null}"""u8.ToArray());
        Assert.NotNull(e);
        Assert.Equal(("Stop", "s", @"C:\x"), (e!.Event, e.SessionId, e.Cwd));
        Assert.Null(HoursService.ParseEventLine("""{"event":"Stop"}"""u8.ToArray()));
        Assert.Null(HoursService.ParseEventLine("garbage"u8.ToArray()));
    }
}
