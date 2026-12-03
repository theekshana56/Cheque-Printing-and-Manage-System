using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cheque.App;

// Every table in the program sizes its columns to what is in them: each column gets the width of its widest value
// (or its heading), and any room left over goes to the widest text column. The table always fits the window, with no
// sideways scrolling: when there is not enough room, the longest text columns give up room first, and text that
// does not fit ends with "…" and shows in full when the mouse is over it.
// It runs again whenever a table gets new rows or changes width. Switched on once, for all tables, in App.
public static class DataGridAutoFit
{
    private static readonly DependencyProperty HookedProperty =
        DependencyProperty.RegisterAttached("Hooked", typeof(bool), typeof(DataGridAutoFit));

    private static readonly DependencyProperty PendingProperty =
        DependencyProperty.RegisterAttached("Pending", typeof(bool), typeof(DataGridAutoFit));

    // The table's width after the last fit, and "fitting now": the fit itself changes widths for a moment,
    // and that must not start another fit (a table whose width follows its columns would never stop)
    private static readonly DependencyProperty FittedWidthProperty =
        DependencyProperty.RegisterAttached("FittedWidth", typeof(double), typeof(DataGridAutoFit), new PropertyMetadata(-1.0));
    private static readonly DependencyProperty FittingProperty =
        DependencyProperty.RegisterAttached("Fitting", typeof(bool), typeof(DataGridAutoFit));

    // A table can opt out: <DataGrid local:DataGridAutoFit.Off="True">
    public static readonly DependencyProperty OffProperty =
        DependencyProperty.RegisterAttached("Off", typeof(bool), typeof(DataGridAutoFit));
    public static bool GetOff(DependencyObject o) => (bool)o.GetValue(OffProperty);
    public static void SetOff(DependencyObject o, bool value) => o.SetValue(OffProperty, value);

