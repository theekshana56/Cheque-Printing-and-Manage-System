using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Cheque.Core;

namespace Cheque.App;

// The due-date colours: green when there is plenty of time, then blue, yellow, orange, light red, red,
// and dark red when overdue. A printed cheque (nothing left to do) stays grey.
public static class DueColors
{
    public record Shade(Color Fill, Color Text, Color Strip);

    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static readonly Shade Done = new(C(0xF2F4F7), C(0x475467), C(0x98A2B3));

    // daysLeft: days from today to the due date (negative = overdue); null = nothing left to do
    public static Shade For(int? daysLeft) => daysLeft switch
    {
        null => Done,
        < 0 => new(C(0x8B1A1A), Colors.White, C(0x8B1A1A)),          // overdue: dark red
        0 => new(C(0xD62828), Colors.White, C(0xD62828)),             // due today: danger red
        1 => new(C(0xE86464), Colors.White, C(0xE86464)),             // red, getting darker each day
        2 => new(C(0xF4A3A3), C(0x5A0F0F), C(0xE86464)),
        3 => new(C(0xFBD0D0), C(0x5A0F0F), C(0xF4A3A3)),
        <= 5 => new(C(0xFFB45C), C(0x5A2A00), C(0xF08A1C)),           // orange
        <= 7 => new(C(0xFFD9A8), C(0x6B3500), C(0xF7A440)),
        <= 10 => new(C(0xFFE45C), C(0x4D3E00), C(0xE8C200)),          // yellow
        <= 14 => new(C(0xFFF3B0), C(0x5C4A00), C(0xF2D640)),
        <= 17 => new(C(0xA8CCF0), C(0x0C447C), C(0x378ADD)),          // blue
        <= 21 => new(C(0xCFE3F7), C(0x0C447C), C(0x85B7EB)),
        <= 29 => new(C(0x8ED39E), C(0x14532D), C(0x3FA35A)),          // green, lighter the further away
        <= 39 => new(C(0xBFE6C8), C(0x14532D), C(0x6CC083)),
        _ => new(C(0xDFF3E3), C(0x14532D), C(0x9AD5A8))
    };

    public static readonly Shade Paid = new(C(0xD1FADF), C(0x05603A), C(0x12B76A));     // printed: done, green
    public static readonly Shade Voided = new(C(0xEAECF0), C(0x475467), C(0x98A2B3));
    public static readonly Shade Returned = new(C(0xFEE4E2), C(0xB42318), C(0xF04438));  // the bank sent it back: red   // void: grey

    public static Shade For(CalendarItem item) => item.Kind switch
    {
        CalendarItem.Printed => item.IsReturned ? Returned : Paid,
        CalendarItem.Void => Voided,
        _ => For(item.DaysLeft)
    };

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // The colour key under the calendar: (days left, label)
    public static readonly (int Days, string Label)[] Key =
    {
        (-1, "Overdue"), (0, "Today"), (2, "1–3 days"), (5, "4–7"), (10, "8–14"), (17, "15–21"), (30, "22+ days left")
    };
}

// For item templates: {Binding Converter={StaticResource DueColor}, ConverterParameter=fill|text|strip}
public class DueColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var shade = value is CalendarItem item ? DueColors.For(item) : DueColors.Done;
        return DueColors.Brush((parameter as string) switch
        {
            "text" => shade.Text,
            "strip" => shade.Strip,
            _ => shade.Fill
        });
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
