using System.Text.Json;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Windowing;

namespace ClaudeMonitoring.Core.Tests;

public class FullscreenDetectionTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);

    [Fact]
    public void WindowCoveringTheMonitorIsFullscreen()
    {
        Assert.True(WindowGeometry.IsFullscreen(new PixelRect(0, 0, 1920, 1080), Monitor, "UnityWndClass", false));
    }

    [Fact]
    public void OverhangingBorderlessWindowIsFullscreen()
    {
        Assert.True(WindowGeometry.IsFullscreen(new PixelRect(-1, -1, 1922, 1082), Monitor, "Chrome_WidgetWin_1", false));
    }

    [Fact]
    public void SmallerWindowIsNotFullscreen()
    {
        Assert.False(WindowGeometry.IsFullscreen(new PixelRect(0, 0, 1920, 1040), Monitor, "Notepad", false));
        Assert.False(WindowGeometry.IsFullscreen(new PixelRect(1, 0, 1919, 1080), Monitor, "Notepad", false));
    }

    [Fact]
    public void MaximizedCaptionedWindowIsNotFullscreen()
    {
        // auto-hide taskbar: a maximized window overhangs the monitor by its resize borders
        Assert.False(WindowGeometry.IsFullscreen(new PixelRect(-8, -8, 1936, 1096), Monitor, "Notepad", maximizedWithCaption: true));
    }

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    public void DesktopIsNeverFullscreen(string cls)
    {
        Assert.False(WindowGeometry.IsFullscreen(new PixelRect(0, 0, 1920, 1080), Monitor, cls, false));
    }

    [Fact]
    public void FullscreenOnOtherMonitorDoesNotCoverThisOne()
    {
        var second = new PixelRect(1920, 0, 2560, 1440);
        Assert.False(WindowGeometry.IsFullscreen(new PixelRect(0, 0, 1920, 1080), second, "Game", false));
        Assert.True(WindowGeometry.IsFullscreen(new PixelRect(1920, 0, 2560, 1440), second, "Game", false));
    }

    [Fact]
    public void DegenerateRectsAreNotFullscreen()
    {
        Assert.False(WindowGeometry.IsFullscreen(new PixelRect(0, 0, 0, 0), new PixelRect(0, 0, 0, 0), "X", false));
    }
}

public class FullscreenAutoHideTests
{
    [Fact]
    public void HidesWhileFullscreenAndShowsAfter()
    {
        var s = new FullscreenAutoHide();
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, true, true, null));
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42));
        Assert.True(s.AutoHidden);
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, true, false, 42));
        Assert.Equal(AutoHideAction.Show, s.Evaluate(true, true, false, null));
        Assert.False(s.AutoHidden);
    }

    [Fact]
    public void DisabledNeverHidesAndDisablingRestores()
    {
        var s = new FullscreenAutoHide();
        Assert.Equal(AutoHideAction.None, s.Evaluate(false, true, true, 42));
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42));
        Assert.Equal(AutoHideAction.Show, s.Evaluate(false, true, false, 42));
    }

    [Fact]
    public void UserHiddenWindowIsNotTouched()
    {
        var s = new FullscreenAutoHide();
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, false, false, 42));
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, false, false, null));
    }

    [Fact]
    public void UserHidingDuringFullscreenKeepsItHidden()
    {
        var s = new FullscreenAutoHide();
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42));
        s.UserHidden();
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, false, false, 42));
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, false, false, null));
    }

    [Fact]
    public void UserShowingDuringFullscreenWinsUntilThatWindowGoes()
    {
        var s = new FullscreenAutoHide();
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42));
        s.UserShown(42, foregroundIsNeutral: false);
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, true, true, 42));
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, true, true, null));
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42)); // a new fullscreen session hides again
    }

    [Fact]
    public void ShowingFromTheTrayOverridesTheFullscreenItHidFor()
    {
        var s = new FullscreenAutoHide();
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42));
        s.UserShown(null, foregroundIsNeutral: true); // the tray has the focus, not the game
        Assert.Equal(42, s.SuppressedFor);
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, true, true, 42)); // back in the game: stays visible
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, true, true, null)); // game closed / left
        Assert.Null(s.SuppressedFor);
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42));
    }

    [Fact]
    public void ShowingWithARegularForegroundDoesNotSuppressAnOldFullscreen()
    {
        var s = new FullscreenAutoHide();
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, false, false, 42)); // seen while the user had it hidden
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, false, false, null)); // then a normal window took over
        s.UserShown(null, foregroundIsNeutral: true);
        Assert.Null(s.SuppressedFor);
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 42));
    }

    [Fact]
    public void AnotherFullscreenWindowEndsTheOverride()
    {
        var s = new FullscreenAutoHide();
        s.UserShown(42, foregroundIsNeutral: false);
        Assert.Equal(AutoHideAction.None, s.Evaluate(true, true, true, 42));
        Assert.Equal(AutoHideAction.Hide, s.Evaluate(true, true, true, 7));
    }

    [Theory]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Shell_SecondaryTrayWnd", true)]
    [InlineData("NotifyIconOverflowWindow", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData(null, false)]
    public void TaskbarAndTrayAreNeutral(string? cls, bool neutral)
    {
        Assert.Equal(neutral, WindowGeometry.IsNeutralForegroundClass(cls));
    }
}

