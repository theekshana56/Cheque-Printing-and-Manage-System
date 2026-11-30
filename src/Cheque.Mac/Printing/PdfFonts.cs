using PdfSharp.Fonts;

namespace Cheque.Mac.Printing;

// PDFsharp needs to be told where the font files are on a Mac (it finds them by itself only on Windows).
// Arial is on every Mac and every Windows PC, and it is what the Windows version prints cheques with.
public sealed class PdfFonts : IFontResolver
{
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        GlobalFontSettings.FontResolver = new PdfFonts();
        _installed = true;
    }

    private static readonly string[] Folders = OperatingSystem.IsWindows()
        ? new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts") }
        : new[] { "/System/Library/Fonts/Supplemental", "/Library/Fonts", "/System/Library/Fonts",
                  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Fonts") };

    // The file names of Arial on a Mac, then on Windows
    private static readonly Dictionary<string, string[]> Files = new()
    {
        ["Arial"] = new[] { "Arial.ttf", "arial.ttf" },
        ["Arial#b"] = new[] { "Arial Bold.ttf", "arialbd.ttf" },
        ["Arial#i"] = new[] { "Arial Italic.ttf", "ariali.ttf" },
        ["Arial#bi"] = new[] { "Arial Bold Italic.ttf", "arialbi.ttf" },
    };

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        => new("Arial" + (bold || italic ? "#" + (bold ? "b" : "") + (italic ? "i" : "") : ""));

    public byte[]? GetFont(string faceName)
    {
        if (!Files.TryGetValue(faceName, out var names)) names = Files["Arial"];
        foreach (var folder in Folders)
            foreach (var name in names)
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
        throw new FileNotFoundException("The Arial font was not found on this computer.");
    }
}
