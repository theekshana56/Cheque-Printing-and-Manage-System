using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cheque.Core;

namespace Cheque.Mac.Views;

public partial class PayeesView : UserControl
{
    public PayeesView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Reload();
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private void Filter_Changed(object? sender, RoutedEventArgs e) => Reload();
    private void Search_Changed(object? sender, TextChangedEventArgs e) => Reload();

    private void Reload()
    {
        try
        {
            var search = SearchBox.Text ?? "";
            var list = Db.Payees().Search(search, InactiveCheck.IsChecked == true);
            PayeeGrid.ItemsSource = list;
            EmptyText.IsVisible = list.Count == 0;
            EmptyText.Text = search.Trim().Length > 0
                ? "No payees match your search."
                : "No payees yet. Click \"Add payee\" to create the first one.";
            SummaryText.Text = list.Count == 0 ? "" : $"{list.Count} {(list.Count == 1 ? "payee" : "payees")}";
        }
        catch (Exception ex) { SummaryText.Text = "Could not load payees: " + ex.Message; }
    }

    private async Task Open(Payee? payee)
    {
        var win = new PayeeEditWindow(payee);
        await win.ShowDialog(Owner);
        if (win.Saved) Reload();
    }

    private async void Add_Click(object? sender, RoutedEventArgs e) => await Open(null);

    private async void Edit_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Payee p) await Open(p);
    }

    private async void Grid_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (e.Source is Control c && c.FindAncestorOfType<Button>(true) != null) return;
        if (PayeeGrid.SelectedItem is Payee p) await Open(p);
    }

    private async void Toggle_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Payee p) return;
        if (p.IsActive && !await Dialogs.YesNo(Owner,
                $"Deactivate \"{p.Name}\"?\n\nThey will no longer appear when you write new cheques. " +
                "Existing cheques are not affected, and you can reactivate them any time.", "Deactivate payee")) return;
        try
        {
            Db.Payees().SetActive(p.Id, !p.IsActive);
            Reload();
        }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message); }
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Files.PickOpen(Owner, "Choose the payee list", Files.Excel, Files.Csv);
        if (path == null) return;
        try
        {
            var plan = PayeeImport.Parse(TableReader.Read(path));
            if (plan.ToAdd.Count == 0)
            {
                await Dialogs.Info(Owner, "No payees could be read from this file.\n\n" + Summary(plan, 5), "Import payees");
                return;
            }

            var sample = string.Join("\n", plan.ToAdd.Take(5).Select(p => "  \u2022 " + p.Name));
            var more = plan.ToAdd.Count > 5 ? $"\n  \u2026 and {plan.ToAdd.Count - 5} more" : "";
            if (!await Dialogs.YesNo(Owner,
                    $"Found {plan.ToAdd.Count} payee(s) in the file:\n{sample}{more}\n\n" +
                    "Names that already exist are left as they are.\n" + Summary(plan, 5) + "\nImport them now?",
                    "Import payees")) return;

            var result = Db.Payees().Import(plan.ToAdd, Path.GetFileName(path));
            Reload();
            await Dialogs.Info(Owner, $"{result.Added} payee(s) added. {result.AlreadyExisted} already existed.", "Import payees");
        }
        catch (Exception ex) { await Dialogs.Warn(Owner, "Could not import: " + ex.Message, "Import payees"); }
    }

    private static string Summary(PayeeImportPlan plan, int maxProblems)
    {
        var lines = plan.Problems.Take(maxProblems).ToList();
        if (plan.Problems.Count > maxProblems) lines.Add($"\u2026 and {plan.Problems.Count - maxProblems} more skipped rows.");
        if (plan.RepeatedInFile > 0) lines.Add($"{plan.RepeatedInFile} repeated name(s) in the file will be added once.");
        return lines.Count == 0 ? "" : string.Join("\n", lines) + "\n";
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
        => await Files.Export(Owner, "Payees", "Payee list", () => ExportTables.Payees(Db.Payees().Search("", true)));
}
