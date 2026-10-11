using System.Reflection;

namespace Stupidit.NetTest;

static class AppIcon
{
    static readonly Bitmap Source = Load();

    public static Icon Create()
    {
        var bitmap = new Bitmap(Source, 32, 32);
        return Icon.FromHandle(bitmap.GetHicon());
    }

    static Bitmap Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Stupidit.NetTest.apple-touch-icon.png")
            ?? throw new InvalidOperationException("没有找到程序图标");
        using var loaded = new Bitmap(stream);
        var bitmap = new Bitmap(loaded.Width, loaded.Height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.DrawImage(loaded, 0, 0, loaded.Width, loaded.Height);
        return bitmap;
    }
}
