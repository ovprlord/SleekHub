using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SleekHub.App.ViewModels;

namespace SleekHub.App.Controls;

/// <summary>One long row of equally wide items. The chosen one stays near the left, with the one before it still in sight. Only items on screen exist as controls.</summary>
public sealed class BigRow : ListBox
{
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(double), typeof(BigRow), new PropertyMetadata(194.0));
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }
    private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register("Offset", typeof(double), typeof(BigRow), new PropertyMetadata(0.0, (o, e) => ((BigRow)o)._scroll?.ScrollToHorizontalOffset((double)e.NewValue)));
    private ScrollViewer? _scroll;

    public BigRow() => SizeChanged += (_, _) => Follow(false);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _scroll = GetTemplateChild("Scroll") as ScrollViewer;
        Dispatcher.InvokeAsync(() => Follow(false), DispatcherPriority.Loaded);
    }
    protected override void OnSelectionChanged(SelectionChangedEventArgs e) { base.OnSelectionChanged(e); Dispatcher.InvokeAsync(() => Follow(true), DispatcherPriority.Loaded); }

    private void Follow(bool smooth)
    {
        if (_scroll is null || SelectedIndex < 0) return;
        var to = Math.Clamp((SelectedIndex - 1) * Step, 0, Math.Max(0, _scroll.ScrollableWidth));
        var from = _scroll.HorizontalOffset;
        BeginAnimation(OffsetProperty, null);
        if (!smooth || Ui.ReduceMotion || Math.Abs(to - from) > Step * 8) { SetValue(OffsetProperty, from); SetValue(OffsetProperty, to); return; }
        BeginAnimation(OffsetProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
    // The wheel moves between the rows, not along them, and a press never selects by itself: the page decides.
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e) { }
    protected override void OnKeyDown(KeyEventArgs e) { }
}

/// <summary>Rows below each other. The chosen one slides to the top.</summary>
public sealed class BigStack : ScrollViewer
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(nameof(Row), typeof(int), typeof(BigStack), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (o, _) => ((BigStack)o).Later(true)));
    public int Row { get => (int)GetValue(RowProperty); set => SetValue(RowProperty, value); }
    private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register("Offset", typeof(double), typeof(BigStack), new PropertyMetadata(0.0, (o, e) => ((BigStack)o).ScrollToVerticalOffset((double)e.NewValue)));
    private int _wheel;

    public BigStack()
    {
        (Focusable, VerticalScrollBarVisibility, HorizontalScrollBarVisibility) = (false, ScrollBarVisibility.Hidden, ScrollBarVisibility.Disabled);
        SizeChanged += (_, _) => Later(false);
        ScrollChanged += (_, e) => { if (e.ExtentHeightChange != 0) Later(false); };
    }
    private void Later(bool smooth) => Dispatcher.InvokeAsync(() => Follow(smooth), DispatcherPriority.Loaded);
    private void Follow(bool smooth)
    {
        if (Content is not ItemsControl l || Row < 0 || l.ItemContainerGenerator.ContainerFromIndex(Row) is not FrameworkElement row || !row.IsVisible) return;
        var to = Math.Clamp(row.TransformToAncestor(l).Transform(default).Y, 0, ScrollableHeight);
        var from = VerticalOffset;
        BeginAnimation(OffsetProperty, null);
        if (!smooth || Ui.ReduceMotion) { SetValue(OffsetProperty, from); SetValue(OffsetProperty, to); return; }
        BeginAnimation(OffsetProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (e.Timestamp - _wheel is >= 0 and < 160 || Content is not ItemsControl l) return;
        _wheel = e.Timestamp;
        SetCurrentValue(RowProperty, Math.Clamp(Row + (e.Delta < 0 ? 1 : -1), 0, Math.Max(0, l.Items.Count - 1)));
    }
}

