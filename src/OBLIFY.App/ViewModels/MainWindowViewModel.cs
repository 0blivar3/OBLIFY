using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OBLIFY.App.Services;
using OBLIFY.App.Localization;
using OBLIFY.Core.Models;
using OBLIFY.Core.Enums;
using OBLIFY.Infrastructure.Library;
using OBLIFY.Infrastructure.Audio;
using OBLIFY.Infrastructure.Updates;

namespace OBLIFY.App.ViewModels;

public sealed record QueueTrackItem(int Index, Track Track, bool IsCurrent);

public partial class MainWindowViewModel : ObservableObject
{
    private readonly LibraryService _libraryService;
    private readonly PlaybackController _playbackController;
    private readonly PlaylistService _playlistService;
    private readonly UserMusicDataService _userMusicDataService;
    private readonly WrappedExportService _wrappedExportService;
    private readonly DatabaseBackupService _databaseBackupService;
    private readonly OBLIFY.Infrastructure.Library.AudioFileInspector _audioFileInspector;
    private readonly AudioLibraryAuditService _audioLibraryAuditService;
    private readonly AudioTagEditor _audioTagEditor;
    private readonly AudioTagCsvImporter _audioTagCsvImporter;
    private readonly UpdateService _updateService;
    private readonly DiscordPresenceService _discordPresenceService;
    private readonly AudioOutputPreferences _audioOutputPreferences;
    private AvailableUpdate? _availableUpdate;
    private IReadOnlyList<AudioTagCsvRow>? _pendingCsvTagRows;
    private CancellationTokenSource? _libraryAuditCancellation;
    private AudioTagChanges? _pendingBatchTagChanges;
    private WrappedSnapshot? _currentWrappedSnapshot;
    private CancellationTokenSource? _scanCancellation;
    private int _libraryLoadVersion;
    private bool _suppressAudioOutputSelectionChange;

    public ObservableCollection<string> AvailableLanguages { get; } = ["English", "Русский"];
    public ObservableCollection<Track> Tracks { get; } = [];
    public ObservableCollection<Track> FilteredTracks { get; } = [];
    public ObservableCollection<LibraryFolder> LibraryFolders { get; } = [];
    public ObservableCollection<Playlist> Playlists { get; } = [];
    public ObservableCollection<Track> SelectedPlaylistTracks { get; } = [];
    public ObservableCollection<QueueTrackItem> QueueTracks { get; } = [];
    public ObservableCollection<Track> FavoriteTracks { get; } = [];
    public ObservableCollection<ListeningHistoryEntry> ListeningHistory { get; } = [];
    public ObservableCollection<AudioOutputDeviceInfo> AudioOutputDevices { get; } = [];
    public AudioOutputDeviceInfo SystemDefaultAudioOutput { get; } = new(string.Empty, "System default");
    public ObservableCollection<ListeningHistoryEntry> FilteredListeningHistory { get; } = [];
    public ObservableCollection<DailyListeningStat> DailyActivity { get; } = [];
    public ObservableCollection<CalendarDayCell> CalendarDays { get; } = [];
    public ObservableCollection<string> CalendarWeekdays { get; } = [];
    public ObservableCollection<TrackListeningStat> TopTracks { get; } = [];
    public ObservableCollection<ArtistListeningStat> TopArtists { get; } = [];
    private readonly HashSet<Guid> _favoriteTrackIds = [];
    private const int PageSize = 100;
    private int _totalTrackCount;

    [ObservableProperty] private int _currentPageIndex;
    [ObservableProperty] private string _pageStatus = "Page 1";
    [ObservableProperty] private bool _canGoToPreviousPage;
    [ObservableProperty] private bool _canGoToNextPage;

    [ObservableProperty] private LibraryFolder? _selectedLibraryFolder;
    [ObservableProperty] private Playlist? _selectedPlaylist;
    [ObservableProperty] private string _newPlaylistName = string.Empty;
    [ObservableProperty] private string _playlistStatus = "Create a playlist to organize your music.";

    [ObservableProperty] private string _currentSection = "Your Library";
    [ObservableProperty] private bool _isLibrarySection = true;
    [ObservableProperty] private bool _isHistorySection;
    [ObservableProperty] private bool _isMusicCalendarSection;
    [ObservableProperty] private bool _isAudioInspectorSection;
    [ObservableProperty] private bool _isStatisticsSection;
    [ObservableProperty] private bool _isWrappedSection;
    [ObservableProperty] private bool _isSettingsSection;
    [ObservableProperty] private string _selectedLanguage = LocalizationService.Instance.Language == "ru" ? "Русский" : "English";
    [ObservableProperty] private bool _isCreatingBackup;
    [ObservableProperty] private bool _isRestoringBackup;
    [ObservableProperty] private bool _isRestoreConfirmed;
    [ObservableProperty] private string _backupStatus = "Your listening data is stored locally on this device.";
    [ObservableProperty] private AudioOutputDeviceInfo? _selectedAudioOutputDevice;
    [ObservableProperty] private bool _isRefreshingAudioDevices;
    [ObservableProperty] private string _audioOutputStatus = "Using the system default audio output.";
    [ObservableProperty] private string _applicationVersion = typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    [ObservableProperty] private string _updateStatus = "Check GitHub for the latest OBLIFY release.";
    [ObservableProperty] private bool _isInAppUpdateSupported = OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;
    [ObservableProperty] private string _discordRpcStatus = "Discord Rich Presence is not configured.";
    [ObservableProperty] private bool _isDiscordRpcEnabled = true;
    [ObservableProperty] private bool _isDiscordRpcConfigured;
    [ObservableProperty] private string _latestUpdateVersion = string.Empty;
    [ObservableProperty] private bool _isCheckingForUpdates;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private bool _hasUpdateAvailable;
    [ObservableProperty] private bool _isMonthlyWrapped = true;
    [ObservableProperty] private int _wrappedPeriodOffset;
    [ObservableProperty] private bool _canGoToNextWrappedPeriod;
    private int _wrappedLoadVersion;
    private int _calendarLoadVersion;
    private int _inspectorSearchVersion;
    [ObservableProperty] private string _wrappedTitle = "Your listening story";
    [ObservableProperty] private string _wrappedSummary = "Your recap will appear after you listen to music.";
    [ObservableProperty] private string _wrappedStatus = string.Empty;
    [ObservableProperty] private string _wrappedUniqueSummary = string.Empty;
    [ObservableProperty] private string _wrappedPeakDay = "—";
    [ObservableProperty] private string _wrappedPeakHour = "—";
    [ObservableProperty] private string _wrappedMusicDna = "Your listening profile is still taking shape.";
    [ObservableProperty] private string _wrappedTopTrackShare = string.Empty;
    [ObservableProperty] private string _wrappedComparisonSummary = "Compare this period with the one before it.";
    [ObservableProperty] private string _wrappedComparisonStatus = string.Empty;
    public ObservableCollection<TrackListeningStat> WrappedTopTracks { get; } = [];
    public ObservableCollection<ArtistListeningStat> WrappedTopArtists { get; } = [];
    public ObservableCollection<AlbumListeningStat> WrappedTopAlbums { get; } = [];
    public ObservableCollection<GenreListeningStat> WrappedTopGenres { get; } = [];

