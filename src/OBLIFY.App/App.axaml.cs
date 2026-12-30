using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using OBLIFY.App.ViewModels;
using OBLIFY.App.Views;

namespace OBLIFY.App;
public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = Program.Services.GetRequiredService<MainWindowViewModel>() };
            desktop.Exit += (_, _) =>
            {
                var viewModel = (MainWindowViewModel)desktop.MainWindow!.DataContext!;
                viewModel.SavePlayerStateAsync().GetAwaiter().GetResult();
                Program.Shutdown();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
