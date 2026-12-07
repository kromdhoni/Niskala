using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;

namespace Niskala.Desktop.Views;

/// <summary>
/// Main unlocked shell. Drives the idle lock with a one-second timer (well within
/// the 15-second execution requirement) and resets it on any user input.
/// </summary>
public partial class ShellWindow : Window
{
    private readonly ShellViewModel _viewModel;
    private readonly IClock _clock;
    private readonly DispatcherTimer _timer;

    public ShellWindow(ShellViewModel viewModel, IClock clock)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _clock = clock;
        DataContext = _viewModel;

        _viewModel.Locked += (_, _) => CloseWithLock();

        _viewModel.TouchActivity(_clock.UtcNow);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += (_, _) => _viewModel.EvaluateIdle(_clock.UtcNow);
        _timer.Start();
    }

    private void OnUserActivity(object sender, MouseEventArgs args)
        => _viewModel.TouchActivity(_clock.UtcNow);

    private void OnUserActivityKey(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.L
            && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            (_viewModel.LockCommand as ICommand)?.Execute(null);
            return;
        }

        _viewModel.TouchActivity(_clock.UtcNow);
    }

    private void CloseWithLock() => DialogResult = false;
}
