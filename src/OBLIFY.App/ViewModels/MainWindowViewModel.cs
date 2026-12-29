using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
namespace OBLIFY.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    [ObservableProperty] private string _currentSection = "Home";
    [ObservableProperty] private bool _isRightPanelOpen = true;
    [ObservableProperty] private bool _isSidebarCollapsed;
    [RelayCommand] private void Navigate(string section) { if (!string.IsNullOrWhiteSpace(section)) CurrentSection = section; }
    [RelayCommand] private void ToggleRightPanel() => IsRightPanelOpen = !IsRightPanelOpen;
    [RelayCommand] private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;
}
