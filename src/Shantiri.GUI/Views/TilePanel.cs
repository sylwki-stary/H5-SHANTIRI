using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Shantiri.GUI.Views;

/// <summary>Układa kafelki jednakowej wielkości w wierszach i tworzy tylko widoczne, bo folder może mieć tysiące plików.</summary>
public sealed class TilePanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty TileWidthProperty = DependencyProperty.Register(
        nameof(TileWidth), typeof(double), typeof(TilePanel), new FrameworkPropertyMetadata(128.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty TileHeightProperty = DependencyProperty.Register(
        nameof(TileHeight), typeof(double), typeof(TilePanel), new FrameworkPropertyMetadata(128.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private Size _viewport;

    /// <summary>Najmniejsza szerokość. Kafelki rozszerzają się, żeby wypełnić wiersz.</summary>
    public double TileWidth
    {
        get => (double)GetValue(TileWidthProperty);
        set => SetValue(TileWidthProperty, value);
    }

    public double TileHeight
    {
        get => (double)GetValue(TileHeightProperty);
        set => SetValue(TileHeightProperty, value);
    }

    public int Columns => Math.Max(1, (int)(_viewport.Width / TileWidth));

    public int VisibleRows => Math.Max(1, (int)(_viewport.Height / TileHeight));

    public ScrollViewer? ScrollOwner { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentWidth => _viewport.Width;
    public double ExtentHeight => (Count + Columns - 1) / Columns * TileHeight;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset { get; private set; }

    private int Count => ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;
    private Size TileSize => new(Math.Floor(_viewport.Width / Columns), TileHeight);

    public void LineUp() => SetVerticalOffset(VerticalOffset - 32);

    public void LineDown() => SetVerticalOffset(VerticalOffset + 32);

    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);

    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);

    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - TileHeight / 2);

    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + TileHeight / 2);

    public void LineLeft()
    {
    }

    public void LineRight()
    {
    }

    public void PageLeft()
    {
    }

    public void PageRight()
    {
    }

    public void MouseWheelLeft()
    {
    }

    public void MouseWheelRight()
    {
    }

    public void SetHorizontalOffset(double offset)
    {
    }

    public void SetVerticalOffset(double offset)
    {
        offset = Limit(offset);
        if (offset == VerticalOffset)
            return;
        VerticalOffset = offset;
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateMeasure();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        var child = visual as UIElement;
        while (child is not null && !InternalChildren.Contains(child))
            child = VisualTreeHelper.GetParent(child) as UIElement;
        if (child is null)
            return Rect.Empty;
        var index = ItemContainerGenerator.IndexFromGeneratorPosition(new(InternalChildren.IndexOf(child), 0));
        BringIndexIntoView(index);
        return rectangle;
    }

    protected override void BringIndexIntoView(int index)
    {
        var top = index / Columns * TileHeight;
        if (top < VerticalOffset)
            SetVerticalOffset(top);
        else if (top + TileHeight > VerticalOffset + ViewportHeight)
            SetVerticalOffset(top + TileHeight - ViewportHeight);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Poza przewijaną listą nie ma granicy, wtedy wystarczy jeden wiersz.
        var viewport = new Size(
            double.IsInfinity(availableSize.Width) ? TileWidth : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? TileHeight : availableSize.Height);
        // Przy zmianie szerokości zostaje na górze ten sam wiersz plików.
        var topItem = (int)(VerticalOffset / TileHeight) * Columns;
        var oldColumns = Columns;
        _viewport = viewport;
        VerticalOffset = Limit(Columns == oldColumns ? VerticalOffset : topItem / Columns * TileHeight);
        ScrollOwner?.InvalidateScrollInfo();

        var first = (int)(VerticalOffset / TileHeight) * Columns;
        var last = Math.Min(Count, ((int)((VerticalOffset + ViewportHeight) / TileHeight) + 1) * Columns) - 1;
        CreateTiles(first, last);
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = TileSize;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var index = ItemContainerGenerator.IndexFromGeneratorPosition(new(i, 0));
            InternalChildren[i].Arrange(new(new(index % Columns * size.Width, index / Columns * TileHeight - VerticalOffset), size));
        }
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace or NotifyCollectionChangedAction.Move
            && args.ItemUICount > 0)
            RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
        InvalidateMeasure();
    }

    private double Limit(double offset) => Math.Max(0, Math.Min(offset, ExtentHeight - ViewportHeight));

    private void CreateTiles(int first, int last)
    {
        // Generator powstaje przy pierwszym odczycie listy dzieci.
        var children = InternalChildren;
        var generator = (IRecyclingItemContainerGenerator)ItemContainerGenerator;

        for (var i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            var index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index <= last)
                continue;
            generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }
        if (last < first)
            return;

        var start = generator.GeneratorPositionFromIndex(first);
        var at = start.Offset == 0 ? start.Index : start.Index + 1;
        using (generator.StartAt(start, GeneratorDirection.Forward, allowStartAtRealizedItem: true))
        {
            for (var index = first; index <= last; index++, at++)
            {
                var child = (UIElement)generator.GenerateNext(out var isNew);
                if (isNew)
                {
                    if (at >= children.Count)
                        AddInternalChild(child);
                    else
                        InsertInternalChild(at, child);
                    generator.PrepareItemContainer(child);
                }
                child.Measure(TileSize);
            }
        }
    }
}
