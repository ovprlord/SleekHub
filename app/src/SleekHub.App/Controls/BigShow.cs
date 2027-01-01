using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using SleekHub.App.Services;

namespace SleekHub.App.Controls;

/// <summary>Movement for big picture mode. Every move ends by itself, so a screen nobody touches costs nothing. All of it stands still with "Reduce motion".</summary>
public static class Fx
{
    private static readonly CubicEase Out = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly BackEase Spring = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 });
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    internal static DoubleAnimation Go(double to, int ms, double? from = null, int wait = 0, bool spring = false) => new(to, TimeSpan.FromMilliseconds(ms)) { From = from, BeginTime = TimeSpan.FromMilliseconds(wait), EasingFunction = spring ? Spring : Out };

    private static (ScaleTransform Size, TranslateTransform Place) Moves(UIElement u)
    {
        if (u.RenderTransform is TransformGroup { IsFrozen: false, Children: [ScaleTransform a, TranslateTransform b] }) return (a, b);
        var (s, t) = (new ScaleTransform(), new TranslateTransform());
        u.RenderTransform = new TransformGroup { Children = { s, t } };
        u.RenderTransformOrigin = new(0.5, 0.5);
        return (s, t);
    }

    /// <summary>The one the controller is on comes forward.</summary>
    public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached("Lift", typeof(bool), typeof(Fx), new PropertyMetadata(false, (o, e) =>
    {
        if (o is not FrameworkElement f) return;
        var (size, _) = Moves(f);
        var to = (bool)e.NewValue ? GetLiftTo(f) : 1;
        if (Ui.ReduceMotion || !f.IsLoaded) { size.BeginAnimation(ScaleTransform.ScaleXProperty, null); size.BeginAnimation(ScaleTransform.ScaleYProperty, null); (size.ScaleX, size.ScaleY) = (to, to); return; }
        var a = Go(to, (bool)e.NewValue ? 300 : 200, spring: (bool)e.NewValue);
        size.BeginAnimation(ScaleTransform.ScaleXProperty, a); size.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }));
    public static bool GetLift(DependencyObject o) => (bool)o.GetValue(LiftProperty);
    public static void SetLift(DependencyObject o, bool v) => o.SetValue(LiftProperty, v);
    public static readonly DependencyProperty LiftToProperty = DependencyProperty.RegisterAttached("LiftTo", typeof(double), typeof(Fx), new PropertyMetadata(1.08));
    public static double GetLiftTo(DependencyObject o) => (double)o.GetValue(LiftToProperty);
    public static void SetLiftTo(DependencyObject o, double v) => o.SetValue(LiftToProperty, v);

    /// <summary>Comes in whenever it appears, this many milliseconds after the page. Rising, or from the side with <see cref="SideProperty"/>.</summary>
    public static readonly DependencyProperty ComeProperty = DependencyProperty.RegisterAttached("Come", typeof(int), typeof(Fx), new PropertyMetadata(-1, (o, e) =>
    {
        if (o is not FrameworkElement f || (int)e.OldValue >= 0) return;
        f.IsVisibleChanged += (_, a) => { if ((bool)a.NewValue) Enter(f, GetCome(f)); };
        f.Loaded += (_, _) => { if (f.IsVisible) Enter(f, GetCome(f)); };
    }));
    public static int GetCome(DependencyObject o) => (int)o.GetValue(ComeProperty);
    public static void SetCome(DependencyObject o, int v) => o.SetValue(ComeProperty, v);
    public static readonly DependencyProperty SideProperty = DependencyProperty.RegisterAttached("Side", typeof(double), typeof(Fx), new PropertyMetadata(0.0));
    public static double GetSide(DependencyObject o) => (double)o.GetValue(SideProperty);
    public static void SetSide(DependencyObject o, double v) => o.SetValue(SideProperty, v);

    /// <summary>Comes in again each time this changes.</summary>
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(object), typeof(Fx), new PropertyMetadata(null, (o, e) => { if (o is FrameworkElement { IsLoaded: true, IsVisible: true } f && e.NewValue is not null) Enter(f, Math.Max(0, GetCome(f))); }));
    public static object? GetOn(DependencyObject o) => o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, object? v) => o.SetValue(OnProperty, v);

    public static void Enter(FrameworkElement f, int wait)
    {
        if (Ui.ReduceMotion || wait < 0) return; // without its item, the number of a template falls back to -1
        var (_, place) = Moves(f);
        var side = GetSide(f);
        DoubleAnimation Free(DoubleAnimation a) { a.FillBehavior = FillBehavior.Stop; return a; }
        // Hidden until its turn: the animation itself holds the first value while it waits.
        var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(wait + 320), FillBehavior = FillBehavior.Stop, KeyFrames = { new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(default)), new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(wait))), new EasingDoubleKeyFrame((double)f.GetAnimationBaseValue(UIElement.OpacityProperty), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(wait + 320)), Out) } };
        f.BeginAnimation(UIElement.OpacityProperty, fade);
        place.BeginAnimation(side != 0 ? TranslateTransform.XProperty : TranslateTransform.YProperty, Free(Go(0, 460, side != 0 ? side : 26, wait)));
    }
}

