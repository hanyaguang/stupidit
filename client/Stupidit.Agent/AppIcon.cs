using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Stupidit.Agent;

public static class AppIcon
{
    const string ResourceName = "Stupidit.Agent.apple-touch-icon.png";
    static readonly int[] Sizes = [16, 20, 24, 32, 48, 64, 256];
    static readonly Bitmap Source = Load();

    public static Icon Create()
    {
        return new Icon(new MemoryStream(BuildIco()));
    }

    static byte[] BuildIco()
    {
        var images = Sizes.Select(size =>
        {
            using var bitmap = Render(size);
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return (size, png: stream.ToArray());
        }).ToArray();

        using var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)images.Length);
            var offset = 6 + 16 * images.Length;
            foreach (var (size, png) in images)
            {
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(png.Length);
                writer.Write(offset);
                offset += png.Length;
            }
            foreach (var (_, png) in images)
                writer.Write(png);
        }
        return output.ToArray();
    }

    static Bitmap Render(int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.SmoothingMode = SmoothingMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.DrawImage(Source, new Rectangle(0, 0, size, size));
        return bitmap;
    }

    static Bitmap Load()
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("没有找到 apple-touch-icon.png");
        using var loaded = new Bitmap(stream);
        var bitmap = new Bitmap(loaded.Width, loaded.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.DrawImage(loaded, 0, 0, loaded.Width, loaded.Height);
        return bitmap;
    }
}
