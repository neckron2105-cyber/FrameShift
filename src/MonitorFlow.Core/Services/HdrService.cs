using System.Runtime.InteropServices;
using MonitorFlow.Core.Interop;
using MonitorFlow.Core.Models;
using static MonitorFlow.Core.Interop.DisplayConfigNative;

namespace MonitorFlow.Core.Services;

public sealed class HdrService : IHdrService
{
    public (bool Supported, bool Enabled) GetHdrStatus(uint adapterLuidLow, int adapterLuidHigh, uint targetId)
    {
        var luid = new LUID { LowPart = adapterLuidLow, HighPart = adapterLuidHigh };

        // 1. Try Windows 11 24H2+ granular API first
        var info2 = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2>(),
                adapterId = luid,
                id = targetId
            }
        };

        if (DisplayConfigGetDeviceInfo(ref info2) == ERROR_SUCCESS)
        {
            // wingdi.h DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2:
            // bit 4 = highDynamicRangeSupported (HDR capability, distinct from bit 0 advancedColorSupported/WCG)
            // activeColorMode == 2 (DISPLAYCONFIG_ADVANCED_COLOR_MODE_HDR) = HDR actively outputting
            bool hdrSupported = (info2.value & (1u << 4)) != 0;
            bool hdrEnabled = info2.activeColorMode == 2;
            return (hdrSupported, hdrEnabled);
        }

        // 2. Fallback to legacy Windows 10 / early Windows 11 API
        var legacy = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(),
                adapterId = luid,
                id = targetId
            }
        };

        if (DisplayConfigGetDeviceInfo(ref legacy) == ERROR_SUCCESS)
        {
            bool supported = (legacy.value & 1u) != 0;
            bool enabled = (legacy.value & 2u) != 0;
            return (supported, enabled);
        }

        return (false, false);
    }

    public OperationResult SetHdrState(MonitorInfo monitor, bool enable)
    {
        if (!monitor.IsActive)
        {
            return new OperationResult(false, Lang.T($"No se puede cambiar HDR en '{monitor.FriendlyName}' porque está desconectado.", $"Can't change HDR on '{monitor.FriendlyName}' because it is disconnected."));
        }

        var luid = new LUID { LowPart = monitor.AdapterLuidLow, HighPart = monitor.AdapterLuidHigh };

        // 1. Try Windows 11 24H2+ API first
        var hdrPacket = new DISPLAYCONFIG_SET_HDR_STATE
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SET_HDR_STATE>(),
                adapterId = luid,
                id = monitor.TargetId
            },
            value = enable ? 1u : 0u
        };

        int hr = DisplayConfigSetDeviceInfo(ref hdrPacket);
        if (hr == ERROR_SUCCESS)
        {
            return new OperationResult(true, Lang.T($"HDR {(enable ? "activado" : "desactivado")} en '{monitor.FriendlyName}'.", $"HDR turned {(enable ? "on" : "off")} on '{monitor.FriendlyName}'."));
        }

        // 2. Fallback to legacy API
        var legacyPacket = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>(),
                adapterId = luid,
                id = monitor.TargetId
            },
            value = enable ? 1u : 0u
        };

        int legacyHr = DisplayConfigSetDeviceInfo(ref legacyPacket);
        if (legacyHr == ERROR_SUCCESS)
        {
            return new OperationResult(true, Lang.T($"HDR {(enable ? "activado" : "desactivado")} en '{monitor.FriendlyName}' (modo compatible).", $"HDR turned {(enable ? "on" : "off")} on '{monitor.FriendlyName}' (compatible mode)."));
        }

        return new OperationResult(false, Lang.T($"No se pudo cambiar HDR en '{monitor.FriendlyName}' (código {hr}/{legacyHr}; verifica si la pantalla soporta HDR).", $"Could not change HDR on '{monitor.FriendlyName}' (code {hr}/{legacyHr}; check that the display supports HDR)."));
    }
}
