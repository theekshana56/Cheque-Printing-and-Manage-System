using Avalonia.Controls;
using Dapper;

namespace Cheque.Mac.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        var hour = DateTime.Now.Hour;
        var part = hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
        GreetingText.Text = $"{part}, {Session.DisplayName}";
        DateText.Text = DateTime.Today.ToString("dddd, d MMMM yyyy");

        // A first look at the company's data, read with the same code as the Windows version
        try
        {
            using var c = Db.Open();
            var cheques = c.ExecuteScalar<long>("SELECT COUNT(*) FROM cheque");
            var payees = c.ExecuteScalar<long>("SELECT COUNT(*) FROM payee WHERE is_active = 1");
            var accounts = c.ExecuteScalar<long>("SELECT COUNT(*) FROM bank_account WHERE is_active = 1");
            CountsText.Text = $"In this company: {cheques} cheques, {payees} payees, {accounts} bank accounts.";
        }
        catch (Exception ex) { CountsText.Text = "Could not read the company's data: " + ex.Message; }
    }
}
