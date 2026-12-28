using MonitorFlow.Core.Interop;
using Windows.Gaming.Input;
using static MonitorFlow.Core.Interop.XInputNative;

namespace MonitorFlow.Core.Services;

[Flags]
public enum XInputButtons : ushort
{
    None = 0,
    DPadLeft = XINPUT_GAMEPAD_DPAD_LEFT,
    DPadRight = XINPUT_GAMEPAD_DPAD_RIGHT,
    Start = XINPUT_GAMEPAD_START,
    Back = XINPUT_GAMEPAD_BACK,
    LeftShoulder = XINPUT_GAMEPAD_LEFT_SHOULDER,
    RightShoulder = XINPUT_GAMEPAD_RIGHT_SHOULDER,
    Guide = XINPUT_GAMEPAD_GUIDE,
    A = XINPUT_GAMEPAD_A,
    B = XINPUT_GAMEPAD_B
}

public enum ControllerGlyphStyle
{
    Xbox,
    PlayStation
}

public sealed record ControllerDeviceInfo(
    string DeviceId,
    string DisplayName,
    ushort VendorId,
    ushort ProductId,
    int Slot,
    ControllerGlyphStyle GlyphStyle,
    bool IsUniqueHardwareId);

public interface IXInputService
{
    IReadOnlyList<int> GetConnectedSlots();
    IReadOnlyList<ControllerDeviceInfo> GetConnectedControllers();
    XInputButtons GetPressedButtons(int slot);
    XInputButtons GetAnyPressedButtons();
    ControllerGlyphStyle GetControllerStyle(int slot);
}

/// <summary>
/// Detecta controles Xbox/XInput (xinput1_4.dll + Windows.Gaming.Input.Gamepad) y controles
/// nativos de PlayStation DualShock 4 / DualSense / DualSense Edge (Windows.Gaming.Input.RawGameController)
/// tanto por USB como por Bluetooth, sin necesidad de DS4Windows ni Steam Input.
/// </summary>
public sealed class XInputService : IXInputService
{
    private const ushort SonyVendorId = 0x054C;

    // Known Sony PlayStation controller Product IDs (DS4 v1/v2/Dongle, DualSense, DualSense Edge)
    private static readonly HashSet<ushort> SonyPlayStationGamepadPids =
    [
        0x05C4, // DualShock 4 (CUH-ZCT1)
        0x09CC, // DualShock 4 v2 (CUH-ZCT2)
        0x0BA0, // DualShock 4 USB Wireless Adapter
        0x0CE6, // DualSense (PS5)
        0x0DF2  // DualSense Edge (PS5)
    ];

    /// <summary>Primer puerto de los controles PlayStation nativos (los de XInput son 0-3).</summary>
    public const int PlayStationSlotBase = 10;
    private const short StickThreshold = 20000; // About 60%: a deliberate push, not drift
    private bool _exSupported = true;

    public XInputService()
    {
        // Subscribing activates WinRT Windows.Gaming.Input enumeration in unpackaged desktop apps
        try
        {
            Gamepad.GamepadAdded += (_, _) => { };
            Gamepad.GamepadRemoved += (_, _) => { };
            RawGameController.RawGameControllerAdded += (_, _) => { };
            RawGameController.RawGameControllerRemoved += (_, _) => { };
        }
        catch
        {
            // Ignore in restricted/headless sessions
        }
    }

    public IReadOnlyList<int> GetConnectedSlots()
    {
        var slots = new SortedSet<int>();

        // 1. Classic XInput slots (0..3)
        for (uint i = 0; i < XUSER_MAX_COUNT; i++)
        {
            if (TryReadXInput(i, out _))
            {
                slots.Add((int)i);
            }
        }

        // 2. WinRT Gamepad (modern Xbox/GIP Bluetooth controllers)
        try
        {
            var gamepads = Gamepad.Gamepads;
            for (int i = 0; i < gamepads.Count; i++)
            {
                slots.Add(i);
            }
        }
        catch { }

        // 3. Native PlayStation controllers via RawGameController (slots 10+)
        // If XInput slot 0 is already active (e.g. via DS4Windows/Steam virtual Xbox controller),
        // we avoid duplicating a second slot so it doesn't double-trigger, while still detecting PS glyph style.
        try
        {
            var psControllers = GetPlayStationRawControllers();
            if (psControllers.Count > 0 && slots.Count == 0)
            {
                for (int i = 0; i < psControllers.Count; i++)
                {
                    slots.Add(PlayStationSlotBase + i);
                }
            }
        }
        catch { }

        return slots.ToList();
    }

