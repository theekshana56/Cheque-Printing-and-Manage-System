using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Runtime.InteropServices;
using Cheque.Core;

namespace Cheque.Mac;

// A round photo of the person, or their initials on a soft colour (the same colours as on Windows)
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

    public static (Color Back, Color Fore) Colours(string? key)
    {
        var hash = 0;
        foreach (var c in key ?? "") hash = unchecked(hash * 31 + c);
        return Palette[(hash & 0x7FFFFFFF) % Palette.Length];
    }

    public static Bitmap? ToBitmap(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }
        catch { return null; }
    }

    public static Control Make(double size, string? name, string? key, Bitmap? photo)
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
            return grid;
        }
        var (back, fore) = Colours(key ?? name);
        grid.Children.Add(new Ellipse { Fill = new SolidColorBrush(back) });
        grid.Children.Add(new TextBlock
        {
            Text = Initials(name),
            FontSize = Math.Round(size * 0.38),
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(fore),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        return grid;
    }

    // A chosen picture made into a small square (the middle of it), small enough for the database.
    // Saved as PNG, which the Windows version shows too.
    public static byte[] Shrink(string path)
    {
        using var source = Load(path);
        var (photo, format) = ToPyramid(source);
        var side = Math.Min(photo.Width, photo.Height);
        return Crop(photo, format, (photo.Width - side) / 2.0, (photo.Height - side) / 2.0, side);
    }

    private const int MaxShortSide = 2048;

    // Reads a picture file. Up to 2048 pixels on its short side are kept, so zooming in to the face still has real
    // detail. Throws ArgumentException with a message for the person.
    public static Bitmap Load(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new ArgumentException("The file was not found.");
        if (info.Length > 25L * 1024 * 1024) throw new ArgumentException("That picture is too large (over 25 MB). Please choose a smaller one.");

        Bitmap source;
        try
        {
            using (var fs = File.OpenRead(path)) source = new Bitmap(fs);
            var (w, h) = (source.PixelSize.Width, source.PixelSize.Height);
            if (Math.Min(w, h) > MaxShortSide)
            {
                // A big phone photo: decoded again, smaller (light on memory), but never below 2048 on its short side
                source.Dispose();
                using var fs = File.OpenRead(path);
                source = w <= h ? Bitmap.DecodeToWidth(fs, MaxShortSide, BitmapInterpolationMode.HighQuality)
                                : Bitmap.DecodeToHeight(fs, MaxShortSide, BitmapInterpolationMode.HighQuality);
            }
        }
        catch
        {
            throw new ArgumentException("That file is not a picture this program can read. Please choose a JPG or PNG picture.");
        }
        if (Math.Min(source.PixelSize.Width, source.PixelSize.Height) < 16)
        {
            source.Dispose();
            throw new ArgumentException("That picture is too small.");
        }
        return source;
    }

    // The photo's pixels (on white), at every size the zoom needs, and the pixel format to draw them back with
    public static (PhotoPyramid Photo, PixelFormat Format) ToPyramid(Bitmap source)
    {
        var format = source.Format ?? PixelFormat.Bgra8888;
        if (format.BitsPerPixel != 32)
            throw new ArgumentException("That picture uses colours this program cannot read. Please save it as a JPG and try again.");
        var w = source.PixelSize.Width;
        var h = source.PixelSize.Height;
        var data = new byte[w * h * 4];
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try { source.CopyPixels(new PixelRect(0, 0, w, h), pin.AddrOfPinnedObject(), data.Length, w * 4); }
        finally { pin.Free(); }
        return (new PhotoPyramid(new PhotoPixels(w, h, data).OnWhite()), format);
    }

    // Pixels back into a picture for the screen (or to save)
    public static WriteableBitmap ToBitmap(PhotoPixels p, PixelFormat format, double dpi = 96)
    {
        var bitmap = new WriteableBitmap(new PixelSize(p.Width, p.Height), new Vector(dpi, dpi), format, AlphaFormat.Premul);
        using var fb = bitmap.Lock();
        for (var y = 0; y < p.Height; y++)
            Marshal.Copy(p.Data, y * p.Width * 4, fb.Address + y * fb.RowBytes, p.Width * 4);
        return bitmap;
    }

    // The chosen square of the photo (in its own pixels), drawn cleanly (sharp when made smaller, smooth and then
    // sharpened when zoomed in past the photo's own pixels), on white, as the small PNG to save
    public static byte[] Crop(PhotoPyramid photo, PixelFormat format, double x, double y, double side)
    {
        side = Math.Max(1, Math.Min(side, Math.Min(photo.Width, photo.Height)));
        x = Math.Clamp(x, 0, photo.Width - side);
        y = Math.Clamp(y, 0, photo.Height - side);
        foreach (var size in new[] { ProfileRules.PhotoSize, 200, 160, 128 })
        {
            using var bitmap = ToBitmap(PhotoResampler.Render(photo, x, y, side, size, 0xFF), format);
            using var ms = new MemoryStream();
            bitmap.Save(ms);
            if (ms.Length <= ProfileRules.MaxPhotoBytes) return ms.ToArray();
        }
        throw new ArgumentException("That picture could not be made small enough. Please choose another.");
    }
}