/// <summary>A band of light that runs across a cover once, when it is chosen.</summary>
public sealed class Shine : FrameworkElement
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.Register(nameof(On), typeof(bool), typeof(Shine), new PropertyMetadata(false, (o, e) => { if ((bool)e.NewValue) ((Shine)o).Run(); }));
    public bool On { get => (bool)GetValue(OnProperty); set => SetValue(OnProperty, value); }
    public double Radius { get; set; } = 12;
    private readonly TranslateTransform _at = new(-4000, 0);
    private static readonly Brush Band = Make();
    private static LinearGradientBrush Make()
    {
        var b = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0), GradientStops = { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(70, 255, 255, 255), 0.5), new(Color.FromArgb(0, 255, 255, 255), 1) } };
        b.Freeze();
        return b;
    }
    public Shine() { IsHitTestVisible = false; Loaded += (_, _) => { if (On) Run(); }; }
    private void Run()
    {
        if (Ui.ReduceMotion || !IsLoaded) return;
        var w = Math.Max(120, ActualWidth);
        _at.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-w * 1.2, w * 1.5, TimeSpan.FromMilliseconds(750)) { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), Radius, Radius));
        dc.PushTransform(_at);
        dc.PushTransform(new SkewTransform(-20, 0, w / 2, h / 2));
        dc.DrawRectangle(Band, null, new Rect(0, -10, w * 0.55, h + 20));
        dc.Pop(); dc.Pop(); dc.Pop();
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); InvalidateVisual(); }
}

