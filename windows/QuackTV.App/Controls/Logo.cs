using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using QuackTV.Core.Net;

namespace QuackTV.App.Controls;

/// <summary>
/// Attached property <c>Logo.Url</c> for an Image: loads in the background, only for rows that exist on screen,
/// and keeps a few hundred decoded at display size.
/// </summary>
public static class Logo
{
    private const int KeepInMemory = 300;
    private static readonly Dictionary<string, BitmapImage?> Memory = [];
    private static readonly Queue<string> Order = new();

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
        if (Memory.TryGetValue(url, out var known))
        {
            image.Source = known;
            return;
        }

        BitmapImage? bitmap = null;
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

    public static BitmapImage? Decode(string path)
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
            bitmap.DecodePixelWidth = 72;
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
