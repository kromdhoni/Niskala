using System.Windows;
using System.Windows.Controls;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

public partial class CreateVaultWindow : Window
{
    private readonly CreateVaultViewModel _viewModel;

    public CreateVaultWindow(CreateVaultViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        GenerateButton.Click += OnGenerateClick;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.Created += (_, _) => CloseWithSuccess();
        _viewModel.Cancelled += (_, _) => Close();
    }

    private void OnGenerateClick(object sender, RoutedEventArgs args)
    {
        // Two password boxes: copy into the VM only when they match so the VM
        // never sees a mismatched pair.
        if (!string.Equals(PasswordBox.Password, ConfirmBox.Password, StringComparison.Ordinal))
        {
            PasswordError.Text = Properties.Strings.PasswordMismatch;
            PasswordError.Visibility = Visibility.Visible;
            return;
        }

        PasswordError.Visibility = Visibility.Collapsed;
        _viewModel.Password = PasswordBox.Password;
        _viewModel.ConfirmPassword = PasswordBox.Password;
        (_viewModel.GenerateCommand as System.Windows.Input.ICommand)?.Execute(null);

        // The plaintext password must not linger in the control state.
        PasswordBox.Clear();
        ConfirmBox.Clear();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CreateVaultViewModel.RecoveryStage) && _viewModel.RecoveryStage)
        {
            // Returning to stage 1 later must show empty boxes again.
            PasswordBox.Clear();
            ConfirmBox.Clear();
        }
    }

    private void CloseWithSuccess() => DialogResult = true;
}
