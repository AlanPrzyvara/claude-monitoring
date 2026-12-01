using System.Collections.ObjectModel;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Usage;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClaudeMonitoring.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public ObservableCollection<AccountCardViewModel> Accounts { get; } = [];

    /// <summary>Recent readings per account, for the "100% às …" forecasts (fed by the app on every fetch).</summary>
    public UsageHistory History { get; } = new();

    [ObservableProperty] public partial string? RecommendedId { get; set; }

    /// <summary>"Efeitos de destaque" (Aparência).</summary>
    public bool AccentEffects
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            UpdateRecommendation();
        }
    } = true;

    /// <summary>"atualizado agora" / "atualizado há 3 min" (newest successful update of any account).</summary>
    [ObservableProperty] public partial string LastUpdatedText { get; set; } = "carregando…";

    /// <summary>Raised after any account state is applied.</summary>
    public event Action? StateApplied;

    public void SyncAccounts(IReadOnlyList<AccountConfig> accounts, Func<string, AccountState> stateFor)
    {
        for (var i = Accounts.Count - 1; i >= 0; i--)
        {
            if (accounts.All(a => a.Id != Accounts[i].Id)) Accounts.RemoveAt(i);
        }
        for (var i = 0; i < accounts.Count; i++)
        {
            var existing = Accounts.FirstOrDefault(c => c.Id == accounts[i].Id);
            if (existing is null)
            {
                existing = new AccountCardViewModel(accounts[i], History.Forecast);
                existing.Apply(stateFor(accounts[i].Id));
                Accounts.Insert(Math.Min(i, Accounts.Count), existing);
            }
            else
            {
                existing.UpdateAccount(accounts[i]);
                var idx = Accounts.IndexOf(existing);
                if (idx != i) Accounts.Move(idx, Math.Min(i, Accounts.Count - 1));
            }
        }
        UpdateRecommendation();
    }

    public void ApplyState(string accountId, AccountState state)
    {
        var card = Accounts.FirstOrDefault(c => c.Id == accountId);
        if (card is null) return;
        card.Apply(state);
        UpdateRecommendation();
        UpdateLastUpdated();
        StateApplied?.Invoke();
    }

    public void RefreshCaptions()
    {
        foreach (var c in Accounts) c.RefreshCaptions();
        UpdateLastUpdated();
    }

    private void UpdateLastUpdated()
    {
        var latest = Accounts.Where(c => c.State.HasUsage && !c.State.Stale).Select(c => c.UpdatedAt).Max();
        if (latest is null)
        {
            LastUpdatedText = Accounts.Any(c => c.State.Stale) ? "sem conexão" : Accounts.Any(c => c.State.Status == AccountStatus.Loading) ? "carregando…" : "";
            return;
        }
        var ago = DateTimeOffset.UtcNow - latest.Value;
        LastUpdatedText = ago.TotalSeconds < 60 ? "atualizado agora"
            : ago.TotalMinutes < 60 ? $"atualizado há {(int)ago.TotalMinutes} min"
            : $"atualizado há {(int)ago.TotalHours} h";
    }

    private void UpdateRecommendation()
    {
        RecommendedId = Recommendation.Pick(Accounts
            .Where(c => c.State.HasUsage)
            .Select(c => new RecommendationCandidate(c.Id, c.State.Usage!.SessionPercent, c.State.Usage.WeeklyPercent, c.State.Stale)));
        // With several accounts the recommended one gets the chip; the accent highlight is also used for a
        // single account (so the accent effects do not depend on having more than one account).
        var several = Accounts.Count > 1;
        foreach (var c in Accounts)
        {
            var isBest = c.Id == RecommendedId;
            c.SetRecommended(isBest && (several || AccentEffects), several && isBest);
        }
    }

    /// <summary>Account whose numbers go in the tray icon: recommended, else first with data.</summary>
    public AccountCardViewModel? TrayAccount =>
        Accounts.FirstOrDefault(c => c.Id == RecommendedId) ?? Accounts.FirstOrDefault(c => c.State.HasUsage);
}
