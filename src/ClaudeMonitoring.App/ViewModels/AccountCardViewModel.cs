using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Usage;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ClaudeMonitoring.App.ViewModels;

public sealed partial class AccountCardViewModel : ObservableObject
{
    private readonly Func<string, UsageData?, DateTimeOffset, UsageForecastResult>? _forecast;

    /// <param name="forecast">forecast provider (account id, current usage, reading time), see <see cref="UsageHistory.Forecast"/></param>
    public AccountCardViewModel(AccountConfig account, Func<string, UsageData?, DateTimeOffset, UsageForecastResult>? forecast = null)
    {
        _forecast = forecast;
        Account = account;
        Label = account.Label;
        BorderBrush = Theme.CardStroke;
        CardBackground = Theme.CardSheen;
    }

    public AccountConfig Account { get; private set; }
    public string Id => Account.Id;

    [ObservableProperty] public partial string Label { get; set; }
    [ObservableProperty] public partial AccountState State { get; set; } = AccountState.Loading;
    [ObservableProperty] public partial int SessionPercent { get; set; }
    [ObservableProperty] public partial int WeeklyPercent { get; set; }
    [ObservableProperty] public partial string SessionCaption { get; set; } = "sessão";
    [ObservableProperty] public partial string WeeklyCaption { get; set; } = "semana";
    [ObservableProperty] public partial string SessionReset { get; set; } = "";
    [ObservableProperty] public partial string WeeklyReset { get; set; } = "";

    /// <summary>"100% às 15:40" when the current pace fills the session before it renews, else "".</summary>
    [ObservableProperty] public partial string SessionForecast { get; set; } = "";
    [ObservableProperty] public partial Visibility SessionForecastVisibility { get; set; } = Visibility.Collapsed;

    /// <summary>"100% sex 18:00" when the current pace fills the week before it renews, else "".</summary>
    [ObservableProperty] public partial string WeeklyForecast { get; set; } = "";
    [ObservableProperty] public partial Visibility WeeklyForecastVisibility { get; set; } = Visibility.Collapsed;
    [ObservableProperty] public partial bool IsStale { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "carregando…";
    [ObservableProperty] public partial string StatusGlyph { get; set; } = "\uE823";
    [ObservableProperty] public partial Brush StatusBrush { get; set; } = Theme.TextSecondary;
    [ObservableProperty] public partial Visibility RingsVisibility { get; set; } = Visibility.Collapsed;
    [ObservableProperty] public partial Visibility StatusVisibility { get; set; } = Visibility.Visible;
    [ObservableProperty] public partial Visibility StaleVisibility { get; set; } = Visibility.Collapsed;
    [ObservableProperty] public partial Visibility RecommendedVisibility { get; set; } = Visibility.Collapsed;
    [ObservableProperty] public partial Brush BorderBrush { get; set; }
    [ObservableProperty] public partial Brush CardBackground { get; set; }

    public DateTimeOffset? UpdatedAt => State.UpdatedAt;

    public void UpdateAccount(AccountConfig account)
    {
        Account = account;
        Label = account.Label;
    }

    /// <param name="highlight">accent border/tint on the card</param>
    /// <param name="showChip">"recomendada" chip (only meaningful with more than one account)</param>
    public void SetRecommended(bool highlight, bool showChip)
    {
        BorderBrush = highlight ? Theme.RecommendedStroke : Theme.CardStroke;
        CardBackground = highlight ? Theme.RecommendedFill : Theme.CardSheen;
        RecommendedVisibility = showChip ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Apply(AccountState state)
    {
        State = state;
        RefreshCaptions();
    }

    /// <summary>Recomputes captions (called every 30 s for the countdown).</summary>
    public void RefreshCaptions()
    {
        var s = State;
        var now = DateTimeOffset.UtcNow;
        if (s.HasUsage)
        {
            SessionPercent = s.Usage!.SessionPercent;
            WeeklyPercent = s.Usage.WeeklyPercent;
            SessionCaption = UsageMath.SessionCaption(s.Usage.Session, now);
            WeeklyCaption = UsageMath.WeeklyCaption(s.Usage.Weekly);
            SessionReset = s.Usage.Session?.ResetsAt is { } sr ? "renova " + UsageMath.Countdown(sr, now) : "sem janela ativa";
            WeeklyReset = s.Usage.Weekly?.ResetsAt is { } wr ? "renova " + UsageMath.WeekdayTime(wr) : "sem janela ativa";
            ApplyForecast(s.Stale || _forecast is null
                ? UsageForecastResult.None
                : _forecast(Id, s.Usage, s.UpdatedAt ?? now), now);
            IsStale = s.Stale;
            RingsVisibility = Visibility.Visible;
            StaleVisibility = s.Stale ? Visibility.Visible : Visibility.Collapsed;
            StatusText = "";
            StatusVisibility = Visibility.Collapsed;
            return;
        }
        ApplyForecast(UsageForecastResult.None, now);
        RingsVisibility = Visibility.Collapsed;
        StatusVisibility = Visibility.Visible;
        StaleVisibility = Visibility.Collapsed;
        IsStale = false;
        (StatusText, StatusGlyph, StatusBrush) = s.Status switch
        {
            AccountStatus.Loading => ("carregando…", "\uE823", Theme.TextSecondary),
            AccountStatus.LoginExpired => ("login expirado — " + (s.Message ?? UsageService.MsgOpenClaudeCode), "\uE8D7", Theme.Warning),
            _ => ("indisponível" + (string.IsNullOrEmpty(s.Message) ? "" : " — " + s.Message), "\uE7BA", Theme.Warning),
        };
    }

    private void ApplyForecast(UsageForecastResult f, DateTimeOffset now)
    {
        SessionForecast = f.SessionFullAt is { } sf && sf > now ? UsageForecast.SessionCaption(sf) : "";
        SessionForecastVisibility = SessionForecast.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WeeklyForecast = f.WeeklyFullAt is { } wf && wf > now ? UsageForecast.WeeklyCaption(wf) : "";
        WeeklyForecastVisibility = WeeklyForecast.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
