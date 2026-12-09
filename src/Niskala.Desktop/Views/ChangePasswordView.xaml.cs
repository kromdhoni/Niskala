using System.Windows;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar ganti password vault.
/// </summary>
public partial class ChangePasswordView : Window
{
    private readonly ViewModels.ChangePasswordViewModel _viewModel;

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
}
