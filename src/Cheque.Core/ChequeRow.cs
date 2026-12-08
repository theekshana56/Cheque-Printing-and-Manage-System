namespace Cheque.Core;

public class ChequeRow
{
    public long Id { get; set; }
    public long BookId { get; set; }
    public int Number { get; set; }
    public long? PayeeId { get; set; }
    public string? PayeeName { get; set; }
    public long? AmountCents { get; set; }
    public string? ChequeDate { get; set; }       // yyyy-MM-dd
    public string Status { get; set; } = "";
    public string? VoidReason { get; set; }
    public string? VoidNote { get; set; }
    public string? VoidedBy { get; set; }
    public string? VoidedAt { get; set; }
    public string CreatedBy { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string BankName { get; set; } = "";
    public string? Last4 { get; set; }
    public string? PrintSentAt { get; set; }      // a real print was sent to the printer: the draft is locked

    // At the bank (printed cheques only): CLEARED or RETURNED, from the bank statement; null while waiting
    public string? ClearStatus { get; set; }
    public string? ClearDate { get; set; }        // yyyy-MM-dd, the date on the bank statement
    public string? ClearReason { get; set; }      // returned: why (ChequeRules.ReturnReasons)
    public string? ClearNote { get; set; }
    public string? ClearMarkedBy { get; set; }
    public bool ClearAuto { get; set; }            // cleared automatically, not confirmed by the bank statement or the Admin
    public bool AutoClearOff { get; set; }         // the Admin said "not paid yet": it is never cleared automatically again
    public bool IsCleared => ClearStatus == "CLEARED";
    public bool IsAutoCleared => IsCleared && ClearAuto;
    public bool IsConfirmedCleared => IsCleared && !ClearAuto;
    // The Admin can mark it cleared or returned: waiting at the bank, or cleared automatically and not confirmed yet
    public bool CanMarkAtBank => Status == "PRINTED" && (ClearStatus == null || IsAutoCleared);
    public bool IsReturned => ClearStatus == "RETURNED";
    public bool IsWaiting => Status == "PRINTED" && ClearStatus == null;     // printed, not yet through the bank

    // Approval of large cheques: NeedsApproval is worked out by the database (a draft at or above the limit, not approved)
    public string? ApprovedBy { get; set; }
    public string? ApprovedAt { get; set; }
    public bool NeedsApproval { get; set; }
    public long? ReplacesId { get; set; }          // this cheque replaces a returned one
    public long? ReplacedById { get; set; }        // this cheque was replaced by another

    // What it pays for (for the records; printed only where the layout has a data field for it)
    public string? InvoiceRef { get; set; }
    public string? PoNumber { get; set; }
    public string? Memo { get; set; }             // printed on the cheque's memo line
    public string? Note { get; set; }             // for the records only (what the invoice / P.O. was about), never printed
    public int AttachmentCount { get; set; }
    public string? Crossing { get; set; }          // chosen on the leaf while writing; null = the layout's usual crossing
    public bool ByHand { get; set; }               // written by hand on a blank leaf (recorded from a photo), not printed
    public bool CanReprint => IsWaiting && !ByHand;
    public bool HasAttachments => AttachmentCount > 0;
    public bool HasInvoice => !string.IsNullOrWhiteSpace(InvoiceRef);
    // The small line under the payee in the lists: "Inv. 4521 · 📎 2"
    public string PaysForText => string.Join("  \u00B7  ", new[]
    {
        HasInvoice ? "Inv. " + InvoiceRef : null,
        string.IsNullOrWhiteSpace(PoNumber) ? null : "P.O. " + PoNumber,
        HasAttachments ? "\U0001F4CE " + AttachmentCount : null,
        string.IsNullOrWhiteSpace(Memo) ? null : Memo,
        string.IsNullOrWhiteSpace(Note) ? null : "\U0001F4DD " + Note
    }.Where(s => s != null));
    public bool HasPaysFor => PaysForText.Length > 0;

    // A cheque is out of date 6 months after its date. From 5 months on, a waiting cheque is "stale": follow it up.
    public DateTime? OutOfDateOn => DateTime.TryParseExact(ChequeDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                                        System.Globalization.DateTimeStyles.None, out var d) ? d.AddMonths(6) : null;
    public bool IsStale => IsWaiting && OutOfDateOn is DateTime o && DateTime.Today >= o.AddMonths(-1);
    public bool IsOutOfDate => IsWaiting && OutOfDateOn is DateTime o && DateTime.Today >= o;

    public bool CanEdit => Status == "DRAFT" && PrintSentAt == null;

    // Used by the screens only
    public string NumberText => Number.ToString("D6");
    public string BankLabel => $"{BankName} ****{Last4}";
    public string BankText => $"{BankName} \u2022\u2022\u2022\u2022 {Last4}";
    public string PayeeText => PayeeName ?? "\u2014";
    public string AmountText => AmountCents is long c ? Money.Format(c) : "\u2014";
    public string DateText => ChequeDate ?? "\u2014";
    public bool IsDraft => Status == "DRAFT";

    // The progress tracker in the Cheques list: Written > Printed > At the bank > Cleared
    // DRAFT, PRINTED (date still ahead), BANK (date reached, waiting), CLEARED, AUTO (assumed cleared), RETURNED, VOID
    public string Stage => Status switch
    {
        "DRAFT" => "DRAFT",
        "VOID" => "VOID",
        "PRINTED" when IsAutoCleared => "AUTO",
        "PRINTED" when IsCleared => "CLEARED",
        "PRINTED" when IsReturned => "RETURNED",
        "PRINTED" when DateTime.TryParseExact(ChequeDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.None, out var d) && d.Date > DateTime.Today => "PRINTED",
        "PRINTED" => "BANK",
        _ => "DRAFT"
    };
    public string TrackTip => string.Join("\n", new[]
    {
        "Written by " + CreatedBy + (CreatedAt.Length >= 10 ? " on " + CreatedAt[..10] : ""),
        Status == "PRINTED" ? (ByHand ? "Written by hand" : "Printed" + (PrintSentAt is { Length: >= 10 } p ? " on " + p[..10] : "")) : null,
        Status == "PRINTED" ? "Cheque date " + DateText : null,
        IsAutoCleared ? $"Taken as cleared on {ClearDate} (not confirmed by the bank yet)"
            : IsCleared ? $"Cleared on {ClearDate}"
            : IsReturned ? $"Returned on {ClearDate}"
            : Status == "PRINTED" ? "Not cleared yet" : null,
        Status == "VOID" ? "Void" + (VoidedAt is { Length: >= 10 } v ? " on " + v[..10] : "") : null
    }.Where(s => s != null));
    public bool IsPrinted => Status == "PRINTED";
    public bool IsVoid => Status == "VOID";
    public string StatusText => Status switch
    {
        "DRAFT" when NeedsApproval => "Needs approval",
        "DRAFT" => "Draft",
        "PRINTED" when IsAutoCleared => "Cleared (auto)",
        "PRINTED" when IsCleared => "Cleared",
        "PRINTED" when IsReturned => "Returned",
        "PRINTED" when IsOutOfDate => "Out of date",
        "PRINTED" when IsStale => "Stale",
        "PRINTED" => "Printed",
        "VOID" => "Void",
        _ => Status
    };

    // The details column: why it was voided, when it cleared, or why it came back
    public string ReasonText => Status == "VOID"
        ? (ChequeRules.FindVoidReason(VoidReason)?.Text ?? "") + (IsReturned ? $" (returned {ClearDate})" : "")
        : IsAutoCleared ? $"Taken as cleared on {ClearDate}: not confirmed by the bank yet"
        : IsCleared ? $"Cleared on {ClearDate}" + (string.IsNullOrEmpty(ClearNote) ? "" : $" \u00B7 {ClearNote}")
        : IsReturned ? $"Returned {ClearDate}: {ChequeRules.FindReturnReason(ClearReason)?.Text ?? ClearReason}" +
                       (string.IsNullOrEmpty(ClearNote) ? "" : $" \u00B7 {ClearNote}")
        : IsOutOfDate ? $"Not cleared: out of date since {OutOfDateOn:yyyy-MM-dd}"
        : IsStale ? $"Not cleared after 5 months: out of date on {OutOfDateOn:yyyy-MM-dd}"
        : ByHand && Status == "PRINTED" ? "Written by hand (recorded from a photo)"
        : Status == "DRAFT" && ApprovedBy != null ? $"Approved by {ApprovedBy}"
        : NeedsApproval ? "Above the approval limit: the Admin must approve it"
        : "";
    public long BankAccountId { get; set; }
}