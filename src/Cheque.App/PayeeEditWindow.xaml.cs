using System.Windows;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class PayeeEditWindow : Window
{
    private readonly Payee _payee;
    private readonly PayeeService _service;
    private readonly bool _isNew;

    public PayeeEditWindow(Payee? existing, PayeeService service)
    {
        InitializeComponent();
        _service = service;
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

        HeadingText.Text = _isNew ? "Add payee" : "Edit payee";
        NameBox.Text = _payee.Name;
        ContactBox.Text = _payee.Contact ?? "";
        EmailBox.Text = _payee.Email ?? "";
        NotesBox.Text = _payee.Notes ?? "";

        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private static string? Clean(string s)
    {
        s = s.Trim();
        return s.Length == 0 ? null : s;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        _payee.Name = NameBox.Text.Trim();
        _payee.Contact = Clean(ContactBox.Text);
        _payee.Email = Clean(EmailBox.Text);
        _payee.Notes = Clean(NotesBox.Text);

        try
        {
            if (_isNew) _service.Add(_payee); else _service.Update(_payee);
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}