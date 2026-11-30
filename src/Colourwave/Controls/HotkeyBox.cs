using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Colourwave.Core;
using Colourwave.ViewModels;

namespace Colourwave.Controls;

/// <summary>Click, then press a key combination. Backspace/Delete clears, Escape cancels.</summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty BindingValueProperty = DependencyProperty.Register(nameof(BindingValue), typeof(HotkeyBinding), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((HotkeyBox)d).Show()));

    public HotkeyBinding? BindingValue { get => (HotkeyBinding?)GetValue(BindingValueProperty); set => SetValue(BindingValueProperty, value); }

    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        Cursor = Cursors.Hand;
        Loaded += (_, _) => Show();
        Unloaded += (_, _) => App.Vm?.RegisterHotkeys(); // re-register if focus left mid-capture
    }

    void Show() => Text = IsKeyboardFocused ? "Press a key combination…" : HotkeyFormat.Format(BindingValue);

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        App.Vm?.SuspendHotkeys(); // so pressing the current combo is captured, not triggered
        Show();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        App.Vm?.RegisterHotkeys();
        Show();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (key == Key.Escape) { Keyboard.ClearFocus(); MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); return; }
        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None) { BindingValue = null; MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); return; }

        int mods = 0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= 1;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= 2;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= 4;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= 8;
        bool fKey = key >= Key.F1 && key <= Key.F24;
        if (mods == 0 && !fKey && !(key >= Key.NumPad0 && key <= Key.Divide)) { Text = "Add Ctrl, Alt or Shift (or use F1–F24)"; return; }
        BindingValue = new HotkeyBinding(mods, KeyInterop.VirtualKeyFromKey(key));
        MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
    }
}
