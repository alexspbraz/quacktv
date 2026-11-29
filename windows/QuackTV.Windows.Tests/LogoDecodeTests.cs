using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuackTV.App.Controls;

namespace QuackTV.Tests;

public class LogoDecodeTests
{
    // Logo bytes come from whatever server a playlist names.
    [Theory]
    [InlineData(120, 60, true)]
    [InlineData(2000, 2000, true)]
    [InlineData(1, 20000, false)]   // scaled to 72 wide this would be 72 x 1,440,000 pixels
    [InlineData(9000, 100, false)]
    public void Only_sensibly_shaped_images_are_decoded(int width, int height, bool accepted)
    {
        var path = Path.GetTempFileName();
        try
        {
            var stride = (width + 7) / 8;
            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.BlackWhite, null, new byte[stride * height], stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = File.Create(path)) encoder.Save(stream);

            var bitmap = Logo.Decode(path);

            Assert.Equal(accepted, bitmap is not null);
            if (bitmap is not null) Assert.Equal(72, bitmap.PixelWidth);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Bytes_that_are_not_an_image_give_nothing()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "<svg/>");
        try { Assert.Null(Logo.Decode(path)); }
        finally { File.Delete(path); }
    }
}
