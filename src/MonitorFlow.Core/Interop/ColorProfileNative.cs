using System.Runtime.InteropServices;
using static MonitorFlow.Core.Interop.DisplayConfigNative;

namespace MonitorFlow.Core.Interop;

internal static class ColorProfileNative
{
    public enum WCS_PROFILE_MANAGEMENT_SCOPE
    {
        WCS_PROFILE_MANAGEMENT_SCOPE_SYSTEM_WIDE = 0,
        WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER = 1
    }

    public enum COLORPROFILETYPE
    {
        CPT_ICC = 0,
        CPT_DMP = 1,
        CPT_CAMP = 2,
        CPT_GMMP = 3
    }

    public enum COLORPROFILESUBTYPE
    {
        CPST_PERCEPTUAL = 0,
        CPST_RELATIVE_COLORIMETRIC = 1,
        CPST_SATURATION = 2,
        CPST_ABSOLUTE_COLORIMETRIC = 3,
        CPST_NONE = 4,
        CPST_RGB_WORKING_SPACE = 5,
        CPST_CUSTOM_WORKING_SPACE = 6,
        CPST_STANDARD_DISPLAY_COLOR_MODE = 7,
        CPST_EXTENDED_DISPLAY_COLOR_MODE = 8
    }

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    public static extern int ColorProfileGetDisplayList(
        WCS_PROFILE_MANAGEMENT_SCOPE scope,
        LUID targetAdapterID,
        uint sourceID,
        out IntPtr profileList,
        out uint profileCount);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    public static extern int ColorProfileGetDisplayDefault(
        WCS_PROFILE_MANAGEMENT_SCOPE scope,
        LUID targetAdapterID,
        uint sourceID,
        COLORPROFILETYPE profileType,
        COLORPROFILESUBTYPE profileSubType,
        out IntPtr profileName);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    public static extern int ColorProfileSetDisplayDefaultAssociation(
        WCS_PROFILE_MANAGEMENT_SCOPE scope,
        [MarshalAs(UnmanagedType.LPWStr)] string profileName,
        COLORPROFILETYPE profileType,
        COLORPROFILESUBTYPE profileSubType,
        LUID targetAdapterID,
        uint sourceID);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    public static extern int ColorProfileAddDisplayAssociation(
        WCS_PROFILE_MANAGEMENT_SCOPE scope,
        [MarshalAs(UnmanagedType.LPWStr)] string profileName,
        LUID targetAdapterID,
        uint sourceID,
        [MarshalAs(UnmanagedType.Bool)] bool setAsDefault,
        [MarshalAs(UnmanagedType.Bool)] bool associateAsAdvancedColor);

    [DllImport("kernel32.dll")]
    public static extern IntPtr LocalFree(IntPtr hMem);
}
