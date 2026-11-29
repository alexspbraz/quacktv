using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuackTV.Core.Net;

namespace QuackTV.App.Controls;

/// <summary>
/// Attached property <c>Logo.Url</c> for an Image: loads in the background, only for rows that exist on screen,
/// and keeps a bounded number decoded at display size. <c>Logo.Width</c> is that size, for pictures wider than a logo.
/// </summary>
public static class Logo
{
    private const int KeepInMemory = 300;
    private const long KeepBytes = 32L * 1024 * 1024;
    private const int LogoWidth = 72;
    private static readonly Dictionary<(string, int), BitmapImage?> Memory = [];
    private static readonly Queue<(string, int)> Order = new();
    private static long _bytes;

    public static readonly DependencyProperty WidthProperty = DependencyProperty.RegisterAttached(
        "Width", typeof(int), typeof(Logo), new PropertyMetadata(0));

    public static void SetWidth(Image image, int value) => image.SetValue(WidthProperty, value);
    public static int GetWidth(Image image) => (int)image.GetValue(WidthProperty);

    public static LogoCache? Cache { get; set; }

    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(Logo), new PropertyMetadata(null, OnUrlChanged));

    public static void SetUrl(Image image, string? value) => image.SetValue(UrlProperty, value);
    public static string? GetUrl(Image image) => (string?)image.GetValue(UrlProperty);

    private static async void OnUrlChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var image = (Image)d;
        image.Source = null; // rows are recycled: never show the previous channel's logo
        if (e.NewValue is not string url || Cache is not { } cache) return;
        var poster = GetWidth(image) > 0;
        var width = poster ? (int)(GetWidth(image) * VisualTreeHelper.GetDpi(image).DpiScaleX) : LogoWidth;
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
        BitmapImage? bitmap = null;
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

    private static long Size(BitmapImage? bitmap) => bitmap is null ? 0 : 4L * bitmap.PixelWidth * bitmap.PixelHeight;

    public static BitmapImage? Decode(string path, int width = LogoWidth)
    {
        try
        {
            using var stream = File.OpenRead(path);
            // Size first, from the header: a thin 1 x 20000 image scaled to 72 wide would need gigabytes.
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            if (frame.PixelWidth > 4096 || frame.PixelHeight > 4096 || frame.PixelHeight > frame.PixelWidth * 4) return null;
            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = width;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception) // untrusted bytes: SVG, HTML or a broken image just means no logo
        {
            return null;
        }
    }
}
