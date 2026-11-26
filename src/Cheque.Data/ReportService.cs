using System.Data;
using System.Globalization;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

public class ReportService
{
    private readonly Func<IDbConnection> _open;

    public ReportService(Func<IDbConnection> open) => _open = open;

    private class Row
    {
        public long Id { get; set; }
        public long BookId { get; set; }
        public long Number { get; set; }
        public long? PayeeId { get; set; }
        public string? PayeeName { get; set; }
        public long AmountCents { get; set; }
        public string? ChequeDate { get; set; }
        public string Status { get; set; } = "";
        public string? VoidReason { get; set; }
        public string? VoidedAt { get; set; }
        public string? CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public string? PrintedAt { get; set; }
    }

    private static DateTime? Local(string? iso) =>
        string.IsNullOrEmpty(iso)
            ? null
            : DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime();

    /// <summary>Every cheque ever recorded, in book and number order.</summary>
    public List<ChequeFact> LoadFacts()
    {
        using var conn = _open();
        var rows = conn.Query<Row>(
            @"SELECT c.id AS Id, c.cheque_book_id AS BookId, c.cheque_number AS Number,
                     c.payee_id AS PayeeId, p.name AS PayeeName,
                     c.amount_cents AS AmountCents, c.cheque_date AS ChequeDate, c.status AS Status,
                     c.void_reason AS VoidReason, c.voided_at AS VoidedAt,
                     c.created_at AS CreatedAt, c.created_by AS CreatedBy,
                     (SELECT MAX(cp.printed_at) FROM cheque_print cp
                       WHERE cp.cheque_id = c.id AND cp.kind = 'REAL' AND cp.reprint_reason IS NULL) AS PrintedAt
              FROM cheque c LEFT JOIN payee p ON p.id = c.payee_id
              ORDER BY c.cheque_book_id, c.cheque_number");

        return rows.Select(r => new ChequeFact
        {
            Id = r.Id,
            BookId = r.BookId,
            Number = r.Number,
            PayeeId = r.PayeeId,
            PayeeName = r.PayeeName,
            AmountCents = r.AmountCents,
            ChequeDate = r.ChequeDate,
            Status = r.Status,
            VoidReason = r.VoidReason,
            VoidedAt = Local(r.VoidedAt),
            CreatedAt = Local(r.CreatedAt),
            CreatedBy = r.CreatedBy,
            PrintedAt = Local(r.PrintedAt)
        }).ToList();
    }
    private FlagOptions Options(FlagOptions? given) =>
        given ?? new SettingsService(_open, "system").LoadFlagOptions();

    public List<Flag> Flags(FlagOptions? options = null) => ReportRules.Find(LoadFacts(), Options(options));

    public DailyReport Daily(DateTime day)
    {
        var facts = LoadFacts();
        return DailyReport.Build(facts, day, ReportRules.Find(facts, Options(null)));
    }
}