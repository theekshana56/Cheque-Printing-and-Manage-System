using System.Diagnostics;
using System.Globalization;

namespace Cheque.Mac.Printing;

// Printing on a Mac goes through CUPS, the Mac's own printing system, with its "lp" and "lpstat" commands.
// The cheque is sent as a PDF at its exact size, with every kind of scaling switched off, so 1 mm stays 1 mm.
public static class MacPrinting
{
    public static bool Available => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    public record Result(bool Ok, string Command, string Output);

    // The printers set up on this Mac, and the default one
    public static (List<string> Printers, string? Default) ListPrinters()
    {
        if (!Available) return (new List<string>(), null);
        var printers = Run("lpstat", "-e").Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var defaultLine = Run("lpstat", "-d").Output;           // "system default destination: NAME"
        var colon = defaultLine.LastIndexOf(':');
        var def = colon >= 0 ? defaultLine[(colon + 1)..].Trim() : null;
        return (printers, string.IsNullOrEmpty(def) ? null : def);
    }

    // chequePage: the paper size is set to exactly the cheque's size (for a single leaf in the manual feed).
    // Otherwise A4 is used and the cheque sits at the top, centred.
    public static Result Print(string pdf, string printer, double widthMm, double heightMm, bool chequePage, string title)
    {
        if (!Available)
        {
            // While developing on Windows: open the PDF instead
            Process.Start(new ProcessStartInfo(pdf) { UseShellExecute = true });
            return new Result(true, "(opened the PDF; printing through CUPS works on a Mac)", "");
        }

        var media = chequePage
            ? string.Format(CultureInfo.InvariantCulture, "Custom.{0:0.##}x{1:0.##}mm", widthMm, heightMm)
            : "A4";
        var args = new List<string>
        {
            "-d", printer,
            "-t", title,
            "-o", "media=" + media,
            "-o", "fit-to-page=false",        // never shrink or stretch to the paper
            "-o", "print-scaling=none",       // the same, for printers that use the newer IPP setting
            pdf
        };
        var r = Run("lp", args.ToArray());
        return r with { Command = "lp " + string.Join(" ", args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a)) };
    }

    private static Result Run(string exe, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info)!;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(30_000);
            return new Result(p.ExitCode == 0, exe, output.Trim());
        }
        catch (Exception ex) { return new Result(false, exe, ex.Message); }
    }
}
