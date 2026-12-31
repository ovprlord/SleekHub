using System.Windows;
using System.Windows.Controls;

namespace SleekHub.App.Controls;

/// <summary>A row of buttons that goes on underneath when the window is too narrow for one line.</summary>
public sealed class Flow : StackPanel
{
    private const double Gap = 8;
    public Flow() => Orientation = Orientation.Horizontal;

    private List<(List<UIElement> Items, double Height)> _lines = [];
    // The space before the first one of a line would push that line in.
    private static double Before(UIElement e, bool first) => first && e is FrameworkElement { Margin.Left: > 0 } f ? f.Margin.Left : 0;

    protected override Size MeasureOverride(Size avail)
    {
        if (Orientation == Orientation.Vertical) return base.MeasureOverride(avail);
        _lines = [];
        double wide = 0, x = 0, h = 0;
        var line = new List<UIElement>();
        void End() { if (line.Count == 0) return; _lines.Add((line, h)); wide = Math.Max(wide, x); (line, x, h) = ([], 0, 0); }
        foreach (UIElement c in InternalChildren)
        {
            if (c is null) continue;
            c.Measure(new Size(avail.Width, avail.Height));
            if (c.DesiredSize.Width <= 0) continue;
            if (line.Count > 0 && x + c.DesiredSize.Width > avail.Width + 0.5) End();
            x += c.DesiredSize.Width - (_lines.Count > 0 ? Before(c, line.Count == 0) : 0);
            h = Math.Max(h, c.DesiredSize.Height);
            line.Add(c);
        }
        End();
        return new Size(wide, _lines.Sum(l => l.Height) + Gap * Math.Max(0, _lines.Count - 1));
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Orientation == Orientation.Vertical) return base.ArrangeOverride(size);
        double y = 0;
        for (var i = 0; i < _lines.Count; i++)
        {
            double x = 0, h = _lines.Count == 1 ? Math.Max(size.Height, _lines[i].Height) : _lines[i].Height;
            foreach (var c in _lines[i].Items)
            {
                if (i > 0) x -= Before(c, c == _lines[i].Items[0]);
                c.Arrange(new Rect(x, y, c.DesiredSize.Width, h));
                x += c.DesiredSize.Width;
            }
            y += h + Gap;
        }
        foreach (UIElement c in InternalChildren) if (c.DesiredSize.Width <= 0) c.Arrange(default);
        return size;
    }
}

/// <summary>A DockPanel whose right side moves underneath when that leaves too little room for the rest.</summary>
public sealed class Spread : DockPanel
{
    /// <summary>What the middle needs at least, unless it is smaller by itself.</summary>
    public double Room { get; set; } = 190;
    public double Gap { get; set; } = 10;
    private bool _under;
    private double _left, _top;
    private readonly List<(UIElement Part, double X, double Y)> _places = [];

    private (List<UIElement> Left, List<UIElement> Right, UIElement? Fill) Parts()
    {
        List<UIElement> left = [], right = [];
        UIElement? fill = null;
        var all = InternalChildren.OfType<UIElement>().ToList();
        for (var i = 0; i < all.Count; i++)
            if (i == all.Count - 1 && LastChildFill) fill = all[i];
            else if (GetDock(all[i]) == Dock.Right) right.Insert(0, all[i]);
            else left.Add(all[i]);
        return (left, right, fill);
    }

    protected override Size MeasureOverride(Size avail)
    {
        _under = false;
        if (double.IsInfinity(avail.Width)) return base.MeasureOverride(avail);
        var (left, right, fill) = Parts();
        if (fill is null || right.Count == 0) return base.MeasureOverride(avail);
        var any = new Size(avail.Width, double.PositiveInfinity);
        foreach (var c in left.Concat(right)) c.Measure(any);
        _left = left.Sum(c => c.DesiredSize.Width);
        var side = right.Sum(c => c.DesiredSize.Width);
        if (side <= 0 || avail.Width - _left - side >= Room) return base.MeasureOverride(avail);
        fill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (avail.Width - _left - side >= Math.Min(Room, fill.DesiredSize.Width)) return base.MeasureOverride(avail);

        _under = true;
        var room = Math.Max(0, avail.Width - _left);
        fill.Measure(new Size(room, double.PositiveInfinity));
        // One that is too wide even for a line of its own has to make do with the line.
        foreach (var c in right) if (c.DesiredSize.Width > room) c.Measure(new Size(room, double.PositiveInfinity));
        _top = fill.DesiredSize.Height;
        double x = 0, line = 0, under = 0;
        _places.Clear();
        foreach (var c in right.Where(c => c.DesiredSize.Width > 0))
        {
            if (x > 0 && x + c.DesiredSize.Width > room + 0.5) { under += line + 8; (x, line) = (0, 0); }
            // Without anything to its left, the space before the first one is not needed.
            if (x == 0 && left.Count == 0 && c is FrameworkElement { Margin.Left: > 0 } f) x = -f.Margin.Left;
            _places.Add((c, x, under));
            x += c.DesiredSize.Width;
            line = Math.Max(line, c.DesiredSize.Height);
        }
        under += line;
        return new Size(avail.Width, Math.Max(_top + Gap + under, left.Select(c => c.DesiredSize.Height).DefaultIfEmpty(0).Max()));
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (!_under) return base.ArrangeOverride(size);
        var (left, right, fill) = Parts();
        double x = 0;
        foreach (var c in left) { c.Arrange(new Rect(x, 0, c.DesiredSize.Width, size.Height)); x += c.DesiredSize.Width; }
        fill!.Arrange(new Rect(x, 0, Math.Max(0, size.Width - x), _top));
        foreach (var (c, at, down) in _places) c.Arrange(new Rect(x + at, _top + Gap + down, c.DesiredSize.Width, c.DesiredSize.Height));
        foreach (var c in right) if (c.DesiredSize.Width <= 0) c.Arrange(default);
        return size;
    }
}

