using System.Collections.ObjectModel;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Usage;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClaudeMonitoring.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public ObservableCollection<AccountCardViewModel> Accounts { get; } = [];

    [ObservableProperty] public partial string? RecommendedId { get; set; }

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
                existing = new AccountCardViewModel(accounts[i]);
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
    }

    public void RefreshCaptions()
    {
        foreach (var c in Accounts) c.RefreshCaptions();
    }

    private void UpdateRecommendation()
    {
        RecommendedId = Recommendation.Pick(Accounts
            .Where(c => c.State.HasUsage)
            .Select(c => new RecommendationCandidate(c.Id, c.State.Usage!.SessionPercent, c.State.Usage.WeeklyPercent, c.State.Stale)));
        var highlight = Accounts.Count > 1;
        foreach (var c in Accounts) c.SetRecommended(highlight && c.Id == RecommendedId);
    }

    /// <summary>Account whose numbers go in the tray icon: recommended, else first with data.</summary>
    public AccountCardViewModel? TrayAccount =>
        Accounts.FirstOrDefault(c => c.Id == RecommendedId) ?? Accounts.FirstOrDefault(c => c.State.HasUsage);
}
