using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using QuackTV.Core.Net;
using SkiaSharp;

namespace QuackTV.Linux;

/// <summary>
/// Attached property <c>Logo.Url</c> for an Image: loads in the background and keeps a bounded number decoded at display
/// size. <c>Logo.Width</c> is that size, for pictures wider than a logo.
/// </summary>
public static class Logo
{
    private const int KeepInMemory = 300;
    private const long KeepBytes = 32L * 1024 * 1024;
    private const int LogoWidth = 72;
    private static readonly Dictionary<(string, int), Bitmap?> Memory = [];
    private static readonly Queue<(string, int)> Order = new();
    private static long _bytes;

    public static readonly AttachedProperty<int> WidthProperty = AvaloniaProperty.RegisterAttached<Image, int>("Width", typeof(Logo));

    public static void SetWidth(Image image, int value) => image.SetValue(WidthProperty, value);
    public static int GetWidth(Image image) => image.GetValue(WidthProperty);

    public static LogoCache? Cache { get; set; }

    public static readonly AttachedProperty<string?> UrlProperty =
        AvaloniaProperty.RegisterAttached<Image, string?>("Url", typeof(Logo));

    public static void SetUrl(Image image, string? value) => image.SetValue(UrlProperty, value);
    public static string? GetUrl(Image image) => image.GetValue(UrlProperty);

    static Logo() => UrlProperty.Changed.AddClassHandler<Image>(OnUrlChanged);

    private static async void OnUrlChanged(Image image, AvaloniaPropertyChangedEventArgs e)
    {
        image.Source = null; // rows are recycled: never show the previous channel's logo
        if (e.NewValue is not string url || Cache is not { } cache) return;
        var poster = GetWidth(image) > 0;
        var width = poster ? (int)(GetWidth(image) * (TopLevel.GetTopLevel(image)?.RenderScaling ?? 1)) : LogoWidth;
        var key = (url, width);
        if (Memory.TryGetValue(key, out var known))
        {
            image.Source = known;
            return;
        }

        if (poster)
        {
            // Posters scrolled straight past are not worth downloading.
            await Task.Delay(150);
            if (GetUrl(image) != url) return;
        }
        Bitmap? bitmap = null;
        var path = await cache.GetAsync(url);
        if (path is not null) bitmap = await Task.Run(() => Decode(path, width));

        if (!Memory.ContainsKey(key))
        {
            Memory[key] = bitmap;
            Order.Enqueue(key);
            _bytes += Size(bitmap);
            while (Order.Count > KeepInMemory || _bytes > KeepBytes)
                if (Memory.Remove(Order.Dequeue(), out var old)) _bytes -= Size(old);
        }
        if (GetUrl(image) == url) image.Source = bitmap;
    }

    private static long Size(Bitmap? bitmap) => bitmap is null ? 0 : 4L * bitmap.PixelSize.Width * bitmap.PixelSize.Height;

    private static Bitmap? Decode(string path, int width)
    {
        try
        {
            // Size first, from the header: a thin 1 x 20000 image scaled to 72 wide would need gigabytes.
            using (var codec = SKCodec.Create(path))
            {
                if (codec is null) return null;
                var size = codec.Info;
                if (size.Width > 4096 || size.Height > 4096 || size.Height > size.Width * 4) return null;
            }
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception) // untrusted bytes: SVG, HTML or a broken image just means no logo
        {
            return null;
        }
    }
}