public class WindowPlacementTests
{
    private const int Margin = 20;
    private static readonly MonitorInfo Primary = new(@"\\.\DISPLAY1", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true, 1.0);
    private static readonly MonitorInfo Right = new(@"\\.\DISPLAY2", new(1920, -200, 2560, 1440), new(1920, -200, 2560, 1400), false, 1.5);

    [Fact]
    public void NothingSavedUsesTopRightOfPrimary()
    {
        var (x, y) = WindowGeometry.Resolve(null, null, null, 372, 160, [Right, Primary], Margin);
        Assert.Equal((1920 - 372 - 20, 20), (x, y));
    }

    [Fact]
    public void DefaultMarginFollowsPrimaryScale()
    {
        var primary = Primary with { Scale = 1.5 };
        var (x, y) = WindowGeometry.Resolve(null, null, null, 300, 100, [primary], Margin);
        Assert.Equal((1920 - 300 - 30, 30), (x, y));
    }

    [Fact]
    public void SavedMonitorGetsSameRelativeSpot()
    {
        var saved = WindowGeometry.Capture(new PixelRect(2000, -100, 372, 160), Right);
        Assert.Equal(@"\\.\DISPLAY2", saved.Monitor);
        Assert.Equal((80, 100), (saved.OffsetX, saved.OffsetY));
        // the virtual-screen layout changed (monitor moved to the left of the primary)
        var moved = Right with { Bounds = new(-2560, 0, 2560, 1440), WorkArea = new(-2560, 0, 2560, 1400) };
        var (x, y) = WindowGeometry.Resolve(saved, 2000, -100, 372, 160, [Primary, moved], Margin);
        Assert.Equal((-2560 + 80, 100), (x, y));
    }

    [Fact]
    public void RightAnchoredWindowStaysAnchoredAfterResolutionChange()
    {
        var saved = WindowGeometry.Capture(new PixelRect(1920 - 372 - 20, 20, 372, 160), Primary);
        var bigger = Primary with { Bounds = new(0, 0, 2560, 1440), WorkArea = new(0, 0, 2560, 1400) };
        var (x, y) = WindowGeometry.Resolve(saved, null, null, 372, 160, [bigger], Margin);
        Assert.Equal((2560 - 372 - 20, 20), (x, y));
    }

