// Use only fixture data. The test executable is its own CLI.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MultiGrokStateGui;
using MultiGrokStateGui.ViewModels;
using MultiGrokStateGui.Views;

const string fixture = "MULTIGROKSTATE_SMOKE_CASE";
if (args.Length > 0)
{
    var scenario = Environment.GetEnvironmentVariable(fixture);
    if (scenario == "offline" && args[0] is "usage" or "login")
    {
        Console.Error.WriteLine("Connection failed");
        Environment.ExitCode = 1;
        return;
    }
    Console.WriteLine(args switch
    {
        ["login"] when Environment.GetEnvironmentVariable("MULTIGROKSTATE_GUI") == "1" => "Signed in",
        ["logout"] => "Signed out",
        ["switch","solo"] => "Switched",
        ["where","--json"] => """{"grokHome":"/demo/auth.json","archives":"/demo/accounts","grokBinary":"/demo/grok"}""",
        ["list","--json"] when scenario == "empty" => "[]",
        ["list","--json"] => $$"""
        [
          {"name":"studio","displayName":"Avery Lin","email":"studio@example.com","status":"expired","isActive":{{(scenario is "solo" or "out" ? "false" : "true")}}},
          {"name":"solo","email":"solo@example.com","status":"valid","isActive":{{(scenario == "solo" ? "true" : "false")}}},
          {"name":"archived","status":"expired"},
          {"name":"limit","status":"valid"}
        ]
        """,
        ["usage","--json"] when scenario == "replaced" => """
            [{"name":"studio","email":"new@example.com","ok":true,"prepaidBalance":99}]
            """,
        ["usage","--json"] => """
        [
          {"name":"studio","email":"studio@example.com","ok":true,"status":"valid","expiresAt":4102444800000,
           "prepaidBalance":4.25,"productUsage":{"grok-build":19.4},"creditUsagePercent":32,"periodType":"weekly",
           "periodEnd":"2099-12-31T23:22:00.123456+00:00",
           "monthly":{"creditUsagePercent":64,"used":64,"limit":100,"periodEnd":"2100-01-01T00:40:00-03:00"}},
          {"name":"solo","ok":true,"prepaidBalance":0,"noCapReported":true,"periodEnd":"bad date"},
          {"name":"archived","ok":false,"error":"Sign in again"},
          {"name":"limit","ok":true,"creditUsagePercent":100,"monthly":{"noCapReported":true}}
        ]
        """,
        _ => throw new InvalidOperationException("Unexpected CLI command")
    });
    return;
}

Environment.SetEnvironmentVariable("MULTIGROKSTATE_CLI", Environment.ProcessPath ?? throw new Exception("Missing executable"));
Environment.SetEnvironmentVariable(fixture, null);
AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var vm = new MainViewModel();
var window = new MainWindow { DataContext = vm };
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
vm.PropertyChanged += (_, e) =>
{
    if (e.PropertyName == nameof(vm.IsBusy) && !vm.IsBusy) timeout.Cancel();
};
window.Show();
Dispatcher.UIThread.MainLoop(timeout.Token);
Check(!vm.IsBusy && !vm.HasStatusError && vm.TotalCount == 4, $"Accounts loaded ({vm.StatusText})");
var studio = vm.Accounts[0];
Check(vm.ActiveAccount == studio && studio.IsHealthy && vm.HealthyCount == 3, "Read renewed credentials from usage");
Check(vm.AlertCount == 2 && vm.TotalPrepaidText == $"{4.25:0.##}" && vm.Accounts[1].BalanceText == "0" &&
    vm.Accounts[2].BalanceText == "—", "Separate unavailable balances, zero balances and account alerts");
Check(studio.Windows.Count == 2 && studio.Windows[1].AllowanceText == "64 / 100" &&
    studio.ProductUsageItems.Single().Product == "grok-build", "Weekly and monthly windows and product usage");
Check(vm.Accounts[1].Windows.Single() is { PercentText: "0%", HasReset: false, HasRemaining: false } &&
    vm.Accounts[3].Windows[1].PercentText == "0%", "Unreported windows and malformed reset time");
using var frame = window.CaptureRenderedFrame();
var resetTimes = window.GetVisualDescendants().OfType<TextBlock>()
    .Where(t => t.IsEffectivelyVisible && t.Classes.Contains("resetTime")).ToArray();
foreach (var (label, date) in new[] { ("Weekly", "2099-12-31T23:22:00Z"), ("Monthly", "2100-01-01T00:40:00-03:00") })
{
    var local = DateTimeOffset.Parse(date).ToLocalTime();
    var quota = studio.Windows.Single(w => w.Label == label);
    var texts = resetTimes.Where(t => t.DataContext == quota).ToArray();
    Check(texts.Length == 2 && texts.All(t => t.Text == $"{local:MM'/'dd HH':'mm}") &&
        texts.Any(t => t.GetVisualAncestors().OfType<Border>().Any(b => b.Classes.Contains("banner"))),
        $"{label} shows reset date and time in both the summary and the row");
}
window.Width = window.MinWidth;
window.Height = window.MinHeight;
using var compact = window.CaptureRenderedFrame();
if (Environment.GetEnvironmentVariable("DASHBOARD_PREVIEW_DIR") is { } dir)
{
    frame?.Save(Path.Combine(dir, "normal.png"), PngBitmapEncoderOptions.Default);
    compact?.Save(Path.Combine(dir, "compact.png"), PngBitmapEncoderOptions.Default);
}
var bars = window.GetVisualDescendants().OfType<ProgressBar>()
    .Where(b => b.IsEffectivelyVisible && b.DataContext is WindowViewModel).Take(2).ToArray();
