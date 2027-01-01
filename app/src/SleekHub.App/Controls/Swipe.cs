using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SleekHub.App.Controls;

/// <summary>Turning from one thing to the next with the mouse wheel, and the small move that shows it.</summary>
public static class Swipe
{
    /// <summary>Called with -1 or 1. Here the wheel turns instead of scrolling the page.</summary>
    public static readonly DependencyProperty TurnProperty = Make("Turn", false);
    /// <summary>The same, but only while Shift is held, so that the page still scrolls.</summary>
    public static readonly DependencyProperty ShiftTurnProperty = Make("ShiftTurn", true);
    public static ICommand? GetTurn(DependencyObject o) => (ICommand?)o.GetValue(TurnProperty);
    public static void SetTurn(DependencyObject o, ICommand? v) => o.SetValue(TurnProperty, v);
    public static ICommand? GetShiftTurn(DependencyObject o) => (ICommand?)o.GetValue(ShiftTurnProperty);
    public static void SetShiftTurn(DependencyObject o, ICommand? v) => o.SetValue(ShiftTurnProperty, v);

    private static DependencyProperty Make(string name, bool shift) => DependencyProperty.RegisterAttached(name, typeof(ICommand), typeof(Swipe), new PropertyMetadata(null, (o, e) =>
    {
        if (o is not UIElement u || e.OldValue is not null || e.NewValue is null) return;
        var last = 0; // a touchpad sends dozens of small steps for one move
        u.PreviewMouseWheel += (_, a) =>
        {
            if (shift && Keyboard.Modifiers != ModifierKeys.Shift || (ICommand?)o.GetValue(shift ? ShiftTurnProperty : TurnProperty) is not { } c || !c.CanExecute(1)) return;
            a.Handled = true;
            if (a.Timestamp - last is >= 0 and < 220) return;
            last = a.Timestamp;
            c.Execute(a.Delta > 0 ? -1 : 1);
        };
    }));

    /// <summary>Lets the element slide in whenever this changes.</summary>
    public static readonly DependencyProperty ShowProperty = DependencyProperty.RegisterAttached("Show", typeof(object), typeof(Swipe), new PropertyMetadata(null, (o, e) =>
    {
        if (o is not FrameworkElement { IsLoaded: true } f || e.OldValue is null || e.NewValue is null || Ui.ReduceMotion) return;
        var t = new TranslateTransform();
        f.RenderTransform = t;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        f.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop });
    }));
    public static object? GetShow(DependencyObject o) => o.GetValue(ShowProperty);
    public static void SetShow(DependencyObject o, object? v) => o.SetValue(ShowProperty, v);
}
