using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace NexusTools;

/// <summary>
/// Panel de rejilla adaptativa que distribuye los elementos automáticamente en columnas
/// según el ancho disponible en la ventana (responsive auto-fit), manteniendo una altura
/// uniforme y alineada por fila.
/// </summary>
public class AdaptiveGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty =
        DependencyProperty.Register(
            nameof(MinItemWidth),
            typeof(double),
            typeof(AdaptiveGrid),
            new FrameworkPropertyMetadata(340.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public AdaptiveGrid()
    {
        VerticalAlignment = VerticalAlignment.Top;
    }

    private int _columns = 2;
    private double[] _rowHeights = Array.Empty<double>();
    private double[] _rowY = Array.Empty<double>();
    private readonly List<UIElement> _visibleBuffer = new(256);

    protected override Size MeasureOverride(Size availableSize)
    {
        _visibleBuffer.Clear();
        var children = InternalChildren;
        int count = children.Count;
        for (int i = 0; i < count; i++)
        {
            var child = children[i];
            if (child != null && child.Visibility != Visibility.Collapsed)
            {
                _visibleBuffer.Add(child);
            }
        }

        int visibleCount = _visibleBuffer.Count;
        if (visibleCount == 0)
        {
            _columns = 1;
            return new Size(0, 0);
        }

        double width = availableSize.Width;
        if (double.IsInfinity(width) || width <= 0)
        {
            _columns = 2;
            width = MinItemWidth * 2;
        }
        else
        {
            _columns = Math.Max(1, (int)Math.Floor(width / Math.Max(50.0, MinItemWidth)));
        }

        double itemWidth = width / _columns;
        // Cuantizar hacia arriba en escalones de 16px para que durante el redimensionamiento con el mouse
        // WPF reutilice su caché de Measure en 31 de cada 32 píxeles sin recortar en ArrangeOverride.
        double measureWidth = Math.Ceiling(itemWidth / 16.0) * 16.0;

        int rows = (visibleCount + _columns - 1) / _columns;
        if (_rowHeights.Length < rows)
        {
            _rowHeights = new double[rows];
            _rowY = new double[rows];
        }
        else
        {
            Array.Clear(_rowHeights, 0, rows);
        }

        var childConstraint = new Size(measureWidth, double.PositiveInfinity);

        for (int i = 0; i < visibleCount; i++)
        {
            var child = _visibleBuffer[i];
            child.Measure(childConstraint);
            int row = i / _columns;
            double h = child.DesiredSize.Height;
            if (h > _rowHeights[row])
            {
                _rowHeights[row] = h;
            }
        }

        double totalHeight = 0;
        for (int r = 0; r < rows; r++)
        {
            _rowY[r] = totalHeight;
            totalHeight += _rowHeights[r];
        }

        return new Size(width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int visibleCount = _visibleBuffer.Count;
        if (visibleCount == 0)
        {
            return finalSize;
        }

        double itemWidth = finalSize.Width / _columns;
        int rows = (visibleCount + _columns - 1) / _columns;

        for (int i = 0; i < visibleCount; i++)
        {
            var child = _visibleBuffer[i];
            int col = i % _columns;
            int row = i / _columns;

            double h = (row < _rowHeights.Length) ? _rowHeights[row] : child.DesiredSize.Height;
            double y = (row < _rowY.Length) ? _rowY[row] : 0;

            child.Arrange(new Rect(col * itemWidth, y, itemWidth, h));
        }

        double totalHeight = (rows > 0 && rows - 1 < _rowY.Length && rows - 1 < _rowHeights.Length)
            ? _rowY[rows - 1] + _rowHeights[rows - 1]
            : finalSize.Height;

        return new Size(finalSize.Width, totalHeight);
    }
}
