using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
        var info = new FileInfo(path);
        if (!info.Exists) throw new ArgumentException("The file was not found.");
        if (info.Length > 25L * 1024 * 1024) throw new ArgumentException("That picture is too large (over 25 MB). Please choose a smaller one.");

        Bitmap source;
        try
        {
            using var fs = File.OpenRead(path);
            source = Bitmap.DecodeToWidth(fs, 1024);
        }
        catch
        {
            throw new ArgumentException("That file is not a picture this program can read. Please choose a JPG or PNG picture.");
        }

        using (source)
        {
            var w = source.PixelSize.Width;
            var h = source.PixelSize.Height;
            var side = Math.Min(w, h);
            if (side < 16) throw new ArgumentException("That picture is too small.");
            var crop = new Rect((w - side) / 2.0, (h - side) / 2.0, side, side);

            foreach (var size in new[] { ProfileRules.PhotoSize, 200, 160, 128 })
            {
                using var target = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
                using (var dc = target.CreateDrawingContext())
                {
                    dc.FillRectangle(Brushes.White, new Rect(0, 0, size, size));
                    dc.DrawImage(source, crop, new Rect(0, 0, size, size));
                }
                using var ms = new MemoryStream();
                target.Save(ms);
                if (ms.Length <= ProfileRules.MaxPhotoBytes) return ms.ToArray();
            }
        }
        throw new ArgumentException("That picture could not be made small enough. Please choose another.");
    }
}
