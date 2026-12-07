using System.IO;
using System.Windows;

namespace Niskala.Desktop.Views;

public partial class VaultPickerWindow : Window
{
    private readonly IReadOnlyList<string> _paths;

    public VaultPickerWindow(IReadOnlyList<string> headerPaths)
    {
        InitializeComponent();
        _paths = headerPaths;
        VaultList.ItemsSource = headerPaths
            .Select(p => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(p) ?? p)) ?? p)
            .ToList();
        VaultList.SelectedIndex = 0;

        PickButton.Click += (_, _) => CloseWithChoice();
        CancelButton.Click += (_, _) => DialogResult = false;
        VaultList.MouseDoubleClick += (_, _) => CloseWithChoice();
    }

    public string? SelectedHeaderPath { get; private set; }

    private void CloseWithChoice()
    {
        var index = VaultList.SelectedIndex;
        if (index < 0)
        {
            return;
        }

        SelectedHeaderPath = _paths[index];
        DialogResult = true;
    }
}