    public static void Enable()
        => EventManager.RegisterClassHandler(typeof(DataGrid), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid || GetOff(grid)) return;
        if (!(bool)grid.GetValue(HookedProperty))
        {
            grid.SetValue(HookedProperty, true);
            System.ComponentModel.DependencyPropertyDescriptor
                .FromProperty(ItemsControl.ItemsSourceProperty, typeof(DataGrid))
                .AddValueChanged(grid, (_, _) => Schedule(grid));
            grid.SizeChanged += (_, args) =>
            {
                if (!args.WidthChanged || (bool)grid.GetValue(FittingProperty)) return;
                if (Math.Abs(args.NewSize.Width - (double)grid.GetValue(FittedWidthProperty)) > 2) Schedule(grid);
            };
            ((System.Collections.Specialized.INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => Schedule(grid);
        }
        Schedule(grid);
    }

    // Once the rows are on screen (many changes close together are done once)
    private static void Schedule(DataGrid grid)
    {
        if ((bool)grid.GetValue(PendingProperty)) return;
        grid.SetValue(PendingProperty, true);
        grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            grid.SetValue(PendingProperty, false);
            grid.SetValue(FittingProperty, true);
            try { Fit(grid); }
            catch { /* sizing is only a nicety */ }
            finally
            {
                grid.SetValue(FittingProperty, false);
                grid.SetValue(FittedWidthProperty, grid.ActualWidth);
            }
        }));
    }

    private static void Fit(DataGrid grid)
    {
        if (!grid.IsLoaded || grid.ActualWidth <= 0 || grid.Columns.Count == 0) return;
        var columns = grid.Columns.Where(c => c.Visibility == Visibility.Visible).ToList();
        if (columns.Count == 0) return;

        // Columns stay where they are and as wide as the program makes them (no dragging), and there is no
        // sideways scrolling: everything is fitted to the window
        grid.CanUserReorderColumns = false;
        grid.CanUserResizeColumns = false;
        grid.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;

        foreach (var c in columns)
        {
            var header = HeaderWidth(grid, c);
            if (c is DataGridTextColumn text)
            {
                // The widest value in the column, measured from the rows themselves
                var natural = Math.Max(header, TextWidth(grid, text));
                if (natural > LongText && CanTrim(text))
                {
                    // Long text (names, banks, notes) shares the rest of the row, in proportion to its length,
                    // and is never narrower than its heading. What does not fit ends with "…" (shown in full when pointed at).
                    c.MinWidth = header;
                    c.Width = new DataGridLength(natural, DataGridLengthUnitType.Star);
                }
                else
                {
                    // Short values (numbers, amounts, dates) keep exactly their width
                    c.MinWidth = natural;
                    c.Width = new DataGridLength(natural);
                }
            }
            else
            {
                // Tick boxes, badges and buttons: as wide as they are drawn, and never narrower than the heading
                c.MinWidth = header;
                c.Width = DataGridLength.SizeToCells;
            }
        }

        // No long text at all: the widest text column takes the spare room, so the table still fills its width
        if (!columns.Any(c => c.Width.IsStar))
        {
            var widest = columns.OfType<DataGridTextColumn>().OrderByDescending(c => c.Width.Value).FirstOrDefault();
            if (widest != null) widest.Width = new DataGridLength(widest.Width.Value, DataGridLengthUnitType.Star);
        }
        grid.UpdateLayout();
    }

    private const double LongText = 110;      // wider than a date or an amount: a name, a bank, a note
    private const double CellPadding = 28;    // the space around the text in a cell
    private const int RowsMeasured = 500;

    // Text columns end with "…" when narrow (their style is set up for it)
    private static bool CanTrim(DataGridTextColumn c)
    {
        if (c.ElementStyle == null || c.ElementStyle == DataGridTextColumn.DefaultElementStyle) c.ElementStyle = TrimmedCell;
        return c.ElementStyle == TrimmedCell
               || c.ElementStyle.Setters.OfType<Setter>().Any(s => s.Property == TextBlock.TextTrimmingProperty);
    }

    // The width the heading needs to show in full (with the sort arrow and the padding)
    private static double HeaderWidth(DataGrid grid, DataGridColumn c)
    {
        var text = c.Header as string ?? (c.Header as TextBlock)?.Text ?? "";
        return text.Length == 0 ? 0 : Measure(grid, text.ToUpperInvariant(), FontWeights.SemiBold, grid.FontSize) + 40;
    }

    // The widest value of a text column, read from the rows (the first 500)
    private static double TextWidth(DataGrid grid, DataGridTextColumn c)
    {
        var path = (c.Binding as System.Windows.Data.Binding)?.Path?.Path;
        if (string.IsNullOrEmpty(path) || path.Contains('.') || path.Contains('[')) return 0;
        var widest = 0.0;
        System.Reflection.PropertyInfo? prop = null;
        Type? type = null;
        foreach (var item in grid.Items.Cast<object>().Take(RowsMeasured))
        {
            if (item == null || item == System.Windows.Data.CollectionView.NewItemPlaceholder) continue;
            if (item.GetType() != type) { type = item.GetType(); prop = type.GetProperty(path); }
            var value = prop?.GetValue(item)?.ToString();
            if (string.IsNullOrEmpty(value)) continue;
            widest = Math.Max(widest, Measure(grid, value, FontWeights.Normal, grid.FontSize));
        }
        return widest == 0 ? 0 : widest + CellPadding;
    }

    private static double Measure(DataGrid grid, string text, FontWeight weight, double size)
    {
        var face = new Typeface(grid.FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                                          face, size, Brushes.Black, VisualTreeHelper.GetDpi(grid).PixelsPerDip);
        return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
    }

    // Text in a table cell: ends with "…" when it does not fit, and shows in full when the mouse is over it
    private static readonly Style TrimmedCell = MakeTrimmedCell();

    private static Style MakeTrimmedCell()
    {
        var s = new Style(typeof(TextBlock));
        s.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        s.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        s.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,
            new System.Windows.Data.Binding("Text") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self) }));
        s.Seal();
        return s;
    }

    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
