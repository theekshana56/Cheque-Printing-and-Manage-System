using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public record FindAction(string Label, string Code, FindEntry Entry);

// One line in the Find results: a group heading, a result, a recent search, or "Show all"
public class FindRow
{
    public bool IsHeader { get; init; }
    public string Header { get; init; } = "";
    public FindEntry? Entry { get; init; }
    public string? Search { get; init; }        // a recent search: Enter puts it back in the box
    public string? MoreKind { get; init; }      // "Show all 34 cheques"
    public string LinkText { get; init; } = "";
    public List<FindAction> Actions { get; init; } = new();
    public string? ClearCode { get; init; }     // a heading with a "Clear" link: "searches" or "items"

    public bool CanClear => ClearCode != null;
    public string ClearName => ClearCode == "items" ? "Clear recently opened" : "Clear recent searches";

    public bool IsLink => Entry == null && !IsHeader;
    public string Icon => Entry?.Icon ?? (Search != null ? "" : "");
    public string Title => Entry?.Title ?? LinkText;
    public string Subtitle => Entry?.Subtitle ?? "";
    public string AmountText => Entry?.AmountText ?? "";
    public string StatusText => Entry?.StatusText ?? "";
}

// Find: one box for cheques, payees, planned payments and bank accounts. Opens over the main window
// (Ctrl+F, or the Find box on Home), answers as you type, and Enter opens the chosen result.
public partial class FindWindow : Window
{
    private static readonly string[] Examples = { "ABC", "000123", "25,000", ">50000", "void", "this month", "last week" };

    private readonly DispatcherTimer _timer;
    private readonly HashSet<string> _showAll = new();
    private List<string> _recentSearches = new();
    private List<string> _recentItems = new();
    private bool _closing;

    public FindEntry? ChosenEntry { get; private set; }
    public string? ChosenAction { get; private set; }

    public FindWindow(Window owner, string? startText = null)
    {
        InitializeComponent();
        Owner = owner;
        CoverOwner(owner);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Run();
        };

        foreach (var example in Examples)
        {
            var chip = new Button { Content = example, Style = (Style)FindResource("ExampleChip"), Focusable = false };
            chip.Click += (_, _) => SetQuery(example);
            ExamplesPanel.Children.Add(chip);
        }

