using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SleekHub.App.Controls;
using SleekHub.App.ViewModels;
using SleekHub.Core.Input;

namespace SleekHub.App;

public partial class MainWindow : Window
{
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint hwnd, int attr, in int value, int size);
    private IInputElement? _before;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            Set(33, 2); // Windows 11 rounded corners; ignored where unsupported
            ThemeChanged(((App)Application.Current).IsDark);
            FitScreen();
        };
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized && !_full ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : default;
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not ShellViewModel vm) return;
            Room(vm, Width);
            SizeChanged += (_, e) => Room(vm, e.NewSize.Width);
            Side.Width = vm.IsCollapsed ? 68 : 248;
            Labels(vm.IsCollapsed);
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.IsCollapsed) && _shown != vm.IsCollapsed) Slide(vm.IsCollapsed); if (e.PropertyName == nameof(vm.Big)) FullScreen(vm.Big is not null); };
            vm.Dialogs.PropertyChanged += (_, _) => DialogChanged(vm.Dialogs.Current is not null);
        };
    }

    /// <summary>Where a controller can go right now: an open dialog, or the page behind it.</summary>
    public FrameworkElement InputArea => DataContext is ShellViewModel { Dialogs.Current: not null } ? Layer : Body;

    private bool _full;
    private WindowState _stateBefore;
    private System.Windows.Shell.WindowChrome? _chrome;
    /// <summary>Covers the whole screen, taskbar included, and goes back to exactly the window there was.</summary>
    private void FullScreen(bool on)
    {
        if (on == _full) return;
        BigLayer.Resources = on && DataContext is ShellViewModel v ? v.S.Looks.ForTheSofa() : new ResourceDictionary();
        if (on) (_stateBefore, _chrome) = (WindowState, System.Windows.Shell.WindowChrome.GetWindowChrome(this));
        _full = on;
        WindowState = WindowState.Normal; // a maximised window keeps its size unless it passes through this
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, on ? null : _chrome);
        (WindowStyle, ResizeMode) = on ? (WindowStyle.None, ResizeMode.NoResize) : (WindowStyle.SingleBorderWindow, ResizeMode.CanResize);
        WindowState = on || _stateBefore == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        Root.Margin = default;
        if (!on && WindowState == WindowState.Maximized) Root.Margin = new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4);
        Activate(); // changing the frame can cost a window its place in front
    }

    private void Set(int attr, int v) => DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, attr, v, 4);
    public void ThemeChanged(bool dark) => Set(20, dark ? 1 : 0);

    private double _scale = 1;
    /// <summary>Everything bigger or smaller, on top of what Windows itself is set to.</summary>
    public void Scale(double by)
    {
        if (by == _scale) return;
        _scale = by;
        Body.LayoutTransform = BigLayer.LayoutTransform = Asked.LayoutTransform = by == 1 ? System.Windows.Media.Transform.Identity : new System.Windows.Media.ScaleTransform(by, by);
        if (DataContext is ShellViewModel vm) Room(vm, ActualWidth);
    }

    private bool _tight;
    /// <summary>What changes with the window's width: the sidebar folds, pages get smaller margins and a dialog never gets wider than the window.</summary>
    private void Room(ShellViewModel vm, double width)
    {
        var w = width / _scale;
        vm.Narrow = w < 1040;
        Asked.MaxWidth = Math.Max(300, w - 40);
        if (w < 820 == _tight) return;
        _tight = !_tight;
        foreach (var k in new[] { "PadHead", "PadPage", "PadFill", "PadDetail" }) Resources.Remove(k);
        if (!_tight) return;
        (Resources["PadHead"], Resources["PadPage"], Resources["PadFill"], Resources["PadDetail"]) = (new Thickness(18, 10, 18, 0), new Thickness(18, 0, 4, 0), new Thickness(18, 14, 8, 14), new Thickness(18, 10, 14, 0));
    }

    /// <summary>With the sidebar folded there is no room for a list, so it opens beside the icon.</summary>
    private void OnPc(object s, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel vm) return;
        if (!vm.IsCollapsed) { vm.TogglePcCommand.Execute(null); return; }
        var m = new System.Windows.Controls.ContextMenu { PlacementTarget = PcBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Right, HorizontalOffset = 8 };
        foreach (var n in vm.NavPc) { var i = new System.Windows.Controls.MenuItem { Header = n.Label, Command = n.GoCommand }; Ui.SetIcon(i, n.Icon); m.Items.Add(i); }
        m.IsOpen = true;
    }

    private void FitScreen()
    {
        var a = SystemParameters.WorkArea;
        if (Width > a.Width) Width = Math.Max(MinWidth, a.Width * 0.96);
        if (Height > a.Height) Height = Math.Max(MinHeight, a.Height * 0.96);
        // Centring was worked out from the original size, which would leave part of the window off a small screen.
        Left = Math.Max(a.Left, a.Left + (a.Width - Width) / 2);
        Top = Math.Max(a.Top, a.Top + (a.Height - Height) / 2);
    }

    private bool? _shown;
    private void Slide(bool collapsed)
    {
        _shown = collapsed;
        Labels(collapsed);
        var to = collapsed ? 68.0 : 248;
        if (Ui.ReduceMotion) { Side.BeginAnimation(WidthProperty, null); Side.Width = to; return; }
        Side.BeginAnimation(WidthProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(190)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
    private void Labels(bool collapsed)
    {
        (CollapseBtn.Content, SearchBtn.Content) = collapsed ? (null, null) : ("Collapse", "Search");
        SearchKeys.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
    }

    // Keyboard focus moves into a dialog when it opens and back to where it was when it closes.
    private void DialogChanged(bool open)
    {
        Body.IsEnabled = !open;
        if (open)
        {
            _before ??= Keyboard.FocusedElement;
            Dispatcher.InvokeAsync(() => { Layer.Focus(); Layer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }, DispatcherPriority.Input);
        }
        else { var b = _before; _before = null; Dispatcher.InvokeAsync(() => b?.Focus(), DispatcherPriority.Input); }
    }

    private static PadKey? Big(Key k) => k switch
    {
        Key.Left => PadKey.Left, Key.Right => PadKey.Right, Key.Up => PadKey.Up, Key.Down => PadKey.Down, Key.PageUp => PadKey.PageBack, Key.PageDown => PadKey.PageForward,
        Key.Enter or Key.Space => PadKey.Accept, Key.Escape or Key.Back => PadKey.Back, Key.D => PadKey.Details, Key.F => PadKey.Favorite, Key.Q => PadKey.PreviousTab, Key.E => PadKey.NextTab, Key.Apps => PadKey.Menu, _ => null,
    };

    // Handled here rather than on the dialog, because focus can be lost when a dialog swaps its buttons.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is ShellViewModel { Dialogs.Current: { } d }) { d.CancelCommand.Execute(null); e.Handled = true; }
        else if (DataContext is ShellViewModel { Dialogs.Current: null, Big: { } big } && Keyboard.Modifiers == ModifierKeys.None && Big(e.Key) is { } k) { big.Pad = false; big.Press(k); e.Handled = true; }
        // The page behind the full-screen view still has the focus. It must not move, press or type anything there.
        else if (DataContext is ShellViewModel { Dialogs.Current: null, Big: not null } && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && e.Key is Key.Tab or Key.Space or Key.Back or Key.Delete or (>= Key.D0 and <= Key.Z) or (>= Key.NumPad0 and <= Key.Divide)) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }

    private void OnMinimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object s, RoutedEventArgs e) => Close();
    protected override void OnMouseDown(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.XButton1 && DataContext is ShellViewModel vm) vm.GoBack(); base.OnMouseDown(e); }
}
