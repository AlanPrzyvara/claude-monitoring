using System.Text.Json;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Alerts;
using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.Core.Tests;

public class AlertTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static UsageData Data(double session, DateTimeOffset sessionReset, double weekly = 10) =>
        new(new UsageWindow(session, sessionReset), new UsageWindow(weekly, Now.AddDays(3)));

    [Fact]
    public void NotifiesOncePerResetWindow()
    {
        var store = new MemoryAlertStore();
        var reset = Now.AddMinutes(160);
        var first = AlertLogic.Evaluate("a", "Pessoal", Data(85, reset), [], store, Now);
        var msg = Assert.Single(first);
        Assert.Equal("Pessoal: sessão em 85%", msg.Title);
        Assert.Contains("em 2h40", msg.Body);
        Assert.Empty(AlertLogic.Evaluate("a", "Pessoal", Data(90, reset), [], store, Now));
    }

    [Fact]
    public void ThresholdUsesRoundedPercent()
    {
        var store = new MemoryAlertStore();
        Assert.Single(AlertLogic.Evaluate("a", "P", Data(79.5, Now.AddHours(1)), [], store, Now));
        Assert.Empty(AlertLogic.Evaluate("a", "Q", Data(79.4, Now.AddHours(1)), [], store, Now));
    }

    [Fact]
    public void RenewedAfterNewResetBelowThreshold()
    {
        var store = new MemoryAlertStore();
        AlertLogic.Evaluate("a", "P", Data(85, Now.AddHours(1)), [], store, Now);
        Assert.Empty(AlertLogic.Evaluate("a", "P", Data(70, Now.AddHours(1)), [], store, Now)); // same window
        var renewed = Assert.Single(AlertLogic.Evaluate("a", "P", Data(3, Now.AddHours(5)), [], store, Now));
        Assert.Equal("P: sessão renovada", renewed.Title);
        Assert.Empty(AlertLogic.Evaluate("a", "P", Data(4, Now.AddHours(5)), [], store, Now));
    }

    [Fact]
    public void SuggestsAccountWithRoom()
    {
        var store = new MemoryAlertStore();
        var peers = new List<AlertPeer>
        {
            new("a", "P", Data(85, Now.AddHours(1)), false),
            new("b", "Trabalho", Data(20, Now.AddHours(1), 30), false),
        };
        var msg = Assert.Single(AlertLogic.Evaluate("a", "P", peers[0].Data, peers, store, Now));
        Assert.Contains("Use Trabalho (sessão 20%, semana 30%)", msg.Body);
    }

    private static List<AlertMessage> Eval(IAlertStore store, double session, DateTimeOffset reset, AlertOptions options, DateTimeOffset? fullAt = null) =>
        AlertLogic.Evaluate("a", "P", Data(session, reset), [], store, Now, options, fullAt, TimeZoneInfo.Utc);

    [Fact]
    public void EachThresholdNotifiesOncePerWindow()
    {
        var store = new MemoryAlertStore();
        var options = new AlertOptions([50, 80, 90, 95]);
        var reset = Now.AddHours(2);
        Assert.Empty(Eval(store, 45, reset, options));
        Assert.Equal("P: sessão em 52%", Assert.Single(Eval(store, 52, reset, options)).Title);
        Assert.Empty(Eval(store, 60, reset, options));
        Assert.Equal("P: sessão em 83%", Assert.Single(Eval(store, 83, reset, options)).Title);
        Assert.Empty(Eval(store, 85, reset, options));
        // jumping past two thresholds at once sends a single alert
        Assert.Equal("P: sessão em 97%", Assert.Single(Eval(store, 97, reset, options)).Title);
        Assert.Empty(Eval(store, 99, reset, options));
        // new window below the lowest threshold: renewed once
        Assert.Equal("P: sessão renovada", Assert.Single(Eval(store, 2, Now.AddHours(5), options)).Title);
        Assert.Empty(Eval(store, 3, Now.AddHours(5), options));
    }

    [Fact]
    public void OnlyEnabledThresholdsNotify()
    {
        var store = new MemoryAlertStore();
        var options = new AlertOptions([90]);
        Assert.Empty(Eval(store, 85, Now.AddHours(1), options));
        Assert.Single(Eval(store, 91, Now.AddHours(1), options));
        Assert.Empty(Eval(new MemoryAlertStore(), 99, Now.AddHours(1), new AlertOptions([])));
    }

    [Fact]
    public void LegacyStoredValueCountsAs80()
    {
        var store = new MemoryAlertStore();
        var reset = Now.AddHours(1);
        store.Set("alert.P.session", (reset.ToUnixTimeSeconds() / 60).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var options = new AlertOptions([80, 90]);
        Assert.Empty(Eval(store, 85, reset, options)); // 80% already sent by the old version
        Assert.Single(Eval(store, 90, reset, options));
    }

    [Fact]
    public void ForecastAlertOncePerSessionWhenUnder30Min()
    {
        var store = new MemoryAlertStore();
        var on = new AlertOptions([], ForecastAlert: true);
        var reset = Now.AddHours(2);
        Assert.Empty(Eval(store, 70, reset, on, Now.AddMinutes(45))); // too far
        Assert.Empty(Eval(store, 70, reset, on)); // no forecast
        Assert.Empty(Eval(store, 70, reset, new AlertOptions([]), Now.AddMinutes(20))); // switched off
        var msg = Assert.Single(Eval(store, 70, reset, on, Now.AddMinutes(20)));
        Assert.Equal("P: sessão chega a 100% em ~20 min", msg.Title);
        Assert.Contains("100% às 12:20", msg.Body);
        Assert.Contains("renova em 2h00", msg.Body);
        Assert.Empty(Eval(store, 75, reset, on, Now.AddMinutes(15)));
        Assert.Single(Eval(store, 10, Now.AddHours(5), on, Now.AddMinutes(10))); // next session
    }
}

public class AlertSettingsTests
{
    [Fact]
    public void OldSettingsKeep80Percent()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("""{"Accounts":[],"NotificationsEnabled":true}""")!;
        s.Normalize();
        Assert.Equal([80], s.AlertThresholds);
        Assert.False(s.ForecastAlertEnabled);
    }

    [Fact]
    public void ChosenThresholdsRoundTrip()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("""{"Accounts":[],"AlertThresholds":[95,50,50,0,120],"ForecastAlertEnabled":true}""")!;
        s.Normalize();
        Assert.Equal([50, 95], s.AlertThresholds);
        Assert.True(s.ForecastAlertEnabled);

        var none = JsonSerializer.Deserialize<AppSettings>("""{"Accounts":[],"AlertThresholds":[]}""")!;
        none.Normalize();
        Assert.Empty(none.AlertThresholds);

        var nul = JsonSerializer.Deserialize<AppSettings>("""{"Accounts":[],"AlertThresholds":null}""")!;
        nul.Normalize();
        Assert.Equal([80], nul.AlertThresholds);
    }
}