/// <summary>Equal columns, as many as fit and never more than Columns. Cards in one row are equally high.</summary>
public sealed class Tiles : Panel
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(Tiles), new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    /// <summary>Narrower than this no column gets, spacing included.</summary>
    public double Least { get; set; } = 230;
    private int _cols = 1;
    private readonly List<double> _rows = [];
    private double _gap;

    private IEnumerable<UIElement> Shown => InternalChildren.OfType<UIElement>().Where(c => c.Visibility != Visibility.Collapsed);

    protected override Size MeasureOverride(Size avail)
    {
        var width = double.IsInfinity(avail.Width) ? Columns * Least : avail.Width;
        _cols = Math.Clamp((int)(width / Least), 1, Math.Max(1, Columns));
        if (Columns == 4 && _cols == 3) _cols = 2; // no single one left over
        _rows.Clear();
        var i = 0;
        foreach (var c in Shown)
        {
            c.Measure(new Size(width / _cols, double.PositiveInfinity));
            if (i++ % _cols == 0) _rows.Add(0);
            _rows[^1] = Math.Max(_rows[^1], c.DesiredSize.Height);
        }
        // Cards that bring no space of their own above and below get some once there is a second row.
        _gap = _rows.Count > 1 && Shown.All(c => c is Border or Panel && ((FrameworkElement)c).Margin is var m && m.Top + m.Bottom < 1) ? 14 : 0;
        return new Size(width, _rows.Sum() + _gap * Math.Max(0, _rows.Count - 1));
    }

    protected override Size ArrangeOverride(Size size)
    {
        double w = size.Width / _cols, y = 0;
        var i = 0;
        foreach (var c in Shown)
        {
            var row = i / _cols;
            if (row >= _rows.Count) break;
            c.Arrange(new Rect(i % _cols * w, y, w, _rows[row]));
            if (++i % _cols == 0) y += _rows[row] + _gap;
        }
        return size;
    }
}

/// <summary>One row of covers: as many as the width has room for. The rest waits until the window is wider.</summary>
public sealed class Strip : Panel
{
    public double Least { get; set; } = 168;
    /// <summary>The text under a cover.</summary>
    public double Extra { get; set; } = 48;
    private const double Gap = 18;
    private double _w;

    protected override Size MeasureOverride(Size avail)
    {
        var width = double.IsInfinity(avail.Width) ? 1000 : avail.Width;
        var cols = Math.Max(2, (int)((width + Gap) / Least));
        _w = (width - Gap * (cols - 1)) / cols;
        var h = _w * 1.5 + Extra;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var c = InternalChildren[i];
            var want = i < cols ? Visibility.Visible : Visibility.Collapsed;
            if (c.Visibility != want) c.Visibility = want;
            if (i < cols) c.Measure(new Size(_w, h));
        }
        return new Size(width, InternalChildren.Count == 0 ? 0 : h);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double x = 0;
        foreach (UIElement c in InternalChildren)
        {
            if (c.Visibility == Visibility.Collapsed) continue;
            c.Arrange(new Rect(x, 0, _w, size.Height));
            x += _w + Gap;
        }
        return size;
    }
}

/// <summary>Fit.Stack="700" on a Grid with columns: below that width its parts stand under each other instead.</summary>
public static class Fit
{
    public static readonly DependencyProperty StackProperty = DependencyProperty.RegisterAttached("Stack", typeof(double), typeof(Fit), new PropertyMetadata(0.0, Changed));
    public static double GetStack(DependencyObject d) => (double)d.GetValue(StackProperty);
    public static void SetStack(DependencyObject d, double v) => d.SetValue(StackProperty, v);
    private static readonly DependencyProperty BeforeProperty = DependencyProperty.RegisterAttached("Before", typeof(List<ColumnDefinition>), typeof(Fit));

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Grid g) return;
        g.SizeChanged += (_, s) => { if (s.WidthChanged) Lay(g, s.NewSize.Width < GetStack(g)); };
    }

    private static void Lay(Grid g, bool stack)
    {
        var before = (List<ColumnDefinition>?)g.GetValue(BeforeProperty);
        if (stack == before is not null) return;
        if (stack)
        {
            g.SetValue(BeforeProperty, g.ColumnDefinitions.ToList());
            // Each column becomes a row; the narrow columns between them become the space in between.
            foreach (var c in g.ColumnDefinitions) g.RowDefinitions.Add(new RowDefinition { Height = c.Width.IsAbsolute && c.Width.Value <= 40 ? new GridLength(16) : GridLength.Auto });
            g.ColumnDefinitions.Clear();
            foreach (UIElement c in g.Children) Grid.SetRow(c, Grid.GetColumn(c));
        }
        else
        {
            g.ClearValue(BeforeProperty);
            foreach (var c in before!) g.ColumnDefinitions.Add(c);
            g.RowDefinitions.Clear();
            foreach (UIElement c in g.Children) Grid.SetRow(c, 0);
        }
    }
}
