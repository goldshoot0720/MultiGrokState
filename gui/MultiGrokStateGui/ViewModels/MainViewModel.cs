using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MultiGrokStateGui.Models;
using MultiGrokStateGui.Services;

namespace MultiGrokStateGui.ViewModels;

public partial class MainViewModel : ViewModelBase, IDisposable
{
    private readonly CliService _cli;
    private CancellationTokenSource? _toastCts;

    public IReadOnlyList<AccountViewModel> Accounts { get; private set; } = [];

    [ObservableProperty]
    private IReadOnlyList<AccountViewModel> _filteredAccounts = [];

    public event EventHandler<string>? CopyRequested;
    public event EventHandler<AccountViewModel>? DeleteRequested;

    public void Dispose()
    {
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _cli.Dispose();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowLoadingState))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "Initializing…";

    [ObservableProperty]
    private bool _hasStatusError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowLoadingState))]
    private bool _isEmpty = true;

    public bool ShowEmptyState => IsEmpty && !IsBusy;
    public bool ShowLoadingState => IsEmpty && IsBusy;

    [ObservableProperty]
    private bool _isFilterEmpty;

    // ── Search, Filter & Sort ────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearch))]
    private string _searchQuery = string.Empty;

    public bool HasSearch => !string.IsNullOrEmpty(SearchQuery);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll))]
    [NotifyPropertyChangedFor(nameof(IsFilterActive))]
    [NotifyPropertyChangedFor(nameof(IsFilterHealthy))]
    [NotifyPropertyChangedFor(nameof(IsFilterAlerts))]
    private string _filterMode = "all";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortLabel))]
    private string _sortMode = "default";

    public bool IsFilterAll => FilterMode == "all";
    public bool IsFilterActive => FilterMode == "active";
    public bool IsFilterHealthy => FilterMode == "healthy";
    public bool IsFilterAlerts => FilterMode == "alerts";

    public string SortLabel => SortMode switch
    {
        "remaining" => "Quota",
        "name" => "Name",
        _ => "Default"
    };

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _healthyCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlerts))]
    private int _alertCount;

    public bool HasAlerts => AlertCount > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveAccount))]
    private AccountViewModel? _activeAccount;

    public bool HasActiveAccount => ActiveAccount != null;

    [ObservableProperty]
    private string _quotaPlaceholder = "No active session";

    [ObservableProperty]
    private string _totalPrepaidText = "—";

    [ObservableProperty]
    private string _balanceCoverage = "";

    [ObservableProperty]
    private string _lastRefreshedText = "Awaiting sync";

    // ── Floating Toast & Paths HUD ───────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasToast))]
    private string? _toastMessage;

    public bool HasToast => !string.IsNullOrWhiteSpace(ToastMessage);

    [ObservableProperty]
    private bool _isHudOpen;

    [ObservableProperty]
    private bool _isWhereLoading;

    [ObservableProperty]
    private string _authJsonPath = "\u2014";

    [ObservableProperty]
    private string _accountsDirPath = "\u2014";

    [ObservableProperty]
    private string _grokBinaryPath = "\u2014";

    public MainViewModel() : this(new CliService()) { }

    public MainViewModel(CliService cli)
    {
        _cli = cli;

        // Auto-load once the window has rendered.
        Dispatcher.UIThread.Post(async () => await RefreshAsync());
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilterAndSort();
    partial void OnFilterModeChanged(string value) => ApplyFilterAndSort();
    partial void OnSortModeChanged(string value) => ApplyFilterAndSort();

    partial void OnHasStatusErrorChanged(bool value)
    {
        if (value) ToastMessage = null;
    }

    [RelayCommand]
    private void SelectTheme(string? themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId)) return;
        var name = ThemeManager.Apply(themeId);
        ShowToast($"Accent color: {name}");
    }

    // ── Filter & Sort Commands ───────────────────────────────────────

    [RelayCommand]
    private void SetFilter(string? mode)
    {
        FilterMode = string.IsNullOrWhiteSpace(mode) ? "all" : mode;
    }

    [RelayCommand]
    private void SetSort(string? mode)
    {
        SortMode = string.IsNullOrWhiteSpace(mode) ? "default" : mode;
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    [RelayCommand]
    private void ClearFilters()
    {
        ClearSearch();
        FilterMode = "all";
    }

    // ── Clipboard & HUD Commands ─────────────────────────────────────

    [RelayCommand]
    private void RequestDelete(AccountViewModel? account)
    {
        if (!IsBusy && account != null) DeleteRequested?.Invoke(this, account);
    }

    [RelayCommand]
    private void CopyText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "\u2014") return;
        CopyRequested?.Invoke(this, value);
    }

    [RelayCommand]
    private async Task ToggleHudAsync()
    {
        IsHudOpen = !IsHudOpen;
        if (!IsHudOpen) return;

        IsWhereLoading = true;
        try
        {
            var info = await _cli.GetWhereAsync();
            AuthJsonPath = info.GrokHome;
            AccountsDirPath = info.Archives;
            GrokBinaryPath = info.GrokBinary;
        }
        catch (Exception ex)
        {
            ShowToast($"Path lookup failed: {ex.Message}");
        }
        finally
        {
            IsWhereLoading = false;
        }
    }

    // ── Core CLI Commands ────────────────────────────────────────────

    private async Task RunAsync(string progress, Func<Task> operation)
    {
        if (IsBusy) return;
        HasStatusError = false;
        ToastMessage = null;
        IsBusy = true;
        StatusText = progress;
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            HasStatusError = true;
            StatusText = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task TransferAccountFileAsync(bool importing, string path) =>
        RunAsync(importing ? "Importing accounts…" : "Exporting accounts…", async () =>
        {
            var result = await _cli.RunCapturedAsync(importing ? ["import"] : ["export", "-f"], backupFile: path);
            if (importing) await LoadAsync();
            if (!HasStatusError) StatusText = result;
        });

    public Task DeleteArchiveAsync(AccountViewModel account) =>
        RunAsync("Deleting archive…", async () =>
        {
            if (account.Name == null) throw new InvalidOperationException("Missing account name.");
            StatusText = await _cli.RunCapturedAsync(["delete", "--yes"], deleteName: account.Name);
            Accounts = Accounts.Where(a => a != account).ToArray();
            IsEmpty = Accounts.Count == 0;
            UpdateSummary();
            ApplyFilterAndSort();
        });

    [RelayCommand]
    private Task RefreshAsync() => RunAsync("Loading accounts…", LoadAsync);

    private async Task LoadAsync()
    {
        StatusText = "Loading accounts…";
        var infos = await _cli.GetAccountsAsync();
        var previous = Accounts.ToLookup(a => a.Name);
        Accounts = infos.Select(info =>
        {
            var existing = previous[info.Name].FirstOrDefault();
            // Reuse the charts and expansion state only for the same identity.
            var account = existing is { HasEmail: true } && info.Status != "invalid" &&
                existing.DisplayName == info.DisplayName &&
                string.Equals(existing.Email, info.Email, StringComparison.OrdinalIgnoreCase)
                ? existing : new AccountViewModel(info);
            if (account == existing) account.ApplyAccount(info);
            account.IsLoading = true;
            return account;
        }).ToArray();
        IsEmpty = Accounts.Count == 0;
        UpdateSummary();
        ApplyFilterAndSort();

        if (IsEmpty)
        {
            StatusText = "No archived accounts";
            LastRefreshedText = $"Synced {DateTime.Now:HH:mm:ss}";
            return;
        }

        StatusText = "Fetching account usage…";

        // One CLI call for all accounts; awaits without blocking the UI thread.
        string? usageError = null;
        try
        {
            var usages = await _cli.GetUsageAsync();
            var byName = usages
                .Where(u => u.Name != null)
                .GroupBy(u => u.Name!)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var vm in Accounts)
            {
                if (vm.Name != null && byName.TryGetValue(vm.Name, out var u) &&
                    (string.IsNullOrEmpty(u.Email) || !vm.HasEmail ||
                     string.Equals(vm.Email, u.Email, StringComparison.OrdinalIgnoreCase)))
                    vm.ApplyUsage(u);
                else
                    vm.ApplyUsage(new UsageInfo { Error = "No matching usage reading" });
            }
        }
        catch (Exception ex)
        {
            // Clear stale readings while keeping the archive list usable.
            foreach (var vm in Accounts.Where(a => a.IsLoading))
                vm.ApplyUsage(new UsageInfo { Error = "Usage unavailable" });
            usageError = ex.Message.Split('\n', 2)[0].Trim();
        }

        UpdateSummary();
        ApplyFilterAndSort();

        var loaded = Accounts.Count(a => a.HasUsage);
        if (loaded > 0) LastRefreshedText = $"Synced {DateTime.Now:HH:mm:ss}";
        HasStatusError = usageError != null || loaded == 0;
        StatusText = usageError != null ? $"Usage unavailable · {usageError}"
            : loaded == Accounts.Count ? "Ready"
            : $"Usage loaded for {loaded} of {Accounts.Count} accounts";
    }

    [RelayCommand]
    private Task LoginAsync() => RunAsync("Complete Grok sign-in in your browser…", async () =>
    {
        await _cli.RunCapturedAsync(["login"]);
        ClearFilters();
        await LoadAsync();
        if (!HasStatusError) ShowToast("Signed in with Grok");
    });

    [RelayCommand]
    private Task LogoutAsync() => RunAsync("Signing out of Grok…", async () =>
    {
        await _cli.RunCapturedAsync(["logout"]);
        await LoadAsync();
        if (!HasStatusError) ShowToast("Signed out of Grok");
    });

    [RelayCommand]
    private Task SwitchAsync(AccountViewModel? account)
    {
        if (account?.Name == null || account.IsActive) return Task.CompletedTask;
        return RunAsync($"Switching to {account.Name}…", async () =>
        {
            await _cli.RunCapturedAsync(["switch", account.Name]);
            await LoadAsync();
            if (!HasStatusError) ShowToast($"Switched to {account.Name}");
        });
    }

    [RelayCommand]
    private Task CheckUpdateAsync() => RunAsync("Checking for updates…", async () =>
        StatusText = await _cli.RunCapturedAsync(["update", "--check"]));

    [RelayCommand]
    private Task UpdateAsync() => RunAsync("Updating the installed CLI…", async () =>
        StatusText = await _cli.RunCapturedAsync(["update"]));

    // ── Internal Helpers ─────────────────────────────────────────────

    public void UpdateCountdowns()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var readingsChanged = false;
        foreach (var account in Accounts)
            readingsChanged |= account.UpdateCountdowns(now);
        if (!readingsChanged) return;

        UpdateSummary();
        if (IsFilterHealthy || IsFilterAlerts) ApplyFilterAndSort();
    }

    private void UpdateSummary()
    {
        TotalCount = Accounts.Count;
        HealthyCount = Accounts.Count(a => a.IsHealthy);
        AlertCount = Accounts.Count(a => a.IsWarningOrExpired);

        ActiveAccount = Accounts.FirstOrDefault(a => a.IsActive);
        QuotaPlaceholder = ActiveAccount switch
        {
            null => "Switch to an archived account to see usage.",
            { IsLoading: true } => "Fetching usage…",
            { NoCapReported: true } => "No usage cap reported",
            _ => "Usage unavailable"
        };

        var balances = Accounts.Select(a => a.PrepaidBalance).OfType<double>().ToArray();
        TotalPrepaidText = balances.Length > 0 ? $"{balances.Sum():0.##}" : "—";
        BalanceCoverage = balances.Length switch
        {
            0 => Accounts.Any(a => a.IsLoading) ? "Fetching usage…" : "No balance data",
            1 when TotalCount == 1 => "1 account",
            _ => $"{balances.Length} of {TotalCount} accounts",
        };
    }

    private void ApplyFilterAndSort()
    {
        IEnumerable<AccountViewModel> query = Accounts;

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var q = SearchQuery.Trim();
            query = query.Where(a =>
                (a.Name?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.Email?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.DisplayName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        query = FilterMode switch
        {
            "active" => query.Where(a => a.IsActive),
            "healthy" => query.Where(a => a.IsHealthy),
            "alerts" => query.Where(a => a.IsWarningOrExpired),
            _ => query,
        };

        query = SortMode switch
        {
            "remaining" => query
                .OrderByDescending(a => a.IsActive)
                .ThenByDescending(a => a.RemainingPercent)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            "name" => query
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            _ => query,
        };

        var filtered = query.ToArray();
        if (!FilteredAccounts.SequenceEqual(filtered))
            FilteredAccounts = filtered;

        IsFilterEmpty = Accounts.Count > 0 && FilteredAccounts.Count == 0;
    }

    public async void ShowToast(string message)
    {
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;

        ToastMessage = message;
        try
        {
            await Task.Delay(2400, token);
            if (!token.IsCancellationRequested)
                ToastMessage = null;
        }
        catch (TaskCanceledException)
        {
        }
    }
}
