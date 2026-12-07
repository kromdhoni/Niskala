using System.Windows;
using System.Windows.Threading;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;

namespace Niskala.Desktop.Views;

public partial class RecoveryWindow : Window
{
    private readonly RecoveryViewModel _viewModel;
    private readonly DispatcherTimer _timer;

    public RecoveryWindow(RecoveryViewModel viewModel, IClock clock)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.Unlocked += (_, _) => CloseWithSuccess();
        BackButton.Click += (_, _) => Close();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += (_, _) => _viewModel.Tick(clock.UtcNow);
        _timer.Start();
    }

    protected override void OnClosed(EventArgs args)
    {
        _timer.Stop();
        base.OnClosed(args);
    }

    private void CloseWithSuccess() => DialogResult = true;
}
