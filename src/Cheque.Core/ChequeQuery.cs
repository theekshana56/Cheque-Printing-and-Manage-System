namespace Cheque.Core;

// What "Find" looks for (like QuickBooks' Find): every box that is filled in must match; empty boxes are ignored
public class ChequeQuery
{
    public string? Payee { get; set; }          // part of the payee's name
    public string? Number { get; set; }         // part of the cheque number, e.g. 123 or 000123
    public string? Invoice { get; set; }        // part of the invoice number or the memo
    public DateTime? From { get; set; }         // cheque date, first day included
    public DateTime? To { get; set; }           // cheque date, last day included
    public long? MinCents { get; set; }
    public long? MaxCents { get; set; }
    public string? Status { get; set; }         // "DRAFT", "PRINTED", "VOID" or null for any
    // At the bank: "WAITING", "CLEARED" (confirmed or automatic), "AUTO" (cleared automatically only), "RETURNED" or null
    public string? BankStatus { get; set; }
    public DateTime? ClearFrom { get; set; }    // the date it cleared or came back, first day included
    public DateTime? ClearTo { get; set; }
    public string? ReturnReason { get; set; }   // a code of ChequeRules.ReturnReasons
    public long? BankAccountId { get; set; }
    public int Limit { get; set; } = 1000;
}
