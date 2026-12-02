using System.Windows;

namespace Padm.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        FitToWorkArea();
    }

    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        Width = Math.Min(Width, Math.Max(MinWidth, area.Width - 64));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height - 64));
        Left = area.Left + ((area.Width - Width) / 2);
        Top = area.Top + ((area.Height - Height) / 2);
    }
}
