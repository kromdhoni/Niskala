using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

const int size = 256;
const string outputDir = "tools/Niskala.IconGen/output";

Directory.CreateDirectory(outputDir);

using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
using var g = Graphics.FromImage(bitmap);
g.SmoothingMode = SmoothingMode.AntiAlias;
g.Clear(Color.Transparent);

// Background: rounded square with dark gradient (matches app theme).
var bgRect = new Rectangle(8, 8, size - 16, size - 16);
using var path = RoundedRect(bgRect, 48);
using var gradient = new LinearGradientBrush(
    bgRect,
    Color.FromArgb(255, 18, 22, 30),
    Color.FromArgb(255, 32, 40, 54),
    LinearGradientMode.ForwardDiagonal);
g.FillPath(gradient, path);

// Border.
using var border = new Pen(Color.FromArgb(255, 90, 110, 140), 3f);
g.DrawPath(border, path);

// Shield silhouette (subtle, privacy/protection motif).
var shield = new GraphicsPath();
shield.AddLine(128f, 54f, 190f, 78f);
shield.AddLine(190f, 140f, 128f, 202f);
shield.AddLine(66f, 140f, 66f, 78f);
shield.CloseFigure();
using var shieldBrush = new SolidBrush(Color.FromArgb(40, 120, 160, 220));
g.FillPath(shieldBrush, shield);
using var shieldPen = new Pen(Color.FromArgb(180, 120, 160, 220), 2f);
g.DrawPath(shieldPen, shield);

// Letter "N" in the center.
using var font = new Font("Segoe UI", 116f, FontStyle.Bold, GraphicsUnit.Pixel);
using var textBrush = new SolidBrush(Color.FromArgb(255, 235, 242, 255));
var text = "N";
var textSize = g.MeasureString(text, font);
g.DrawString(text, font, textBrush,
    (size - textSize.Width) / 2f,
    (size - textSize.Height) / 2f - 6f);

// Save PNG.
var pngPath = Path.Combine(outputDir, "Niskala.png");
bitmap.Save(pngPath, ImageFormat.Png);

// Save ICO (multi-size by resampling).
var icoPath = Path.Combine(outputDir, "Niskala.ico");
SaveIco(bitmap, icoPath, new[] { 16, 32, 48, 64, 128, 256 });

Console.WriteLine($"Logo dibuat:");
Console.WriteLine($"  {pngPath}");
Console.WriteLine($"  {icoPath}");

static GraphicsPath RoundedRect(Rectangle bounds, int radius)
{
    var path = new GraphicsPath();
    var r = radius;
    var d = r * 2;
    path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
    path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
    path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
    path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
    path.CloseFigure();
    return path;
}

static void SaveIco(Bitmap source, string path, int[] sizes)
{
    using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
    using var bw = new BinaryWriter(fs);

    // ICONDIR
    bw.Write((ushort)0);            // reserved
    bw.Write((ushort)1);            // type: icon
    bw.Write((ushort)sizes.Length); // count

    var images = new List<byte[]>();
    foreach (var s in sizes)
    {
        using var resized = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using var rg = Graphics.FromImage(resized);
        rg.SmoothingMode = SmoothingMode.AntiAlias;
        rg.DrawImage(source, new Rectangle(0, 0, s, s));

        using var ms = new MemoryStream();
        resized.Save(ms, ImageFormat.Png);
        images.Add(ms.ToArray());
    }

    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        var s = sizes[i];
        var data = images[i];
        bw.Write((byte)(s == 256 ? 0 : s)); // width
        bw.Write((byte)(s == 256 ? 0 : s)); // height
        bw.Write((byte)0);                  // colors
        bw.Write((byte)0);                  // reserved
        bw.Write((ushort)1);                // planes
        bw.Write((ushort)32);               // bpp
        bw.Write(data.Length);
        bw.Write(offset);
        offset += data.Length;
    }

    foreach (var data in images)
    {
        bw.Write(data);
    }
}
