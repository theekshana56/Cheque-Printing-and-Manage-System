using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Cheque.Core;

namespace Cheque.App;

// Profile photos. A chosen picture is turned straight away into a small square JPEG (256 x 256, about 20 KB),
// so photos never slow the program down or make the database or backups big.
public static class PhotoHelper
{
    private const long MaxFileBytes = 25L * 1024 * 1024;

    // Reads a picture file and returns the small JPEG to save. Throws ArgumentException with a message for the person.
    public static byte[] Shrink(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new ArgumentException("The file was not found.");
        if (info.Length > MaxFileBytes) throw new ArgumentException("That picture is too large (over 25 MB). Please choose a smaller one.");

        BitmapSource source;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            img.DecodePixelWidth = 1024;          // a phone photo is not decoded at full size: fast and light on memory
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            source = Rotate(img, Orientation(path));
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or InvalidOperationException or ArgumentException)
        {
            throw new ArgumentException("That file is not a picture this program can read. Please choose a JPG, PNG or BMP picture.");
        }

        // The middle square, scaled to 256 x 256 on a white background (for pictures with see-through parts)
        var side = Math.Min(source.PixelWidth, source.PixelHeight);
        if (side < 16) throw new ArgumentException("That picture is too small.");
        var square = new CroppedBitmap(source, new Int32Rect((source.PixelWidth - side) / 2, (source.PixelHeight - side) / 2, side, side));

        var size = ProfileRules.PhotoSize;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, size, size));
            dc.DrawImage(square, new Rect(0, 0, size, size));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        // Quality is lowered only if a picture somehow comes out too big
        foreach (var quality in new[] { 85, 70, 55 })
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            if (ms.Length <= ProfileRules.MaxPhotoBytes) return ms.ToArray();
        }
        throw new ArgumentException("That picture could not be made small enough. Please choose another.");
    }

    // The saved JPEG as a picture for the screen, or null
    public static ImageSource? ToImage(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            var img = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    // Phone photos say which way up they were taken; the pixels themselves are stored sideways
    private static int Orientation(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return frame.Metadata is BitmapMetadata md && md.ContainsQuery("System.Photo.Orientation") &&
                   md.GetQuery("System.Photo.Orientation") is ushort o ? o : 1;
        }
        catch { return 1; }
    }

    private static BitmapSource Rotate(BitmapSource img, int orientation)
    {
        var angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        if (angle == 0) return img;
        var rotated = new TransformedBitmap(img, new RotateTransform(angle));
        rotated.Freeze();
        return rotated;
    }
}

// A round picture of the person, or their initials on a soft colour when there is no photo
public static class Avatar
{
    private static readonly (Color Back, Color Fore)[] Palette =
    {
        (Color.FromRgb(0xDB, 0xEA, 0xFE), Color.FromRgb(0x1E, 0x40, 0xAF)),
        (Color.FromRgb(0xD1, 0xFA, 0xDF), Color.FromRgb(0x05, 0x60, 0x3A)),
        (Color.FromRgb(0xFE, 0xF0, 0xC7), Color.FromRgb(0x93, 0x37, 0x0D)),
        (Color.FromRgb(0xFC, 0xE7, 0xF6), Color.FromRgb(0x9E, 0x16, 0x5F)),
        (Color.FromRgb(0xEB, 0xE9, 0xFE), Color.FromRgb(0x4A, 0x1F, 0xB8)),
        (Color.FromRgb(0xCF, 0xF9, 0xFE), Color.FromRgb(0x0E, 0x70, 0x90)),
    };

    public static string Initials(string? name)
    {
        var words = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                .Where(w => char.IsLetterOrDigit(w[0])).ToList();
        return words.Count switch
        {
            0 => "?",
            1 => words[0][..1].ToUpperInvariant(),
            _ => (words[0][..1] + words[^1][..1]).ToUpperInvariant()
        };
    }

    // The same person always gets the same colour
    public static (Brush Back, Brush Fore) Colours(string? key)
    {
        var hash = 0;
        foreach (var c in key ?? "") hash = unchecked(hash * 31 + c);
        var (back, fore) = Palette[(hash & 0x7FFFFFFF) % Palette.Length];
        var b = new SolidColorBrush(back);
        var f = new SolidColorBrush(fore);
        b.Freeze();
        f.Freeze();
        return (b, f);
    }

    public static FrameworkElement Make(double size, string? name, string? key, ImageSource? photo)
    {
        var grid = new Grid { Width = size, Height = size };
        if (photo != null)
        {
            grid.Children.Add(new Ellipse
            {
                Fill = new ImageBrush(photo) { Stretch = Stretch.UniformToFill },
                Stroke = new SolidColorBrush(Color.FromRgb(0xEA, 0xEC, 0xF0)),
                StrokeThickness = 1
            });
        }
        else
        {
            var (back, fore) = Colours(key ?? name);
            grid.Children.Add(new Ellipse { Fill = back });
            grid.Children.Add(new TextBlock
            {
                Text = Initials(name),
                FontSize = Math.Round(size * 0.38),
                FontWeight = FontWeights.SemiBold,
                Foreground = fore,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        return grid;
    }
}
