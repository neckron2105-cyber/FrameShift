using Microsoft.UI.Input;
using MonitorFlow.Core.Services;
using Windows.System;
using Windows.UI.Core;

namespace MonitorFlow.App.Services;

internal static class HotkeyCapture
{
    /// <summary>Teclas modificadoras pulsadas en este momento (Ctrl, Alt, Shift, Win).</summary>
    public static uint PressedModifiers()
    {
        uint modifiers = 0;
        if (IsKeyDown(VirtualKey.Control)) modifiers |= HotkeyText.Control;
        if (IsKeyDown(VirtualKey.Menu)) modifiers |= HotkeyText.Alt;
        if (IsKeyDown(VirtualKey.Shift)) modifiers |= HotkeyText.Shift;
        if (IsKeyDown(VirtualKey.LeftWindows) || IsKeyDown(VirtualKey.RightWindows)) modifiers |= HotkeyText.Win;
        return modifiers;
    }

    private static bool IsKeyDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
