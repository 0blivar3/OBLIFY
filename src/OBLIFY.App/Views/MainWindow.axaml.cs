using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using OBLIFY.App.ViewModels;

namespace OBLIFY.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void VolumeSlider_ValueChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
            await viewModel.SetVolumeAsync((float)(e.NewValue / 100));
    }


    private void SeekSlider_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
            viewModel.IsSeeking = true;
    }

    private async void SeekSlider_PointerReleased(object? sender, PointerReleasedEventArgs e) =>
        await CommitSeekAsync(sender);

    private async void SeekSlider_KeyUp(object? sender, KeyEventArgs e) =>
        await CommitSeekAsync(sender);

    private async Task CommitSeekAsync(object? sender)
    {
        if (sender is Slider slider && DataContext is MainWindowViewModel viewModel)
            await viewModel.SeekToAsync(slider.Value);
    }

    private async void BrowseFolder_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a music folder",
            AllowMultiple = false
        });

        var selectedFolder = folders.FirstOrDefault();
        if (selectedFolder is null)
            return;

        if (DataContext is MainWindowViewModel viewModel)
            viewModel.FolderPath = selectedFolder.Path.LocalPath;
    }
    private async void RestoreBackup_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || !viewModel.IsRestoreConfirmed)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an OBLIFY database backup",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("SQLite database")
                {
                    Patterns = ["*.db", "*.sqlite", "*.sqlite3"]
                }
            ]
        });

        var selectedFile = files.FirstOrDefault();
        if (selectedFile is null)
            return;

        await viewModel.RestoreDatabaseBackupAsync(selectedFile.Path.LocalPath);
    }

    private async void ImportTagCsv_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import per-track tag changes",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("CSV files") { Patterns = ["*.csv"] }
            ]
        });

        var selectedFile = files.FirstOrDefault();
        if (selectedFile is not null)
            await viewModel.ImportTagCsvAsync(selectedFile.Path.LocalPath);
    }

}
