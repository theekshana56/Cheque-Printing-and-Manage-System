using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cheque.Core;

namespace Cheque.App;

public partial class ChequesPage : UserControl
{
    private bool _writeNew;
    private FindRequest? _request;

    // The bank account whose cheques are shown (each bank on its own tab). It stays chosen while the program is open.
    private static long? _bankId;
    private bool _firstLoad = true;

    // Only the Admin sees "Delete" on unprinted drafts
    public bool IsAdmin { get; } = Session.Role == "admin";
    // Cleared and returned, and bank statements: the Admin, or a role that allows it (user roles)
    public bool CanBank { get; } = Perms.Can(Permissions.BankStatus);
    // Approving large cheques: the Admin, or a role that allows it
    public bool CanApprove { get; } = Perms.Can(Permissions.ChequeApprove);

    // status: open with this filter ("DRAFT", "PRINTED", "VOID"); writeNew: open "Write cheque" straight away;
    // request: what Find asked for (open a cheque, write one for a payee, show a payee's cheques)
    public ChequesPage(string? status = null, bool writeNew = false, FindRequest? request = null)
    {
        InitializeComponent();
        BankBar.Visibility = CanBank ? Visibility.Visible : Visibility.Collapsed;
        if (CanBank)
        {
            // A tick box in the heading chooses all the cheques shown, or none
            _allTick = new CheckBox { Focusable = false, ToolTip = "Choose all the cheques shown", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 0, 0) };     // lines up with the row boxes
            _allTick.PreviewMouseLeftButtonDown += (_, args) =>
            {
                args.Handled = true;
                if (ChequeGrid.Items.Count > 0 && ChequeGrid.SelectedItems.Count == ChequeGrid.Items.Count) ChequeGrid.UnselectAll();
                else ChequeGrid.SelectAll();
            };
            SelectColumn.Header = _allTick;
            SelectColumn.Visibility = Visibility.Visible;
        }
        _writeNew = writeNew;
        _request = request;
        if (request?.Action == "search") SearchBox.Text = request.Text ?? "";
        switch (status)
        {
            case "DRAFT": ChipDraft.IsChecked = true; break;
            case "PRINTED": case "WAITING": ChipWaiting.IsChecked = true; break;
            case "CLEARED": ChipCleared.IsChecked = true; break;
            case "AUTO": ChipCleared.IsChecked = true; SearchBox.Text = "auto"; break;     // cleared automatically only
            case "RETURNED": ChipReturned.IsChecked = true; break;
            case "VOID": ChipVoid.IsChecked = true; break;
        }
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        Reload();
        if (_writeNew)
        {
            _writeNew = false;
            Dispatcher.BeginInvoke(new Action(() => OpenEditor(null)), DispatcherPriority.ContextIdle);
        }
        if (_request is { } request)
        {
            _request = null;
            Dispatcher.BeginInvoke(new Action(() => DoFound(request)), DispatcherPriority.ContextIdle);
        }
    }

    // Carries out what was chosen in Find
    private void DoFound(FindRequest request)
    {
        if (request.Action == "search") return;
        if (request.Action == "write")
        {
            OpenEditor(null, request.Prefill);
            return;
        }

        var r = AppDb.Cheques().Get(request.Id);
        if (r == null) return;
        if (r.BankAccountId != _bankId)
        {
            _bankId = r.BankAccountId;                       // the cheque's own bank
            Reload();
        }
        ChequeGrid.SelectedItem = (ChequeGrid.ItemsSource as System.Collections.IEnumerable)?
            .OfType<ChequeRow>().FirstOrDefault(x => x.Id == r.Id);
        if (ChequeGrid.SelectedItem != null) ChequeGrid.ScrollIntoView(ChequeGrid.SelectedItem);

        switch (request.Action)
        {
            case "edit" when r.CanEdit:
                OpenEditor(r);
                break;
            case "void" when r.Status != "VOID":
                StartVoid(r, null);
                break;
            case "reprint" when r.Status == "PRINTED":
                ShowPreview(r, true);
                break;
            default:
                if (r.CanEdit && request.Action == "open") OpenEditor(r);
                else ShowPreview(r);
                break;
        }
    }

    // ===== One tab for each bank account =====

    // Builds the tabs and returns the cheques of the chosen bank (the latest 500)
    private List<ChequeRow> ShowBankTabs(List<ChequeRow> all)
    {
        var counts = all.GroupBy(r => r.BankAccountId).ToDictionary(g => g.Key, g => g.Count());
        // Closed accounts only when they have cheques to show
        var accounts = AppDb.BankAccounts().ListAccounts(true)
            .Where(a => a.IsActive || counts.ContainsKey(a.Id) || a.Id == _bankId).ToList();

        // The bank chosen before; on opening, a bank that has cheques to show (for example drafts from "Print drafts")
        if (_bankId == null || accounts.All(a => a.Id != _bankId) ||
            (_firstLoad && !counts.ContainsKey(_bankId.Value) && counts.Count > 0))
            _bankId = accounts.FirstOrDefault(a => counts.ContainsKey(a.Id))?.Id ?? accounts.FirstOrDefault()?.Id;
        _firstLoad = false;

        BankTabs.Children.Clear();
        foreach (var a in accounts) BankTabs.Children.Add(BankTab(a, counts.TryGetValue(a.Id, out var n) ? n : 0));
        BankTabs.Visibility = accounts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // The bank is on the tab, so the column is not needed
        BankColumn.Visibility = accounts.Count > 0 ? Visibility.Collapsed : Visibility.Visible;

        var shown = _bankId is long id && accounts.Count > 0 ? all.Where(r => r.BankAccountId == id) : all;
        return shown.Take(500).ToList();
    }

    private static Brush Hex(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    // A tab in the bank's own colour: its name, the last four digits and how many cheques it has in this view
    private Border BankTab(BankAccount a, int count)
    {
        var chosen = a.Id == _bankId;
        var colours = BankColours.For(a.BankName);
        var ink = Hex(colours.Ink);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = ink, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock
        {
            Text = a.BankName, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = chosen ? ink : Hex("#344054")
        });
        if (a.NumberMasked.Length > 0)
            row.Children.Add(new TextBlock { Text = "  " + a.NumberMasked, FontSize = 12, Foreground = Hex("#667085"), VerticalAlignment = VerticalAlignment.Center });
        if (!a.IsActive)
            row.Children.Add(new TextBlock { Text = "  (closed)", FontSize = 11, Foreground = Hex("#98A2B3"), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(10, 0, 0, 0),
            Background = chosen ? ink : Hex("#F2F4F7"), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = count.ToString(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = chosen ? Brushes.White : Hex("#475467") }
        });

        var tab = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8, 12, 8),
            Margin = new Thickness(0, 0, 8, 8),
            Background = chosen ? Hex(colours.Tint) : Brushes.White,
            BorderBrush = chosen ? ink : Hex("#D0D5DD"),
            BorderThickness = new Thickness(chosen ? 1.5 : 1),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"{a.BankName}{(string.IsNullOrWhiteSpace(a.Branch) ? "" : ", " + a.Branch)}  \u00B7  {a.AccountName}"
        };
        if (!chosen)
        {
            tab.MouseEnter += (_, _) => tab.BorderBrush = ink;
            tab.MouseLeave += (_, _) => tab.BorderBrush = Hex("#D0D5DD");
        }
        tab.MouseLeftButtonUp += (_, _) =>
        {
            if (_bankId == a.Id) return;
            _bankId = a.Id;
            ChequeGrid.UnselectAll();
            Reload();
        };
        return tab;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Reload();
    }

    private string? SelectedStatus()
    {
        if (ChipDraft.IsChecked == true) return "DRAFT";
        if (ChipWaiting.IsChecked == true) return "WAITING";
        if (ChipCleared.IsChecked == true) return "CLEARED";
        if (ChipReturned.IsChecked == true) return "RETURNED";
        if (ChipVoid.IsChecked == true) return "VOID";
        return null;
    }

    private void Reload()
    {
        try
        {
            // Every bank's matching cheques are read once: the tabs show how many each bank has, the list shows one bank
            var all = AppDb.Cheques().List(SearchBox.Text, SelectedStatus(), 5000);
            var list = ShowBankTabs(all);
            ChequeGrid.ItemsSource = list;

            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var notVoid = list.Where(r => r.Status != "VOID").ToList();
            SummaryText.Text = list.Count == 0
                ? ""
                : $"{list.Count} {(list.Count == 1 ? "cheque" : "cheques")}" +
                  (list.Count >= 500 ? " (the latest 500)" : "") +
                  $"  \u00B7  {Money.Currency} {Money.Format(notVoid.Sum(r => r.AmountCents ?? 0))} not counting void ones" +
                  (list.Any(r => r.IsWaiting)
                      ? $"  \u00B7  {Money.Currency} {Money.Format(list.Where(r => r.IsWaiting).Sum(r => r.AmountCents ?? 0))} waiting to clear"
                      : "");
            UpdateBankBar();
            EmptyText.Text = (SearchBox.Text.Trim().Length > 0 || SelectedStatus() != null)
                ? "No cheques match your filters."
                : "No cheques yet. Click “Write cheque” to write the first one.";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load cheques: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenEditor(ChequeRow? cheque, ChequePrefill? prefill = null)
    {
        // A role that may not write cheques: a new one is refused, a draft opens in the preview instead
        if (!Perms.Can(Permissions.ChequeWrite))
        {
            if (cheque == null) Perms.Check(Permissions.ChequeWrite, this);
            else ShowPreview(cheque);
            return;
        }
        var win = new ChequeEditWindow(cheque, prefill) { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
        if (win.ShowDialog() != true) return;
        // A cheque written on another bank: go to that bank's tab, so it is seen in the list
        if (win.SavedChequeId is long savedId && AppDb.Cheques().Get(savedId) is { } written) _bankId = written.BankAccountId;
        Reload();

        // "Save and print": show the print preview of the cheque that was just saved, with its Print button
        if (win.PrintAfterSave && win.SavedChequeId is long id &&
            AppDb.Cheques().Get(id) is { Status: "DRAFT" } saved)
            ShowPreview(saved);
    }

    private void Write_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

    // "More" next to "Write cheque": the less used ways of adding to the cheque list
    // The menu card lines up with the right edge of the buttons (its own margin leaves room for the shadow)
    private void HeaderMore_Click(object sender, RoutedEventArgs e)
    {
        MorePopup.HorizontalOffset = HeaderButtons.ActualWidth - (340 + 12 + 12) + 12;
        MorePopup.IsOpen = !MorePopup.IsOpen;
    }

    private void MenuHandwritten_Click(object sender, RoutedEventArgs e)
    {
        MorePopup.IsOpen = false;
        Handwritten_Click(sender, e);
    }

    private void MenuSpoil_Click(object sender, RoutedEventArgs e)
    {
        MorePopup.IsOpen = false;
        Spoil_Click(sender, e);
    }

    // A blank leaf that was filled in by hand: recorded from the photo the client sent
    private void Handwritten_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
        var win = new HandwrittenChequeWindow { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
        if (win.ShowDialog() == true) Reload();
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r && r.CanEdit) OpenEditor(r);
    }

    // Double-click: a draft opens for editing, a printed or void cheque opens in the preview
    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ChequeGrid.SelectedItem is not ChequeRow r ||
            e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase) return;
        if (r.CanEdit) OpenEditor(r);
        else ShowPreview(r);
    }

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r) ShowPreview(r);
    }

    // The print preview. From there the person can print straight away, or go back to edit the draft.
    private void ShowPreview(ChequeRow r, bool reprint = false)
    {
        var win = new ChequePreviewWindow(r, reprint) { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
        win.ShowDialog();
        Reload();

        if (win.WantsVoid) StartVoid(r, "MISPRINT");                // the leaf was spoiled while printing
        else if (win.WantsEdit && AppDb.Cheques().Get(r.Id) is { CanEdit: true } draft) OpenEditor(draft);
    }

    // Admin only: deletes an unprinted draft, so its cheque number (its leaf) is used for the next cheque
    private void DeleteDraft(ChequeRow r)
    {
        if (!IsAdmin || !r.CanEdit) return;

        var answer = MessageBox.Show(Window.GetWindow(this),
            $"Delete draft cheque No. {r.NumberText}?\n\n{r.PayeeText}  \u00B7  {Money.Currency} {r.AmountText}  \u00B7  {r.BankText}\n\n" +
            $"The draft is removed and number {r.NumberText} is used for the next cheque written from this book, " +
            "so keep that leaf in the cheque book. This is recorded in the activity log.",
            "Delete draft", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            AppDb.Cheques().DeleteDraft(r.Id);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Delete draft", MessageBoxButton.OK, MessageBoxImage.Warning);
            Reload();
        }
    }

    // ===== At the bank (Admin only) =====

    private List<ChequeRow> Selected => ChequeGrid.SelectedItems.OfType<ChequeRow>().ToList();

    private CheckBox? _allTick;

    // A tick box adds or removes its row from the chosen ones, keeping the others chosen
    private void RowTick_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        DependencyObject? d = (DependencyObject)sender;
        while (d != null && d is not DataGridRow) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        if (d is DataGridRow row) row.IsSelected = !row.IsSelected;
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_allTick != null)
        {
            var chosen = ChequeGrid.SelectedItems.Count;
            _allTick.IsChecked = chosen == 0 ? (bool?)false : chosen == ChequeGrid.Items.Count ? true : null;     // some: half ticked
        }
        UpdateBankBar();
    }

    private void UpdateBankBar()
    {
        if (!CanBank) return;
        var sel = Selected;
        var waiting = sel.Count(r => r.CanMarkAtBank);
        ClearedButton.IsEnabled = waiting > 0;
        ClearedButton.Content = waiting > 1 ? $"Mark {waiting} cleared" : "Mark cleared";
        ReturnedButton.IsEnabled = sel.Count == 1 && sel[0].CanMarkAtBank;
        UndoBankButton.IsEnabled = sel.Count == 1 && sel[0].ClearStatus != null && sel[0].Status == "PRINTED";
    }

    private void OpenBankStatus(IEnumerable<ChequeRow> cheques, bool returned)
    {
        if (!CanBank) return;
        var list = cheques.Where(r => r.CanMarkAtBank).ToList();
        if (list.Count == 0) return;
        var win = new BankStatusWindow(list, returned) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void RowCleared_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r) OpenBankStatus(new[] { r }, false);
    }

    private void MarkCleared_Click(object sender, RoutedEventArgs e) => OpenBankStatus(Selected, false);

    private void MarkReturned_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { Count: 1 } sel) OpenBankStatus(sel, true);
    }

    private void UndoBank_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { Count: 1 } sel) UndoBank(sel[0]);
    }

    private void UndoBank(ChequeRow r)
    {
        if (!CanBank || r.ClearStatus == null || r.Status != "PRINTED") return;
        var what = r.IsAutoCleared ? "not paid yet" : r.IsCleared ? "cleared" : "returned";
        var question = r.IsAutoCleared
            ? $"It was taken as cleared automatically on {r.ClearDate}, but the money has not left the account yet.\n\n" +
              "Mark it not paid yet? It waits at the bank again and is not cleared automatically again: mark it cleared " +
              "or returned yourself when the bank statement shows it."
            : $"It is marked {what} on {r.ClearDate}. Undo this, so it is waiting at the bank again?\n\n" +
              "The earlier mark stays in the activity log.";
        if (MessageBox.Show(Window.GetWindow(this),
                $"Cheque No. {r.NumberText}  \u00B7  {r.PayeeText}  \u00B7  {Money.Currency} {r.AmountText}\n\n" + question,
                r.IsAutoCleared ? "Not paid yet" : "Undo " + what, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            AppDb.Cheques().UndoBankStatus(r.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Undo " + what, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Reload();
    }

    // "More": everything else that can be done with this cheque, in a small menu, so the table stays narrow
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || button.DataContext is not ChequeRow r) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string text, Action action, bool danger = false)
        {
            var item = new MenuItem { Header = text };
            if (danger) item.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        if (r.CanEdit && Perms.Can(Permissions.ChequeWrite)) Add("Edit", () => OpenEditor(r));
        Add(r.HasAttachments ? $"Invoice and files ({r.AttachmentCount})…" : "Invoice and files…", () => ShowDetails(r));
        if (CanApprove && r.NeedsApproval) Add("Approve (large cheque)", () => Approve(r));
        if (r.Status == "PRINTED" && r.IsReturned && Perms.Can(Permissions.ChequeWrite) && Perms.Can(Permissions.ChequeVoid))
            Add("Void and write a replacement…", () => ReplaceReturned(r));
        if (r.CanReprint && Perms.Can(Permissions.ChequeReprint)) Add("Reprint (paper jam or blank print)", () => StartPrint(r, true));
        if (CanBank && r.CanMarkAtBank)
        {
            Add(r.IsAutoCleared ? "Confirm cleared…" : "Mark cleared…", () => OpenBankStatus(new[] { r }, false));
            Add("Mark returned…", () => OpenBankStatus(new[] { r }, true));
        }
        if (CanBank && r.Status == "PRINTED" && r.ClearStatus != null)
            Add(r.IsAutoCleared ? "Not paid yet" : r.IsCleared ? "Undo cleared" : "Undo returned", () => UndoBank(r));
        if (r.Status != "VOID" && !r.IsCleared && Perms.Can(Permissions.ChequeVoid))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            Add("Void…", () => StartVoid(r, null), true);
        }
        if (IsAdmin && r.CanEdit) Add("Delete draft…", () => DeleteDraft(r), true);

        if (menu.Items.Count == 0) Add("Nothing more for this cheque", () => { });
        menu.IsOpen = true;
    }

    // The invoice number, memo and attached files, for any cheque (the invoice often arrives after printing)
    private void ShowDetails(ChequeRow r)
    {
        var win = new ChequeDetailsWindow(r) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void Void_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r) StartVoid(r, null);
    }

    private void StartVoid(ChequeRow r, string? presetReason)
    {
        if (!Perms.Check(Permissions.ChequeVoid, this)) return;
        var summary = $"Cheque No. {r.NumberText}  \u00B7  {r.PayeeText}  \u00B7  {Money.Currency} {r.AmountText}  \u00B7  {r.BankText}";
        string? warning = r.Status == "PRINTED"
            ? "This cheque has already been printed. Make sure the paper cheque is destroyed or marked as cancelled. " +
              "Voiding a printed cheque is highlighted for the Admin."
            : null;

        var win = new VoidWindow("Void cheque", summary, warning,
                                 (_, code, note) => AppDb.Cheques().Void(r.Id, code, note), null, presetReason)
        { Owner = Window.GetWindow(this) };

        if (win.ShowDialog() == true) Reload();
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ChequeRow r || r.Status != "DRAFT") return;
        if (!Perms.Check(Permissions.ChequePrint, this)) return;
        if (r.NeedsApproval && !CanApprove)
        {
            MessageBox.Show(Window.GetWindow(this),
                $"Cheque No. {r.NumberText} ({Money.Currency} {r.AmountText}) is above the approval limit.\n\n" +
                "The Admin has been told and must approve it before it can be printed.",
                "Needs approval", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ShowPreview(r);   // preview first
    }

    // ===== Large cheques: the Admin approves =====

    private void Approve(ChequeRow r)
    {
        if (!CanApprove) return;
        if (MessageBox.Show(Window.GetWindow(this),
                $"Approve cheque No. {r.NumberText}?\n\n{r.PayeeText}  \u00B7  {Money.Currency} {r.AmountText}  \u00B7  {r.BankText}\n" +
                $"Written by {r.CreatedBy}.\n\nIt can then be printed. If it is changed, it needs approving again.",
                "Approve cheque", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { AppDb.Cheques().Approve(r.Id); }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, "Approve cheque", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Reload();
    }

    // ===== Returned cheques: void it and write a new one for the same payee =====

    private void ReplaceReturned(ChequeRow r)
    {
        if (!Perms.Check(Permissions.ChequeWrite, this) || !Perms.Check(Permissions.ChequeVoid, this)) return;
        if (MessageBox.Show(Window.GetWindow(this),
                $"Cheque No. {r.NumberText} was returned by the bank.\n\n{r.PayeeText}  \u00B7  {Money.Currency} {r.AmountText}\n\n" +
                "A new cheque opens with the same payee, amount and bank, dated today. When you save it, the returned " +
                "cheque is voided and linked to the new one. Destroy the returned paper cheque.",
                "Replace returned cheque", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;

        var prefill = new ChequePrefill
        {
            PayeeId = r.PayeeId ?? 0,
            AmountCents = r.AmountCents ?? 0,
            Date = DateTime.Today,
            BankAccountId = r.BankAccountId,
            InvoiceRef = r.InvoiceRef,
            Memo = r.Memo
        };
        var win = new ChequeEditWindow(null, prefill) { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
        if (win.ShowDialog() != true || win.SavedChequeId is not long newId) return;

        try { AppDb.Cheques().ReplaceReturned(r.Id, newId); }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "The new cheque was saved, but the returned one could not be voided: " + ex.Message,
                            "Replace returned cheque", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Reload();
        if (win.PrintAfterSave && AppDb.Cheques().Get(newId) is { Status: "DRAFT" } saved) ShowPreview(saved);
    }

    // ===== Bank statement (Admin only) =====

    private void ImportStatement_Click(object sender, RoutedEventArgs e)
    {
        if (!CanBank) return;
        var win = new StatementImportWindow { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    // A printed cheque that jammed or came out blank: print it again on the same leaf
    private void Reprint_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r && r.Status == "PRINTED") StartPrint(r, true);
    }

    // Printing happens on the print preview screen (one screen: preview, choices and the Print button)
    private void StartPrint(ChequeRow r, bool reprint = false) => ShowPreview(r, reprint);

    private void Spoil_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.ChequeVoid, this)) return;
        var books = AppDb.Cheques().OpenBooks();
        if (books.Count == 0)
        {
            MessageBox.Show("There is no cheque book with unused numbers.", "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var win = new VoidWindow("Skip a damaged leaf",
            "Use this when a blank cheque leaf is torn, spoiled or lost. Its number is recorded as void, " +
            "so the cheque book has no unexplained gaps.",
            null,
            (bookId, code, note) => AppDb.Cheques().SpoilNextLeaf(bookId!.Value, code, note),
            books)
        { Owner = Window.GetWindow(this) };

        if (win.ShowDialog() == true) Reload();
    }
}