using System;
using System.Text.Json;

namespace Cheque.Core;

// A cheque layout saved to a file, so it can be copied to another PC.
// The printer shift is left out: it belongs to one printer, not to the cheque.
public static class LayoutFile
{
    public const string Extension = ".cqlayout";
    private const string Marker = "ChequeSystem layout";

    private class FileShape
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public TemplateLayout? Layout { get; set; }
    }

    public static string Export(ChequeTemplate t) => JsonSerializer.Serialize(
        new FileShape { Format = Marker, Version = 1, WidthMm = t.WidthMm, HeightMm = t.HeightMm, Layout = t.Layout },
        new JsonSerializerOptions { WriteIndented = true });

    public static (double WidthMm, double HeightMm, TemplateLayout Layout) Import(string json)
    {
        FileShape? file;
        try { file = JsonSerializer.Deserialize<FileShape>(json); }
        catch (JsonException) { file = null; }

        if (file == null || file.Format != Marker || file.Layout?.Fields == null || file.Layout.Fields.Count == 0)
            throw new InvalidOperationException("This is not a cheque layout file made by Cheque System.");
        if (file.Version != 1)
            throw new InvalidOperationException("This layout file comes from a different version of Cheque System.");

        return (file.WidthMm, file.HeightMm, file.Layout);
    }
}
