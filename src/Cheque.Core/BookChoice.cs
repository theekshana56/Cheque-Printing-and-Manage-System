namespace Cheque.Core;

// A cheque book that can still be used, for the "which book?" list
public class BookChoice
{
    public long BookId { get; set; }
    public long BankAccountId { get; set; }
    public string AccountText { get; set; } = "";
    public int NextNumber { get; set; }
    public int Left { get; set; }

    public string Text => $"{AccountText}  \u00B7  next {NextNumber:D6}  ({Left} left)";
}