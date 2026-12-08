using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;

namespace Cheque.App;

public partial class PayeesPage : UserControl
{
    public PayeesPage() { InitializeComponent(); }

    private void Page_Loaded(object sender, RoutedEventArgs e) => Reload();

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Reload();
    }

    private void Reload()
    {
        try
        {
            var list = AppDb.Payees().Search(SearchBox.Text, InactiveCheck.IsChecked == true);
            PayeeGrid.ItemsSource = list;
            CountText.Text = list.Count == 1 ? "1 payee" : $"{list.Count} payees";

            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = SearchBox.Text.Trim().Length > 0
                ? "No payees match your search."
                : "No payees yet. Click “Add payee” to create the first one.";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load payees: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Open(Payee? payee)
    {
        if (!Perms.Check(Permissions.PayeeEdit, this)) return;
        var win = new PayeeEditWindow(payee, AppDb.Payees()) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.PayeeEdit, this)) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the payee list",
            Filter = "Excel or CSV files (*.xlsx;*.csv)|*.xlsx;*.csv|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var plan = PayeeImport.Parse(TableReader.Read(dlg.FileName));
            if (plan.ToAdd.Count == 0)
            {
                MessageBox.Show("No payees could be read from this file.\n\n" + Summary(plan, 5),
                                "Import payees", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sample = string.Join("\n", plan.ToAdd.Take(5).Select(p => "  \u2022 " + p.Name));
            var more = plan.ToAdd.Count > 5 ? $"\n  \u2026 and {plan.ToAdd.Count - 5} more" : "";
            var ask = MessageBox.Show(
                $"Found {plan.ToAdd.Count} payee(s) in the file:\n{sample}{more}\n\n" +
                "Names that already exist are left as they are.\n" + Summary(plan, 5) + "\nImport them now?",
                "Import payees", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;

            var result = AppDb.Payees().Import(plan.ToAdd, System.IO.Path.GetFileName(dlg.FileName));
            Reload();
            MessageBox.Show($"{result.Added} payee(s) added. {result.AlreadyExisted} already existed.",
                            "Import payees", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not import: " + ex.Message, "Import payees",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string Summary(PayeeImportPlan plan, int maxProblems)
    {
        var lines = plan.Problems.Take(maxProblems).ToList();
        if (plan.Problems.Count > maxProblems) lines.Add($"\u2026 and {plan.Problems.Count - maxProblems} more skipped rows.");
        if (plan.RepeatedInFile > 0) lines.Add($"{plan.RepeatedInFile} repeated name(s) in the file will be added once.");
        return lines.Count == 0 ? "" : string.Join("\n", lines) + "\n";
    }

    private void Export_Click(object sender, RoutedEventArgs e)
        => ExportHelper.Run("Payees", "Payee list", () => ExportTables.Payees(AppDb.Payees().Search("", true)));

    private void Add_Click(object sender, RoutedEventArgs e) => Open(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Payee p) Open(p);
    }

    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (PayeeGrid.SelectedItem is Payee p && e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase)
            Open(p);
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.PayeeEdit, this)) return;
        if (((FrameworkElement)sender).DataContext is not Payee p) return;

        if (p.IsActive)
        {
            var answer = MessageBox.Show(
                $"Deactivate “{p.Name}”?\n\nThey will no longer appear when you write new cheques. " +
                "Existing cheques are not affected, and you can reactivate them any time.",
                "Deactivate payee", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        try
        {
            AppDb.Payees().SetActive(p.Id, !p.IsActive);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Only the Admin sees "Delete"
    private void AdminOnly_Loaded(object sender, RoutedEventArgs e)
        => ((FrameworkElement)sender).Visibility = Session.Role == "admin" ? Visibility.Visible : Visibility.Collapsed;

    // Like QuickBooks: a payee can be deleted only when no cheque carries the name.
    // Drafts can be deleted first; printed and void cheques are permanent, so then the payee can only be deactivated.
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Payee p) return;
        const string title = "Delete payee";

        try
        {
            var u = AppDb.Payees().Usage(p.Id);

            if (u.Records > 0)
            {
                var text = $"\u201c{p.Name}\u201d cannot be deleted.\n\n" +
                           $"{u.Records} printed or void cheque(s) carry this name. Those are permanent records, " +
                           "so the payee must stay in the system.";
                if (!p.IsActive)
                {
                    MessageBox.Show(text + "\n\nThis payee is already inactive, so they do not appear when you write new cheques.",
                                    title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                if (MessageBox.Show(text + "\n\nDeactivate them instead, so they no longer appear when you write new cheques?",
                                    title, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    AppDb.Payees().SetActive(p.Id, false);
                    Reload();
                }
                return;
            }

            if (u.Drafts > 0)
            {
                if (MessageBox.Show(
                        $"\u201c{p.Name}\u201d still has {u.Drafts} draft cheque(s).\n\n" +
                        "Delete those drafts first (Cheques \u203a More \u203a Delete draft), or change them to another payee. " +
                        "Then come back and delete the payee.\n\nShow their drafts now?",
                        title, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes
                    && Window.GetWindow(this) is MainWindow main)
                    main.GoTo("cheques", "DRAFT", request: new FindRequest("search", 0, Text: p.Name));
                return;
            }

            var plans = u.Plans > 0 ? $"\n\nTheir {u.Plans} planned payment(s) in the Calendar will be deleted too." : "";
            if (MessageBox.Show(
                    $"Delete \u201c{p.Name}\u201d for good?{plans}\n\nNo cheque carries this name. " +
                    "The activity log keeps a record that the payee was deleted. This cannot be undone.",
                    title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            AppDb.Payees().Delete(p.Id);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}