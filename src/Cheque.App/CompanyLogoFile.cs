using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cheque.App;

// The company logo: the chosen picture made small (at most 160 pixels on its long side) and kept as a PNG,
// so a transparent background stays transparent and the database stays small.
public static class CompanyLogoFile
{
    private const int MaxSide = 160;

    // Throws ArgumentException with a message for the person
    public static byte[] MakeLogo(string path)
    {
        BitmapSource source = PhotoHelper.Load(path);
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale < 1.0) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        var pixels = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        var bytes = ms.ToArray();
        if (bytes.Length > Cheque.Data.SettingsService.MaxLogoBytes)
            throw new ArgumentException("That logo is too detailed to keep small. Please choose a simpler picture.");
        return bytes;
    }
}
