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

    public bool CanEdit => Status == "DRAFT" && PrintSentAt == null;

    // Used by the screens only
    public string NumberText => Number.ToString("D6");
    public string BankLabel => $"{BankName} ****{Last4}";
    public string BankText => $"{BankName} \u2022\u2022\u2022\u2022 {Last4}";
    public string PayeeText => PayeeName ?? "\u2014";
    public string AmountText => AmountCents is long c ? Money.Format(c) : "\u2014";
    public string DateText => ChequeDate ?? "\u2014";
    public bool IsDraft => Status == "DRAFT";
    public bool IsPrinted => Status == "PRINTED";
    public bool IsVoid => Status == "VOID";
    public string StatusText => Status switch { "DRAFT" => "Draft", "PRINTED" => "Printed", "VOID" => "Void", _ => Status };
    public string ReasonText => ChequeRules.FindVoidReason(VoidReason)?.Text ?? "";
    public long BankAccountId { get; set; }
}