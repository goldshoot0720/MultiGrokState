using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using MultiGrokStateGui.Models;

namespace MultiGrokStateGui.ViewModels;

public sealed record ProductUsageItem(string Product, string PercentText);

/// <summary>
/// Per-account display item that merges <see cref="AccountInfo"/> and
/// <see cref="UsageInfo"/> into observable, UI-friendly properties.
/// </summary>
public partial class AccountViewModel : ObservableObject
{
    public AccountViewModel(AccountInfo info)
    {
        Name = info.Name;
        Email = info.Email;
        DisplayName = info.DisplayName;
        ApplyAccount(info);
    }

    public string? Name { get; }
    public string? Email { get; }
    public string? DisplayName { get; }
    public string ArchiveLabel => $"{Name}_auth.json";

    // ── Token status ────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDisplay))]
    [NotifyPropertyChangedFor(nameof(IsWarningOrExpired))]
    [NotifyPropertyChangedFor(nameof(IsHealthy))]
    [NotifyPropertyChangedFor(nameof(IsTokenWarning))]
    [NotifyPropertyChangedFor(nameof(AlertLabel))]
    private string? _status = "unknown";

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpiryText))]
    [NotifyPropertyChangedFor(nameof(HasExpiry))]
    private long? _expiresAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorMaxLines))]
    private bool _isExpanded;

    public int ErrorMaxLines => IsExpanded ? 0 : 2;

    public string AvatarText
    {
        get
        {
            var source = (HasDisplayName ? DisplayName : Name)?.Trim();
            if (string.IsNullOrEmpty(source)) return "?";
            var parts = source.Split([' ', '.', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
            var initials = parts.Length < 2 ? StringInfo.GetNextTextElement(source) :
                StringInfo.GetNextTextElement(parts[0]) + StringInfo.GetNextTextElement(parts[^1]);
            return initials.ToUpperInvariant();
        }
    }

    // Keep the same tint across refreshes, searches and changes in sort order.
    public string AvatarTone => (Name ?? "").Aggregate(0, (n, c) => (n * 31 + c) % 5).ToString(CultureInfo.InvariantCulture);

    // ── Rate-limit windows ──────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWindows))]
    [NotifyPropertyChangedFor(nameof(HasLimitReached))]
    [NotifyPropertyChangedFor(nameof(IsWarningOrExpired))]
    [NotifyPropertyChangedFor(nameof(AlertLabel))]
    private IReadOnlyList<WindowViewModel> _windows = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProductUsage))]
    private IReadOnlyList<ProductUsageItem> _productUsageItems = [];

    [ObservableProperty]
    private bool _noCapReported;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BalanceText))]
    private double? _prepaidBalance;

    public string BalanceText => PrepaidBalance?.ToString("0.##") ?? "—";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(IsWarningOrExpired))]
    [NotifyPropertyChangedFor(nameof(AlertLabel))]
    [NotifyPropertyChangedFor(nameof(QuotaUnavailable))]
    [NotifyPropertyChangedFor(nameof(ShowFetchingUsage))]
    private string? _error;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuotaUnavailable))]
    [NotifyPropertyChangedFor(nameof(ShowFetchingUsage))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuotaUnavailable))]
    [NotifyPropertyChangedFor(nameof(ShowFetchingUsage))]
    private bool _hasUsage;

    public bool QuotaUnavailable => !IsLoading && !HasUsage && !HasError;
    public bool ShowFetchingUsage => IsLoading && !HasUsage && !HasError;
    public string AlertLabel => IsTokenWarning ? StatusDisplay :
        HasLimitReached ? "Limit reached" : HasError ? "Usage error" : "";

    public string StatusDisplay => string.IsNullOrWhiteSpace(Status) ? "Unknown" :
        char.ToUpperInvariant(Status[0]) + Status[1..];

    public bool IsHealthy => string.Equals(Status, "valid", StringComparison.OrdinalIgnoreCase);

    public bool IsWarningOrExpired => HasError || HasLimitReached || IsTokenWarning;

    public bool IsTokenWarning =>
        string.Equals(Status, "expiring", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "expired", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "invalid", StringComparison.OrdinalIgnoreCase);

    public bool HasEmail => !string.IsNullOrWhiteSpace(Email);

    public bool HasDisplayName =>
        !string.IsNullOrWhiteSpace(DisplayName) &&
        !string.Equals(DisplayName.Trim(), Email?.Trim(), StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(DisplayName.Trim(), Name?.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool HasExpiry => ExpiresAt != null;

    /// <summary>
    /// Compact token expiry for the status column.
    /// </summary>
    public string ExpiryText
    {
        get
        {
            if (ExpiresAt == null) return string.Empty;
            var ms = ExpiresAt.Value - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (ms <= 0)
            {
                var m = -ms / 60_000;
                if (m == 0) return "Just expired";
                if (m >= 1440) return $"Expired {m / 1440}d ago";
                return m < 60 ? $"Expired {m}m ago" : $"Expired {m / 60}h ago";
            }
            if (ms < 60_000) return "Expires in <1m";
            var secs = ms / 1000;
            var h = secs / 3600;
            var mm = (secs % 3600) / 60;
            if (h >= 24) return $"Expires in {h / 24}d {h % 24}h";
            if (h > 0) return $"Expires in {h}h {mm}m";
            return $"Expires in {mm}m";
        }
    }

    public bool UpdateCountdowns(long now)
    {
        var before = Status;
        if (ExpiresAt is long expiry)
        {
            // Match tokenStatus's two-minute warning without contacting the CLI.
            if (Status is "valid" or "expiring")
                Status = expiry <= now ? "expired" : expiry - now <= 120_000 ? "expiring" : "valid";
            OnPropertyChanged(nameof(ExpiryText));
        }
        foreach (var window in Windows) window.UpdateCountdown();
        return before != Status;
    }

    public bool HasWindows => Windows.Count > 0;

    public bool HasProductUsage => ProductUsageItems.Count > 0;
    public bool HasLimitReached => Windows.Any(w => w.UsedPercent >= 100);
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public double? RemainingPercent => Windows.Min(w => w.RemainingPercent);

    public void ApplyAccount(AccountInfo info)
    {
        Status = info.Status ?? "unknown";
        IsActive = info.IsActive;
        ExpiresAt = info.ExpiresAt;
    }

    public void ApplyUsage(UsageInfo info)
    {
        HasUsage = info.Ok;
        IsLoading = false;
        Error = info.Ok ? null : info.Error ?? "Usage unavailable";
        if (info.Ok && info.Status != null)
        {
            Status = info.Status;
            ExpiresAt = info.ExpiresAt;
        }

        PrepaidBalance = info.Ok ? info.PrepaidBalance : null;
        NoCapReported = info.Ok && info.NoCapReported;
        ProductUsageItems = info.Ok && info.ProductUsage != null
            ? info.ProductUsage.Select(p => new ProductUsageItem(p.Key, $"{p.Value:0.#}%")).ToArray()
            : [];

        if (!info.Ok)
        {
            Windows = [];
            return;
        }

        // The credits endpoint can itself return a monthly window.
        var label = info.PeriodType switch { "monthly" => "Monthly", "daily" => "Daily", _ => "Weekly" };
        var windows = new List<WindowViewModel>
        {
            new(label, info.CreditUsagePercent, info.Used, info.Limit, info.PeriodEnd, info.NoCapReported)
        };
        if (info.Monthly is { } monthly && label != "Monthly")
            windows.Add(new("Monthly", monthly.CreditUsagePercent, monthly.Used, monthly.Limit,
                monthly.PeriodEnd, monthly.NoCapReported));
        Windows = windows;
    }
}
