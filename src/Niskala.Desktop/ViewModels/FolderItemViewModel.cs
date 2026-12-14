using CommunityToolkit.Mvvm.ComponentModel;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Satu baris di rel folder Media: folder pengguna, atau entri tetap
/// "Semua" / "Tanpa folder". Folder bisa disembunyikan tanpa dihapus.
/// </summary>
public sealed partial class FolderItemViewModel : ObservableObject
{
    public const string AllId = "__all";
    public const string NoneId = "__none";

    public FolderItemViewModel(string id, string name, string kind, int count, bool isHidden = false)
    {
        Id = id;
        Name = name;
        Kind = kind;
        _count = count;
        _isHidden = isHidden;
    }

    public static FolderItemViewModel All(string kindLabel, int count)
        => new(AllId, $"Semua {kindLabel}", string.Empty, count);

    public static FolderItemViewModel Remaining(string kindLabel, int count)
        => new(NoneId, "Tanpa folder", string.Empty, count);

    public string Id { get; }

    public string Name { get; }

    /// <summary>Kategori induk folder ("Foto" / "Video"); kosong untuk entri tetap.</summary>
    public string Kind { get; }

    public bool IsSystemEntry => Id is AllId or NoneId;

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private bool _isHidden;

    public string CountDisplay => Count.ToString();

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(CountDisplay));
}
