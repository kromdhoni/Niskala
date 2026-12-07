using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;

namespace Niskala.Desktop.Views;

public partial class UnlockWindow : Window
{
    private readonly UnlockViewModel _viewModel;
    private readonly IClock _clock;
    private readonly Func<RecoveryWindow> _recoveryWindowFactory;
    private readonly DispatcherTimer _timer;

    public UnlockWindow(UnlockViewModel viewModel, IClock clock, Func<RecoveryWindow> recoveryWindowFactory)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _clock = clock;
        _recoveryWindowFactory = recoveryWindowFactory;
        DataContext = _viewModel;

        UnlockButton.Click += OnUnlockClick;
        RecoveryLinkButton.Click += OnRecoveryClick;
        _viewModel.Unlocked += (_, _) => CloseWithSuccess();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += (_, _) => _viewModel.Tick(_clock.UtcNow);
        _timer.Start();
    }

    private void OnUnlockClick(object sender, RoutedEventArgs args)
    {
        _viewModel.Password = PasswordBox.Password;
        (_viewModel.UnlockCommand as ICommand)?.Execute(null);
        PasswordBox.Clear();
    }

    private void OnPasswordKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
        {
            OnUnlockClick(sender, args);
        }
    }

    private void OnRecoveryClick(object sender, RoutedEventArgs args)
    {
        var recovery = _recoveryWindowFactory();
        var result = recovery.ShowDialog();
        if (result == true)
        {
            CloseWithSuccess();
        }
    }

    protected override void OnClosed(EventArgs args)
    {
        _timer.Stop();
        base.OnClosed(args);
    }

    private void CloseWithSuccess() => DialogResult = true;
}
