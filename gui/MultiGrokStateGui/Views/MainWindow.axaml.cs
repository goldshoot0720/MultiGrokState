using Avalonia.Controls;
using Avalonia.Interactivity;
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

    private async void ImportZip(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Import accounts from ZIP", FileTypeFilter = [Zip]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is string path)
                await vm.TransferZipAsync(path, importing: true);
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
                await vm.TransferZipAsync(path, importing: false);
        }
        catch (Exception ex) { vm.StatusText = ex.Message; }
    }
}