    [ObservableProperty] private string _statisticsSummary = "Listening statistics will appear after you play music.";
    [ObservableProperty] private string _statisticsStatus = string.Empty;
    [ObservableProperty] private string _statisticsRangeLabel = "Last 30 days";
    [ObservableProperty] private int _calendarMonthOffset;
    [ObservableProperty] private string _calendarMonthTitle = DateTime.Today.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
    [ObservableProperty] private string _calendarSummary = "No listening activity recorded yet.";
    [ObservableProperty] private string _calendarStatus = string.Empty;
    [ObservableProperty] private Track? _selectedInspectorTrack;
    [ObservableProperty] private string _inspectorSearchText = string.Empty;
    [ObservableProperty] private string _inspectorSearchStatus = "Search the full library by title, artist or album.";
    [ObservableProperty] private bool _isSearchingInspectorTracks;
    public ObservableCollection<Track> InspectorTracks { get; } = [];
    public ObservableCollection<LibraryAuditIssue> LibraryAuditIssues { get; } = [];
    public ObservableCollection<DuplicateFileGroup> DuplicateFileGroups { get; } = [];
    public ObservableCollection<AudioTagCsvPreviewRow> CsvTagPreviews { get; } = [];
    public ObservableCollection<AudioTagEditPreview> TagEditPreviews { get; } = [];
    [ObservableProperty] private string _batchTagTitle = string.Empty;
    [ObservableProperty] private string _batchTagArtist = string.Empty;
    [ObservableProperty] private string _batchTagAlbum = string.Empty;
    [ObservableProperty] private string _batchTagAlbumArtist = string.Empty;
    [ObservableProperty] private string _batchTagGenre = string.Empty;
    [ObservableProperty] private string _batchTagComposer = string.Empty;
    [ObservableProperty] private string _batchTagYear = string.Empty;
    [ObservableProperty] private string _batchTagTrackNumber = string.Empty;
    [ObservableProperty] private string _batchTagDiscNumber = string.Empty;
    [ObservableProperty] private string _batchTagBpm = string.Empty;
    [ObservableProperty] private bool _isCsvTagEditConfirmed;
    [ObservableProperty] private string _csvTagImportStatus = "Import a CSV with one row per file to prepare per-track changes.";
    [ObservableProperty] private string _tagEditPreviewStatus = "Search for tracks, enter only the tags to change, then preview.";
    [ObservableProperty] private bool _isPreviewingTagEdits;
    [ObservableProperty] private bool _isApplyingTagEdits;
    [ObservableProperty] private bool _isBatchTagEditConfirmed;
    [ObservableProperty] private bool _isLibraryToolsSection;
    [ObservableProperty] private bool _isAuditingLibrary;
    [ObservableProperty] private string _libraryAuditStatus = "Run an on-demand audit to find duplicates, missing files and incomplete tags.";
    [ObservableProperty] private AudioFileInspection? _audioInspection;
    [ObservableProperty] private bool _isInspectingAudio;
    [ObservableProperty] private string _audioInspectorStatus = "Choose a track to inspect its file properties.";
    [ObservableProperty] private string _historyFromDate = string.Empty;
    [ObservableProperty] private string _historyToDate = string.Empty;
    [ObservableProperty] private string _historySearchText = string.Empty;
    [ObservableProperty] private string _historySummary = "No listening history yet.";
    [ObservableProperty] private string _historyStatus = string.Empty;
    [ObservableProperty] private int _historyPageIndex;
    [ObservableProperty] private string _historyPageStatus = "Page 1";
    [ObservableProperty] private bool _canGoToPreviousHistoryPage;
    [ObservableProperty] private bool _canGoToNextHistoryPage;
    private const int HistoryPageSize = 50;
    private int _historyLoadVersion;
    [ObservableProperty] private bool _isRightPanelOpen = true;
    [ObservableProperty] private string _folderPath = string.Empty;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _libraryStatus = "Choose a folder to scan your music.";
    [ObservableProperty] private string _scanProgressText = string.Empty;
    [ObservableProperty] private Track? _currentTrack;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _volumePercent = 100;
    [ObservableProperty] private bool _isExclusiveAudioOutput;
    [ObservableProperty] private bool _useWasapiExclusiveOutput;
    [ObservableProperty] private bool _audioOutputRestartRequired;
    [ObservableProperty] private bool _isExclusiveAudioAvailable = OperatingSystem.IsWindows();
    [ObservableProperty] private double _playbackPositionSeconds;
    [ObservableProperty] private double _playbackDurationSeconds;
    [ObservableProperty] private string _playbackPositionLabel = "0:00";
    [ObservableProperty] private string _playbackDurationLabel = "0:00";
    [ObservableProperty] private bool _isSeeking;
    [ObservableProperty] private bool _isPlaybackSeekEnabled;
    [ObservableProperty] private bool _isShuffleEnabled;
    [ObservableProperty] private PlaybackRepeatMode _repeatMode;

    public MainWindowViewModel(LibraryService libraryService, PlaybackController playbackController, PlaylistService playlistService, UserMusicDataService userMusicDataService, WrappedExportService wrappedExportService, DatabaseBackupService databaseBackupService, OBLIFY.Infrastructure.Library.AudioFileInspector audioFileInspector, AudioLibraryAuditService audioLibraryAuditService, AudioTagEditor audioTagEditor, AudioTagCsvImporter audioTagCsvImporter, UpdateService updateService, DiscordPresenceService discordPresenceService, AudioOutputPreferences audioOutputPreferences)
    {
        _libraryService = libraryService;
        _playbackController = playbackController;
        _playlistService = playlistService;
        _userMusicDataService = userMusicDataService;
        _wrappedExportService = wrappedExportService;
        _databaseBackupService = databaseBackupService;
        _audioFileInspector = audioFileInspector;
        _audioLibraryAuditService = audioLibraryAuditService;
        _audioTagEditor = audioTagEditor;
        _audioTagCsvImporter = audioTagCsvImporter;
        _updateService = updateService;
        _discordPresenceService = discordPresenceService;
        _audioOutputPreferences = audioOutputPreferences;
        if (!IsInAppUpdateSupported)
            UpdateStatus = "In-app updates are currently supported on Windows x64 only. macOS builds can be updated by installing a newer DMG.";
        IsExclusiveAudioOutput = OperatingSystem.IsWindows() && audioOutputPreferences.UseWasapiExclusive;
        UseWasapiExclusiveOutput = audioOutputPreferences.UseWasapiExclusive;
        DiscordRpcStatus = _discordPresenceService.Status;
        IsDiscordRpcConfigured = _discordPresenceService.IsConfigured;
        _playbackController.PlaybackPositionChanged += OnPlaybackTimingChanged;
        _playbackController.PlaybackDurationChanged += OnPlaybackTimingChanged;
        _playbackController.CurrentTrackChanged += OnPlaybackCurrentTrackChanged;
        _playbackController.PlaybackError += OnPlaybackError;
        _playbackController.QueueChanged += OnQueueChanged;
        _playbackController.ListeningHistoryChanged += OnListeningHistoryChanged;
        _playbackController.AudioOutputRecovered += OnAudioOutputRecovered;
        _playbackController.AudioOutputDeviceChanged += OnAudioOutputDeviceChanged;
        _ = InitializeLibraryAsync();
    }

    private async Task InitializeLibraryAsync()
    {
        await LoadLibraryAsync();
        await LoadLibraryFoldersAsync();
        await LoadPlaylistsAsync();
        await LoadUserMusicDataAsync();
        await LoadStatisticsAsync();
        await RestorePlayerStateAsync();
        await RefreshAudioOutputDevicesAsync();
        RefreshQueue();
    }

    private async Task RestorePlayerStateAsync()
    {
        try
        {
            var state = await _userMusicDataService.GetPlayerStateAsync();
            var savedIds = UserMusicDataService.DeserializeQueueIds(state.QueueTrackIdsJson);
            if (savedIds.Count == 0 && state.CurrentTrackId is null) return;

            // Load the complete library, not just the currently visible page.
            var availableTracks = await _libraryService.GetTracksForQueueAsync(string.Empty);
            await _playbackController.RestoreStateAsync(availableTracks, state);
            VolumePercent = IsExclusiveAudioOutput ? 100 : Math.Clamp(state.VolumePercent, 0, 100);
            IsShuffleEnabled = state.ShuffleEnabled;
            RepeatMode = Enum.IsDefined(typeof(PlaybackRepeatMode), state.RepeatMode)
                ? (PlaybackRepeatMode)state.RepeatMode : PlaybackRepeatMode.Off;
            LibraryStatus = _playbackController.Queue.Current is null
                ? "Previous playback session could not be fully restored."
                : $"Restored queue · {_playbackController.Queue.Tracks.Count} tracks. Press Play to resume.";
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Could not restore previous playback session: {exception.Message}";
        }
    }