/// <summary>A grid that tells how many items stand next to each other, so the page knows what is below.</summary>
public sealed class BigGrid : ListBox
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(BigGrid), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }

    public BigGrid() => LayoutUpdated += (_, _) => { if (IsVisible && Find(this) is { } p && p.Columns != Columns) SetCurrentValue(ColumnsProperty, p.Columns); };
    protected override void OnSelectionChanged(SelectionChangedEventArgs e) { base.OnSelectionChanged(e); Dispatcher.InvokeAsync(() => { if (SelectedItem is { } i) ScrollIntoView(i); }, DispatcherPriority.Loaded); }
    protected override void OnKeyDown(KeyEventArgs e) { }
    private CardPanel? _panel;
    private CardPanel? Find(DependencyObject o)
    {
        if (_panel is { IsVisible: true }) return _panel;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if ((c as CardPanel ?? Find(c)) is { } p) return _panel = p; }
        return null;
    }
}

/// <summary>Draws everything as large as the screen asks for: laid out for 1600 by 900, and the same on a small monitor and a big TV.</summary>
public sealed class BigStage : Border
{
    protected override void OnRenderSizeChanged(SizeChangedInfo i)
    {
        base.OnRenderSizeChanged(i);
        if (Child is not FrameworkElement c || ActualWidth < 1) return;
        var by = Math.Clamp(Math.Min(ActualHeight / 900, ActualWidth / 1280), 0.5, 4);
        c.LayoutTransform = new ScaleTransform(by, by);
    }
}

/// <summary>Plays a clip across the whole screen, again and again.</summary>
public sealed class BigVideo : Grid
{
    public static readonly DependencyProperty ViewerProperty = DependencyProperty.Register(nameof(Viewer), typeof(BigViewer), typeof(BigVideo), new PropertyMetadata(null, (o, e) => ((BigVideo)o).Follow(e.OldValue as BigViewer, e.NewValue as BigViewer)));
    public static readonly DependencyProperty FileProperty = DependencyProperty.Register(nameof(File), typeof(string), typeof(BigVideo), new PropertyMetadata(null, (o, _) => ((BigVideo)o).Open()));
    public BigViewer? Viewer { get => (BigViewer?)GetValue(ViewerProperty); set => SetValue(ViewerProperty, value); }
    public string? File { get => (string?)GetValue(FileProperty); set => SetValue(FileProperty, value); }

    private readonly MediaElement _m = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Uniform };
    private readonly Border _done = new() { Height = 4, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Words _bad = new() { Text = "Windows cannot play this video.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _playing;

    public BigVideo()
    {
        _done.SetResourceReference(Border.BackgroundProperty, "Accent");
        _bad.SetResourceReference(StyleProperty, "T.Section");
        Children.Add(_m); Children.Add(_done); Children.Add(_bad);
        _m.MediaEnded += (_, _) => { _m.Position = default; _m.Play(); };
        _m.MediaFailed += (_, _) => _bad.Visibility = Visibility.Visible;
        _timer.Tick += (_, _) => { if (_m.NaturalDuration is { HasTimeSpan: true, TimeSpan.Ticks: > 0 } d) _done.Width = Math.Clamp(ActualWidth * _m.Position / d.TimeSpan, 0, ActualWidth); };
        Loaded += (_, _) => Open();
        Unloaded += (_, _) => Shut();
    }
    private void Follow(BigViewer? was, BigViewer? now)
    {
        if (was is not null) { was.PauseAsked -= Pause; was.SkipAsked -= Skip; }
        if (now is not null) { now.PauseAsked += Pause; now.SkipAsked += Skip; }
    }
    private void Open()
    {
        Shut();
        if (!IsLoaded || File is not { } f) return;
        _m.Source = new Uri(f);
        _m.Play();
        _playing = true;
        _timer.Start();
    }
    private void Shut()
    {
        _timer.Stop();
        _m.Stop(); _m.Close();
        _m.Source = null;
        _done.Width = 0;
        _bad.Visibility = Visibility.Collapsed;
    }
    private void Pause() { if (_playing) _m.Pause(); else _m.Play(); _playing = !_playing; }
    private void Skip(int s) { if (_m.NaturalDuration is { HasTimeSpan: true } d) _m.Position = TimeSpan.FromSeconds(Math.Clamp(_m.Position.TotalSeconds + s, 0, Math.Max(0, d.TimeSpan.TotalSeconds - 0.2))); }
}
