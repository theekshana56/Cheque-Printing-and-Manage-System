using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cheque.Core;

namespace Cheque.Mac.Views;

public partial class ChequesView : UserControl
{
    // The bank account whose cheques are shown (each bank on its own tab). It stays chosen while the program is open.
    private static long? _bankId;
    private bool _firstLoad = true;

    public ChequesView()
    {
        InitializeComponent();
        BankBar.IsVisible = CanBank;
        ChequeGrid.Columns[0].IsVisible = CanBank;          // the tick boxes
        AttachedToVisualTree += (_, _) => Reload();
    }

    // Only the Admin deletes drafts, approves large cheques and records what the bank did
    public bool IsAdmin => Session.IsAdmin;
    // Cleared and returned, bank statements and approving: the Admin, or a role that allows it (user roles)
    public bool CanBank => Perms.Can(Cheque.Core.Permissions.BankStatus);
    public bool CanApprove => Perms.Can(Cheque.Core.Permissions.ChequeApprove);

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private string? SelectedStatus()
        => ChipDraft.IsChecked == true ? "DRAFT"
         : ChipWaiting.IsChecked == true ? "WAITING"
         : ChipCleared.IsChecked == true ? "CLEARED"
         : ChipReturned.IsChecked == true ? "RETURNED"
         : ChipVoid.IsChecked == true ? "VOID"
         : null;

