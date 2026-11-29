using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using QuackTV.Core.Net;
using SkiaSharp;

namespace QuackTV.Linux;

/// <summary>Attached property <c>Logo.Url</c> for an Image: loads in the background and keeps a few hundred decoded.</summary>
public static class Logo
{
    private const int KeepInMemory = 300;
    private static readonly Dictionary<string, Bitmap?> Memory = [];
    private static readonly Queue<string> Order = new();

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
        if (Memory.TryGetValue(url, out var known))
        {
            image.Source = known;
            return;
        }

        Bitmap? bitmap = null;
        var path = await cache.GetAsync(url);
        if (path is not null) bitmap = await Task.Run(() => Decode(path));

        if (!Memory.ContainsKey(url))
        {
            Memory[url] = bitmap;
            Order.Enqueue(url);
            if (Order.Count > KeepInMemory) Memory.Remove(Order.Dequeue());
        }
        if (GetUrl(image) == url) image.Source = bitmap;
    }

    private static Bitmap? Decode(string path)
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
            return Bitmap.DecodeToWidth(stream, 72);
        }
        catch (Exception) // untrusted bytes: SVG, HTML or a broken image just means no logo
        {
            return null;
        }
    }
}
