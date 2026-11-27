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
}