        if (!string.IsNullOrWhiteSpace(startText)) QueryBox.Text = startText;
        Deactivated += (_, _) => CloseQuietly();
    }

    // Lies exactly over the main window's content, dimming it, with the search card near the top
    private void CoverOwner(Window owner)
    {
        if (owner.Content is FrameworkElement root && root.IsLoaded &&
            PresentationSource.FromVisual(root)?.CompositionTarget is { } target)
        {
            var topLeft = target.TransformFromDevice.Transform(root.PointToScreen(new Point(0, 0)));
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = topLeft.X;
            Top = topLeft.Y;
            Width = root.ActualWidth;
            Height = root.ActualHeight;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = 900;
            Height = 660;
        }
        Card.Width = Math.Min(780, Width - 48);
        Card.MaxHeight = Math.Max(320, Math.Min(700, Height - 104));
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        QueryBox.Focus();
        QueryBox.CaretIndex = QueryBox.Text.Length;
        Run();

        var user = Session.UserName;
        try
        {
            var recent = await Task.Run(() =>
            {
                var svc = new FindService(AppDb.Open, user);
                return (svc.RecentSearches(), svc.RecentItems());
            });
            (_recentSearches, _recentItems) = recent;
        }
        catch { /* no recent list: Find still works */ }

        await FindIndex.RefreshAsync();      // picks up anything that changed since the last time
        if (!_closing) Run();
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        QueryHint.Visibility = QueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _showAll.Clear();
        _timer.Stop();
        _timer.Start();
    }

    private void SetQuery(string text)
    {
        QueryBox.Text = text;
        QueryBox.CaretIndex = text.Length;
        QueryBox.Focus();
    }

    // ===== Searching =====

    private void Run()
    {
        var text = QueryBox.Text;
        ExamplesPanel.Visibility = text.Trim().Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowRecent();
            return;
        }

        var keep = (Results.SelectedItem as FindRow)?.Entry?.Key;
        var watch = Stopwatch.StartNew();
        var query = Finder.Parse(text, DateTime.Today);
        var result = Finder.Search(FindIndex.Entries, query, 5, _showAll);

        // Nothing found with the smart reading ("may" as a month, say): try every word as plain text
        if (result.Total == 0 && query.Understood.Count > 0)
        {
            var plainQuery = Finder.Parse(text, DateTime.Today, literal: true);
            var plain = Finder.Search(FindIndex.Entries, plainQuery, 5, _showAll);
            if (plain.Total > 0)
            {
                query = plainQuery;
                result = plain;
            }
        }
        watch.Stop();

        ShowUnderstood(query.Understood);

        var rows = new List<FindRow>();
        foreach (var g in result.Groups)
        {
            rows.Add(new FindRow { IsHeader = true, Header = $"{g.Label.ToUpperInvariant()}   {g.Total}" });
            rows.AddRange(g.Hits.Select(h => new FindRow { Entry = h, Actions = ActionsFor(h) }));
            if (g.Total > g.Hits.Count)
                rows.Add(new FindRow { MoreKind = g.Kind, LinkText = $"Show all {g.Total} {g.Label.ToLowerInvariant()}" });
        }
        ShowRows(rows, keep);

        EmptyText.Text = !FindIndex.Ready
            ? "Getting ready…"
            : $"Nothing found for “{text.Trim()}”. Check the spelling, or try part of a name or a number.";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var ms = watch.Elapsed.TotalMilliseconds;
        StatsText.Text = $"{result.Total} found  ·  {(ms < 1 ? "under 1 ms" : $"{ms:0} ms")}";
    }

    private void ShowRecent()
    {
        UnderstoodPanel.Visibility = Visibility.Collapsed;
        var rows = new List<FindRow>();

        var byKey = _recentItems.Count == 0
            ? new Dictionary<string, FindEntry>()
            : FindIndex.Entries.Where(x => _recentItems.Contains(x.Key)).ToDictionary(x => x.Key);
        var opened = _recentItems.Where(byKey.ContainsKey).Select(k => byKey[k]).ToList();
        if (opened.Count > 0)
        {
            rows.Add(new FindRow { IsHeader = true, Header = "RECENTLY OPENED", ClearCode = "items" });
            rows.AddRange(opened.Select(h => new FindRow { Entry = h, Actions = ActionsFor(h) }));
        }
        if (_recentSearches.Count > 0)
        {
            rows.Add(new FindRow { IsHeader = true, Header = "RECENT SEARCHES", ClearCode = "searches" });
            rows.AddRange(_recentSearches.Select(s => new FindRow { Search = s, LinkText = s }));
        }
        ShowRows(rows, null);

        EmptyText.Text = "Type to find cheques, payees, planned payments and bank accounts. Results appear as you type.";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StatsText.Text = FindIndex.Ready ? $"{FindIndex.Entries.Count:N0} items ready to search" : "Getting ready…";
    }

    private void ShowRows(List<FindRow> rows, string? keepKey)
    {
        Results.ItemsSource = rows;
        var index = keepKey == null ? -1 : rows.FindIndex(r => r.Entry?.Key == keepKey);
        if (index < 0) index = rows.FindIndex(r => !r.IsHeader);
        Results.SelectedIndex = index;
        if (index >= 0) Results.ScrollIntoView(rows[index]);
    }

    // The chips under the box: what the search was understood as ("Void", "November 2026", "From LKR 50,000.00")
    private void ShowUnderstood(List<string> parts)
    {
        UnderstoodPanel.Children.Clear();
        if (parts.Count == 0)
        {
            UnderstoodPanel.Visibility = Visibility.Collapsed;
            return;
        }
        UnderstoodPanel.Children.Add(new TextBlock
        {
            Text = "Showing",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextMutedBrush"),
            Margin = new Thickness(0, 2, 8, 0)
        });
        foreach (var p in parts)
            UnderstoodPanel.Children.Add(new Border
            {
                Background = (Brush)FindResource("AccentSoftBrush"),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 2, 9, 2),
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock { Text = p, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") }
            });
        UnderstoodPanel.Visibility = Visibility.Visible;
    }

    // What can be done with each kind of result. The first one is what Enter does.
    private static List<FindAction> ActionsFor(FindEntry e)
    {
        var list = new List<FindAction>();
        void Add(string label, string code) => list.Add(new FindAction(label, code, e));

        switch (e.Kind)
        {
            case FindKinds.Cheque when e.Status == "DRAFT":
                Add("Edit", "edit"); Add("Preview and print", "print"); Add("Void", "void");
                break;
            case FindKinds.Cheque when e.Status == "PRINTED":
                Add("Preview", "open"); Add("Reprint", "reprint"); Add("Void", "void");
                break;
            case FindKinds.Cheque:
                Add("View", "open");
                break;
            case FindKinds.Payee:
                if (e.Status != "INACTIVE") Add("Write a cheque", "write");
                Add("See their cheques", "cheques");
                break;
            case FindKinds.Plan:
                Add("Show in calendar", "calendar");
                break;
            default:
                Add("Open bank accounts", "banks");
                break;
        }
        return list;
    }

    // ===== Keys and clicks =====

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                CloseQuietly();
                break;
            case Key.Down:
                Move(1);
                break;
            case Key.Up:
                Move(-1);
                break;
            case Key.PageDown:
                Move(6);
                break;
            case Key.PageUp:
                Move(-6);
                break;
            case Key.Enter:
                if (Results.SelectedItem is FindRow row) Activate(row, null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Move(int by)
    {
        if (Results.ItemsSource is not List<FindRow> rows || rows.Count == 0) return;
        var step = Math.Sign(by);
        var i = Results.SelectedIndex;
        var moved = 0;
        var target = i;
        while (moved < Math.Abs(by))
        {
            var next = target + step;
            while (next >= 0 && next < rows.Count && rows[next].IsHeader) next += step;
            if (next < 0 || next >= rows.Count) break;
            target = next;
            moved++;
        }
        if (target == i || target < 0) return;
        Results.SelectedIndex = target;
        Results.ScrollIntoView(rows[target]);
    }

    private static T? Up<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    // The mouse picks the row it is over, so its actions show
    private void Results_MouseMove(object sender, MouseEventArgs e)
    {
        if (Up<ListBoxItem>(e.OriginalSource as DependencyObject) is { DataContext: FindRow { IsHeader: false } row } item &&
            !item.IsSelected)
            Results.SelectedItem = row;
    }

    // A click on a heading (beside its "Clear" link) must not select it
    private void Results_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (Up<ButtonBase>(source) == null && Up<ListBoxItem>(source) is { DataContext: FindRow { IsHeader: true } })
            e.Handled = true;
    }

    // "Clear" beside RECENT SEARCHES or RECENTLY OPENED
    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var what = ((FrameworkElement)sender).Tag as string;
        if (what == "items") _recentItems = new();
        else _recentSearches = new();
        ShowRecent();
        QueryBox.Focus();

        var user = Session.UserName;
        try
        {
            await Task.Run(() =>
            {
                var svc = new FindService(AppDb.Open, user);
                if (what == "items") svc.ForgetItems();
                else svc.ForgetSearches();
            });
        }
        catch { /* the list is already cleared on screen; it comes back only if saving failed */ }
    }

    private void Results_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (Up<ButtonBase>(source) != null) return;              // an action button handles itself
        if (Up<ListBoxItem>(source) is { DataContext: FindRow { IsHeader: false } row }) Activate(row, null);
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is FindAction a) Choose(a.Entry, a.Code);
        e.Handled = true;
    }

    private void Activate(FindRow row, string? code)
    {
        if (row.IsHeader) return;
        if (row.Search != null)
        {
            SetQuery(row.Search);
            return;
        }
        if (row.MoreKind != null)
        {
            _showAll.Add(row.MoreKind);
            Run();
            return;
        }
        if (row.Entry is FindEntry entry && (code ?? row.Actions.FirstOrDefault()?.Code) is string action)
            Choose(entry, action);
    }

    private void Choose(FindEntry entry, string action)
    {
        ChosenEntry = entry;
        ChosenAction = action;

        // Remembered for next time (recent searches and recently opened)
        var user = Session.UserName;
        var search = QueryBox.Text.Trim();
        Task.Run(() =>
        {
            try { new FindService(AppDb.Open, user).Remember(search, entry.Key); }
            catch { /* only a help */ }
        });
        CloseQuietly();
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseQuietly();

    private void Card_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        Dispatcher.BeginInvoke(new Action(Close));
    }
}