    private void Filter_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true }) Reload();
    }

    private void Search_Changed(object? sender, TextChangedEventArgs e) => Reload();

    private List<ChequeRow> _shown = new();

    public void Reload()
    {
        try
        {
            var search = SearchBox.Text ?? "";
            // Every bank's matching cheques are read once: the tabs show how many each bank has, the list shows one bank
            var list = ShowBankTabs(Db.Cheques().List(search, SelectedStatus(), 5000));
            _shown = list;
            var ids = list.Select(r => r.Id).ToHashSet();
            _chosen.RemoveWhere(id => !ids.Contains(id));     // only cheques that are still shown stay ticked
            ChequeGrid.ItemsSource = list;
            EmptyText.IsVisible = list.Count == 0;
            EmptyText.Text = search.Trim().Length > 0 || SelectedStatus() != null
                ? "No cheques match your filters."
                : "No cheques yet. Click \"Write cheque\" to write the first one.";

            var notVoid = list.Where(r => r.Status != "VOID").ToList();
            var waiting = list.Where(r => r.IsWaiting).ToList();
            SummaryText.Text = list.Count == 0 ? ""
                : $"{list.Count} {(list.Count == 1 ? "cheque" : "cheques")}" + (list.Count >= 500 ? " (the latest 500)" : "") +
                  $"  ·  {Money.Currency} {Money.Format(notVoid.Sum(r => r.AmountCents ?? 0))} not counting void ones" +
                  (waiting.Count > 0 ? $"  ·  {Money.Currency} {Money.Format(waiting.Sum(r => r.AmountCents ?? 0))} waiting to clear" : "");
            RefreshTicks();
        }
        catch (Exception ex) { SummaryText.Text = "Could not load cheques: " + ex.Message; }
    }

    // ===== One tab for each bank account =====

    // Builds the tabs and returns the cheques of the chosen bank (the latest 500)
    private List<ChequeRow> ShowBankTabs(List<ChequeRow> all)
    {
        var counts = all.GroupBy(r => r.BankAccountId).ToDictionary(g => g.Key, g => g.Count());
        // Closed accounts only when they have cheques to show
        var accounts = Db.BankAccounts().ListAccounts(true)
            .Where(a => a.IsActive || counts.ContainsKey(a.Id) || a.Id == _bankId).ToList();

        // The bank chosen before; on opening, a bank that has cheques to show (for example drafts from "Print drafts")
        if (_bankId == null || accounts.All(a => a.Id != _bankId) ||
            (_firstLoad && !counts.ContainsKey(_bankId.Value) && counts.Count > 0))
            _bankId = accounts.FirstOrDefault(a => counts.ContainsKey(a.Id))?.Id ?? accounts.FirstOrDefault()?.Id;
        _firstLoad = false;

        BankTabs.Children.Clear();
        foreach (var a in accounts) BankTabs.Children.Add(BankTab(a, counts.TryGetValue(a.Id, out var n) ? n : 0));
        BankTabs.IsVisible = accounts.Count > 0;
        // The bank is on the tab, so the column is not needed
        if (ChequeGrid.Columns.FirstOrDefault(col => Equals(col.Header, "Bank")) is { } bankColumn)
            bankColumn.IsVisible = accounts.Count == 0;

        var shown = _bankId is long id && accounts.Count > 0 ? all.Where(r => r.BankAccountId == id) : all;
        return shown.Take(500).ToList();
    }

    // A tab in the bank's own colour: its name, the last four digits and how many cheques it has in this view
    private Border BankTab(BankAccount a, int count)
    {
        var chosen = a.Id == _bankId;
        var colours = BankColours.For(a.BankName);
        var ink = Brush.Parse(colours.Ink);
        var line = Brush.Parse("#D0D5DD");

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = ink, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock
        {
            Text = a.BankName, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = chosen ? ink : Brush.Parse("#344054")
        });
        if (a.NumberMasked.Length > 0)
            row.Children.Add(new TextBlock { Text = "  " + a.NumberMasked, FontSize = 12, Foreground = Brush.Parse("#667085"), VerticalAlignment = VerticalAlignment.Center });
        if (!a.IsActive)
            row.Children.Add(new TextBlock { Text = "  (closed)", FontSize = 11, Foreground = Brush.Parse("#98A2B3"), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1), Margin = new Thickness(10, 0, 0, 0),
            Background = chosen ? ink : Brush.Parse("#F2F4F7"), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = count.ToString(), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = chosen ? Brushes.White : Brush.Parse("#475467") }
        });

        var tab = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8, 12, 8),
            Margin = new Thickness(0, 0, 8, 8),
            Background = chosen ? Brush.Parse(colours.Tint) : Brushes.White,
            BorderBrush = chosen ? ink : line,
            BorderThickness = new Thickness(chosen ? 1.5 : 1),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(tab, $"{a.BankName}{(string.IsNullOrWhiteSpace(a.Branch) ? "" : ", " + a.Branch)}  ·  {a.AccountName}");
        if (!chosen)
        {
            tab.PointerEntered += (_, _) => tab.BorderBrush = ink;
            tab.PointerExited += (_, _) => tab.BorderBrush = line;
        }
        tab.PointerReleased += (_, _) =>
        {
            if (_bankId == a.Id) return;
            _bankId = a.Id;
            Reload();
        };
        return tab;
    }

    // From Home: show one status, or start a new cheque straight away
    public void Start(string? status, bool writeNew)
    {
        (status switch
        {
            "DRAFT" => ChipDraft,
            "PRINTED" or "WAITING" => ChipWaiting,
            "CLEARED" or "AUTO" => ChipCleared,
            "RETURNED" => ChipReturned,
            "VOID" => ChipVoid,
            _ => ChipAll
        }).IsChecked = true;
        if (status == "AUTO") SearchBox.Text = "auto";              // cleared automatically only
        if (writeNew) Avalonia.Threading.Dispatcher.UIThread.Post(async () => await OpenEditor(null));
    }

    // Shows the cheques that match a text, in one status (e.g. a payee's drafts before deleting the payee)
    public void SearchFor(string text, string? status)
    {
        Start(status, false);
        SearchBox.Text = text;
        Reload();
    }

    // Opens a cheque found elsewhere (Find, a notification): a draft opens for editing; others open on the print screen
    public async Task Show(long chequeId)
    {
        var found = Db.Cheques().Get(chequeId);
        if (found == null) return;
        _bankId = found.BankAccountId;                      // the cheque's own bank
        ChipAll.IsChecked = true;
        SearchBox.Text = found.NumberText;          // shows this cheque even when it is older than the latest 500
        Reload();
        var row = (ChequeGrid.ItemsSource as IEnumerable<ChequeRow>)?.FirstOrDefault(r => r.Id == chequeId);
        if (row == null) return;
        ChequeGrid.SelectedItem = row;
        ChequeGrid.ScrollIntoView(row, null);
        if (row.CanEdit) await OpenEditor(row);
        else await ShowPrint(row);
    }

    public async Task OpenEditor(ChequeRow? cheque, ChequePrefill? prefill = null)
    {
        // A role that may not write cheques: a new one is refused, a draft opens on the print screen instead
        if (!Perms.Can(Cheque.Core.Permissions.ChequeWrite))
        {
            if (cheque == null) Perms.Allowed(Cheque.Core.Permissions.ChequeWrite, Owner);
            else await ShowPrint(cheque);
            return;
        }
        var win = new ChequeEditWindow(cheque, prefill);
        await win.ShowDialog(Owner);
        if (!win.Saved) return;
        // A cheque written on another bank: go to that bank's tab, so it is seen in the list
        if (win.SavedChequeId is long savedId && Db.Cheques().Get(savedId) is { } written) _bankId = written.BankAccountId;
        Reload();
        await TellFilesProblem(win);

        // "Save and print": the print screen of the cheque that was just saved
        if (win.PrintAfterSave && win.SavedChequeId is long id && Db.Cheques().Get(id) is { Status: "DRAFT" } saved)
            await ShowPrint(saved);
    }

    // The print screen: preview, choices and the Print button. A printed cheque can be reprinted from there.
    public async Task ShowPrint(ChequeRow r, bool reprint = false)
    {
        var win = new PrintChequeWindow(r, reprint);
        await win.ShowDialog(Owner);
        Reload();
        if (win.WantsVoid) await StartVoid(r, "MISPRINT");                 // the leaf was spoiled while printing
        else if (win.WantsEdit && Db.Cheques().Get(r.Id) is { CanEdit: true } draft) await OpenEditor(draft);
    }

    private async void Print_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ChequeRow r) return;
        if (r.Status == "DRAFT" && !Perms.Allowed(Cheque.Core.Permissions.ChequePrint, Owner)) return;
        if (r.Status == "DRAFT" && r.NeedsApproval && !CanApprove)
        {
            await Dialogs.Info(Owner,
                $"Cheque No. {r.NumberText} ({Money.Currency} {r.AmountText}) is above the approval limit.\n\n" +
                "The Admin has been told and must approve it before it can be printed.", "Needs approval");
            return;
        }
        await ShowPrint(r);
    }

    private async void Write_Click(object? sender, RoutedEventArgs e) => await OpenEditor(null);

    // "More" next to "Write cheque": the less used ways of adding to the cheque list
    private void HeaderMore_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };

        Button Row(string icon, string iconBack, string iconColour, string title, string detail, Action run)
        {
            var row = new Button
            {
                Background = Avalonia.Media.Brushes.Transparent,
                BorderThickness = new Avalonia.Thickness(0),
                CornerRadius = new Avalonia.CornerRadius(8),
                Padding = new Avalonia.Thickness(12, 10),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                Content = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("40,*"),
                    Children =
                    {
                        new Border
                        {
                            Width = 30, Height = 30, CornerRadius = new Avalonia.CornerRadius(8),
                            Background = Avalonia.Media.Brush.Parse(iconBack), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                            Child = new TextBlock
                            {
                                Text = icon, FontSize = 15, Foreground = Avalonia.Media.Brush.Parse(iconColour),
                                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                            }
                        },
                        new StackPanel
                        {
                            [Grid.ColumnProperty] = 1,
                            Children =
                            {
                                new TextBlock { Text = title, FontWeight = Avalonia.Media.FontWeight.SemiBold, FontSize = 14 },
                                new TextBlock { Text = detail, FontSize = 12, Opacity = 0.7, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(0, 2, 0, 0) }
                            }
                        }
                    }
                }
            };
            row.Click += (_, _) => { flyout.Hide(); run(); };
            return row;
        }

        flyout.Content = new StackPanel
        {
            Width = 320,
            Spacing = 2,
            Children =
            {
                Row("\U0001F4F7", "#EEF4FF", "#1D4ED8", "Add handwritten cheque", "A blank leaf filled in by hand: add it from the photo",
                    () => Handwritten_Click(sender, e)),
                Row("\u26A0", "#FEF3F2", "#B42318", "Skip a damaged leaf", "Record a torn or spoiled leaf so its number is not used",
                    () => Spoil_Click(sender, e))
            }
        };
        flyout.ShowAt(button);
    }

    // A blank leaf that was filled in by hand: recorded from the photo the client sent
    private async void Handwritten_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.ChequeWrite, Owner)) return;
        var win = new HandwrittenChequeWindow();
        await win.ShowDialog(Owner);
        if (win.SavedChequeId != null) Reload();
    }

    private async void Grid_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (e.Source is Control c && (c.FindAncestorOfType<Button>(true) != null || c.FindAncestorOfType<CheckBox>(true) != null)) return;
        if (ChequeGrid.SelectedItem is not ChequeRow r) return;
        if (r.CanEdit) await OpenEditor(r);
        else await ShowPrint(r);                                            // a printed or void cheque: look at it
    }

    // ===== More: everything else for this cheque, in a small menu, so the table stays narrow =====

    private void More_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not ChequeRow r) return;
        var menu = new MenuFlyout();
        void Add(string text, Func<Task> action, bool danger = false)
        {
            var item = new MenuItem { Header = text };
            if (danger) item.Foreground = Avalonia.Media.Brush.Parse("#B42318");
            item.Click += async (_, _) => await action();
            menu.Items.Add(item);
        }

        if (r.CanEdit && Perms.Can(Cheque.Core.Permissions.ChequeWrite)) Add("Edit", () => OpenEditor(r));
        Add(r.HasAttachments ? $"Invoice and files ({r.AttachmentCount})…" : "Invoice and files…", () => ShowDetails(r));
        if (CanApprove && r.NeedsApproval) Add("Approve (large cheque)", () => Approve(r));
        if (r.Status == "PRINTED" && r.IsReturned && Perms.Can(Cheque.Core.Permissions.ChequeWrite) && Perms.Can(Cheque.Core.Permissions.ChequeVoid))
            Add("Void and write a replacement…", () => ReplaceReturned(r));
        if (r.CanReprint && Perms.Can(Cheque.Core.Permissions.ChequeReprint)) Add("Reprint (paper jam or blank print)", () => ShowPrint(r, true));
        if (CanBank && r.CanMarkAtBank)
        {
            Add(r.IsAutoCleared ? "Confirm cleared…" : "Mark cleared…", () => OpenBankStatus(new[] { r }, false));
            Add("Mark returned…", () => OpenBankStatus(new[] { r }, true));
        }
        if (CanBank && r.Status == "PRINTED" && r.ClearStatus != null)
            Add(r.IsAutoCleared ? "Not paid yet" : r.IsCleared ? "Undo cleared" : "Undo returned", () => UndoBank(r));
        if (r.Status != "VOID" && !r.IsCleared && Perms.Can(Cheque.Core.Permissions.ChequeVoid))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            Add("Void…", () => StartVoid(r, null), true);
        }
        if (IsAdmin && r.CanEdit) Add("Delete draft…", () => DeleteDraft(r), true);

        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Nothing more for this cheque", IsEnabled = false });
        menu.ShowAt(button);
    }

    // The invoice number, memo and attached files, for any cheque (the invoice often arrives after printing)
    private async Task ShowDetails(ChequeRow r)
    {
        var win = new ChequeDetailsWindow(r);
        await win.ShowDialog(Owner);
        if (win.Saved) Reload();
    }

    private async Task TellFilesProblem(ChequeEditWindow win)
    {
        if (win.FilesProblem is { } problem)
            await Dialogs.Warn(Owner, "The cheque was saved, but its invoice details or files could not be: " + problem +
                                      "\n\nOpen it again from More › Invoice and files to try again.", "Cheque saved");
    }

    // Admin only: deletes an unprinted draft, so its cheque number (its leaf) is used for the next cheque
    private async Task DeleteDraft(ChequeRow r)
    {
        if (!r.CanEdit) return;
        if (!IsAdmin)
        {
            await Dialogs.Info(Owner, "Only the Admin can delete a draft cheque. You can void it instead.", "Delete draft");
            return;
        }
        if (!await Dialogs.YesNo(Owner,
                $"Delete draft cheque No. {r.NumberText}?\n\n{r.PayeeText}  ·  {Money.Currency} {r.AmountText}  ·  {r.BankText}\n\n" +
                $"The draft is removed and number {r.NumberText} is used for the next cheque written from this book, " +
                "so keep that leaf in the cheque book. This is recorded in the activity log.",
                "Delete draft", warning: true)) return;
        try { Db.Cheques().DeleteDraft(r.Id); }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message, "Delete draft"); }
        Reload();
    }

    private async Task StartVoid(ChequeRow r, string? presetReason)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.ChequeVoid, Owner)) return;
        if (r.Status == "VOID") { await Dialogs.Info(Owner, "This cheque is already void."); return; }
        if (r.IsCleared) { await Dialogs.Info(Owner, "The bank has paid this cheque, so it cannot be voided."); return; }

        var summary = $"Cheque No. {r.NumberText}  ·  {r.PayeeText}  ·  {Money.Currency} {r.AmountText}  ·  {r.BankText}";
        var warning = r.Status == "PRINTED"
            ? "This cheque has already been printed. Make sure the paper cheque is destroyed or marked as cancelled. " +
              "Voiding a printed cheque is highlighted for the Admin."
            : null;
        var win = new VoidWindow("Void cheque", summary, warning, (_, code, note) => Db.Cheques().Void(r.Id, code, note), null, presetReason);
        await win.ShowDialog(Owner);
        if (win.Done) Reload();
    }

    // ===== Large cheques: the Admin approves =====

    private async Task Approve(ChequeRow r)
    {
        if (!CanApprove) return;
        if (!await Dialogs.YesNo(Owner,
                $"Approve cheque No. {r.NumberText}?\n\n{r.PayeeText}  ·  {Money.Currency} {r.AmountText}  ·  {r.BankText}\n" +
                $"Written by {r.CreatedBy}.\n\nIt can then be printed. If it is changed, it needs approving again.",
                "Approve cheque")) return;
        try { Db.Cheques().Approve(r.Id); }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message, "Approve cheque"); }
        Reload();
    }

    // ===== Returned cheques: void it and write a new one for the same payee =====

    private async Task ReplaceReturned(ChequeRow r)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.ChequeWrite, Owner) || !Perms.Allowed(Cheque.Core.Permissions.ChequeVoid, Owner)) return;
        if (!await Dialogs.Show(Owner,
                $"Cheque No. {r.NumberText} was returned by the bank.\n\n{r.PayeeText}  ·  {Money.Currency} {r.AmountText}\n\n" +
                "A new cheque opens with the same payee, amount and bank, dated today. When you save it, the returned " +
                "cheque is voided and linked to the new one. Destroy the returned paper cheque.",
                "Replace returned cheque", "Continue", "Cancel", false)) return;

        var prefill = new ChequePrefill
        {
            PayeeId = r.PayeeId ?? 0,
            AmountCents = r.AmountCents ?? 0,
            Date = DateTime.Today,
            BankAccountId = r.BankAccountId,
            InvoiceRef = r.InvoiceRef,
            Memo = r.Memo
        };
        var win = new ChequeEditWindow(null, prefill);
        await win.ShowDialog(Owner);
        if (!win.Saved || win.SavedChequeId is not long newId) return;
        await TellFilesProblem(win);

        try { Db.Cheques().ReplaceReturned(r.Id, newId); }
        catch (Exception ex)
        {
            await Dialogs.Warn(Owner, "The new cheque was saved, but the returned one could not be voided: " + ex.Message,
                               "Replace returned cheque");
        }
        Reload();
        if (win.PrintAfterSave && Db.Cheques().Get(newId) is { Status: "DRAFT" } saved) await ShowPrint(saved);
    }

    // ===== At the bank (Admin only): tick cheques, then mark them =====

    private readonly HashSet<long> _chosen = new();
    private readonly HashSet<CheckBox> _ticks = new();
    private readonly HashSet<CheckBox> _hooked = new();
    private bool _settingTicks;

    private List<ChequeRow> Chosen => _shown.Where(r => _chosen.Contains(r.Id)).ToList();

    private void RowTick_Loaded(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box) return;
        _ticks.Add(box);
        if (_hooked.Add(box)) box.DataContextChanged += (_, _) => SetTick(box);  // rows are reused while scrolling
        SetTick(box);
    }

    private void RowTick_Unloaded(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox box) _ticks.Remove(box);
    }

    private void SetTick(CheckBox box)
    {
        _settingTicks = true;
        box.IsChecked = box.DataContext is ChequeRow r && _chosen.Contains(r.Id);
        _settingTicks = false;
    }

    private void RowTick_Changed(object? sender, RoutedEventArgs e)
    {
        if (_settingTicks || sender is not CheckBox { DataContext: ChequeRow r } box) return;
        if (box.IsChecked == true) _chosen.Add(r.Id);
        else _chosen.Remove(r.Id);
        UpdateBankBar();
    }

    private void AllTick_Click(object? sender, RoutedEventArgs e)
    {
        if (_shown.Count > 0 && _chosen.Count == _shown.Count) _chosen.Clear();
        else foreach (var r in _shown) _chosen.Add(r.Id);
        RefreshTicks();
    }

    private void RefreshTicks()
    {
        foreach (var box in _ticks) SetTick(box);
        UpdateBankBar();
    }

    private void UpdateBankBar()
    {
        if (!CanBank) return;
        var sel = Chosen;
        AllTick.IsChecked = sel.Count == 0 ? false : sel.Count == _shown.Count ? true : null;     // some: half ticked
        ChosenText.Text = sel.Count == 0 ? "Tick cheques to mark them"
            : $"{sel.Count} ticked  ·  {Money.Currency} {Money.Format(sel.Sum(r => r.AmountCents ?? 0))}";
        var waiting = sel.Count(r => r.CanMarkAtBank);
        ClearedButton.IsEnabled = waiting > 0;
        ClearedButton.Content = waiting > 1 ? $"Mark {waiting} cleared" : "Mark cleared";
        ReturnedButton.IsEnabled = sel.Count == 1 && sel[0].CanMarkAtBank;
        UndoBankButton.IsEnabled = sel.Count == 1 && sel[0].ClearStatus != null && sel[0].Status == "PRINTED";
    }

    private async Task OpenBankStatus(IEnumerable<ChequeRow> cheques, bool returned)
    {
        if (!CanBank) return;
        var list = cheques.Where(r => r.CanMarkAtBank).ToList();
        if (list.Count == 0) return;
        var win = new BankStatusWindow(list, returned);
        await win.ShowDialog(Owner);
        if (!win.Done) return;
        _chosen.Clear();
        Reload();
    }

    private async void MarkCleared_Click(object? sender, RoutedEventArgs e) => await OpenBankStatus(Chosen, false);

    private async void MarkReturned_Click(object? sender, RoutedEventArgs e)
    {
        if (Chosen is { Count: 1 } sel) await OpenBankStatus(sel, true);
    }

    private async void UndoBank_Click(object? sender, RoutedEventArgs e)
    {
        if (Chosen is { Count: 1 } sel) await UndoBank(sel[0]);
    }

    private async Task UndoBank(ChequeRow r)
    {
        if (!CanBank || r.ClearStatus == null || r.Status != "PRINTED") return;
        var what = r.IsAutoCleared ? "not paid yet" : r.IsCleared ? "cleared" : "returned";
        var title = r.IsAutoCleared ? "Not paid yet" : "Undo " + what;
        var question = r.IsAutoCleared
            ? $"It was taken as cleared automatically on {r.ClearDate}, but the money has not left the account yet.\n\n" +
              "Mark it not paid yet? It waits at the bank again and is not cleared automatically again: mark it cleared " +
              "or returned yourself when the bank statement shows it."
            : $"It is marked {what} on {r.ClearDate}. Undo this, so it is waiting at the bank again?\n\n" +
              "The earlier mark stays in the activity log.";
        if (!await Dialogs.YesNo(Owner,
                $"Cheque No. {r.NumberText}  ·  {r.PayeeText}  ·  {Money.Currency} {r.AmountText}\n\n" + question, title)) return;
        try { Db.Cheques().UndoBankStatus(r.Id); }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message, title); }
        Reload();
    }

    // ===== Bank statement (Admin only) =====

    private async void ImportStatement_Click(object? sender, RoutedEventArgs e)
    {
        if (!CanBank) return;
        var win = new StatementImportWindow();
        await win.ShowDialog(Owner);
        if (win.Applied) Reload();
    }

    private async void Spoil_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.ChequeVoid, Owner)) return;
        var books = Db.Cheques().OpenBooks();
        if (books.Count == 0)
        {
            await Dialogs.Info(Owner, "There is no cheque book with unused numbers.");
            return;
        }
        var win = new VoidWindow("Skip a damaged leaf",
            "Use this when a blank cheque leaf is torn, spoiled or lost. Its number is recorded as void, " +
            "so the cheque book has no unexplained gaps.",
            null, (bookId, code, note) => Db.Cheques().SpoilNextLeaf(bookId!.Value, code, note), books);
        await win.ShowDialog(Owner);
        if (win.Done) Reload();
    }
}
