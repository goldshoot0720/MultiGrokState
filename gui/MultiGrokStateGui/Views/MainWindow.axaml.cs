using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MultiGrokStateGui.ViewModels;

namespace MultiGrokStateGui.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private static readonly FilePickerFileType Zip = new("ZIP archive") { Patterns = ["*.zip"], AppleUniformTypeIdentifiers = ["public.zip-archive"] };

    private async void DeleteArchive(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AccountViewModel account } ||
            DataContext is not MainViewModel vm || vm.IsBusy || account.Name == null) return;

        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var delete = new Button { Content = "Delete archive" };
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

    private static readonly FilePickerFileType AccountBackup = new("Grok account JSON or ZIP")
    {
        Patterns = ["*_auth.json", "*.zip"],
        AppleUniformTypeIdentifiers = ["public.json", "public.zip-archive"],
        MimeTypes = ["application/json", "application/zip"]
    };

    private async void ImportAccounts(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Import a Grok account JSON file or ZIP", FileTypeFilter = [AccountBackup]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is string path)
                await vm.TransferAccountsAsync(path, importing: true);
        }
        catch (Exception ex) { vm.StatusText = ex.Message; }
    }

    private async void ExportZip(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "Export unencrypted account credentials", SuggestedFileName = "grok-accounts.zip",
                DefaultExtension = "zip", FileTypeChoices = [Zip], ShowOverwritePrompt = true
            });
            if (file?.TryGetLocalPath() is string path)
                await vm.TransferAccountsAsync(path, importing: false);
        }
        catch (Exception ex) { vm.StatusText = ex.Message; }
    }
}
