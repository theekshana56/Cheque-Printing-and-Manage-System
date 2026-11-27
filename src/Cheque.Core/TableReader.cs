using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Cheque.Core;

// Reads a spreadsheet (.xlsx) or a text table (.csv, .txt) into rows of text. No extra software needed.
public static class TableReader
{
    public const long MaxFileBytes = 5 * 1024 * 1024;
    public const long MaxUnpackedBytes = 60L * 1024 * 1024;     // a tiny .xlsx cannot unpack into gigabytes
    public const int MaxRows = 5000;

    public static List<string[]> Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidOperationException("That file could not be found.");
        if (info.Length > MaxFileBytes) throw new InvalidOperationException("That file is too large (5 MB at most).");

        var ext = info.Extension.ToLowerInvariant();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ext switch
        {
            ".xlsx" => ReadXlsx(stream),
            ".csv" or ".txt" => ReadCsv(new StreamReader(stream, Encoding.UTF8, true).ReadToEnd()),
            ".xls" => throw new InvalidOperationException(
                "Old .xls files are not supported. In Excel choose File \u2192 Save As \u2192 Excel Workbook (.xlsx) or CSV, then import that."),
            _ => throw new InvalidOperationException("Please choose an Excel (.xlsx) or CSV (.csv) file.")
        };
    }

    // ----- CSV -----

    public static List<string[]> ReadCsv(string text)
    {
        text = text.TrimStart('\uFEFF');
        var first = text.Split('\n', 2)[0];
        char delim = ',';
        int best = first.Count(c => c == ',');
        foreach (var d in new[] { ';', '\t' })
        {
            var n = first.Count(c => c == d);
            if (n > best) { best = n; delim = d; }
        }

        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;

        void EndCell() { row.Add(cell.ToString()); cell.Clear(); }
        void EndRow()
        {
            EndCell();
            if (row.Any(c => c.Trim().Length > 0)) rows.Add(row.ToArray());
            row = new List<string>();
        }

        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == delim) EndCell();
            else if (ch == '\r') { }
            else if (ch == '\n') EndRow();
            else cell.Append(ch);

            if (rows.Count > MaxRows) throw TooMany();
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    // ----- XLSX (a zip of XML files) -----

    private static Stream Limited(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxUnpackedBytes) throw new InvalidOperationException("That workbook is too large to import.");
        return new CappedStream(entry.Open(), MaxUnpackedBytes);
    }

    // Stops reading once more than 'max' bytes have come out, whatever the zip claims about its size
    private sealed class CappedStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _max;
        private long _read;

        public CappedStream(Stream inner, long max) { _inner = inner; _max = max; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = _inner.Read(buffer, offset, count);
            _read += n;
            if (_read > _max) throw new InvalidOperationException("That workbook is too large to import.");
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }

    private static List<string[]> ReadXlsx(Stream stream)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(stream, ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new InvalidOperationException("That does not look like a valid .xlsx file."); }

        using (zip)
        {
            var strings = new List<string>();
            var sst = zip.GetEntry("xl/sharedStrings.xml");
            if (sst != null)
            {
                using var s = Limited(sst);
                foreach (var si in XDocument.Load(s).Descendants().Where(e => e.Name.LocalName == "si"))
                    strings.Add(string.Concat(si.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)));
            }

            var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")
                ?? zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/") && e.FullName.EndsWith(".xml"))
                              .OrderBy(e => e.FullName, StringComparer.Ordinal).FirstOrDefault()
                ?? throw new InvalidOperationException("That workbook has no sheets.");

            var rows = new List<string[]>();
            using var ss = Limited(sheet);
            foreach (var r in XDocument.Load(ss).Descendants().Where(e => e.Name.LocalName == "row"))
            {
                var cells = new Dictionary<int, string>();
                int next = 0;
                foreach (var c in r.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    var col = ColumnOf((string?)c.Attribute("r"), next);
                    next = col + 1;
                    var type = (string?)c.Attribute("t");
                    var v = c.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? "";
                    string text;
                    if (type == "s") text = int.TryParse(v, out var ix) && ix >= 0 && ix < strings.Count ? strings[ix] : "";
                    else if (type == "inlineStr") text = string.Concat(c.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
                    else text = v;
                    if (col < 50) cells[col] = text;
                }
                if (cells.Count == 0) continue;

                var arr = new string[cells.Keys.Max() + 1];
                for (int i = 0; i < arr.Length; i++) arr[i] = cells.TryGetValue(i, out var t) ? t : "";
                if (arr.Any(x => x.Trim().Length > 0)) rows.Add(arr);
                if (rows.Count > MaxRows) throw TooMany();
            }
            return rows;
        }
    }

    // "C5" -> 2 (column letters only)
    private static int ColumnOf(string? reference, int fallback)
    {
        if (string.IsNullOrEmpty(reference)) return fallback;
        int col = 0, n = 0;
        foreach (var ch in reference)
        {
            if (!char.IsLetter(ch)) break;
            col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            n++;
        }
        return n == 0 ? fallback : col - 1;
    }

    private static InvalidOperationException TooMany()
        => new($"That file has more than {MaxRows} rows. Split it into smaller files.");
}
