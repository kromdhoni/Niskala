using Serilog;

namespace Niskala.Desktop.Logging;

/// <summary>
/// Pencatat log tanpa nama file / path / konten — PRD §13 melarang nama file
/// sensitif di log. Objek Exception tidak pernah dicatat: pesan exception (mis.
/// FileNotFoundException) berisi path yang dilarang ada di log. Nama file hanya
/// muncul di pesan status UI (pilihan UX yang sudah disetujui), bukan di log.
/// </summary>
internal static class SafeLog
{
    public static void LogImportFailure(Exception exception) =>
        Log.Error("Gagal mengimpor {Type}.", exception.GetType().Name);

    public static void LogFailure(string context, Exception exception) =>
        Log.Error("{Context} ({Type}).", context, exception.GetType().Name);

    public static void LogFatalFailure(string context, Exception exception) =>
        Log.Fatal("{Context} ({Type}).", context, exception.GetType().Name);
}