    private void OnListeningHistoryChanged() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _ = LoadUserMusicDataAsync();
            _ = LoadStatisticsAsync();
            if (IsWrappedSection) _ = LoadWrappedAsync();
            if (IsMusicCalendarSection) _ = LoadMusicCalendarAsync();
        });

    public Task SavePlayerStateAsync() => _playbackController.SaveStateAsync();

    private async Task LoadUserMusicDataAsync()
    {
        try
        {
            var favorites = await _userMusicDataService.GetFavoritesAsync();
            FavoriteTracks.Clear();
            _favoriteTrackIds.Clear();
            foreach (var track in favorites)
            {
                FavoriteTracks.Add(track);
                _favoriteTrackIds.Add(track.Id);
            }
            var history = await _userMusicDataService.GetHistoryAsync(10);
            ListeningHistory.Clear();
            foreach (var entry in history) ListeningHistory.Add(entry);
            await LoadHistoryPageAsync();
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Could not load listening data: {exception.Message}";
        }
    }

    partial void OnCurrentSectionChanged(string value)
    {
        IsLibrarySection = value is "Your Library" or "Home" or "Search" or "Playlists" or "Liked Songs";
        IsHistorySection = value == "Listening History";
        IsMusicCalendarSection = value == "Music Calendar";
        IsAudioInspectorSection = value == "Audio Inspector";
        IsLibraryToolsSection = value == "Library Tools";
        if (IsMusicCalendarSection) _ = LoadMusicCalendarAsync();
        IsStatisticsSection = value == "Statistics";
        IsWrappedSection = value == "OBLIFY Wrapped";
        IsSettingsSection = value == "Settings";
        if (IsHistorySection) _ = LoadHistoryPageAsync();
        if (IsStatisticsSection) _ = LoadStatisticsAsync();
        if (IsWrappedSection) _ = LoadWrappedAsync();
    }

    partial void OnHistoryFromDateChanged(string value) => ResetHistoryPageAndLoad();
    partial void OnHistoryToDateChanged(string value) => ResetHistoryPageAndLoad();
    partial void OnHistorySearchTextChanged(string value) => ResetHistoryPageAndLoad();

    private void ResetHistoryPageAndLoad()
    {
        HistoryPageIndex = 0;
        _ = LoadHistoryPageAsync();
    }


    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingForUpdates || IsDownloadingUpdate)
            return;

        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            UpdateStatus = "In-app updates are currently available for Windows x64 only.";
            HasUpdateAvailable = false;
            _availableUpdate = null;
            return;
        }

        IsCheckingForUpdates = true;
        HasUpdateAvailable = false;
        _availableUpdate = null;
        UpdateStatus = "Checking the official OBLIFY release manifest…";
        try
        {
            var currentVersion = typeof(MainWindowViewModel).Assembly.GetName().Version ?? new Version(0, 1, 0);
            var update = await _updateService.CheckForUpdateAsync(currentVersion);
            if (update is null)
            {
                LatestUpdateVersion = string.Empty;
                UpdateStatus = $"OBLIFY {ApplicationVersion} is up to date.";
                return;
            }

            _availableUpdate = update;
            LatestUpdateVersion = update.Version.ToString(3);
            HasUpdateAvailable = true;
            UpdateStatus = $"OBLIFY {LatestUpdateVersion} is available · {(update.Size / 1024d / 1024d):N1} MB. The portable update package will be checksum-verified before files are replaced.";
        }
        catch (Exception exception)
        {
            UpdateStatus = $"Could not check for updates: {exception.Message}";
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAndInstallUpdateAsync()
    {
        var update = _availableUpdate;
        if (update is null || IsDownloadingUpdate)
            return;

        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            UpdateStatus = "In-place updates are currently available for Windows x64 only.";
            return;
        }

        IsDownloadingUpdate = true;
        try
        {
            UpdateStatus = $"Downloading OBLIFY {update.Version.ToString(3)}…";
            var updateDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OBLIFY", "Updates");
            var progress = new Progress<double>(value =>
                UpdateStatus = $"Downloading OBLIFY {update.Version.ToString(3)}… {value:P0}");
            var packagePath = await _updateService.DownloadUpdatePackageAsync(
                update, updateDirectory, progress);

            var installDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            var executablePath = Path.Combine(installDirectory, "OBLIFY.exe");
            UpdateStatus = "Download verified. Preparing to replace application files…";
            _ = UpdateService.StartInPlaceUpdate(
                packagePath, updateDirectory, installDirectory, executablePath, Environment.ProcessId);
            UpdateStatus = "Update helper started. OBLIFY will close, replace its files and restart automatically.";
            if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown();
        }
        catch (Exception exception)
        {
            UpdateStatus = $"Update could not be prepared: {exception.Message}";
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private async Task PreviousCalendarMonthAsync()
    {
        CalendarMonthOffset--;
        await LoadMusicCalendarAsync();
    }

    [RelayCommand]
    private async Task NextCalendarMonthAsync()
    {
        if (CalendarMonthOffset < 0) CalendarMonthOffset++;
        await LoadMusicCalendarAsync();
    }

    [RelayCommand]
    private async Task RefreshMusicCalendarAsync() => await LoadMusicCalendarAsync();

    private async Task LoadMusicCalendarAsync()
    {
        var loadVersion = Interlocked.Increment(ref _calendarLoadVersion);
        try
        {
            var month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(CalendarMonthOffset);
            CalendarMonthTitle = month.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
            var days = await _userMusicDataService.GetCalendarMonthAsync(month.Year, month.Month);
            if (loadVersion != Volatile.Read(ref _calendarLoadVersion)) return;

            var culture = System.Globalization.CultureInfo.CurrentCulture;
            var firstWeekday = culture.DateTimeFormat.FirstDayOfWeek;
            CalendarWeekdays.Clear();
            for (var offset = 0; offset < 7; offset++)
            {
                var weekday = (DayOfWeek)(((int)firstWeekday + offset) % 7);
                CalendarWeekdays.Add(culture.DateTimeFormat.GetAbbreviatedDayName(weekday));
            }

            var lookup = days.ToDictionary(day => day.Date);
            CalendarDays.Clear();
            var leadingCells = (7 + (int)new DateTime(month.Year, month.Month, 1).DayOfWeek - (int)firstWeekday) % 7;
            for (var index = 0; index < leadingCells; index++)
                CalendarDays.Add(new CalendarDayCell(null, 0, 0, 0, string.Empty, true));

            var totalPlays = 0;
            long totalMilliseconds = 0;
            foreach (var dayNumber in Enumerable.Range(1, DateTime.DaysInMonth(month.Year, month.Month)))
            {
                var date = new DateOnly(month.Year, month.Month, dayNumber);
                if (lookup.TryGetValue(date, out var day))
                {
                    CalendarDays.Add(new CalendarDayCell(date, day.PlayCount, day.UniqueTracks,
                        day.ListenedMilliseconds, dayNumber.ToString("00", culture)));
                    totalPlays += day.PlayCount;
                    totalMilliseconds += day.ListenedMilliseconds;
                }
                else
                    CalendarDays.Add(new CalendarDayCell(date, 0, 0, 0, dayNumber.ToString("00", culture)));
            }

            var activeDays = days.Count(day => day.PlayCount > 0);
            CalendarSummary = $"{totalPlays:N0} plays · {FormatListeningTime(TimeSpan.FromMilliseconds(totalMilliseconds))} listened · {activeDays} active days";
            CalendarStatus = totalPlays == 0
                ? "No listening sessions in this month. Your calendar will fill in automatically as you listen."
                : "Daily activity is based on saved listening sessions and local calendar dates.";
        }
        catch (Exception exception)
        {
            if (loadVersion == Volatile.Read(ref _calendarLoadVersion))
                CalendarStatus = $"Could not load Music Calendar: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RunLibraryAuditAsync()
    {
        if (IsAuditingLibrary) return;
        IsAuditingLibrary = true;
        LibraryAuditIssues.Clear();
        DuplicateFileGroups.Clear();
        LibraryAuditStatus = "Checking file availability, tags and exact file hashes…";
        try
        {
            _libraryAuditCancellation?.Dispose();
            _libraryAuditCancellation = new CancellationTokenSource();
            var cancellationToken = _libraryAuditCancellation.Token;
            var tracks = await _libraryService.GetTracksForQueueAsync(string.Empty, cancellationToken);
            var progress = new Progress<(int Completed, int Total, string CurrentFile)>(value =>
                LibraryAuditStatus = $"Auditing {value.Completed:N0}/{value.Total:N0} · {value.CurrentFile}");
            var result = await _audioLibraryAuditService.AuditAsync(tracks, progress, cancellationToken);
            foreach (var issue in result.Issues)
                LibraryAuditIssues.Add(issue);
            foreach (var group in result.DuplicateFileGroups)
                DuplicateFileGroups.Add(group);
            LibraryAuditStatus = $"{result.CheckedFiles:N0} files checked · {result.UnavailableFiles:N0} unavailable · " +
                                 $"{result.DuplicateGroups:N0} exact duplicate groups · {result.MetadataIssues:N0} metadata issues · " +
                                 $"{result.CachedHashes:N0} hashes reused from cache.";
        }
        catch (OperationCanceledException) when (_libraryAuditCancellation?.IsCancellationRequested == true)
        {
            LibraryAuditStatus = "Library audit cancelled. No audio files were modified.";
        }
        catch (Exception exception)
        {
            LibraryAuditStatus = $"Library audit failed: {exception.Message}";
        }
        finally
        {
            IsAuditingLibrary = false;
            _libraryAuditCancellation?.Dispose();
            _libraryAuditCancellation = null;
        }
    }

    [RelayCommand]
    private Task CancelLibraryAuditAsync()
    {
        _libraryAuditCancellation?.Cancel();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task InspectTrackAsync(Track? track)
    {
        if (track is null) return;
        if (!InspectorTracks.Any(item => item.Id == track.Id))
            InspectorTracks.Insert(0, track);
        SelectedInspectorTrack = track;
        CurrentSection = "Audio Inspector";
        await InspectAudioFileAsync(track);
    }


    [RelayCommand]
    private async Task SearchInspectorTracksAsync()
    {
        var query = InspectorSearchText.Trim();
        var searchVersion = Interlocked.Increment(ref _inspectorSearchVersion);
        if (query.Length < 2)
        {
            InspectorSearchStatus = "Enter at least 2 characters to search the full library.";
            return;
        }

        IsSearchingInspectorTracks = true;
        try
        {
            var total = await _libraryService.GetTrackCountAsync(query);
            var matches = await _libraryService.GetTracksPageAsync(0, 50, query);
            if (searchVersion != Volatile.Read(ref _inspectorSearchVersion)) return;
            InspectorTracks.Clear();
            foreach (var track in matches)
                InspectorTracks.Add(track);
            if (SelectedInspectorTrack is not null &&
                !InspectorTracks.Any(track => track.Id == SelectedInspectorTrack.Id))
                SelectedInspectorTrack = null;
            InspectorSearchStatus = total == 0
                ? "No tracks match this search."
                : total > matches.Count
                    ? $"Showing 50 of {total:N0} matches. Refine the search to narrow the results."
                    : $"{total:N0} matching tracks.";
        }
        catch (Exception exception)
        {
            if (searchVersion == Volatile.Read(ref _inspectorSearchVersion))
                InspectorSearchStatus = $"Could not search the library: {exception.Message}";
        }
        finally
        {
            if (searchVersion == Volatile.Read(ref _inspectorSearchVersion))
                IsSearchingInspectorTracks = false;
        }
    }

    private bool TryBuildBatchTagChanges(out AudioTagChanges changes, out string error)
    {
        uint? ParseNumber(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (!uint.TryParse(value.Trim(), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                throw new FormatException($"{field} must be a non-negative integer.");
            return parsed;
        }

        try
        {
            changes = new AudioTagChanges(
                Title: NullIfBlank(BatchTagTitle), Artist: NullIfBlank(BatchTagArtist),
                Album: NullIfBlank(BatchTagAlbum), AlbumArtist: NullIfBlank(BatchTagAlbumArtist),
                Genre: NullIfBlank(BatchTagGenre), Year: ParseNumber(BatchTagYear, "Year"),
                TrackNumber: ParseNumber(BatchTagTrackNumber, "Track number"),
                Composer: NullIfBlank(BatchTagComposer), DiscNumber: ParseNumber(BatchTagDiscNumber, "Disc number"),
                BeatsPerMinute: ParseNumber(BatchTagBpm, "BPM"));
            error = changes == new AudioTagChanges() ? "Enter at least one tag value." : string.Empty;
            return error.Length == 0;
        }
        catch (FormatException exception)
        {
            changes = new AudioTagChanges();
            error = exception.Message;
            return false;
        }
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [RelayCommand]
    private async Task PreviewBatchTagEditsAsync()
    {
        if (InspectorTracks.Count == 0)
        {
            TagEditPreviewStatus = "Search for tracks before preparing a batch edit.";
            return;
        }

        if (!TryBuildBatchTagChanges(out var changes, out var validationError))
        {
            TagEditPreviewStatus = validationError + " Blank fields are left unchanged.";
            return;
        }

        IsPreviewingTagEdits = true;
        IsBatchTagEditConfirmed = false;
        _pendingBatchTagChanges = changes;
        TagEditPreviews.Clear();
        try
        {
            var previews = await Task.Run(() => _audioTagEditor.PreviewBatch(
                InspectorTracks.Select(track => track.FilePath).ToArray(), changes));
            foreach (var preview in previews) TagEditPreviews.Add(preview);
            TagEditPreviewStatus = $"Preview ready for {previews.Count:N0} visible search results. No files have been changed.";
        }
        catch (Exception exception)
        {
            TagEditPreviewStatus = $"Could not preview tag changes: {exception.Message}";
        }
        finally
        {
            IsPreviewingTagEdits = false;
        }
    }

    [RelayCommand]
    private async Task ApplyBatchTagEditsAsync()
    {
        if (!IsBatchTagEditConfirmed || TagEditPreviews.Count == 0 ||
            TagEditPreviews.Count != InspectorTracks.Count || !TryBuildBatchTagChanges(out var currentChanges, out _) || currentChanges != _pendingBatchTagChanges)
        {
            TagEditPreviewStatus = "Create a fresh preview and confirm the batch before applying it.";
            return;
        }

        IsApplyingTagEdits = true;
        try
        {
            var currentPaths = InspectorTracks.Select(track => Path.GetFullPath(track.FilePath))
                .ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            if (TagEditPreviews.Any(preview => !currentPaths.Contains(Path.GetFullPath(preview.FilePath))))
                throw new InvalidOperationException("The search results changed after the preview. Preview the batch again.");

            var editedPaths = TagEditPreviews.Select(preview => preview.FilePath).ToArray();
            var backups = await _audioTagEditor.ApplyBatchAsync(TagEditPreviews.ToArray(), _pendingBatchTagChanges!);
            IsBatchTagEditConfirmed = false;
            _pendingBatchTagChanges = null;
            try
            {
                var refreshed = await _libraryService.RefreshTracksFromFilesAsync(editedPaths);
                TagEditPreviewStatus = $"Updated {backups.Count:N0} files · refreshed {refreshed:N0} library records. Original files were backed up.";
                await LoadLibraryAsync();
                await LoadPlaylistsAsync();
                await LoadUserMusicDataAsync();
                await SearchInspectorTracksAsync();
            }
            catch (Exception refreshException)
            {
                TagEditPreviewStatus = $"Tags were updated and backed up, but the library refresh failed: {refreshException.Message}";
            }
        }
        catch (Exception exception)
        {
            TagEditPreviewStatus = $"Batch edit failed: {exception.Message}";
        }
        finally
        {
            IsApplyingTagEdits = false;
        }
    }

    public async Task ImportTagCsvAsync(string csvPath)
    {
        CsvTagPreviews.Clear();
        _pendingCsvTagRows = null;
        IsCsvTagEditConfirmed = false;
        try
        {
            var rows = await _audioTagCsvImporter.ImportAsync(csvPath);
            var previews = await Task.Run(() => rows.Select(row =>
                new AudioTagCsvPreviewRow(row.RowNumber, _audioTagEditor.Preview(row.FilePath, row.Changes))).ToArray());
            _pendingCsvTagRows = rows;
            foreach (var preview in previews) CsvTagPreviews.Add(preview);
            CsvTagImportStatus = $"Preview ready: {rows.Count:N0} per-file changes. No files have been modified.";
        }
        catch (Exception exception)
        {
            CsvTagImportStatus = $"CSV import failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task ApplyImportedTagCsvAsync()
    {
        if (!IsCsvTagEditConfirmed || _pendingCsvTagRows is null ||
            _pendingCsvTagRows.Count == 0 || _pendingCsvTagRows.Count != CsvTagPreviews.Count)
        {
            CsvTagImportStatus = "Import and review a CSV preview, then confirm before applying.";
            return;
        }

        try
        {
            var editedPaths = _pendingCsvTagRows.Select(row => row.FilePath).ToArray();
            var count = _pendingCsvTagRows.Count;
            await _audioTagEditor.ApplyCsvBatchAsync(_pendingCsvTagRows, CsvTagPreviews.ToArray());
            _pendingCsvTagRows = null;
            IsCsvTagEditConfirmed = false;
            try
            {
                var refreshed = await _libraryService.RefreshTracksFromFilesAsync(editedPaths);
                CsvTagImportStatus = $"Applied {count:N0} CSV changes · refreshed {refreshed:N0} library records. Original files were backed up.";
                await LoadLibraryAsync();
                await LoadPlaylistsAsync();
                await LoadUserMusicDataAsync();
                await SearchInspectorTracksAsync();
            }
            catch (Exception refreshException)
            {
                CsvTagImportStatus = $"CSV tags were applied and backed up, but the library refresh failed: {refreshException.Message}";
            }
        }
        catch (Exception exception)
        {
            CsvTagImportStatus = $"CSV batch failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task InspectSelectedAudioAsync()
    {
        if (SelectedInspectorTrack is not null)
            await InspectAudioFileAsync(SelectedInspectorTrack);
    }

    private async Task InspectAudioFileAsync(Track track)
    {
        IsInspectingAudio = true;
        AudioInspectorStatus = $"Reading {Path.GetFileName(track.FilePath)}…";
        try
        {
            AudioInspection = await Task.Run(() => _audioFileInspector.Inspect(track.FilePath));
            AudioInspectorStatus = "Read-only inspection completed. The source file and its tags were not modified.";
        }
        catch (Exception exception)
        {
            AudioInspection = null;
            AudioInspectorStatus = $"Could not inspect this audio file: {exception.Message}";
        }
        finally
        {
            IsInspectingAudio = false;
        }
    }

    [RelayCommand]
    private async Task PreviousWrappedPeriodAsync()
    {
        WrappedPeriodOffset--;
        CanGoToNextWrappedPeriod = false;
        await LoadWrappedAsync();
    }

    [RelayCommand]
    private async Task NextWrappedPeriodAsync()
    {
        if (WrappedPeriodOffset < 0) WrappedPeriodOffset++;
        CanGoToNextWrappedPeriod = WrappedPeriodOffset < 0;
        await LoadWrappedAsync();
    }

    [RelayCommand]
    private async Task ShowMonthlyWrappedAsync()
    {
        IsMonthlyWrapped = true;
        WrappedPeriodOffset = 0;
        CanGoToNextWrappedPeriod = false;
        await LoadWrappedAsync();
    }

    [RelayCommand]
    private async Task ShowYearlyWrappedAsync()
    {
        IsMonthlyWrapped = false;
        WrappedPeriodOffset = 0;
        await LoadWrappedAsync();
    }

    [RelayCommand]
    private async Task ExportWrappedPngAsync()
    {
        if (_currentWrappedSnapshot is null)
        {
            WrappedStatus = "Load a Wrapped period before exporting.";
            return;
        }

        try
        {
            var path = await Task.Run(() => _wrappedExportService.ExportPng(_currentWrappedSnapshot, WrappedTitle));
            WrappedStatus = $"PNG exported: {path}";
        }
        catch (Exception exception)
        {
            WrappedStatus = $"PNG export failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task ExportWrappedPdfAsync()
    {
        if (_currentWrappedSnapshot is null)
        {
            WrappedStatus = "Load a Wrapped period before exporting.";
            return;
        }

        try
        {
            var path = await Task.Run(() => _wrappedExportService.ExportPdf(_currentWrappedSnapshot, WrappedTitle));
            WrappedStatus = $"PDF exported: {path}";
        }
        catch (Exception exception)
        {
            WrappedStatus = $"PDF export failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshWrappedAsync() => await LoadWrappedAsync();

    private async Task LoadWrappedAsync()
    {
        var loadVersion = ++_wrappedLoadVersion;
        try
        {
            var today = DateTime.Today;
            var currentPeriodStart = IsMonthlyWrapped
                ? new DateTime(today.Year, today.Month, 1)
                : new DateTime(today.Year, 1, 1);
            var periodStart = IsMonthlyWrapped
                ? currentPeriodStart.AddMonths(WrappedPeriodOffset)
                : currentPeriodStart.AddYears(WrappedPeriodOffset);
            var periodEnd = IsMonthlyWrapped ? periodStart.AddMonths(1) : periodStart.AddYears(1);

            var startOffset = TimeZoneInfo.Local.GetUtcOffset(periodStart);
            var endOffset = TimeZoneInfo.Local.GetUtcOffset(periodEnd);
            var startUtc = new DateTimeOffset(DateTime.SpecifyKind(periodStart, DateTimeKind.Unspecified), startOffset).ToUniversalTime();
            var endUtc = new DateTimeOffset(DateTime.SpecifyKind(periodEnd, DateTimeKind.Unspecified), endOffset).ToUniversalTime();

            WrappedTitle = IsMonthlyWrapped
                ? periodStart.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture) + " Wrapped"
                : periodStart.ToString("yyyy", System.Globalization.CultureInfo.InvariantCulture) + " Wrapped";

            var snapshot = await _userMusicDataService.GetWrappedAsync(startUtc, endUtc, 5);
            _currentWrappedSnapshot = snapshot;
            var previousStart = IsMonthlyWrapped ? periodStart.AddMonths(-1) : periodStart.AddYears(-1);
            var previousEnd = periodStart;
            if (WrappedPeriodOffset == 0)
            {
                // Compare month-to-date/year-to-date with the same elapsed span,
                // rather than comparing a partial current period with a full previous one.
                var elapsedDays = Math.Max(0, (DateTime.Today - periodStart.Date).Days);
                var previousLastDay = (previousEnd - previousStart).Days - 1;
                previousEnd = previousStart
                    .AddDays(Math.Min(elapsedDays, previousLastDay))
                    .Add(DateTime.Now.TimeOfDay);
            }
            var previousStartOffset = TimeZoneInfo.Local.GetUtcOffset(previousStart);
            var previousEndOffset = TimeZoneInfo.Local.GetUtcOffset(previousEnd);
            var previousStartUtc = new DateTimeOffset(DateTime.SpecifyKind(previousStart, DateTimeKind.Unspecified), previousStartOffset).ToUniversalTime();
            var previousEndUtc = new DateTimeOffset(DateTime.SpecifyKind(previousEnd, DateTimeKind.Unspecified), previousEndOffset).ToUniversalTime();
            var previous = await _userMusicDataService.GetWrappedAsync(previousStartUtc, previousEndUtc, 1);
            if (loadVersion != _wrappedLoadVersion) return;

            var playDelta = snapshot.TotalPlays - previous.TotalPlays;
            var timeDelta = snapshot.TotalListenedMilliseconds - previous.TotalListenedMilliseconds;
            var playChange = FormatPeriodChange(playDelta, previous.TotalPlays);
            var timeChange = FormatPeriodChange(timeDelta, previous.TotalListenedMilliseconds);
            WrappedComparisonSummary = $"{playChange} plays · {timeChange} listening time";
            WrappedComparisonStatus = previous.TotalPlays == 0
                ? "No listening data in the previous period to compare against."
                : $"Compared with {previousStart.ToString(IsMonthlyWrapped ? "MMMM yyyy" : "yyyy", System.Globalization.CultureInfo.CurrentCulture)}.";

            WrappedTopTracks.Clear();
            foreach (var item in snapshot.TopTracks) WrappedTopTracks.Add(item);
            WrappedTopArtists.Clear();
            foreach (var item in snapshot.TopArtists) WrappedTopArtists.Add(item);
            WrappedTopAlbums.Clear();
            foreach (var item in snapshot.TopAlbums) WrappedTopAlbums.Add(item);
            WrappedTopGenres.Clear();
            foreach (var item in snapshot.TopGenres) WrappedTopGenres.Add(item);

            WrappedSummary = snapshot.TotalPlays == 0
                ? "No listening sessions were recorded in this period."
                : $"{snapshot.TotalPlays:N0} plays · {FormatListeningTime(TimeSpan.FromMilliseconds(snapshot.TotalListenedMilliseconds))} of music";
            WrappedUniqueSummary = $"{snapshot.UniqueTracks:N0} tracks · {snapshot.UniqueArtists:N0} artists · {snapshot.CompletedPlays:N0} completed plays";
            WrappedPeakDay = snapshot.PeakDay?.ToString("ddd, dd MMM", System.Globalization.CultureInfo.CurrentCulture) ?? "No peak day yet";
            WrappedPeakHour = snapshot.PeakHour is int hour ? $"{hour:00}:00–{(hour + 1) % 24:00}:00" : "No listening hour yet";
            WrappedMusicDna = snapshot.TopGenres.Count == 0
                ? "Genre DNA is unavailable because your tracks do not have genre tags yet."
                : $"Your sound leaned towards {string.Join(", ", snapshot.TopGenres.Take(3).Select(item => item.Genre))}.";
            WrappedTopTrackShare = snapshot.TopTracks.FirstOrDefault() is { } topTrack && snapshot.TotalPlays > 0
                ? $"{topTrack.Track.Title} made up {(double)topTrack.PlayCount / snapshot.TotalPlays:P0} of your plays."
                : "Your top track will appear here after your first session.";
            WrappedStatus = snapshot.TotalPlays == 0
                ? "Try another period or keep listening — OBLIFY will build this recap automatically."
                : "Based on listening sessions saved locally on this device.";
        }
        catch (Exception exception)
        {
            if (loadVersion == _wrappedLoadVersion)
                WrappedStatus = $"Could not build Wrapped: {exception.Message}";
        }
    }

    private static string FormatPeriodChange(long difference, long previous)
    {
        var direction = difference > 0 ? "↑" : difference < 0 ? "↓" : "→";
        var absolute = Math.Abs(difference);
        var amount = absolute.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
        var percentage = previous > 0 ? $" ({(double)difference / previous:+0%;-0%;0%})" : string.Empty;
        return $"{direction} {amount}{percentage}";
    }

    private async Task LoadStatisticsAsync()
    {
        try
        {
            var snapshot = await _userMusicDataService.GetStatisticsAsync(topLimit: 10, activityDays: 30);
            TopTracks.Clear();
            foreach (var item in snapshot.TopTracks) TopTracks.Add(item);
            TopArtists.Clear();
            foreach (var item in snapshot.TopArtists) TopArtists.Add(item);

            var activity = snapshot.DailyActivity.ToDictionary(x => x.Date);
            DailyActivity.Clear();
            var today = DateOnly.FromDateTime(DateTime.Now);
            for (var offset = 29; offset >= 0; offset--)
            {
                var date = today.AddDays(-offset);
                DailyActivity.Add(activity.TryGetValue(date, out var day)
                    ? day : new DailyListeningStat(date, 0, 0));
            }

            StatisticsSummary = $"{snapshot.TotalPlays:N0} plays  ·  {snapshot.UniqueTracks:N0} unique tracks  ·  {FormatListeningTime(TimeSpan.FromMilliseconds(snapshot.TotalListenedMilliseconds))} listened";
            StatisticsRangeLabel = $"Last 30 days · {snapshot.DailyActivity.Sum(x => x.PlayCount):N0} plays";
            StatisticsStatus = snapshot.TotalPlays == 0
                ? "Play some music and your personal statistics will build automatically."
                : "Statistics are calculated from listening sessions saved on this device.";
        }
        catch (Exception exception)
        {
            StatisticsStatus = $"Could not load statistics: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshStatisticsAsync() => await LoadStatisticsAsync();

    private async Task LoadHistoryPageAsync()
    {
        var version = Interlocked.Increment(ref _historyLoadVersion);
        DateOnly? from = DateOnly.TryParseExact(HistoryFromDate, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsedFrom)
            ? parsedFrom : null;
        DateOnly? to = DateOnly.TryParseExact(HistoryToDate, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsedTo)
            ? parsedTo : null;

        if (!string.IsNullOrWhiteSpace(HistoryFromDate) && from is null)
        {
            HistoryStatus = "Start date is invalid. Use YYYY-MM-DD.";
            return;
        }
        if (!string.IsNullOrWhiteSpace(HistoryToDate) && to is null)
        {
            HistoryStatus = "End date is invalid. Use YYYY-MM-DD.";
            return;
        }
        if (from is not null && to is not null && from > to)
        {
            HistoryStatus = "Start date must not be after end date.";
            return;
        }

        try
        {
            var page = await _userMusicDataService.GetHistoryPageAsync(
                HistoryPageIndex, HistoryPageSize, HistorySearchText, from, to);
            if (version != Volatile.Read(ref _historyLoadVersion)) return;

            HistoryPageIndex = page.PageIndex;
            FilteredListeningHistory.Clear();
            foreach (var entry in page.Entries) FilteredListeningHistory.Add(entry);

            HistorySummary = $"{page.TotalCount:N0} plays  ·  {page.UniqueTrackCount:N0} unique tracks  ·  {FormatListeningTime(TimeSpan.FromMilliseconds(page.TotalListenedMilliseconds))} listened";
            CanGoToPreviousHistoryPage = page.PageIndex > 0;
            CanGoToNextHistoryPage = page.PageIndex + 1 < page.PageCount;
            HistoryPageStatus = page.PageCount == 0
                ? "No pages"
                : $"Page {page.PageIndex + 1} of {page.PageCount} · {page.TotalCount:N0} plays";
            HistoryStatus = page.TotalCount == 0
                ? "No listening sessions match these filters."
                : "History is filtered and paginated directly in the local database.";
        }
        catch (Exception exception)
        {
            if (version == Volatile.Read(ref _historyLoadVersion))
                HistoryStatus = $"Could not load history: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task PreviousHistoryPageAsync()
    {
        if (!CanGoToPreviousHistoryPage) return;
        HistoryPageIndex--;
        await LoadHistoryPageAsync();
    }

    [RelayCommand]
    private async Task NextHistoryPageAsync()
    {
        if (!CanGoToNextHistoryPage) return;
        HistoryPageIndex++;
        await LoadHistoryPageAsync();
    }

    private static string FormatListeningTime(TimeSpan duration)
    {
        if (duration.TotalDays >= 1) return $"{(int)duration.TotalDays}d {duration.Hours}h";
        if (duration.TotalHours >= 1) return $"{(int)duration.TotalHours}h {duration.Minutes}m";
        return $"{Math.Max(0, (int)duration.TotalMinutes)}m";
    }

    [RelayCommand]
    private void ClearHistoryFilters()
    {
        HistoryFromDate = string.Empty;
        HistoryToDate = string.Empty;
        HistorySearchText = string.Empty;
        HistoryPageIndex = 0;
        _ = LoadHistoryPageAsync();
    }

    [RelayCommand]
    private async Task PlayHistoryEntryAsync(ListeningHistoryEntry? entry)
    {
        if (entry?.Track is null) return;
        try
        {
            await _playbackController.PlayAsync(entry.Track);
            IsPlaying = true;
        }
        catch (Exception exception)
        {
            HistoryStatus = $"Could not play this track: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshHistoryAsync()
    {
        await LoadUserMusicDataAsync();
    }

    public bool IsFavorite(Guid trackId) => _favoriteTrackIds.Contains(trackId);

    [RelayCommand]
    private async Task ToggleFavoriteAsync(Track? track)
    {
        if (track is null) return;
        try
        {
            var makeFavorite = !_favoriteTrackIds.Contains(track.Id);
            await _userMusicDataService.SetFavoriteAsync(track.Id, makeFavorite);
            if (makeFavorite)
            {
                _favoriteTrackIds.Add(track.Id);
                FavoriteTracks.Insert(0, track);
            }
            else
            {
                _favoriteTrackIds.Remove(track.Id);
                var existing = FavoriteTracks.FirstOrDefault(item => item.Id == track.Id);
                if (existing is not null) FavoriteTracks.Remove(existing);
            }
        }
        catch (Exception exception)
        {
            LibraryStatus = $"Could not update favorite: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshListeningHistoryAsync() => await LoadUserMusicDataAsync();


    [RelayCommand]
    private async Task RefreshAudioOutputDevicesAsync()
    {
        if (IsRefreshingAudioDevices) return;
        IsRefreshingAudioDevices = true;
        try
        {
            var devices = _playbackController.GetAudioOutputDevices();
            AudioOutputDevices.Clear();
            AudioOutputDevices.Add(SystemDefaultAudioOutput);
            foreach (var device in devices)
                AudioOutputDevices.Add(device);

            var selectedId = _playbackController.SelectedAudioOutputDeviceId;
            _suppressAudioOutputSelectionChange = true;
            SelectedAudioOutputDevice = AudioOutputDevices.FirstOrDefault(item =>
                string.Equals(item.Id, selectedId ?? string.Empty, StringComparison.Ordinal)) ?? SystemDefaultAudioOutput;
            _suppressAudioOutputSelectionChange = false;

            AudioOutputStatus = devices.Count == 0
                ? "The audio backend did not expose a device list. System default output remains available."
                : $"{devices.Count} audio output device(s) available.";
        }
        catch (Exception exception)
        {
            IsRefreshingAudioDevices = false;
            AudioOutputStatus = $"Could not enumerate audio outputs: {exception.Message}";
        }
        finally
        {
            IsRefreshingAudioDevices = false;
        }
    }

    partial void OnSelectedAudioOutputDeviceChanged(AudioOutputDeviceInfo? value)
    {
        if (_suppressAudioOutputSelectionChange || value is null)
            return;
        _ = ApplyAudioOutputDeviceAsync(value);
    }

    private async Task ApplyAudioOutputDeviceAsync(AudioOutputDeviceInfo device)
    {
        try
        {
            var selectedId = string.IsNullOrWhiteSpace(device.Id) ? null : device.Id;
            var applied = await _playbackController.SetAudioOutputDeviceAsync(selectedId);
            AudioOutputStatus = applied
                ? (selectedId is null ? "Using the system default audio output." : $"Audio output: {device.Name}")
                : "That audio device is no longer available. Refresh the device list and try again.";
        }
        catch (Exception exception)
        {
            AudioOutputStatus = $"Could not change audio output: {exception.Message}";
            await RefreshAudioOutputDevicesAsync();
        }
    }

    private void OnAudioOutputDeviceChanged() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var id = _playbackController.SelectedAudioOutputDeviceId;
            IsRefreshingAudioDevices = true;
            SelectedAudioOutputDevice = AudioOutputDevices.FirstOrDefault(item =>
                string.Equals(item.Id, id ?? string.Empty, StringComparison.Ordinal)) ?? SystemDefaultAudioOutput;
            IsRefreshingAudioDevices = false;
        });

    private void OnAudioOutputRecovered(string message) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            IsRefreshingAudioDevices = true;
            SelectedAudioOutputDevice = SystemDefaultAudioOutput;
            IsRefreshingAudioDevices = false;
            AudioOutputStatus = message;
        });

    [RelayCommand]
    private async Task CreateDatabaseBackupAsync()
    {
        if (IsCreatingBackup) return;
        IsCreatingBackup = true;
        BackupStatus = "Creating a consistent database backup…";
        try
        {
            var path = await _databaseBackupService.CreateBackupAsync();
            BackupStatus = $"Backup created and verified: {path}";
        }
        catch (Exception exception)
        {
            BackupStatus = $"Backup failed: {exception.Message}";
        }
        finally
        {
            IsCreatingBackup = false;
        }
    }

    public async Task RestoreDatabaseBackupAsync(string backupPath)
    {
        if (IsRestoringBackup) return;
        if (!IsRestoreConfirmed)
        {
            BackupStatus = "Confirm that you understand the current local database will be replaced.";
            return;
        }

        IsRestoringBackup = true;
        BackupStatus = "Stopping playback and validating the selected backup…";
        try
        {
            await _playbackController.StopAsync();
            var safetyBackupPath = await _databaseBackupService.RestoreBackupAsync(backupPath);
            await LoadLibraryAsync();
            await LoadLibraryFoldersAsync();
            await LoadPlaylistsAsync();
            await LoadUserMusicDataAsync();
            await LoadStatisticsAsync();
            await RestorePlayerStateAsync();
            RefreshQueue();
            IsRestoreConfirmed = false;
            BackupStatus = $"Database restored. Previous data was saved to: {safetyBackupPath}";
        }
        catch (Exception exception)
        {
            BackupStatus = $"Restore failed: {exception.Message}";
        }
        finally
        {
            IsRestoringBackup = false;
        }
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
            LibraryStatus = $"Found {result.Discovered} tracks · {result.Added} added · {result.Updated} updated · {result.Moved} moved files matched · {result.Relinked} references restored · {result.Removed} removed · {result.Failed} skipped" + (result.IsComplete ? string.Empty : " · Sync incomplete; stale tracks preserved");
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
    private async Task CreatePlaylistAsync()
    {
        try
        {
            var playlist = await _playlistService.CreatePlaylistAsync(NewPlaylistName);
            NewPlaylistName = string.Empty;
            await LoadPlaylistsAsync();
            await SelectPlaylistAsync(playlist.Id);
            PlaylistStatus = $"Created playlist: {playlist.Name}";
        }
        catch (Exception exception)
        {
            PlaylistStatus = $"Could not create playlist: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task SelectPlaylistAsync(Guid playlistId)
    {
        try
        {
            var playlist = await _playlistService.GetPlaylistAsync(playlistId);
            SelectedPlaylist = playlist;
            SelectedPlaylistTracks.Clear();
            if (playlist is not null)
                foreach (var entry in playlist.Entries.OrderBy(entry => entry.Position))
                    SelectedPlaylistTracks.Add(entry.DisplayTrack);
            PlaylistStatus = playlist is null
                ? "Playlist not found."
                : $"{playlist.Name} · {SelectedPlaylistTracks.Count} tracks";
        }
        catch (Exception exception)
        {
            PlaylistStatus = $"Could not load playlist: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RenameSelectedPlaylistAsync()
    {
        if (SelectedPlaylist is null || string.IsNullOrWhiteSpace(NewPlaylistName)) return;
        try
        {
            await _playlistService.RenamePlaylistAsync(SelectedPlaylist.Id, NewPlaylistName);
            NewPlaylistName = string.Empty;
            await SelectPlaylistAsync(SelectedPlaylist.Id);
            await LoadPlaylistsAsync();
            PlaylistStatus = "Playlist renamed.";
        }
        catch (Exception exception) { PlaylistStatus = $"Could not rename playlist: {exception.Message}"; }
    }

    [RelayCommand]
    private async Task MovePlaylistTrackUpAsync(Track? track) => await MovePlaylistTrackAsync(track, -1);

    [RelayCommand]
    private async Task MovePlaylistTrackDownAsync(Track? track) => await MovePlaylistTrackAsync(track, 1);

    private async Task MovePlaylistTrackAsync(Track? track, int offset)
    {
        if (SelectedPlaylist is null || track is null) return;
        var index = SelectedPlaylistTracks.ToList().FindIndex(item => item.Id == track.Id);
        var newPosition = index + offset;
        if (index < 0 || newPosition < 0 || newPosition >= SelectedPlaylistTracks.Count) return;
        await _playlistService.MoveTrackAsync(SelectedPlaylist.Id, track.Id, newPosition);
        await SelectPlaylistAsync(SelectedPlaylist.Id);
    }
    [RelayCommand]
    private async Task AddPageToPlaylistAsync()
    {
        if (SelectedPlaylist is null || Tracks.Count == 0) return;
        try
        {
            var added = await _playlistService.AddTracksAsync(SelectedPlaylist.Id, Tracks.Select(track => track.Id));
            await SelectPlaylistAsync(SelectedPlaylist.Id);
            await LoadPlaylistsAsync();
            PlaylistStatus = $"Added {added} tracks to {SelectedPlaylist.Name}.";
        }
        catch (Exception exception)
        {
            PlaylistStatus = $"Could not add tracks: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RemovePlaylistTrackAsync(Track? track)
    {
        if (SelectedPlaylist is null || track is null) return;
        await _playlistService.RemoveTrackAsync(SelectedPlaylist.Id, track.Id);
        await SelectPlaylistAsync(SelectedPlaylist.Id);
        await LoadPlaylistsAsync();
    }

    [RelayCommand]
    private async Task DeletePlaylistAsync(Playlist? playlist)
    {
        if (playlist is null) return;
        await _playlistService.DeletePlaylistAsync(playlist.Id);
        if (SelectedPlaylist?.Id == playlist.Id)
        {
            SelectedPlaylist = null;
            SelectedPlaylistTracks.Clear();
        }
        await LoadPlaylistsAsync();
        PlaylistStatus = $"Deleted playlist: {playlist.Name}";
    }

    [RelayCommand]
    private async Task PlaySelectedPlaylistAsync()
    {
        var playableTracks = SelectedPlaylistTracks.Where(track => !string.IsNullOrWhiteSpace(track.FilePath) && File.Exists(track.FilePath)).ToList();
        if (playableTracks.Count == 0)
        {
            PlaylistStatus = "None of the playlist tracks are currently available in the library.";
            return;
        }
        await _playbackController.PlayQueueAsync(playableTracks);
        IsPlaying = true;
        if (playableTracks.Count != SelectedPlaylistTracks.Count)
            PlaylistStatus = $"Queued {playableTracks.Count} available tracks; {SelectedPlaylistTracks.Count - playableTracks.Count} are unavailable.";
    }

    [RelayCommand]
    private async Task AddToQueueAsync(Track? track)
    {
        if (track is null) return;
        if (string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
        {
            PlaylistStatus = "This track is no longer available at its original file location.";
            return;
        }
        await _playbackController.EnqueueAsync(track);
        IsPlaying = CurrentTrack is not null;
        PlaylistStatus = $"Added to queue: {track.Title}";
    }

    [RelayCommand]
    private void ToggleShuffle()
    {
        IsShuffleEnabled = !IsShuffleEnabled;
        _playbackController.SetShuffle(IsShuffleEnabled);
    }

    [RelayCommand]
    private void CycleRepeatMode()
    {
        RepeatMode = RepeatMode switch
        {
            PlaybackRepeatMode.Off => PlaybackRepeatMode.All,
            PlaybackRepeatMode.All => PlaybackRepeatMode.One,
            _ => PlaybackRepeatMode.Off
        };
        _playbackController.SetRepeatMode(RepeatMode);
    }

    [RelayCommand]
    private void MoveQueueTrackUp(QueueTrackItem? item) => MoveQueueTrack(item, -1);

    [RelayCommand]
    private void MoveQueueTrackDown(QueueTrackItem? item) => MoveQueueTrack(item, 1);

    private void MoveQueueTrack(QueueTrackItem? item, int offset)
    {
        if (item is null) return;
        _playbackController.MoveQueueItem(item.Index, item.Index + offset);
    }
    [RelayCommand]
    private async Task RemoveQueueTrackAsync(QueueTrackItem? item)
    {
        if (item is not null) await _playbackController.RemoveFromQueueAsync(item.Index);
    }

    [RelayCommand]
    private async Task ClearQueueAsync() => await _playbackController.ClearQueueAsync();

    private async Task LoadPlaylistsAsync()
    {
        var playlists = await _playlistService.GetPlaylistsAsync();
        Playlists.Clear();
        foreach (var playlist in playlists) Playlists.Add(playlist);
    }

    private void OnQueueChanged() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(RefreshQueue);

    private void RefreshQueue()
    {
        QueueTracks.Clear();
        for (var index = 0; index < _playbackController.Queue.Tracks.Count; index++)
            QueueTracks.Add(new QueueTrackItem(index, _playbackController.Queue.Tracks[index], index == _playbackController.Queue.CurrentIndex));
    }

    [RelayCommand]
    private async Task PlayTrackAsync(Track? track)
    {
        if (track is null)
            return;
        if (string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
        {
            LibraryStatus = "This track is no longer available at its original file location.";
            return;
        }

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
        if (IsExclusiveAudioOutput)
        {
            VolumePercent = 100;
            return;
        }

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

    partial void OnCurrentTrackChanged(Track? value) => UpdateDiscordPresence();
    partial void OnIsPlayingChanged(bool value) => UpdateDiscordPresence();
    partial void OnIsDiscordRpcEnabledChanged(bool value)
    {
        _discordPresenceService.SetEnabled(value);
        UpdateDiscordPresence();
    }

    partial void OnSelectedLanguageChanged(string value) =>
        LocalizationService.Instance.SetLanguage(value);

    partial void OnUseWasapiExclusiveOutputChanged(bool value)
    {
        _audioOutputPreferences.SetUseWasapiExclusive(value);
        AudioOutputRestartRequired = value != IsExclusiveAudioOutput;
    }

    private void OnPlaybackTimingChanged() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(RefreshPlaybackTiming);

    private void RefreshPlaybackTiming()
    {
        var position = CurrentTrack is null ? TimeSpan.Zero : _playbackController.Position;
        var duration = CurrentTrack is null ? TimeSpan.Zero : _playbackController.Duration;
        if (CurrentTrack is null) IsSeeking = false;
        PlaybackDurationSeconds = Math.Max(0, duration.TotalSeconds);
        if (!IsSeeking)
            PlaybackPositionSeconds = Math.Clamp(position.TotalSeconds, 0, Math.Max(0, duration.TotalSeconds));
        PlaybackPositionLabel = FormatPlaybackTime(position);
        PlaybackDurationLabel = FormatPlaybackTime(duration);
        IsPlaybackSeekEnabled = CurrentTrack is not null && duration > TimeSpan.Zero;
    }

    private static string FormatPlaybackTime(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        return value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");
    }

    public async Task SeekToAsync(double seconds)
    {
        if (CurrentTrack is null) return;
        var duration = _playbackController.Duration;
        var maximum = duration > TimeSpan.Zero ? duration.TotalSeconds : Math.Max(0, seconds);
        var target = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, maximum));
        await _playbackController.SeekAsync(target);
        IsSeeking = false;
        RefreshPlaybackTiming();
        UpdateDiscordPresence();
    }

    private void UpdateDiscordPresence() => _discordPresenceService.Update(
        CurrentTrack, IsPlaying, _playbackController.Position, _playbackController.Duration);

    private void OnPlaybackCurrentTrackChanged(Track? track) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            CurrentTrack = track;
            if (track is null)
                IsPlaying = false;
            RefreshPlaybackTiming();
        });

    private void OnPlaybackError(string message) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => LibraryStatus = $"Playback error: {message}");
}