    public IReadOnlyList<ControllerDeviceInfo> GetConnectedControllers()
    {
        var result = new List<ControllerDeviceInfo>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Modern WinRT Gamepads mapped to RawGameController (exposes NonRoamableId, DisplayName, VID, PID)
        try
        {
            var gamepads = Gamepad.Gamepads;
            for (int i = 0; i < gamepads.Count; i++)
            {
                var raw = RawGameController.FromGameController(gamepads[i]);
                if (raw is not null)
                {
                    var info = CreateDeviceInfoFromRaw(raw, slot: i);
                    if (seenIds.Add(info.DeviceId))
                    {
                        result.Add(info);
                    }
                }
            }
        }
        catch { }

        // 2. Native RawGameControllers (captures DualSense / DualShock 4 / 8BitDo / direct USB/BT HID controllers)
        try
        {
            int psIdx = 0;
            foreach (var raw in RawGameController.RawGameControllers)
            {
                bool isSony = raw.HardwareVendorId == SonyVendorId;
                bool isGamepad = isSony
                    ? (SonyPlayStationGamepadPids.Contains(raw.HardwareProductId) || (raw.ButtonCount >= 12 && raw.AxisCount >= 4))
                    : (raw.ButtonCount >= 10 && raw.AxisCount >= 4);

                if (!isGamepad) continue;

                int slot = isSony ? (PlayStationSlotBase + psIdx++) : Math.Min(result.Count, 3);
                var info = CreateDeviceInfoFromRaw(raw, slot);
                if (seenIds.Add(info.DeviceId))
                {
                    result.Add(info);
                }
            }
        }
        catch { }

        // 3. Fallback to classic XInput slots if WinRT RawGameController wasn't populated
        if (result.Count == 0)
        {
            foreach (int slot in GetConnectedSlots())
            {
                var style = GetControllerStyle(slot);
                string fallbackId = $"XINPUT_SLOT_{slot}";
                string name = style == ControllerGlyphStyle.PlayStation
                    ? $"PlayStation Controller #{slot + 1}"
                    : $"Xbox / XInput Controller #{slot + 1}";
                result.Add(new ControllerDeviceInfo(
                    DeviceId: fallbackId,
                    DisplayName: name,
                    VendorId: 0,
                    ProductId: 0,
                    Slot: slot,
                    GlyphStyle: style,
                    IsUniqueHardwareId: false));
            }
        }

        return result;
    }

    private static ControllerDeviceInfo CreateDeviceInfoFromRaw(RawGameController raw, int slot)
    {
        bool isSony = raw.HardwareVendorId == SonyVendorId;
        bool hasUniqueId = !string.IsNullOrWhiteSpace(raw.NonRoamableId);
        string deviceId = hasUniqueId
            ? raw.NonRoamableId
            : $"VID_{raw.HardwareVendorId:X4}_PID_{raw.HardwareProductId:X4}_SLOT_{slot}";

        string name = !string.IsNullOrWhiteSpace(raw.DisplayName)
            ? raw.DisplayName.Trim()
            : isSony
                ? GetFriendlySonyName(raw.HardwareProductId)
                : $"Controller ({raw.HardwareVendorId:X4}:{raw.HardwareProductId:X4})";

        return new ControllerDeviceInfo(
            DeviceId: deviceId,
            DisplayName: name,
            VendorId: raw.HardwareVendorId,
            ProductId: raw.HardwareProductId,
            Slot: slot,
            GlyphStyle: isSony ? ControllerGlyphStyle.PlayStation : ControllerGlyphStyle.Xbox,
            IsUniqueHardwareId: hasUniqueId);
    }

    private static string GetFriendlySonyName(ushort pid) => pid switch
    {
        0x0CE6 => "DualSense Wireless Controller",
        0x0DF2 => "DualSense Edge Wireless Controller",
        0x05C4 or 0x09CC or 0x0BA0 => "DualShock 4 Wireless Controller",
        _ => "PlayStation Controller"
    };

    public ControllerGlyphStyle GetControllerStyle(int slot)
    {
        if (slot >= PlayStationSlotBase)
        {
            return ControllerGlyphStyle.PlayStation;
        }

        // If a physical Sony DualSense / DualShock 4 is connected (even via DS4Windows/Steam Input), show PS glyphs
        try
        {
            if (GetPlayStationRawControllers().Count > 0)
            {
                return ControllerGlyphStyle.PlayStation;
            }
        }
        catch { }

        return ControllerGlyphStyle.Xbox;
    }

