using System.Text.Json;
using System.Text.Json.Serialization;
using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class ConfigStore : IConfigStore
{
    public const int MaxSupportedSchemaVersion = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _fileLock = new();

    public string ConfigFilePath { get; }
    public bool LastLoadFailed { get; private set; }
    public string? LastLoadError { get; private set; }

    public ConfigStore(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            ConfigFilePath = customPath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            ConfigFilePath = Path.Combine(appData, "FrameShift", "config.json");

            // Seamless one-time migration from legacy MonitorFlow config so zero user profiles/rules are lost
            string legacyPath = Path.Combine(appData, "MonitorFlow", "config.json");
            if (!File.Exists(ConfigFilePath) && File.Exists(legacyPath))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ConfigFilePath)!);
                    File.Copy(legacyPath, ConfigFilePath, overwrite: false);
                }
                catch { }
            }
        }
    }

    public AppConfig Load()
    {
        lock (_fileLock)
        {
            LastLoadFailed = false;
            LastLoadError = null;

            if (!File.Exists(ConfigFilePath))
            {
                return new AppConfig();
            }

            try
            {
                string json = File.ReadAllText(ConfigFilePath);
                var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (config is null || config.Settings is null)
                {
                    throw new InvalidDataException("El archivo de configuración está vacío o tiene una estructura inválida.");
                }

                NormalizeLoadedConfig(config);
                return config;
            }
            catch (Exception ex)
            {
                LastLoadFailed = true;
                LastLoadError = ex.Message;
                TryCreateCorruptBackup();
                return new AppConfig();
            }
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (_fileLock)
        {
            string? dir = Path.GetDirectoryName(ConfigFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // Preserve a recoverable backup of the last valid config before replacing
            if (File.Exists(ConfigFilePath) && !LastLoadFailed)
            {
                try
                {
                    File.Copy(ConfigFilePath, ConfigFilePath + ".bak", overwrite: true);
                }
                catch { }
            }

            string json = JsonSerializer.Serialize(config, JsonOptions);
            string tempPath = $"{ConfigFilePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, ConfigFilePath, overwrite: true);
                LastLoadFailed = false;
                LastLoadError = null;
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }
        }
    }

    public void ExportTo(AppConfig config, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(config);
        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(destinationPath, json);
    }

    public int LastImportedDisabledAppActionCount { get; private set; }

    public AppConfig ImportFrom(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            throw new FileNotFoundException("No se encontró el archivo de configuración a importar.", sourcePath);
        }

        string json = File.ReadAllText(sourcePath);
        AppConfig? imported;
        try
        {
            imported = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"El archivo JSON tiene errores de sintaxis: {ex.Message}", ex);
        }

        ValidateImportedConfig(imported);

        // Security: disable all imported launch/close app actions until the user explicitly reviews & enables them
        LastImportedDisabledAppActionCount = DisableAllAppActions(imported!);

        // Save only after full validation succeeds (preserves .bak of previous valid config)
        Save(imported!);
        return imported!;
    }

    public static int DisableAllAppActions(AppConfig config)
    {
        int disabledCount = 0;
        foreach (var profile in config.Profiles)
        {
            foreach (var launch in profile.AppsToLaunch)
            {
                if (launch.Enabled)
                {
                    launch.Enabled = false;
                    disabledCount++;
                }
            }

            foreach (var close in profile.AppsToClose)
            {
                if (close.Enabled)
                {
                    close.Enabled = false;
                    disabledCount++;
                }
            }
        }

        return disabledCount;
    }

    public static void ValidateImportedConfig(AppConfig? config)
    {
        if (config is null)
        {
            throw new InvalidDataException("El archivo JSON no contiene una configuración válida de FrameShift.");
        }

        if (config.SchemaVersion < 1 || config.SchemaVersion > MaxSupportedSchemaVersion)
        {
            throw new InvalidDataException($"Versión de esquema no compatible ({config.SchemaVersion}).");
        }

        if (config.Settings is null)
        {
            throw new InvalidDataException("La sección 'settings' es obligatoria y no puede ser nula.");
        }

        if (config.XInputTrigger is null)
        {
            throw new InvalidDataException("La sección 'xInputTrigger' es obligatoria y no puede ser nula.");
        }

        if (config.GamingMode is null)
        {
            throw new InvalidDataException("La sección 'gamingMode' es obligatoria y no puede ser nula.");
        }

        if (config.Profiles is null || config.Profiles.Any(p => p is null))
        {
            throw new InvalidDataException("La lista 'profiles' es inválida o contiene elementos nulos.");
        }

        if (config.Rules is null || config.Rules.Any(r => r is null))
        {
            throw new InvalidDataException("La lista 'rules' es inválida o contiene elementos nulos.");
        }

        if (config.ProcessRules is null || config.ProcessRules.Any(r => r is null))
        {
            throw new InvalidDataException("La lista 'processRules' es inválida o contiene elementos nulos.");
        }

        if (config.KnownMonitors is null || config.KnownMonitors.Any(m => m is null))
        {
            throw new InvalidDataException("La lista 'knownMonitors' es inválida o contiene elementos nulos.");
        }

        if (config.XInputTrigger.ControllerAssignments is null ||
            config.XInputTrigger.ControllerAssignments.Any(a => a is null))
        {
            throw new InvalidDataException("La lista 'controllerAssignments' es inválida o contiene elementos nulos.");
        }

        var profileIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in config.Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id))
            {
                throw new InvalidDataException("Cada perfil debe tener un identificador 'id' no vacío.");
            }

            if (!profileIds.Add(profile.Id))
            {
                throw new InvalidDataException($"Hay perfiles duplicados con el mismo ID ('{profile.Id}').");
            }

            if (string.IsNullOrWhiteSpace(profile.Name))
            {
                throw new InvalidDataException($"El perfil '{profile.Id}' debe tener un nombre válido.");
            }

            if (profile.Monitors is null || profile.Monitors.Any(m => m is null))
            {
                throw new InvalidDataException($"El perfil '{profile.Name}' contiene entradas de monitor nulas.");
            }

            if (profile.AppsToLaunch is null || profile.AppsToLaunch.Any(a => a is null))
            {
                throw new InvalidDataException($"El perfil '{profile.Name}' contiene acciones de apertura nulas.");
            }

            if (profile.AppsToClose is null || profile.AppsToClose.Any(a => a is null))
            {
                throw new InvalidDataException($"El perfil '{profile.Name}' contiene acciones de cierre nulas.");
            }

            if (profile.AppsToLaunch is null || profile.AppsToLaunch.Any(a => a is null) ||
                profile.AppsToClose is null || profile.AppsToClose.Any(a => a is null))
            {
                throw new InvalidDataException($"El perfil '{profile.Name}' contiene acciones de aplicaciones nulas.");
            }
        }

        foreach (var rule in config.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.TargetProfileId) || !profileIds.Contains(rule.TargetProfileId))
            {
                throw new InvalidDataException($"La regla de pantalla '{rule.Name}' apunta a un perfil inexistente ('{rule.TargetProfileId}').");
            }

            if (rule.RevertMode == RuleRevertMode.ApplySpecificProfile &&
                !string.IsNullOrWhiteSpace(rule.RevertProfileId) &&
                !profileIds.Contains(rule.RevertProfileId))
            {
                throw new InvalidDataException($"La regla '{rule.Name}' referencia un perfil de reversión inexistente.");
            }
        }

        foreach (var procRule in config.ProcessRules)
        {
            if (string.IsNullOrWhiteSpace(procRule.TargetProfileId) || !profileIds.Contains(procRule.TargetProfileId))
            {
                throw new InvalidDataException($"La regla por app '{procRule.Name}' apunta a un perfil inexistente ('{procRule.TargetProfileId}').");
            }

            if (procRule.RevertMode == RuleRevertMode.ApplySpecificProfile &&
                !string.IsNullOrWhiteSpace(procRule.RevertProfileId) &&
                !profileIds.Contains(procRule.RevertProfileId))
            {
                throw new InvalidDataException($"La regla por app '{procRule.Name}' referencia un perfil de reversión inexistente.");
            }
        }

        foreach (var assign in config.XInputTrigger.ControllerAssignments)
        {
            if (string.IsNullOrWhiteSpace(assign.TargetProfileId) || !profileIds.Contains(assign.TargetProfileId))
            {
                throw new InvalidDataException($"La asignación de control '{assign.ControllerName}' apunta a un perfil inexistente.");
            }

            if (assign.RevertMode == RuleRevertMode.ApplySpecificProfile &&
                !string.IsNullOrWhiteSpace(assign.RevertProfileId) &&
                !profileIds.Contains(assign.RevertProfileId))
            {
                throw new InvalidDataException($"La asignación de control '{assign.ControllerName}' referencia un perfil de reversión inexistente.");
            }
        }

        if (!string.IsNullOrWhiteSpace(config.XInputTrigger.TargetProfileId) &&
            !profileIds.Contains(config.XInputTrigger.TargetProfileId))
        {
            throw new InvalidDataException("El perfil predeterminado de control referencia un perfil inexistente.");
        }

        if (!string.IsNullOrWhiteSpace(config.GamingMode.TargetProfileId) &&
            !profileIds.Contains(config.GamingMode.TargetProfileId))
        {
            throw new InvalidDataException("El perfil de modo consola referencia un perfil inexistente.");
        }
    }

    private static void NormalizeLoadedConfig(AppConfig config)
    {
        config.XInputTrigger ??= new XInputTriggerSettings();
        config.XInputTrigger.ControllerAssignments ??= [];
        config.XInputTrigger.ControllerAssignments.RemoveAll(a => a is null);

        config.GamingMode ??= new GamingModeSettings();
        config.Profiles ??= [];
        config.Profiles.RemoveAll(p => p is null);
        foreach (var p in config.Profiles)
        {
            p.Monitors ??= [];
            p.Monitors.RemoveAll(m => m is null);
            p.AppsToLaunch ??= [];
            p.AppsToLaunch.RemoveAll(a => a is null);
            p.AppsToClose ??= [];
            p.AppsToClose.RemoveAll(a => a is null);
        }

        config.Rules ??= [];
        config.Rules.RemoveAll(r => r is null);
        config.ProcessRules ??= [];
        config.ProcessRules.RemoveAll(r => r is null);
        config.KnownMonitors ??= [];
        config.KnownMonitors.RemoveAll(m => m is null);
    }

    private void TryCreateCorruptBackup()
    {
        try
        {
            if (!File.Exists(ConfigFilePath)) return;
            string backupPath = $"{ConfigFilePath}.corrupt-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.bak";
            File.Copy(ConfigFilePath, backupPath, overwrite: true);
        }
        catch { }
    }
}
