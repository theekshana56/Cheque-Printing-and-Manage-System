using System;
using System.Linq;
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
        // Version 2 has items the person added (data fields, text boxes, pictures, lines, boxes): an older
        // Cheque System would drop them, so it refuses the file instead
        new FileShape { Format = Marker, Version = t.Layout.Fields.Any(FieldKinds.IsCustom) ? 2 : 1, WidthMm = t.WidthMm, HeightMm = t.HeightMm, Layout = t.Layout },
        new JsonSerializerOptions { WriteIndented = true });

    public static (double WidthMm, double HeightMm, TemplateLayout Layout) Import(string json)
    {
        FileShape? file;
        try { file = JsonSerializer.Deserialize<FileShape>(json); }
        catch (JsonException) { file = null; }

        if (file == null || file.Format != Marker || file.Layout?.Fields == null || file.Layout.Fields.Count == 0)
            throw new InvalidOperationException("This is not a cheque layout file made by Cheque System.");
        if (file.Version is not (1 or 2))
            throw new InvalidOperationException("This layout file comes from a newer version of Cheque System. Update Cheque System on this PC first.");

        return (file.WidthMm, file.HeightMm, file.Layout);
    }
}
