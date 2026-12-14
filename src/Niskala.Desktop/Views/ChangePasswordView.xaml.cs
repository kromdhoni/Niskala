using System.Windows;
using System.Windows.Controls;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar ganti password vault. Dibuka dari Pengaturan › Keamanan.
/// </summary>
public partial class ChangePasswordView : UserControl
{
    private readonly ViewModels.ChangePasswordViewModel _viewModel;

    public event Action<string>? NavigateRequested;

    public ChangePasswordView(ViewModels.ChangePasswordViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        // Sync password boxes ke ViewModel properties
        PasswordBox.PasswordChanged += (_, _) => _viewModel.CurrentPassword = PasswordBox.Password;
        NewPasswordBox.PasswordChanged += (_, _) => _viewModel.NewPassword = NewPasswordBox.Password;
        ConfirmPasswordBox.PasswordChanged += (_, _) => _viewModel.ConfirmPassword = ConfirmPasswordBox.Password;
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Settings");
}
