using System.Drawing.Drawing2D;

namespace Laurel;

// game art Steam already saved in appcache/librarycache, nothing is downloaded
static class Art
{
    public static readonly Size Size = new(184, 86);

    public static string Find(uint appId)
    {
        string dir = Path.Combine(Steam.Root, "appcache", "librarycache", appId.ToString());
        if (!Directory.Exists(dir)) return null;
        var files = Directory.GetFiles(dir, "*.jpg", SearchOption.AllDirectories);
        return new[] { "header.jpg", "library_header.jpg", "library_600x900.jpg" }
            .Select(want => files.FirstOrDefault(f => Path.GetFileName(f).Equals(want, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(f => f != null);
    }

    public static bool HasCover(uint appId)
    {
        string dir = Path.Combine(Steam.Root, "appcache", "librarycache", appId.ToString());
        return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "library_600x900.jpg", SearchOption.AllDirectories).Any();
    }

    // fitted into the tile without stretching
    public static Bitmap Load(uint appId)
    {
        string file = Find(appId);
        if (file == null) return null;
        try
        {
            using var source = Image.FromFile(file);
            var result = new Bitmap(Size.Width, Size.Height);
            using var g = Graphics.FromImage(result);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float scale = Math.Min((float)Size.Width / source.Width, (float)Size.Height / source.Height);
            int w = (int)Math.Round(source.Width * scale), h = (int)Math.Round(source.Height * scale);
            g.DrawImage(source, (Size.Width - w) / 2, (Size.Height - h) / 2, w, h);
            return result;
        }
        catch (Exception e) when (e is IOException or OutOfMemoryException or ArgumentException) { return null; }
    }

    public static Bitmap Blank()
    {
        var result = new Bitmap(Size.Width, Size.Height);
        using var g = Graphics.FromImage(result);
        g.Clear(Color.FromArgb(220, 220, 220));
        return result;
    }
}
