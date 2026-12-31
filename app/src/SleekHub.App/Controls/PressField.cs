using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SleekHub.App.Controls;

/// <summary>A button that answers to the press and not to letting go, for measuring how fast someone is.</summary>
public sealed class PressField : Button
{
    public PressField() { ClickMode = ClickMode.Press; SetResourceReference(StyleProperty, "B.Card"); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.IsRepeat) { e.Handled = true; return; } // a held key is one press
        if (e.Key == Key.Space) { if (Command?.CanExecute(null) == true) Command.Execute(null); e.Handled = true; return; }
        base.OnKeyDown(e);
    }
}
