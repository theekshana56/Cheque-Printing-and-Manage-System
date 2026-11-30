using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Cheque.Mac.Views;

public partial class MainWindow : Window
{
    // True when the person signed out (the sign-in window comes back); false when the window was closed (quit)
    public bool SignedOut { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Title = $"{MacPaths.CompanyName} - Cheque System";
        CompanyTopText.Text = MacPaths.CompanyName;
        WhereTopText.Text = "Data on this Mac";
        UserText.Text = Session.DisplayName;
        RoleText.Text = Session.IsAdmin ? "Admin" : "Accountant";
        VersionText.Text = "Version " + Ui.Version;
        GoTo("home");
    }

    private Control GoTo(string page)
    {
        Control view = page switch
        {
            "cheques" => new ChequesView(),
            "payees" => new PayeesView(),
            "banks" => new BankAccountsView(),
            "printtest" => new PrintTestView(),
            _ => new HomeView()
        };
        PageHost.Content = view;
        foreach (var nav in new[] { HomeNav, ChequesNav, PayeesNav, BanksNav, PrintTestNav })
            nav.Classes.Set("selected", (string?)nav.Tag == page);
        return view;
    }

    // Cmd+F on a Mac (Ctrl+F on Windows) opens Find from any page
    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.F && (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)))
        {
            e.Handled = true;
            await OpenFind();
        }
    }

    private async void Find_Click(object? sender, RoutedEventArgs e) => await OpenFind();

    private bool _findOpen;

    private async Task OpenFind()
    {
        if (_findOpen) return;
        _findOpen = true;
        try
        {
            var win = new FindWindow();
            await win.ShowDialog(this);
            if (win.ChosenId is long id && GoTo("cheques") is ChequesView cheques) await cheques.Show(id);
        }
        finally { _findOpen = false; }
    }

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string page }) GoTo(page);
    }

    private async void SignOut_Click(object? sender, RoutedEventArgs e)
    {
        if (!await Dialogs.YesNo(this, "Sign out now?", "Sign out")) return;
        SignedOut = true;
        Close();
    }
}
