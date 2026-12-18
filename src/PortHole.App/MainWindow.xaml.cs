using System.ComponentModel;
using System.Windows;
using PortHole.App.ViewModels;

namespace PortHole.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        // Auto-close tunnel and room on app exit
        _viewModel.Dispose();
    }
}