    public XInputButtons GetPressedButtons(int slot)
    {
        XInputButtons buttons = XInputButtons.None;

        if (slot >= 0 && slot < XUSER_MAX_COUNT)
        {
            if (TryReadXInput((uint)slot, out var state))
            {
                buttons |= (XInputButtons)state.Gamepad.wButtons;
                if (state.Gamepad.sThumbLX <= -StickThreshold) buttons |= XInputButtons.DPadLeft;
                if (state.Gamepad.sThumbLX >= StickThreshold) buttons |= XInputButtons.DPadRight;
            }

            try
            {
                var gamepads = Gamepad.Gamepads;
                if (slot < gamepads.Count)
                {
                    var reading = gamepads[slot].GetCurrentReading();
                    if (reading.Buttons.HasFlag(GamepadButtons.DPadLeft)) buttons |= XInputButtons.DPadLeft;
                    if (reading.Buttons.HasFlag(GamepadButtons.DPadRight)) buttons |= XInputButtons.DPadRight;
                    if (reading.Buttons.HasFlag(GamepadButtons.A)) buttons |= XInputButtons.A;
                    if (reading.Buttons.HasFlag(GamepadButtons.B)) buttons |= XInputButtons.B;
                    if (reading.Buttons.HasFlag(GamepadButtons.Menu)) buttons |= XInputButtons.Start;
                    if (reading.Buttons.HasFlag(GamepadButtons.View)) buttons |= XInputButtons.Back;
                    if (reading.Buttons.HasFlag(GamepadButtons.LeftShoulder)) buttons |= XInputButtons.LeftShoulder;
                    if (reading.Buttons.HasFlag(GamepadButtons.RightShoulder)) buttons |= XInputButtons.RightShoulder;
                }
            }
            catch { }
        }
        else if (slot >= PlayStationSlotBase)
        {
            int psIdx = slot - PlayStationSlotBase;
            try
            {
                var psControllers = GetPlayStationRawControllers();
                if (psIdx >= 0 && psIdx < psControllers.Count)
                {
                    buttons |= ReadPlayStationButtons(psControllers[psIdx]);
                }
            }
            catch { }
        }

        return buttons;
    }

    public XInputButtons GetAnyPressedButtons()
    {
        XInputButtons combined = XInputButtons.None;
        bool readPlayStation = false;

        foreach (int slot in GetConnectedSlots())
        {
            if (slot >= PlayStationSlotBase) readPlayStation = true;
            combined |= GetPressedButtons(slot);
        }

        // Read native PS controllers once if XInput slot 0 was active (e.g. DS4Windows/Steam Input)
        if (!readPlayStation)
        {
            try
            {
                foreach (var ps in GetPlayStationRawControllers())
                {
                    combined |= ReadPlayStationButtons(ps);
                }
            }
            catch { }
        }

        return combined;
    }

    private static List<RawGameController> GetPlayStationRawControllers()
    {
        var list = new List<RawGameController>();
        foreach (var raw in RawGameController.RawGameControllers)
        {
            if (raw.HardwareVendorId != SonyVendorId) continue;

            // Strict check: known DualShock 4 / DualSense PID OR genuine gamepad button/axis count
            // (excludes Sony headphones / audio HID receivers)
            if (SonyPlayStationGamepadPids.Contains(raw.HardwareProductId) ||
                (raw.ButtonCount >= 12 && raw.AxisCount >= 4))
            {
                list.Add(raw);
            }
        }
        return list;
    }

    private static XInputButtons ReadPlayStationButtons(RawGameController raw)
    {
        int btnCount = raw.ButtonCount;
        if (btnCount < 10) return XInputButtons.None;

        var buttons = new bool[btnCount];
        var switches = new GameControllerSwitchPosition[raw.SwitchCount];
        var axes = new double[raw.AxisCount];

        raw.GetCurrentReading(buttons, switches, axes);

        // Standard Sony DS4 / DualSense HID button indices on Windows:
        // 0=Square, 1=Cross(X), 2=Circle(O), 3=Triangle, 4=L1, 5=R1, 6=L2, 7=R2, 8=Share/Create, 9=Options, 12=PS
        XInputButtons mapped = XInputButtons.None;
        if (btnCount > 1 && buttons[1]) mapped |= XInputButtons.A;             // Cross (✕) -> Confirm
        if (btnCount > 2 && buttons[2]) mapped |= XInputButtons.B;             // Circle (○) -> Cancel
        if (btnCount > 4 && buttons[4]) mapped |= XInputButtons.LeftShoulder;  // L1
        if (btnCount > 5 && buttons[5]) mapped |= XInputButtons.RightShoulder; // R1
        if (btnCount > 8 && buttons[8]) mapped |= XInputButtons.Back;          // Share / Create
        if (btnCount > 9 && buttons[9]) mapped |= XInputButtons.Start;         // Options
        if (btnCount > 12 && buttons[12]) mapped |= XInputButtons.Guide;       // PS Home button

        if (switches.Length > 0)
        {
            var hat = switches[0];
            if (hat is GameControllerSwitchPosition.Left or GameControllerSwitchPosition.UpLeft or GameControllerSwitchPosition.DownLeft)
            {
                mapped |= XInputButtons.DPadLeft;
            }
            else if (hat is GameControllerSwitchPosition.Right or GameControllerSwitchPosition.UpRight or GameControllerSwitchPosition.DownRight)
            {
                mapped |= XInputButtons.DPadRight;
            }
        }
        return mapped;
    }

    private bool TryReadXInput(uint slot, out XINPUT_STATE state)
    {
        state = default;
        if (_exSupported)
        {
            try
            {
                return XInputGetStateEx(slot, out state) == ERROR_SUCCESS;
            }
            catch (EntryPointNotFoundException)
            {
                _exSupported = false;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            return XInputGetState(slot, out state) == ERROR_SUCCESS;
        }
        catch
        {
            return false;
        }
    }
}
