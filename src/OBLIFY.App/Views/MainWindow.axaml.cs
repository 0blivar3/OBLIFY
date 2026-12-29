using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OBLIFY.App.ViewModels;

namespace OBLIFY.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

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
}
