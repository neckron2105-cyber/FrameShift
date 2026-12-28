using MonitorFlow.Core.Models;
using Windows.System;

namespace MonitorFlow.Core.Services;

/// <summary>Crea atajos globales a partir de las teclas pulsadas.</summary>
public static class HotkeyText
{
    // Same values as RegisterHotKey's MOD_*
    public const uint Alt = 0x0001;
    public const uint Control = 0x0002;
    public const uint Shift = 0x0004;
    public const uint Win = 0x0008;

    public static bool IsModifier(VirtualKey key) => key
        is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
        or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
        or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
        or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    public static HotkeyBinding Create(uint modifiers, VirtualKey key)
    {
        var parts = new List<string>();
        if ((modifiers & Control) != 0) parts.Add("Ctrl");
        if ((modifiers & Alt) != 0) parts.Add("Alt");
        if ((modifiers & Shift) != 0) parts.Add("Shift");
        if ((modifiers & Win) != 0) parts.Add("Win");

        string name = key.ToString();
        bool isDigit = name.StartsWith("Number", StringComparison.Ordinal) && name.Length == 7; // Number0..Number9
        parts.Add(isDigit ? name[6..] : name);

        return new HotkeyBinding { Modifiers = modifiers, VirtualKey = (uint)key, DisplayText = string.Join(" + ", parts) };
    }
}
