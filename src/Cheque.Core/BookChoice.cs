using System.ComponentModel;

namespace Cheque.Core;

// A cheque book that can still be used, for the "which book?" list
public class BookChoice : INotifyPropertyChanged
{
    public long BookId { get; set; }
    public long BankAccountId { get; set; }
    public string AccountText { get; set; } = "";
    public string BankName { get; set; } = "";       // for the cheque leaf on screen
    public string? Branch { get; set; }
    public string? Last4 { get; set; }
    public int NextNumber { get; set; }
    public int Left { get; set; }

    // The number the Admin is typing for the new cheque instead of the next one: the list follows it as it is typed
    private int? _chosenNumber;
    private bool _chosenUsable = true;

    public int? ChosenNumber
    {
        get => _chosenNumber;
        set { if (_chosenNumber != value) { _chosenNumber = value; Changed(); } }
    }

    // False while the typed number cannot be used (not in the book, or its leaf is used already)
    public bool ChosenUsable
    {
        get => _chosenUsable;
        set { if (_chosenUsable != value) { _chosenUsable = value; Changed(); } }
    }

    public string Text => ChosenNumber is int n
        ? $"{AccountText}  \u00B7  No. {n:D6} {(ChosenUsable ? "(changed)" : "(cannot be used)")}  ({Left} left)"
        : $"{AccountText}  \u00B7  next {NextNumber:D6}  ({Left} left)";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChosenNumber)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
    }
}
