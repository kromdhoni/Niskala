namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Satu baris aktivitas terbaru di dashboard. <see cref="Kind"/> memilih
/// ikon dan warna tile: "foto", "video", atau "dokumen".
/// </summary>
public sealed class ActivityItemViewModel
{
    public ActivityItemViewModel(string kind, string title, string timeLabel, string sizeDisplay)
    {
        Kind = kind;
        Title = title;
        TimeLabel = timeLabel;
        SizeDisplay = sizeDisplay;
    }

    public string Kind { get; }

    public string Title { get; }

    public string TimeLabel { get; }

    public string SizeDisplay { get; }
}
