using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

public partial class PayeeEditWindow : Window
{
    private readonly Payee _payee;
    private readonly bool _isNew;

    public bool Saved { get; private set; }

    public PayeeEditWindow() : this(null) { }

    public PayeeEditWindow(Payee? existing)
    {
        InitializeComponent();
        _isNew = existing == null;

        // Work on a copy so Cancel leaves the list untouched
        _payee = existing == null
            ? new Payee()
            : new Payee
            {
                Id = existing.Id,
                Name = existing.Name,
                Contact = existing.Contact,
                Email = existing.Email,
                Notes = existing.Notes,
                IsActive = existing.IsActive
            };

        Title = HeadingText.Text = _isNew ? "Add payee" : "Edit payee";
        NameBox.Text = _payee.Name;
        ContactBox.Text = _payee.Contact ?? "";
        EmailBox.Text = _payee.Email ?? "";
        NotesBox.Text = _payee.Notes ?? "";

        Opened += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private static string? Clean(string? s)
    {
        s = (s ?? "").Trim();
        return s.Length == 0 ? null : s;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        _payee.Name = (NameBox.Text ?? "").Trim();
        _payee.Contact = Clean(ContactBox.Text);
        _payee.Email = Clean(EmailBox.Text);
        _payee.Notes = Clean(NotesBox.Text);

        try
        {
            var service = Db.Payees();
            if (_isNew) service.Add(_payee); else service.Update(_payee);
            Saved = true;
            Close();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
