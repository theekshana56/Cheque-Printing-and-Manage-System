using System.Data;
using System.Text.Json;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

public class TemplateService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public TemplateService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    // The saved layout, or the default one if this bank account has none yet
    public ChequeTemplate Get(long bankAccountId)
    {
        using var conn = _open();
        var row = conn.QuerySingleOrDefault<TemplateRow>(
            @"SELECT id AS Id, bank_account_id AS BankAccountId, width_mm AS WidthMm, height_mm AS HeightMm,
                     offset_x_mm AS OffsetXMm, offset_y_mm AS OffsetYMm, layout_json AS LayoutJson
              FROM cheque_template WHERE bank_account_id = @bankAccountId", new { bankAccountId });

        if (row == null) return TemplateDefaults.Create(bankAccountId);

        return new ChequeTemplate
        {
            Id = row.Id,
            BankAccountId = row.BankAccountId,
            WidthMm = row.WidthMm,
            HeightMm = row.HeightMm,
            OffsetXMm = row.OffsetXMm,
            OffsetYMm = row.OffsetYMm,
            Layout = JsonSerializer.Deserialize<TemplateLayout>(row.LayoutJson, JsonOptions) ?? new TemplateLayout()
        };
    }

    public void Save(ChequeTemplate t)
    {
        Validate(t);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var account = conn.QuerySingleOrDefault<AccountRow>(
            "SELECT bank_name AS BankName, account_no_last4 AS Last4 FROM bank_account WHERE id = @id",
            new { id = t.BankAccountId }, tx)
            ?? throw new InvalidOperationException("This bank account no longer exists.");

        conn.Execute(
            @"INSERT INTO cheque_template (bank_account_id, width_mm, height_mm, offset_x_mm, offset_y_mm, layout_json, updated_at)
              VALUES (@BankAccountId, @WidthMm, @HeightMm, @OffsetXMm, @OffsetYMm, @json, @now)
              ON CONFLICT(bank_account_id) DO UPDATE SET
                  width_mm = excluded.width_mm, height_mm = excluded.height_mm,
                  offset_x_mm = excluded.offset_x_mm, offset_y_mm = excluded.offset_y_mm,
                  layout_json = excluded.layout_json, updated_at = excluded.updated_at",
            new
            {
                t.BankAccountId,
                t.WidthMm,
                t.HeightMm,
                t.OffsetXMm,
                t.OffsetYMm,
                json = JsonSerializer.Serialize(t.Layout, JsonOptions),
                now = DateTime.UtcNow.ToString("o")
            }, tx);

        new AuditWriter(conn).Write(_user, "TEMPLATE_SAVED", $"{account.BankName} ****{account.Last4}", tx);
        tx.Commit();
    }

    // ===== Alignment shift of one cheque book (leaves of different books can sit slightly differently) =====

    public const double MaxBookShiftMm = 5;

    public (double X, double Y) GetBookShift(long bookId)
    {
        using var conn = _open();
        var r = conn.QuerySingleOrDefault<ShiftRow>(
            "SELECT COALESCE(shift_x_mm, 0) AS X, COALESCE(shift_y_mm, 0) AS Y FROM cheque_book WHERE id = @bookId",
            new { bookId });
        return r == null ? (0, 0) : (r.X, r.Y);
    }

    public void SaveBookShift(long bookId, double xMm, double yMm)
    {
        if (!(Math.Abs(xMm) <= MaxBookShiftMm && Math.Abs(yMm) <= MaxBookShiftMm))
            throw new InvalidOperationException($"The alignment shift of a cheque book must be within {MaxBookShiftMm} mm either way.");

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var first = conn.QuerySingleOrDefault<long?>(
            "SELECT first_number FROM cheque_book WHERE id = @bookId", new { bookId }, tx)
            ?? throw new InvalidOperationException("This cheque book no longer exists.");

        conn.Execute("UPDATE cheque_book SET shift_x_mm = @xMm, shift_y_mm = @yMm WHERE id = @bookId",
                     new { xMm, yMm, bookId }, tx);

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        new AuditWriter(conn).Write(_user, "BOOK_ALIGNMENT_SET",
            $"book from No. {first}: {xMm.ToString("0.0", inv)} mm across, {yMm.ToString("0.0", inv)} mm down", tx);
        tx.Commit();
    }

    private class ShiftRow
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    // The checks are written so that a blank or invalid number also fails
    private const double MicrClearBandMm = 15.9;     // 0.625 inch

    private static void Validate(ChequeTemplate t)
    {
        if (!(t.WidthMm >= 100 && t.WidthMm <= 300))
            throw new InvalidOperationException("The cheque width must be between 100 and 300 mm.");
        if (!(t.HeightMm >= 50 && t.HeightMm <= 150))
            throw new InvalidOperationException("The cheque height must be between 50 and 150 mm.");
        if (!(Math.Abs(t.OffsetXMm) <= 20 && Math.Abs(t.OffsetYMm) <= 20))
            throw new InvalidOperationException("The alignment shift must be within 20 mm either way.");
        if (!TemplateDefaults.DateFormats.Contains(t.Layout.DateFormat))
            throw new InvalidOperationException("Please choose one of the listed date formats.");

        var pitch = t.Layout.DateBoxPitchMm;
        if (!(pitch == 0 || (pitch >= 3 && pitch <= 15)))
            throw new InvalidOperationException("The distance between date boxes must be 0 (no boxes) or between 3 and 15 mm.");
        if (!FeedModes.Rotations.Contains(t.Layout.FeedRotation))
            throw new InvalidOperationException("Please choose one of the listed ways of feeding the cheque.");
        if (!FeedModes.Guides.Contains(t.Layout.FeedGuide))
            throw new InvalidOperationException("Please choose where the printer's paper guide is.");
        if (!CrossingStyles.All.Contains(t.Layout.DefaultCrossing))
            throw new InvalidOperationException("Please choose one of the listed crossing styles.");
        if (!(t.Layout.CrossingAngleDeg >= 0 && t.Layout.CrossingAngleDeg <= 90))
            throw new InvalidOperationException("The crossing angle must be between 0 and 90 degrees.");
        if (!(t.Layout.CrossingGapMm >= 2 && t.Layout.CrossingGapMm <= 15))
            throw new InvalidOperationException("The gap between the crossing lines must be between 2 and 15 mm.");

        // Items the person added: data fields, text boxes, pictures, lines and boxes
        var custom = CustomFields.Problem(t);
        if (custom != null) throw new InvalidOperationException(custom);

        foreach (var f in t.Layout.Fields.Where(f => f.Enabled && !FieldKinds.IsCustom(f)))
        {
            // A boxed date is as wide as its eight boxes
            var width = f.Key == FieldKeys.Date && pitch > 0 ? pitch * 8 : f.Width;

            if (!(f.FontSize >= 6 && f.FontSize <= 24))
                throw new InvalidOperationException($"{f.Label}: the font size must be between 6 and 24.");
            if (!(f.X >= 0 && f.Y >= 0 && width >= 5 && f.X + width <= t.WidthMm && f.Y <= t.HeightMm - 3))
                throw new InvalidOperationException($"{f.Label} would print outside the cheque. Check its position and width.");

            // The bottom strip of a cheque is kept clear for the bank's MICR line
            var textHeightMm = f.FontSize * 25.4 / 72 * 1.2;
            if (f.Y + textHeightMm > t.HeightMm - MicrClearBandMm)
                throw new InvalidOperationException(
                    $"{f.Label} would print in the bottom {MicrClearBandMm} mm of the cheque, which must stay clear for the bank's MICR line. Move it up.");
        }
    }

    private class TemplateRow
    {
        public long Id { get; set; }
        public long BankAccountId { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double OffsetXMm { get; set; }
        public double OffsetYMm { get; set; }
        public string LayoutJson { get; set; } = "";
    }

    private class AccountRow
    {
        public string BankName { get; set; } = "";
        public string? Last4 { get; set; }
    }
}