    [Fact]
    public void BottomLeftAnchorScalesWithDpi()
    {
        var saved = WindowGeometry.Capture(new PixelRect(10, 1040 - 160 - 40, 372, 160), Primary);
        var hiDpi = Primary with { Scale = 2.0 };
        var (x, y) = WindowGeometry.Resolve(saved, null, null, 744, 320, [hiDpi], Margin);
        Assert.Equal((20, 1040 - 320 - 80), (x, y));
    }

    [Fact]
    public void AnchorUsesTheSavedSizeNotTheStartupPlaceholder()
    {
        var saved = WindowGeometry.Capture(new PixelRect(1500, 1040 - 400 - 20, 372, 400), Primary);
        // at startup the window is still 372x160; it grows to 400 once the content is measured
        Assert.Equal((1500, 620), WindowGeometry.Resolve(saved, null, null, 372, 160, [Primary], Margin));
    }

    [Fact]
    public void MissingMonitorFallsBackToPrimaryDefaultCorner()
    {
        var saved = WindowGeometry.Capture(new PixelRect(3000, 500, 372, 160), Right);
        var (x, y) = WindowGeometry.Resolve(saved, 3000, 500, 372, 160, [Primary], Margin);
        Assert.Equal((1920 - 372 - 20, 20), (x, y));
    }

    [Fact]
    public void MonitorNameMatchIsCaseInsensitive()
    {
        var saved = WindowGeometry.Capture(new PixelRect(100, 100, 372, 160), Primary);
        saved.Monitor = saved.Monitor.ToLowerInvariant();
        Assert.Equal((100, 100), WindowGeometry.Resolve(saved, null, null, 372, 160, [Primary], Margin));
    }

    [Fact]
    public void ResultIsClampedInsideTheWorkArea()
    {
        var saved = WindowGeometry.Capture(new PixelRect(1500, 900, 372, 160), Primary); // right/bottom anchored
        var small = Primary with { Bounds = new(0, 0, 1280, 720), WorkArea = new(0, 0, 1280, 680) };
        var (x, y) = WindowGeometry.Resolve(saved, null, null, 2000, 900, [small], Margin);
        Assert.Equal((0, 0), (x, y));
    }

    [Fact]
    public void LegacyPositionIsKeptAndClampedOnItsMonitor()
    {
        Assert.Equal((500, 300), WindowGeometry.Resolve(null, 500, 300, 372, 160, [Primary, Right], Margin));
        Assert.Equal((1920 + 2560 - 372, -200),WindowGeometry.Resolve(null, 4400, -300, 372, 160, [Primary, Right], Margin));
    }

    [Fact]
    public void LegacyPositionOffEveryMonitorUsesDefaultCorner()
    {
        Assert.Equal((1920 - 372 - 20, 20), WindowGeometry.Resolve(null, 9000, 9000, 372, 160, [Primary], Margin));
    }

    [Fact]
    public void NoMonitorsKeepsLegacyCoordinates()
    {
        Assert.Equal((5, 6), WindowGeometry.Resolve(null, 5, 6, 372, 160, [], Margin));
    }

    [Fact]
    public void SettingsRoundTripAndMigration()
    {
        var old = JsonSerializer.Deserialize<AppSettings>("""{"WindowX": 10, "WindowY": 20}""")!;
        old.Normalize();
        Assert.Null(old.WindowPlacement);
        Assert.True(old.HideInFullscreen);
        Assert.Equal((10, 20), WindowGeometry.Resolve(old.WindowPlacement, old.WindowX, old.WindowY, 372, 160, [Primary], Margin));

        old.WindowPlacement = WindowGeometry.Capture(new PixelRect(2000, -100, 372, 160), Right);
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old))!;
        back.Normalize();
        Assert.Equal(@"\\.\DISPLAY2", back.WindowPlacement?.Monitor);
        Assert.Equal(1.5, back.WindowPlacement!.Scale);

        var broken = JsonSerializer.Deserialize<AppSettings>("""{"WindowPlacement": {"Monitor": ""}}""")!;
        broken.Normalize();
        Assert.Null(broken.WindowPlacement);
    }
}
