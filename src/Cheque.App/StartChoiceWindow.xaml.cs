using System.Windows;

namespace Cheque.App;

// The very first start on a PC: keep the data here, or use the data on the main PC
public partial class StartChoiceWindow : Window
{
    public bool Connect { get; private set; }

    public StartChoiceWindow() => InitializeComponent();

    private void Setup_Click(object sender, RoutedEventArgs e)
    {
        Connect = false;
        DialogResult = true;
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        Connect = true;
        DialogResult = true;
    }
}
