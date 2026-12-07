using System.Windows;
using System.Windows.Controls;

namespace BiblioFlow.Desktop.Controls;

/// <summary>
/// Panel adaptable que calcula automáticamente el número de columnas según el ancho disponible,
/// garantizando una distribución uniforme de tarjetas al redimensionar la ventana.
/// </summary>
public sealed class AdaptiveGridPanel : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty =
        DependencyProperty.Register(
            nameof(MinColumnWidth),
            typeof(double),
            typeof(AdaptiveGridPanel),
            new FrameworkPropertyMetadata(230d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MaxColumnsProperty =
        DependencyProperty.Register(
            nameof(MaxColumns),
            typeof(int),
            typeof(AdaptiveGridPanel),
            new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ColumnSpacingProperty =
        DependencyProperty.Register(
            nameof(ColumnSpacing),
            typeof(double),
            typeof(AdaptiveGridPanel),
            new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty RowSpacingProperty =
        DependencyProperty.Register(
            nameof(RowSpacing),
            typeof(double),
            typeof(AdaptiveGridPanel),
            new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinColumnWidth
    {
        get => (double)GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private int CalculateColumns(double availableWidth)
    {
        if (double.IsInfinity(availableWidth) || availableWidth <= 0)
            return Math.Max(1, MaxColumns);

        var maxCols = Math.Max(1, MaxColumns);
        var minWidth = Math.Max(80d, MinColumnWidth);
        var cols = (int)Math.Floor((availableWidth + ColumnSpacing) / (minWidth + ColumnSpacing));
        return Math.Clamp(cols, 1, maxCols);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var visibleChildren = InternalChildren.Cast<UIElement>()
            .Where(c => c.Visibility != Visibility.Collapsed)
            .ToList();

        if (visibleChildren.Count == 0)
            return new Size(0, 0);

        var columns = CalculateColumns(availableSize.Width);
        var colSpacing = Math.Max(0, ColumnSpacing);
        var rowSpacing = Math.Max(0, RowSpacing);

        var itemWidth = double.IsInfinity(availableSize.Width)
            ? MinColumnWidth
            : Math.Max(0, (availableSize.Width - colSpacing * (columns - 1)) / columns);

        var rows = (int)Math.Ceiling(visibleChildren.Count / (double)columns);
        var rowHeights = new double[rows];

        for (var i = 0; i < visibleChildren.Count; i++)
        {
            var child = visibleChildren[i];
            child.Measure(new Size(itemWidth, double.PositiveInfinity));
            var row = i / columns;
            rowHeights[row] = Math.Max(rowHeights[row], child.DesiredSize.Height);
        }

        var totalHeight = rowHeights.Sum() + rowSpacing * Math.Max(0, rows - 1);
        var totalWidth = double.IsInfinity(availableSize.Width)
            ? columns * itemWidth + colSpacing * (columns - 1)
            : availableSize.Width;

        return new Size(totalWidth, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visibleChildren = InternalChildren.Cast<UIElement>()
            .Where(c => c.Visibility != Visibility.Collapsed)
            .ToList();

        if (visibleChildren.Count == 0)
            return finalSize;

        var columns = CalculateColumns(finalSize.Width);
        var colSpacing = Math.Max(0, ColumnSpacing);
        var rowSpacing = Math.Max(0, RowSpacing);

        var itemWidth = Math.Max(0, (finalSize.Width - colSpacing * (columns - 1)) / columns);
        var rows = (int)Math.Ceiling(visibleChildren.Count / (double)columns);
        var rowHeights = new double[rows];

        for (var i = 0; i < visibleChildren.Count; i++)
        {
            var row = i / columns;
            rowHeights[row] = Math.Max(rowHeights[row], visibleChildren[i].DesiredSize.Height);
        }

        var y = 0d;
        for (var r = 0; r < rows; r++)
        {
            var x = 0d;
            for (var c = 0; c < columns; c++)
            {
                var idx = r * columns + c;
                if (idx >= visibleChildren.Count) break;

                visibleChildren[idx].Arrange(new Rect(x, y, itemWidth, rowHeights[r]));
                x += itemWidth + colSpacing;
            }

            y += rowHeights[r] + rowSpacing;
        }

        return finalSize;
    }
}
