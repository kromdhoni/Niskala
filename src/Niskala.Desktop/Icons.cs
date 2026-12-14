using System.Windows.Media;

namespace Niskala.Desktop;

/// <summary>
/// Authored stroke icon set, 24x24 viewport, one consistent 1.7 stroke and
/// round joins/caps. Drawn as geometry (not emoji, not font glyphs) so every
/// surface shares one icon system.
/// </summary>
public static class Icons
{
    public static Geometry Home { get; } = Parse(
        "M4.5 10.5 L12 4.5 L19.5 10.5 V19.5 H14.5 V14.5 H9.5 V19.5 H4.5 Z");

    public static Geometry Image { get; } = Parse(
        "M4.5 5.5 H19.5 V18.5 H4.5 Z M4.5 15.5 L9.5 10.5 L13.5 14.5 L16.5 12 L19.5 14.8 "
        + "M7.4 8 A1.3 1.3 0 1 1 10 8 A1.3 1.3 0 1 1 7.4 8 Z");

    public static Geometry Video { get; } = Parse(
        "M4.5 6.5 H15 V17.5 H4.5 Z M15 10 L19.8 7.2 V16.8 L15 14 Z");

    public static Geometry Play { get; } = Parse("M9 6.5 L18 12 L9 17.5 Z");

    public static Geometry Upload { get; } = Parse(
        "M12 15.5 V4.8 M7.4 9.4 L12 4.8 L16.6 9.4 M5 19.5 H19");

    public static Geometry Download { get; } = Parse(
        "M12 4.8 V15.5 M7.4 10.9 L12 15.5 L16.6 10.9 M5 19.5 H19");

    public static Geometry ShieldCheck { get; } = Parse(
        "M12 2.8 L19.2 5.5 V11.4 C19.2 15.7 16.3 19.3 12 20.8 C7.7 19.3 4.8 15.7 4.8 11.4 V5.5 Z "
        + "M8.7 11.9 L11 14.2 L15.5 9.6");

    public static Geometry Lock { get; } = Parse(
        "M6.5 10.5 H17.5 V20 H6.5 Z M8.8 10.5 V7.8 A3.2 3.2 0 0 1 15.2 7.8 V10.5 M12 14 V16.5");

    public static Geometry Trash { get; } = Parse(
        "M5 7.2 H19 M9.5 7.2 V5.4 H14.5 V7.2 M7.3 7.2 L8.1 19.6 H15.9 L16.7 7.2 "
        + "M10.4 10.6 V16.4 M13.6 10.6 V16.4");

    public static Geometry Gear { get; } = Parse(
        "M5.4 12 A6.6 6.6 0 1 1 18.6 12 A6.6 6.6 0 1 1 5.4 12 Z "
        + "M9 12 A3 3 0 1 1 15 12 A3 3 0 1 1 9 12 Z "
        + "M19 12 H21.2 M12 19 V21.2 M2.8 12 H5 M12 2.8 V5 "
        + "M16.95 16.95 L18.5 18.5 M7.05 16.95 L5.5 18.5 M7.05 7.05 L5.5 5.5 M16.95 7.05 L18.5 5.5");

    public static Geometry Grid { get; } = Parse(
        "M4.5 4.5 H10.4 V10.4 H4.5 Z M13.6 4.5 H19.5 V10.4 H13.6 Z "
        + "M4.5 13.6 H10.4 V19.5 H4.5 Z M13.6 13.6 H19.5 V19.5 H13.6 Z");

    public static Geometry Database { get; } = Parse(
        "M12 3.5 C16 3.5 19.2 5.2 19.2 7.3 C19.2 9.4 16 11.1 12 11.1 C8 11.1 4.8 9.4 4.8 7.3 C4.8 5.2 8 3.5 12 3.5 Z "
        + "M4.8 7.3 V12.9 M19.2 7.3 V12.9 M4.8 12.9 C4.8 15 8 16.7 12 16.7 C16 16.7 19.2 15 19.2 12.9 "
        + "M4.8 16.7 C4.8 18.8 8 20.5 12 20.5 C16 20.5 19.2 18.8 19.2 16.7");

