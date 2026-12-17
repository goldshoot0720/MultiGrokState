using System.ComponentModel;
using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MultiGrokStateGui.ViewModels;

namespace MultiGrokStateGui.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _subscribedVm;

    public MainWindow()
    {
        InitializeComponent();

        // Fit the initial window inside the usable desktop, including on scaled displays.
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen != null)
        {
            var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
            Width = Math.Clamp(area.Width - 32, MinWidth, Width);
            Height = Math.Clamp(area.Height - 48, MinHeight, Height);
        }

        if (OperatingSystem.IsMacOS())
        {
            ExtendClientAreaToDecorationsHint = true;
            MacTrafficLightSpacer.Width = 74;
        }

        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, e) =>
        {
            Classes.Set("compact", e.NewSize.Width < 1040);
            Classes.Set("narrow", e.NewSize.Width < 1120);
        };

        var clock = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        clock.Tick += (_, _) => _subscribedVm?.UpdateCountdowns();
        Activated += (_, _) => _subscribedVm?.UpdateCountdowns();
        Opened += (_, _) => clock.Start();
        Closed += (_, _) =>
        {
            clock.Stop();
            _subscribedVm?.Dispose();
            DataContext = null;
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not MainViewModel vm) return;

        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key == Key.F && e.KeyModifiers == modifier && !vm.IsEmpty)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && vm.IsHudOpen)
        {
            vm.ToggleHudCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsFocused)
        {
            vm.ClearSearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_subscribedVm != null)
        {
            _subscribedVm.DeleteRequested -= DeleteArchive;
            _subscribedVm.CopyRequested -= OnCopyRequested;
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _subscribedVm = DataContext as MainViewModel;
        if (_subscribedVm != null)
        {
            _subscribedVm.DeleteRequested += DeleteArchive;
            _subscribedVm.CopyRequested += OnCopyRequested;
            _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SearchQuery) or nameof(MainViewModel.FilterMode)
            or nameof(MainViewModel.SortMode))
            ArchiveScroll.ScrollToHome();
    }

    private async void OnCopyRequested(object? sender, string text)
    {
        if (sender is not MainViewModel vm) return;
        try
        {
            var clipboard = GetTopLevel(this)?.Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
            await clipboard.SetTextAsync(text);
            vm.ShowToast("Copied to clipboard");
        }
        catch (Exception ex) { vm.ShowToast(ex.Message); }
    }

    private static readonly FilePickerFileType ZipType = new("ZIP archive") { Patterns = ["*.zip"], AppleUniformTypeIdentifiers = ["public.zip-archive"] };

    private static readonly FilePickerFileType AccountBackupType = new("Grok backups (*.zip, *_auth.json)")
    {
        Patterns = ["*.zip", "*_auth.json"],
        AppleUniformTypeIdentifiers = ["public.zip-archive", "public.json"],
    };

    private async void OnExportZip(object? sender, RoutedEventArgs e) => await PickAccountFileAsync(false);

    private async void OnImportAccounts(object? sender, RoutedEventArgs e) => await PickAccountFileAsync(true);

    private async void DeleteArchive(object? sender, AccountViewModel account)
    {
        if (sender is not MainViewModel vm || vm.IsBusy || account.Name == null) return;

        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var delete = new Button { Content = "Delete archive", Classes = { "danger" } };
        var dialog = new Window
        {
            Title = "Delete account archive?", Width = 420, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20), Spacing = 16, Children =
                {
                    new TextBlock { Text = $"Delete {account.Name}_auth.json from the accounts directory? Your current login is preserved.", TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                                     Spacing = 8, Children = { cancel, delete } }
                }
            }
        };
        cancel.Click += (_, _) => dialog.Close(false);
        delete.Click += (_, _) => dialog.Close(true);
        dialog.Opened += (_, _) => cancel.Focus();
        if (await dialog.ShowDialog<bool>(this)) await vm.DeleteArchiveAsync(account);
    }

    private async Task PickAccountFileAsync(bool importing)
    {
        if (DataContext is not MainViewModel vm || vm.IsBusy) return;
        try
        {
            using var file = importing
                ? (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Import Grok accounts from ZIP or *_auth.json", FileTypeFilter = [AccountBackupType],
                })).FirstOrDefault()
                : await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save account ZIP (contains sign-in credentials)",
                    SuggestedFileName = $"grok-accounts-{DateTime.Now:yyyyMMdd}.zip",
                    DefaultExtension = "zip", FileTypeChoices = [ZipType], ShowOverwritePrompt = true,
                });
            if (file == null) return;
            var path = file.TryGetLocalPath() ?? throw new IOException("Choose a local file.");
            await vm.TransferAccountFileAsync(importing, path);
        }
        catch (Exception ex)
        {
            vm.HasStatusError = true;
            vm.StatusText = ex.Message;
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.Source is Control c && c.FindAncestorOfType<Button>(includeSelf: true) != null)
            return;

        BeginMoveDrag(e);
    }
}