Check(bars.Length == 2 && bars[0].Bounds.Width > 0 &&
    bars[0].TranslatePoint(new Point(bars[0].Bounds.Width, 0), window)!.Value.X <
    bars[1].TranslatePoint(default, window)!.Value.X, "Separate quota bars at minimum width");
Check(resetTimes.All(t => t.Bounds.Width >= t.TextLayout.Width && t.Bounds.Height > 0),
    "Keep reset times readable at minimum width");
var labels = window.GetVisualDescendants().OfType<TextBlock>()
    .Where(t => t.IsEffectivelyVisible && t.Classes.Contains("shortPeriod")).Take(2).ToArray();
Check(labels.Select(t => t.Text).SequenceEqual(["Weekly", "Monthly"]) &&
    labels.All(t => t.Bounds.Width >= t.TextLayout.Width), "Short period labels fit at minimum width");
var details = window.GetVisualDescendants().OfType<ToggleButton>()
    .First(b => b.IsEffectivelyVisible && b.Classes.Contains("details"));
var point = details.TranslatePoint(new Point(details.Bounds.Width / 2, details.Bounds.Height / 2), window)!.Value;
window.MouseMove(point);
window.MouseDown(point, MouseButton.Left);
window.MouseUp(point, MouseButton.Left);
Check(studio.IsExpanded, "Expand account details");
using var expanded = window.CaptureRenderedFrame();
var scroll = window.FindControl<ScrollViewer>("ArchiveScroll")!;
scroll.ScrollToEnd();
using var scrolled = window.CaptureRenderedFrame();
Check(scroll.Offset.Y > 0, "Scroll the archive");
vm.SearchQuery = "Avery";
Check(scroll.Offset.Y == 0 && vm.FilteredAccounts.Single() == studio, "Find display name and reset scroll");
vm.SearchQuery = "absent";
Check(vm.IsFilterEmpty, "No matching accounts");
vm.ClearFiltersCommand.Execute(null);
vm.FilterMode = "alerts";
Check(vm.FilteredAccounts.Select(a => a.Name).SequenceEqual(["archived","limit"]), "Show errors and exhausted limits");
vm.FilterMode = "all";
vm.SortMode = "remaining";
Check(vm.FilteredAccounts.First() == studio && vm.FilteredAccounts[1].Name == "limit", "Keep active first and unknown quotas last");
studio.ExpiresAt = DateTimeOffset.Now.AddMinutes(1).ToUnixTimeMilliseconds();
vm.UpdateCountdowns();
Check(studio.IsTokenWarning && vm.AlertCount == 3, "Recompute warnings over time");
WaitFor(vm.RefreshCommand.ExecuteAsync(null));
Check(vm.ActiveAccount is { IsExpanded: true, HasWindows: true } && vm.AlertCount == 2, "Refresh without collapsing details");
WaitFor(vm.ToggleHudCommand.ExecuteAsync(null));
Check(vm.IsHudOpen && vm.AuthJsonPath == "/demo/auth.json" && vm.AccountsDirPath == "/demo/accounts" &&
    vm.GrokBinaryPath == "/demo/grok", "Read Grok paths");
WaitFor(vm.ToggleHudCommand.ExecuteAsync(null));
Environment.SetEnvironmentVariable(fixture, "solo");
WaitFor(vm.SwitchCommand.ExecuteAsync(vm.Accounts[1]));
Check(vm.ActiveAccount?.Name == "solo" && vm.FilteredAccounts[0].IsActive, "Refresh after switching");
Environment.SetEnvironmentVariable(fixture, "out");
WaitFor(vm.LogoutCommand.ExecuteAsync(null));
Check(!vm.HasStatusError && !vm.HasActiveAccount, "Refresh after sign-out");
Environment.SetEnvironmentVariable(fixture, "offline");
WaitFor(vm.LoginCommand.ExecuteAsync(null));
Check(!vm.IsBusy && vm.HasStatusError && vm.StatusText.Contains("Connection failed"), "Show login failure in the dashboard");
Environment.SetEnvironmentVariable(fixture, null);
WaitFor(vm.LoginCommand.ExecuteAsync(null));
Check(!vm.HasStatusError && vm.ActiveAccount?.Name == "studio", "Refresh after sign-in");
Environment.SetEnvironmentVariable(fixture, "offline");
var sync = vm.LastRefreshedText;
WaitFor(vm.RefreshCommand.ExecuteAsync(null));
Check(!vm.HasToast && vm.HasStatusError && vm.LastRefreshedText == sync && vm.TotalPrepaidText == "—" &&
    vm.Accounts.All(a => !a.IsLoading && !a.HasWindows && !a.HasUsage), "Clear stale readings if usage fails");
Environment.SetEnvironmentVariable(fixture, "replaced");
WaitFor(vm.RefreshCommand.ExecuteAsync(null));
Check(vm.Accounts[0].HasError && vm.Accounts[0].PrepaidBalance == null, "Reject usage from a replaced account");
Environment.SetEnvironmentVariable(fixture, "empty");
WaitFor(vm.RefreshCommand.ExecuteAsync(null));
Check(vm.ShowEmptyState && !vm.HasActiveAccount && !vm.IsFilterEmpty, "Show first-run prompt");
window.Close();

static void WaitFor(Task task)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    task.GetAwaiter().OnCompleted(timeout.Cancel);
    Dispatcher.UIThread.MainLoop(timeout.Token);
    if (!task.IsCompleted) throw new TimeoutException("Dashboard command timed out");
    task.GetAwaiter().GetResult();
}

static void Check(bool passed, string message)
{
    if (!passed) throw new InvalidOperationException(message);
    Console.WriteLine($"PASS: {message}");
}
