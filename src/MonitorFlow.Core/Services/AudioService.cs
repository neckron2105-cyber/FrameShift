using System.Runtime.InteropServices;
using MonitorFlow.Core.Models;
using static MonitorFlow.Core.Interop.AudioNative;

namespace MonitorFlow.Core.Services;

public sealed class AudioService : IAudioService
{
    public IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices()
    {
        var result = new List<AudioDeviceInfo>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            string? defaultId = GetDefaultDeviceIdInternal(enumerator);

            int hr = enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out collection);
            if (hr != 0 || collection is null)
            {
                return result;
            }

            collection.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                IPropertyStore? store = null;
                try
                {
                    if (collection.Item(i, out device) != 0 || device is null) continue;
                    if (device.GetId(out string id) != 0 || string.IsNullOrWhiteSpace(id)) continue;

                    string name = id;
                    if (device.OpenPropertyStore(STGM_READ, out store) == 0 && store is not null)
                    {
                        var key = PKEY_Device_FriendlyName;
                        if (store.GetValue(ref key, out var prop) == 0)
                        {
                            try
                            {
                                if (prop.vt == 31 && prop.pointerValue != IntPtr.Zero) // VT_LPWSTR
                                {
                                    name = Marshal.PtrToStringUni(prop.pointerValue) ?? id;
                                }
                            }
                            finally
                            {
                                PropVariantClear(ref prop);
                            }
                        }
                    }

                    result.Add(new AudioDeviceInfo
                    {
                        Id = id,
                        Name = name,
                        IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                    });
                }
                finally
                {
                    if (store is not null) Marshal.ReleaseComObject(store);
                    if (device is not null) Marshal.ReleaseComObject(device);
                }
            }
        }
        catch
        {
            // Core Audio may fail in headless sessions; return whatever was enumerated
        }
        finally
        {
            if (collection is not null) Marshal.ReleaseComObject(collection);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return result.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public AudioDeviceInfo? GetDefaultPlaybackDevice() =>
        GetPlaybackDevices().FirstOrDefault(d => d.IsDefault);

    public async Task<OperationResult> SetDefaultPlaybackDeviceAsync(
        string deviceIdOrName,
        int retryTimeoutMs = 4500,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(deviceIdOrName))
        {
            return new OperationResult(true, Lang.T("Sin cambio de audio configurado.", "No audio change configured."));
        }

        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(Math.Max(500, retryTimeoutMs));
        AudioDeviceInfo? target = null;

        // HDMI audio devices on TVs can take 1-4 seconds to appear after video becomes active
        while (DateTimeOffset.UtcNow <= deadline)
        {
            ct.ThrowIfCancellationRequested();

            var devices = GetPlaybackDevices();
            target = devices.FirstOrDefault(d =>
                string.Equals(d.Id, deviceIdOrName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Name, deviceIdOrName, StringComparison.OrdinalIgnoreCase));

            if (target is not null)
            {
                break;
            }

            await Task.Delay(450, ct);
        }

        if (target is null)
        {
            return new OperationResult(false, Lang.T($"No se encontró la salida de audio activa '{deviceIdOrName}'.", $"The active audio output '{deviceIdOrName}' was not found."));
        }

        IPolicyConfig? policyConfig = null;
        try
        {
            policyConfig = (IPolicyConfig)new PolicyConfigClientComObject();
            int hr1 = policyConfig.SetDefaultEndpoint(target.Id, ERole.eConsole);
            int hr2 = policyConfig.SetDefaultEndpoint(target.Id, ERole.eMultimedia);
            int hr3 = policyConfig.SetDefaultEndpoint(target.Id, ERole.eCommunications);

            if (hr1 == 0 || hr2 == 0)
            {
                return new OperationResult(true, Lang.T($"Salida de audio cambiada a '{target.Name}'.", $"Audio output changed to '{target.Name}'."));
            }

            return new OperationResult(false, Lang.T($"Error al establecer audio '{target.Name}' (HRESULT {hr1:X8}/{hr2:X8}/{hr3:X8}).", $"Error setting audio '{target.Name}' (HRESULT {hr1:X8}/{hr2:X8}/{hr3:X8})."));
        }
        catch (Exception ex)
        {
            return new OperationResult(false, Lang.T($"Excepción al cambiar audio: {ex.Message}", $"Exception changing audio: {ex.Message}"));
        }
        finally
        {
            if (policyConfig is not null) Marshal.ReleaseComObject(policyConfig);
        }
    }

    private static string? GetDefaultDeviceIdInternal(IMMDeviceEnumerator enumerator)
    {
        IMMDevice? device = null;
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device) == 0 && device is not null)
            {
                if (device.GetId(out string id) == 0)
                {
                    return id;
                }
            }
        }
        finally
        {
            if (device is not null) Marshal.ReleaseComObject(device);
        }

        return null;
    }
}
