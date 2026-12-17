using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MultiGrokStateGui.ViewModels;

/// <summary>A quota window shared by the active account summary and archive rows.</summary>
public sealed class WindowViewModel : ObservableObject
{
    public WindowViewModel(string label, double? percent, double? used, double? limit, string? periodEnd, bool noCap)
    {
        Label = label;
        UsedPercent = percent ?? (noCap ? 0 : null);
        RemainingPercent = UsedPercent is { } value && !noCap ? Math.Clamp(100 - value, 0, 100) : null;
        AllowanceText = limit > 0 ? $"{used ?? 0:0.##} / {limit:0.##}" :
            used.HasValue ? $"Used {used:0.##}" : "";
        if (DateTimeOffset.TryParse(periodEnd, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
            _resetTime = end.ToLocalTime();
    }

    public string AllowanceText { get; }
    public bool HasAllowance => AllowanceText.Length > 0;
    public string UsageTooltip => string.Join(" · ", new[] { AllowanceText, RemainingText }.Where(t => t.Length > 0));
    public bool HasTooltip => HasRemaining || HasAllowance;

    private readonly DateTimeOffset? _resetTime;

    public string Label { get; }
    public double? UsedPercent { get; }
    public double? RemainingPercent { get; }
    public string PercentText => UsedPercent is double used ? $"{used:0.#}%" : "—";
    public double PercentValue => Math.Clamp(UsedPercent ?? 0, 0, 100);
    public double SweepAngle => PercentValue * 3.6;
    public bool IsElevated => UsedPercent is >= 70 and < 90;
    public bool IsCritical => UsedPercent >= 90;
    public string RemainingText => RemainingPercent is double left ? $"{left:0.#}% remaining" : "";
    public bool HasRemaining => RemainingPercent.HasValue;
    public bool HasReset => _resetTime.HasValue;
    public bool IsResetDue => _resetTime <= DateTimeOffset.Now;

    public string ResetCountdown
    {
        get
        {
            if (_resetTime is not { } reset) return "";
            var left = reset - DateTimeOffset.Now;
            if (left <= TimeSpan.Zero) return "Reset due";
            if (left.Days > 0) return $"Resets in {left.Days}d {left.Hours}h";
            if (left.Hours > 0) return $"Resets in {left.Hours}h {left.Minutes}m";
            return left.Minutes > 0 ? $"Resets in {left.Minutes}m" : "Resets in <1m";
        }
    }

    public string ResetLocalTime => _resetTime?.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    // Tooltips and expanded rows include the full year.
    public string ResetText => _resetTime is { } reset
        ? reset.ToString("'Resets' MMMM d, yyyy 'at' HH:mm", CultureInfo.InvariantCulture)
        : "";

    public void UpdateCountdown()
    {
        if (!HasReset) return;
        OnPropertyChanged(nameof(ResetCountdown));
        OnPropertyChanged(nameof(IsResetDue));
    }
}