/// <summary>The picture behind everything. A new one fades in over the last, and comes closer very slowly. A clip plays there without sound once you stay on it.</summary>
public sealed class BigBackdrop : Grid
{
    private static DependencyProperty Text(string name, Action<BigBackdrop> changed) => DependencyProperty.Register(name, typeof(string), typeof(BigBackdrop), new PropertyMetadata(null, (o, _) => changed((BigBackdrop)o)));
    public static readonly DependencyProperty SourceProperty = Text(nameof(Source), b => b.Load()), VideoProperty = Text(nameof(Video), b => b.Await());
    public string? Source { get => (string?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string? Video { get => (string?)GetValue(VideoProperty); set => SetValue(VideoProperty, value); }

    private Image _front = Make(), _back = Make();
    private readonly Grid _film = new() { ClipToBounds = true };
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(1100) };
    private MediaElement? _m;
    private int _gen;

    private static Image Make()
    {
        var i = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0, RenderTransformOrigin = new(0.6, 0.4), RenderTransform = new ScaleTransform() };
        RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.Linear); // it moves: the better one would be worked out again for every frame
        return i;
    }
    public BigBackdrop()
    {
        (IsHitTestVisible, ClipToBounds) = (false, true);
        Children.Add(_back); Children.Add(_front); Children.Add(_film);
        _wait.Tick += (_, _) => { _wait.Stop(); Play(); };
        Loaded += (_, _) => { Load(); Await(); };
        Unloaded += (_, _) => { _wait.Stop(); Shut(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Await(); else { _wait.Stop(); Shut(); } };
    }

    private async void Load()
    {
        if (!IsLoaded) return;
        var gen = ++_gen;
        ImageSource? i = null;
        if (!string.IsNullOrEmpty(Source))
            try { i = await ImageLoader.LoadAsync(Source, 1920); } catch (OperationCanceledException) { }
        if (gen != _gen || i is not null && ReferenceEquals(i, _front.Source) && _front.Opacity > 0.9) return;
        (_front, _back) = (_back, _front);
        SetZIndex(_back, 0); SetZIndex(_front, 1); SetZIndex(_film, 2);
        var gone = _back;
        var still = Ui.ReduceMotion;
        void Done() { if (!ReferenceEquals(gone, _front)) gone.Source = null; }
        if (still) { _back.BeginAnimation(OpacityProperty, null); _front.BeginAnimation(OpacityProperty, null); _back.Opacity = 0; _front.Source = i; _front.Opacity = i is null ? 0 : 1; Done(); return; }
        var leave = Fx.Go(0, 800);
        leave.Completed += (_, _) => Done();
        _back.BeginAnimation(OpacityProperty, leave);
        _front.Source = i;
        _front.BeginAnimation(OpacityProperty, Fx.Go(i is null ? 0 : 1, 700, 0));
        if (i is null) return;
        var closer = new DoubleAnimation(1, 1.08, TimeSpan.FromSeconds(16)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(closer, 30);
        var size = (ScaleTransform)_front.RenderTransform;
        size.BeginAnimation(ScaleTransform.ScaleXProperty, closer); size.BeginAnimation(ScaleTransform.ScaleYProperty, closer);
    }

    private void Await()
    {
        _wait.Stop();
        Shut();
        if (IsLoaded && IsVisible && !Ui.ReduceMotion && Video is { Length: > 0 }) _wait.Start();
    }
    private void Play()
    {
        if (Video is not { } f || !IsVisible) return;
        var m = _m = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        m.MediaOpened += (_, _) => m.BeginAnimation(OpacityProperty, Fx.Go(1, 600, 0));
        m.MediaEnded += (_, _) => { m.Position = default; m.Play(); };
        m.MediaFailed += (_, _) => { if (ReferenceEquals(_m, m)) Shut(); };
        _film.Children.Add(m);
        m.Source = new Uri(f);
        m.Play();
    }
    private void Shut()
    {
        if (_m is not { } m) return;
        _m = null;
        m.Stop(); m.Close(); m.Source = null;
        _film.Children.Remove(m);
    }
}

/// <summary>Puts a line under the chosen tab, which slides there.</summary>
public sealed class BigTabs : Grid
{
    public static readonly DependencyProperty AtProperty = DependencyProperty.Register(nameof(At), typeof(int), typeof(BigTabs), new PropertyMetadata(0, (o, _) => ((BigTabs)o).Follow(true)));
    public int At { get => (int)GetValue(AtProperty); set => SetValue(AtProperty, value); }
    private readonly Border _line = new() { Height = 4, CornerRadius = new(2), Width = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, RenderTransform = new TranslateTransform(), IsHitTestVisible = false };
    private double _x, _w;
    public BigTabs()
    {
        _line.SetResourceReference(Border.BackgroundProperty, "Accent");
        Loaded += (_, _) => { if (_line.Parent is null) Children.Add(_line); Follow(false); };
        LayoutUpdated += (_, _) => { if (IsVisible && Place() is var (x, w) && (Math.Abs(x - _x) > 0.5 || Math.Abs(w - _w) > 0.5)) Move(x, w, _w > 0); };
    }
    private (double X, double Width)? Place() => Children.Count > 0 && Children[0] is ItemsControl l && l.ItemContainerGenerator.ContainerFromIndex(At) is FrameworkElement { ActualWidth: > 0 } c && VisualTreeHelper.GetChildrenCount(c) > 0 && VisualTreeHelper.GetChild(c, 0) is FrameworkElement { ActualWidth: > 0 } f
        ? (f.TransformToAncestor(this).Transform(default).X, f.ActualWidth) : null;
    private void Follow(bool smooth) { if (Place() is var (x, w)) Move(x, w, smooth); }
    private void Move(double x, double w, bool smooth)
    {
        (_x, _w) = (x, w);
        var ms = smooth && !Ui.ReduceMotion ? 300 : 1;
        _line.RenderTransform.BeginAnimation(TranslateTransform.XProperty, Fx.Go(x, ms));
        _line.BeginAnimation(WidthProperty, Fx.Go(w, ms));
    }
}

/// <summary>The way in: the mark, a band of light, and then the screen behind it.</summary>
public sealed class BigIntro : Grid
{
    public BigIntro()
    {
        IsHitTestVisible = false;
        Background = new SolidColorBrush(Color.FromRgb(6, 8, 7));
        var mark = new Path { Data = Geometry.Parse("M194,0 L525,0 441,79 205,79 145,138 406,138 484,209 362,324 0,324 80,247 335,247 387,197 163,197 72,116 Z"), Fill = Brushes.White, Stretch = Stretch.Uniform, Width = 190, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0, RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new ScaleTransform(0.86, 0.86) };
        var light = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0.35), GradientStops = { new(Color.FromRgb(232, 238, 235), 0), new(Color.FromRgb(232, 238, 235), 0), new(Color.FromRgb(62, 226, 140), 0), new(Color.FromRgb(232, 238, 235), 0), new(Color.FromRgb(232, 238, 235), 1) } };
        mark.Fill = light;
        Children.Add(mark);
        Loaded += (_, _) =>
        {
            if (Ui.ReduceMotion) { Visibility = Visibility.Collapsed; return; }
            Opacity = 1;
            mark.BeginAnimation(OpacityProperty, Fx.Go(1, 260, 0));
            var grow = Fx.Go(1, 900);
            mark.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, grow); mark.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            for (var i = 1; i <= 3; i++) light.GradientStops[i].BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(-0.5 + i * 0.16, 0.85 + i * 0.16, TimeSpan.FromMilliseconds(620)) { BeginTime = TimeSpan.FromMilliseconds(160), EasingFunction = new SineEase() });
            var leave = Fx.Go(0, 420, 1, 820);
            leave.Completed += (_, _) => Visibility = Visibility.Collapsed;
            BeginAnimation(OpacityProperty, leave);
        };
    }
}

/// <summary>Rings of light behind the cover while a game starts. They stop after half a minute, whatever the game does.</summary>
public sealed class BigPulse : Grid
{
    public BigPulse()
    {
        IsHitTestVisible = false;
        for (var i = 0; i < 3; i++)
        {
            var ring = new Border { BorderThickness = new(2), CornerRadius = new(22), Opacity = 0, RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new ScaleTransform() };
            ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
            Children.Add(ring);
        }
        Loaded += (_, _) =>
        {
            if (Ui.ReduceMotion) return;
            for (var i = 0; i < Children.Count; i++)
            {
                var ring = (Border)Children[i];
                DoubleAnimation A(double from, double to) { var a = Fx.Go(to, 2400, from, i * 800); a.RepeatBehavior = new(TimeSpan.FromSeconds(30)); Timeline.SetDesiredFrameRate(a, 30); return a; }
                ring.BeginAnimation(OpacityProperty, A(0.55, 0));
                ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, A(1, 1.45)); ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, A(1, 1.3));
            }
        };
    }
}
