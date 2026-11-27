using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Usage;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClaudeMonitoring.App.ViewModels;

public sealed partial class AccountCardViewModel : ObservableObject
{
    private static readonly SolidColorBrush GreenBorder = new(Color.FromArgb(255, 77, 194, 122));
    private static readonly SolidColorBrush NoBorder = new(Colors.Transparent);

    public AccountCardViewModel(AccountConfig account)
    {
        Account = account;
        Label = account.Label;
    }

    public AccountConfig Account { get; private set; }
    public string Id => Account.Id;

    [ObservableProperty] public partial string Label { get; set; }
    [ObservableProperty] public partial AccountState State { get; set; } = AccountState.Loading;
    [ObservableProperty] public partial int SessionPercent { get; set; }
    [ObservableProperty] public partial int WeeklyPercent { get; set; }
    [ObservableProperty] public partial string SessionCaption { get; set; } = "sessão";
    [ObservableProperty] public partial string WeeklyCaption { get; set; } = "semana";
    [ObservableProperty] public partial bool IsStale { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "carregando…";
    [ObservableProperty] public partial Visibility RingsVisibility { get; set; } = Visibility.Collapsed;
    [ObservableProperty] public partial Visibility StatusVisibility { get; set; } = Visibility.Visible;
    [ObservableProperty] public partial Brush BorderBrush { get; set; } = NoBorder;

    public void UpdateAccount(AccountConfig account)
    {
        Account = account;
        Label = account.Label;
    }

    public void SetRecommended(bool recommended) => BorderBrush = recommended ? GreenBorder : NoBorder;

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
            IsStale = s.Stale;
            RingsVisibility = Visibility.Visible;
            StatusText = s.Stale ? "sem conexão" : "";
            StatusVisibility = s.Stale ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        RingsVisibility = Visibility.Collapsed;
        StatusVisibility = Visibility.Visible;
        IsStale = false;
        StatusText = s.Status switch
        {
            AccountStatus.Loading => "carregando…",
            AccountStatus.LoginExpired => "login expirado — " + (s.Message ?? UsageService.MsgOpenClaudeCode),
            _ => "indisponível" + (string.IsNullOrEmpty(s.Message) ? "" : " — " + s.Message),
        };
    }
}
