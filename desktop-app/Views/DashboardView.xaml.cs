using System.Windows;
using System.Windows.Controls;

namespace BiblioFlow.Desktop.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    private void OnDashboardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // En ventanas estrechas apilamos la tabla y el panel lateral para preservar la legibilidad.
        var isCompact = e.NewSize.Width < 980;

        if (isCompact)
        {
            LeftColumn.Width = new GridLength(1, GridUnitType.Star);
            GapColumn.Width = new GridLength(0);
            RightColumn.Width = new GridLength(0);
            RowGap.Height = new GridLength(18);

            Grid.SetRow(SidePanelStack, 2);
            Grid.SetColumn(SidePanelStack, 0);
        }
        else
        {
            LeftColumn.Width = new GridLength(1.65, GridUnitType.Star);
            GapColumn.Width = new GridLength(18);
            RightColumn.Width = new GridLength(1, GridUnitType.Star);
            RowGap.Height = new GridLength(0);

            Grid.SetRow(SidePanelStack, 0);
            Grid.SetColumn(SidePanelStack, 2);
        }
    }
}
