using System;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cheque.Core;

namespace Cheque.App;

public static class PrintHelper
{
    // Shows the Windows print dialog and prints. Returns the printer name, or null if the user cancelled.
    // With a layout, the cheque is turned to suit how it is fed into the printer (see FeedModes).
    public static string? Print(Visual visual, string description, ChequeTemplate? template = null)
    {
        var feed = template?.Layout.FeedRotation ?? 0;

        var dialog = new PrintDialog();
        if (feed != 0) TryPortrait(dialog);
        if (dialog.ShowDialog() != true) return null;

        Visual toPrint = visual;
        if (feed != 0 && template != null)
        {
            TryPortrait(dialog);                                  // in case it was changed in the dialog

            var pageWidth = Math.Min(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
            if (!(pageWidth > 0)) pageWidth = 793.7;              // A4 as a fallback

            var w = template.WidthMm * ChequeRenderer.MmToDip;
            var h = template.HeightMm * ChequeRenderer.MmToDip;
            var left = template.Layout.FeedGuide switch
            {
                "Left" => 0.0,
                "Right" => pageWidth - h,
                _ => (pageWidth - h) / 2
            };

            // 90: (x, y) -> (h - y, x)    270: (x, y) -> (y, w - x)     then moved across to the paper guide
            var matrix = feed == 90
                ? new Matrix(0, 1, -1, 0, h + left, 0)
                : new Matrix(0, -1, 1, 0, left, w);

            var wrapper = new ContainerVisual { Transform = new MatrixTransform(matrix) };
            wrapper.Children.Add(visual);
            toPrint = wrapper;
        }

        dialog.PrintVisual(toPrint, description);
        return dialog.PrintQueue?.Name;
    }

    private static void TryPortrait(PrintDialog dialog)
    {
        try { dialog.PrintTicket.PageOrientation = PageOrientation.Portrait; }
        catch { /* some drivers refuse; the printout is then wrong, which the test page shows */ }
    }
}
