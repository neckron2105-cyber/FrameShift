using System.Runtime.InteropServices;

namespace MonitorFlow.Core.Services;

public enum AppSoundEffect
{
    ControllerConnected,
    ProfileSwitched,
    PromptCancelled,
    ProfileCycle
}

public interface ISoundService
{
    void Play(AppSoundEffect effect);
}

public sealed class SoundService : ISoundService
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_FILENAME = 0x00020000;

    private readonly string _soundsDir;

    public SoundService(string? soundsDirectory = null)
    {
        _soundsDir = soundsDirectory ?? Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds");
    }

    public void Play(AppSoundEffect effect)
    {
        string fileName = effect switch
        {
            AppSoundEffect.ControllerConnected => "controller_connected.wav",
            AppSoundEffect.ProfileSwitched => "profile_switched.wav",
            AppSoundEffect.PromptCancelled => "prompt_cancelled.wav",
            AppSoundEffect.ProfileCycle => "profile_cycle.wav",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(fileName)) return;

        string fullPath = Path.Combine(_soundsDir, fileName);
        if (!File.Exists(fullPath)) return;

        try
        {
            PlaySoundW(fullPath, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
        }
        catch
        {
            // Ignore audio playback issues if audio service is temporarily restarting during HDMI switch
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySoundW(string pszSound, IntPtr hmod, uint fdwSound);
}
