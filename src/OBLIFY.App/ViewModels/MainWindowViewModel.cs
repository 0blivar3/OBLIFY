using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OBLIFY.App.Services;
using OBLIFY.Core.Models;

namespace OBLIFY.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly LibraryService _libraryService;
    private readonly PlaybackController _playbackController;
    private CancellationTokenSource? _scanCancellation;
    private int _libraryLoadVersion;

    public ObservableCollection<Track> Tracks { get; } = [];
    public ObservableCollection<Track> FilteredTracks { get; } = [];
    public ObservableCollection<LibraryFolder> LibraryFolders { get; } = [];
    private const int PageSize = 100;
    private int _totalTrackCount;

    [ObservableProperty] private int _currentPageIndex;
    [ObservableProperty] private string _pageStatus = "Page 1";
    [ObservableProperty] private bool _canGoToPreviousPage;
    [ObservableProperty] private bool _canGoToNextPage;

    [ObservableProperty] private LibraryFolder? _selectedLibraryFolder;

    [ObservableProperty] private string _currentSection = "Your Library";
    [ObservableProperty] private bool _isRightPanelOpen = true;
    [ObservableProperty] private string _folderPath = string.Empty;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _libraryStatus = "Choose a folder to scan your music.";
    [ObservableProperty] private string _scanProgressText = string.Empty;
    [ObservableProperty] private Track? _currentTrack;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _volumePercent = 100;

    public MainWindowViewModel(LibraryService libraryService, PlaybackController playbackController)
    {
        _libraryService = libraryService;
        _playbackController = playbackController;
        _playbackController.CurrentTrackChanged += OnPlaybackCurrentTrackChanged;
        _playbackController.PlaybackError += OnPlaybackError;
        _ = InitializeLibraryAsync();
    }

    private async Task InitializeLibraryAsync()
    {
        await LoadLibraryAsync();
        await LoadLibraryFoldersAsync();
    }

    [RelayCommand]
    private void Navigate(string section)
    {
        if (!string.IsNullOrWhiteSpace(section))
            CurrentSection = section;
    }

    [RelayCommand]
    private void ToggleRightPanel() => IsRightPanelOpen = !IsRightPanelOpen;

    [RelayCommand]
    private async Task ScanFolderAsync()
    {
        if (IsScanning || string.IsNullOrWhiteSpace(FolderPath))
            return;

        IsScanning = true;
        _scanCancellation = new CancellationTokenSource();
        ScanProgressText = "Preparing scan…";
        LibraryStatus = "Scanning audio files…";
        try
        {
            var progress = new Progress<(int Completed, int Total, string CurrentFile)>(update =>
                ScanProgressText = update.Total == 0
                    ? "No supported audio files found."
                    : $"Scanning {update.Completed + 1} / {update.Total}: {update.CurrentFile}");

            var result = await _libraryService.ScanFolderAsync(FolderPath, progress, _scanCancellation.Token);
            await LoadLibraryAsync();
            await LoadLibraryFoldersAsync();
            LibraryStatus = $"Found {result.Discovered} tracks · {result.Added} added · {result.Updated} updated · {result.Removed} removed · {result.Failed} skipped" + (result.IsComplete ? string.Empty : " · Sync incomplete; stale tracks preserved");
            ScanProgressText = string.Empty;
        }
        catch (OperationCanceledException)
        {
            LibraryStatus = "Library scan cancelled.";
            ScanProgressText = string.Empty;
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Scan failed: {exception.Message}";
            ScanProgressText = string.Empty;
        }
        finally
        {
            _scanCancellation?.Dispose();
            _scanCancellation = null;
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task RemoveLibraryFolderAsync(LibraryFolder? folder)
    {
        if (folder is null) return;
        try
        {
            await _libraryService.RemoveFolderAsync(folder.Id);
            await LoadLibraryFoldersAsync();
            LibraryStatus = $"Removed source folder: {folder.DisplayName}. Existing tracks were kept.";
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Could not remove source folder: {exception.Message}";
        }
    }

    [RelayCommand]
    private void CancelScan() => _scanCancellation?.Cancel();

    [RelayCommand]
    private async Task PlayTrackAsync(Track? track)
    {
        if (track is null)
            return;

        try
        {
            // Pagination must not truncate the playback queue at the current page boundary.
            var queue = await _libraryService.GetTracksForQueueAsync(SearchText);
            var queueIndex = queue.ToList().FindIndex(item => item.Id == track.Id);
            if (queueIndex < 0) return;
            await _playbackController.PlayQueueAsync(queue, queueIndex);
            IsPlaying = true;
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Playback failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task TogglePlaybackAsync()
    {
        if (CurrentTrack is null)
            return;

        if (IsPlaying)
            await _playbackController.PauseAsync();
        else
            await _playbackController.ResumeAsync();

        IsPlaying = !IsPlaying;
    }

    [RelayCommand]
    private async Task PreviousAsync()
    {
        await _playbackController.PreviousAsync();
        IsPlaying = CurrentTrack is not null;
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        await _playbackController.NextAsync();
        IsPlaying = CurrentTrack is not null;
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        await _playbackController.StopAsync();
        IsPlaying = false;
    }

    public async Task SetVolumeAsync(float volume)
    {
        await _playbackController.SetVolumeAsync(volume);
        VolumePercent = Math.Clamp(volume * 100, 0, 100);
    }

    partial void OnSearchTextChanged(string value)
    {
        CurrentPageIndex = 0;
        _ = LoadLibraryAsync();
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (CurrentPageIndex <= 0) return;
        CurrentPageIndex--;
        await LoadLibraryAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (!CanGoToNextPage) return;
        CurrentPageIndex++;
        await LoadLibraryAsync();
    }

    private async Task LoadLibraryFoldersAsync()
    {
        try
        {
            var folders = await _libraryService.GetFoldersAsync();
            LibraryFolders.Clear();
            foreach (var folder in folders)
                LibraryFolders.Add(folder);
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Could not load library folders: {exception.Message}";
        }
    }

    private async Task LoadLibraryAsync()
    {
        var loadVersion = Interlocked.Increment(ref _libraryLoadVersion);
        try
        {
            var query = SearchText.Trim();
            var totalTrackCount = await _libraryService.GetTrackCountAsync(query);
            if (loadVersion != Volatile.Read(ref _libraryLoadVersion)) return;

            var maxPage = Math.Max(0, (totalTrackCount - 1) / PageSize);
            if (CurrentPageIndex > maxPage) CurrentPageIndex = maxPage;

            var tracks = await _libraryService.GetTracksPageAsync(CurrentPageIndex, PageSize, query);
            if (loadVersion != Volatile.Read(ref _libraryLoadVersion)) return;

            _totalTrackCount = totalTrackCount;
            Tracks.Clear();
            FilteredTracks.Clear();
            foreach (var track in tracks)
            {
                Tracks.Add(track);
                FilteredTracks.Add(track);
            }

            CanGoToPreviousPage = CurrentPageIndex > 0;
            CanGoToNextPage = (CurrentPageIndex + 1) * PageSize < _totalTrackCount;
            PageStatus = _totalTrackCount == 0
                ? "No tracks"
                : $"Page {CurrentPageIndex + 1} of {maxPage + 1} · {_totalTrackCount:N0} tracks";

            if (_totalTrackCount > 0 && LibraryStatus.StartsWith("Choose a folder", StringComparison.Ordinal))
                LibraryStatus = $"{_totalTrackCount:N0} tracks in your library";
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Could not load library: {exception.Message}";
        }
    }

    private void OnPlaybackCurrentTrackChanged(Track? track) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            CurrentTrack = track;
            if (track is null)
                IsPlaying = false;
        });

    private void OnPlaybackError(string message) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => LibraryStatus = $"Playback error: {message}");
}
