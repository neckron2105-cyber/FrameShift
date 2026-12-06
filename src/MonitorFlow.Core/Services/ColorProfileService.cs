using System.Runtime.InteropServices;
using MonitorFlow.Core.Models;
using static MonitorFlow.Core.Interop.ColorProfileNative;
using static MonitorFlow.Core.Interop.DisplayConfigNative;

namespace MonitorFlow.Core.Services;

public interface IColorProfileService
{
    IReadOnlyList<string> GetInstalledColorProfiles();
    string? GetDefaultHdrProfile(uint adapterLuidLow, int adapterLuidHigh, uint sourceId);
    OperationResult SetDefaultHdrProfile(MonitorInfo monitor, string profileName);
}

public sealed class ColorProfileService : IColorProfileService
{
    public IReadOnlyList<string> GetInstalledColorProfiles()
    {
        try
        {
            string colorDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "spool", "drivers", "color");

            if (!Directory.Exists(colorDir))
            {
                return [];
            }

            return Directory.EnumerateFiles(colorDir)
                .Where(f => f.EndsWith(".icc", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".icm", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .OrderByDescending(n => n.Contains("HDR", StringComparison.OrdinalIgnoreCase))
                .ThenBy(n => n.StartsWith("sRGB", StringComparison.OrdinalIgnoreCase) || n.StartsWith("RSWOP", StringComparison.OrdinalIgnoreCase))
                .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public string? GetDefaultHdrProfile(uint adapterLuidLow, int adapterLuidHigh, uint sourceId)
    {
        var luid = new LUID { LowPart = adapterLuidLow, HighPart = adapterLuidHigh };

        // Check Current User scope first, then System Wide
        foreach (var scope in new[] { WCS_PROFILE_MANAGEMENT_SCOPE.WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER, WCS_PROFILE_MANAGEMENT_SCOPE.WCS_PROFILE_MANAGEMENT_SCOPE_SYSTEM_WIDE })
        {
            try
            {
                int hr = ColorProfileGetDisplayDefault(
                    scope,
                    luid,
                    sourceId,
                    COLORPROFILETYPE.CPT_ICC,
                    COLORPROFILESUBTYPE.CPST_EXTENDED_DISPLAY_COLOR_MODE,
                    out IntPtr namePtr);

                if (hr == 0 && namePtr != IntPtr.Zero)
                {
                    try
                    {
                        string? name = Marshal.PtrToStringUni(namePtr);
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            return Path.GetFileName(name);
                        }
                    }
                    finally
                    {
                        LocalFree(namePtr);
                    }
                }
            }
            catch
            {
                // API unavailable or no extended profile associated
            }
        }

        return null;
    }

    public OperationResult SetDefaultHdrProfile(MonitorInfo monitor, string profileName)
    {
        if (!monitor.IsActive)
        {
            return new OperationResult(false, $"No se puede aplicar el perfil HDR '{profileName}' en '{monitor.FriendlyName}' porque está desconectado.");
        }

        if (string.IsNullOrWhiteSpace(profileName))
        {
            return new OperationResult(true, "Sin cambio de perfil de color HDR.");
        }

        var luid = new LUID { LowPart = monitor.AdapterLuidLow, HighPart = monitor.AdapterLuidHigh };
        string cleanName = Path.GetFileName(profileName.Trim());

        try
        {
            // 1. Try setting as default directly if already associated for Advanced Color (HDR)
            int hr = ColorProfileSetDisplayDefaultAssociation(
                WCS_PROFILE_MANAGEMENT_SCOPE.WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER,
                cleanName,
                COLORPROFILETYPE.CPT_ICC,
                COLORPROFILESUBTYPE.CPST_EXTENDED_DISPLAY_COLOR_MODE,
                luid,
                monitor.SourceId);

            if (hr == 0)
            {
                return new OperationResult(true, $"Perfil de color HDR '{cleanName}' aplicado en '{monitor.FriendlyName}'.");
            }

            // 2. Associate for Advanced Color (HDR) and set as default in Current User scope
            int addHr = ColorProfileAddDisplayAssociation(
                WCS_PROFILE_MANAGEMENT_SCOPE.WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER,
                cleanName,
                luid,
                monitor.SourceId,
                setAsDefault: true,
                associateAsAdvancedColor: true);

            if (addHr == 0)
            {
                return new OperationResult(true, $"Perfil de color HDR '{cleanName}' asociado y aplicado en '{monitor.FriendlyName}'.");
            }

            // 3. Retry in System Wide scope as fallback
            int sysHr = ColorProfileSetDisplayDefaultAssociation(
                WCS_PROFILE_MANAGEMENT_SCOPE.WCS_PROFILE_MANAGEMENT_SCOPE_SYSTEM_WIDE,
                cleanName,
                COLORPROFILETYPE.CPT_ICC,
                COLORPROFILESUBTYPE.CPST_EXTENDED_DISPLAY_COLOR_MODE,
                luid,
                monitor.SourceId);

            if (sysHr == 0)
            {
                return new OperationResult(true, $"Perfil de color HDR '{cleanName}' aplicado en '{monitor.FriendlyName}'.");
            }

            return new OperationResult(false, $"Windows no pudo aplicar el perfil HDR '{cleanName}' en '{monitor.FriendlyName}' (HR {hr:X8}/{addHr:X8}).");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Error al aplicar perfil HDR '{cleanName}': {ex.Message}");
        }
    }
}
