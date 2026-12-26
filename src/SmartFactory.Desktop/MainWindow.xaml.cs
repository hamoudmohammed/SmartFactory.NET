using System.Windows;
using SmartFactory.Desktop.ViewModels;

namespace SmartFactory.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private async void OnSignInClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            await vm.SignInAsync(LoginPasswordBox.Password);
        }
    }
}