    public static Geometry Folder { get; } = Parse(
        "M4.5 6.5 H10 L11.8 8.8 H19.5 V18.5 H4.5 Z");

    public static Geometry FolderPlus { get; } = Parse(
        "M4.5 6.5 H10 L11.8 8.8 H19.5 V18.5 H4.5 Z M12 14.6 H16 M14 12.6 V16.6");

    public static Geometry Eye { get; } = Parse(
        "M2.8 12 C5.3 8.2 8.5 6.4 12 6.4 C15.5 6.4 18.7 8.2 21.2 12 "
        + "C18.7 15.8 15.5 17.6 12 17.6 C8.5 17.6 5.3 15.8 2.8 12 Z "
        + "M9.4 12 A2.6 2.6 0 1 1 14.6 12 A2.6 2.6 0 1 1 9.4 12 Z");

    public static Geometry EyeOff { get; } = Parse(
        "M3.4 9.4 C5.7 7.2 8.7 6.4 12 6.4 C15.5 6.4 18.7 8.2 21.2 12 "
        + "C20.1 13.7 18.8 15.1 17.3 16.1 "
        + "M6 8.1 C4.9 8.9 3.7 10.2 2.8 12 C5.3 15.8 8.5 17.6 12 17.6 "
        + "C13.4 17.6 14.8 17.2 16.1 16.5 M4 4 L20 20");

    public static Geometry ArrowLeft { get; } = Parse("M19.5 12 H5 M10.5 6.5 L5 12 L10.5 17.5");

    public static Geometry Music { get; } = Parse(
        "M9.5 17.5 V6.5 L18.5 4.7 V15.7 M9.5 9.5 L18.5 7.7 "
        + "M5.1 17.9 A2.1 2.1 0 1 1 9.3 17.9 A2.1 2.1 0 1 1 5.1 17.9 Z "
        + "M14.1 16.1 A2.1 2.1 0 1 1 18.3 16.1 A2.1 2.1 0 1 1 14.1 16.1 Z");

    public static Geometry Bell { get; } = Parse(
        "M12 3.3 C15.1 3.3 17.3 5.7 17.3 8.9 V12.7 L18.9 15.7 H5.1 L6.7 12.7 V8.9 C6.7 5.7 8.9 3.3 12 3.3 Z "
        + "M9.7 18.3 A2.3 2.3 0 0 0 14.3 18.3");

    public static Geometry Sun { get; } = Parse(
        "M7.4 12 A4.6 4.6 0 1 1 16.6 12 A4.6 4.6 0 1 1 7.4 12 Z "
        + "M12 2.2 V4.8 M12 19.2 V21.8 M2.2 12 H4.8 M19.2 12 H21.8 "
        + "M5.1 5.1 L6.9 6.9 M17.1 17.1 L18.9 18.9 M18.9 5.1 L17.1 6.9 M6.9 17.1 L5.1 18.9");

    public static Geometry Clock { get; } = Parse(
        "M3.4 12 A8.6 8.6 0 1 1 20.6 12 A8.6 8.6 0 1 1 3.4 12 Z M12 7 V12 L15.3 14");

    public static Geometry Bolt { get; } = Parse("M13.2 2.8 L5.6 13.2 H11 L10.2 21.2 L18.6 10.4 H12.6 Z");

    public static Geometry ArrowRight { get; } = Parse("M4.5 12 H19 M13.5 6.5 L19 12 L13.5 17.5");

    public static Geometry ChevronRight { get; } = Parse("M9.5 5.8 L15.7 12 L9.5 18.2");

    public static Geometry ChevronDown { get; } = Parse("M5.8 9.5 L12 15.7 L18.2 9.5");

    public static Geometry Person { get; } = Parse(
        "M8.4 8.2 A3.6 3.6 0 1 1 15.6 8.2 A3.6 3.6 0 1 1 8.4 8.2 Z "
        + "M4.8 20 C4.8 16.2 8 14.2 12 14.2 C16 14.2 19.2 16.2 19.2 20");

    public static Geometry Search { get; } = Parse(
        "M4.4 10.8 A6.4 6.4 0 1 1 17.2 10.8 A6.4 6.4 0 1 1 4.4 10.8 Z M15.6 15.6 L20.6 20.6");

    private static Geometry Parse(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
