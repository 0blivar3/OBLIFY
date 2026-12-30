using Avalonia;
using Avalonia.Fonts.Inter;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using OBLIFY.App.ViewModels;
using OBLIFY.App.Services;
using OBLIFY.Core.Interfaces;
using OBLIFY.Core.Playback;
using OBLIFY.Infrastructure.Audio;
using OBLIFY.Infrastructure.Database;
using OBLIFY.Infrastructure.Library;
using OBLIFY.Infrastructure.Updates;
using Serilog;

namespace OBLIFY.App;

internal static class Program
{
    private static IHost? _host;
    public static IServiceProvider Services => _host?.Services ?? throw new InvalidOperationException("Host is not initialized.");

    [STAThread]
    public static void Main(string[] args)
    {
        var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OBLIFY");
        Directory.CreateDirectory(Path.Combine(dataDirectory, "Logs"));
        _host = Host.CreateDefaultBuilder(args)
            .UseSerilog((_, configuration) => configuration.MinimumLevel.Information()
                .WriteTo.File(Path.Combine(dataDirectory, "Logs", "oblify-.log"), rollingInterval: RollingInterval.Day))
            .ConfigureServices(services =>
            {
                services.AddDbContextFactory<OblifyDbContext>(options =>
                    options.UseSqlite($"Data Source={Path.Combine(dataDirectory, "oblify.db")}"));
                services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromMinutes(5) });
                services.AddSingleton<UpdateService>();
                services.AddSingleton<DiscordPresenceService>();
                services.AddSingleton<AudioOutputPreferences>();
                services.AddSingleton<MainWindowViewModel>();
                services.AddSingleton<PlaybackQueue>();
                services.AddSingleton<IAudioEngine, LibVlcAudioEngine>();
                services.AddSingleton<PlaybackController>();
                services.AddSingleton<AudioFileScanner>();
                services.AddSingleton<LibraryService>();
                services.AddSingleton<PlaylistService>();
                services.AddSingleton<UserMusicDataService>();
                services.AddSingleton<WrappedExportService>();
                services.AddSingleton<DatabaseBackupService>();
                services.AddSingleton<OBLIFY.Infrastructure.Library.AudioFileInspector>();
                services.AddSingleton<AudioLibraryAuditService>();
                services.AddSingleton<AudioTagEditor>();
                services.AddSingleton<AudioTagCsvImporter>();
                services.AddHostedService<DatabaseInitializer>();
            }).Build();
        _host.Start();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static void Shutdown()
    {
        if (_host is null) return;
        _host.StopAsync().GetAwaiter().GetResult();
        _host.Dispose();
        Log.CloseAndFlush();
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect().WithInterFont().LogToTrace();
}
