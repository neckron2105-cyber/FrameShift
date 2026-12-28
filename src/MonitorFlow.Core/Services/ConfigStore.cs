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
    private AppConfig? _lastImportedConfig;
    private bool _unreadOriginalNeedsCopy;
    private bool _keepExistingBackup;

    public string ConfigFilePath { get; }
    public bool LastLoadFailed { get; private set; }
    public bool LastLoadRecoveredFromBackup { get; private set; }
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
            LastLoadRecoveredFromBackup = false;
            LastLoadError = null;
            _unreadOriginalNeedsCopy = false;
            _keepExistingBackup = false;

            if (!File.Exists(ConfigFilePath))
            {
                return new AppConfig();
            }

            try
            {
                return ReadConfigFile(ConfigFilePath);
            }
            catch (Exception ex)
            {
                LastLoadFailed = true;
                LastLoadError = ex.Message;
                _unreadOriginalNeedsCopy = !TryCreateCorruptBackup();
                return RecoverFromBackup(originalIsLocked: ex is IOException or UnauthorizedAccessException);
            }
        }
    }

    private AppConfig RecoverFromBackup(bool originalIsLocked)
    {
        string backupPath = ConfigFilePath + ".bak";
        if (!File.Exists(backupPath))
        {
            return new AppConfig();
        }

        AppConfig recovered;
        try
        {
            recovered = ReadConfigFile(backupPath);
        }
        catch
        {
            // Starting empty: never let this session's saves replace a backup that may still be salvageable
            _keepExistingBackup = true;
            return new AppConfig();
        }

        LastLoadRecoveredFromBackup = true;

        // A damaged file that already has a copy can be repaired right away. A locked one may hold newer data: leave it.
        if (!originalIsLocked && !_unreadOriginalNeedsCopy)
        {
            try
            {
                File.Copy(backupPath, ConfigFilePath, overwrite: true);
                LastLoadFailed = false;
            }
            catch { }
        }
        return recovered;
    }

    private static AppConfig ReadConfigFile(string path)
    {
        string json = ReadAllTextWithRetry(path);
        ValidateRawConfigJson(json);
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
        if (config is null || config.Settings is null)
        {
            throw new InvalidDataException(Lang.T("El archivo de configuración está vacío o tiene una estructura inválida.", "The settings file is empty or has an invalid structure."));
        }

        NormalizeLoadedConfig(config);
        return config;
    }

    /// <summary>Reintenta los bloqueos breves (antivirus, copias de seguridad, sincronización en la nube).</summary>
    private static string ReadAllTextWithRetry(string path)
    {
        const int maxAttempts = 6;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (attempt < maxAttempts && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    public void Save(AppConfig config)
    {
        bool shouldUpdateBackup = true;
        lock (_fileLock)
        {
            // If the caller just ran ImportFrom(path) (which already backed up the previous config to .bak
            // and persisted this exact imported instance), a follow-up ReplaceConfig/Save of that same instance
            // must NOT overwrite the pre-import .bak with the newly imported config.
            if (_lastImportedConfig is not null)
            {
                if (ReferenceEquals(config, _lastImportedConfig))
                {
                    shouldUpdateBackup = false;
                }
                _lastImportedConfig = null;
            }
        }
        Save(config, shouldUpdateBackup);
    }

    public void Save(AppConfig config, bool updateBackup)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (_fileLock)
        {
            if (_lastImportedConfig is not null && !ReferenceEquals(config, _lastImportedConfig))
            {
                _lastImportedConfig = null;
            }

            string? dir = Path.GetDirectoryName(ConfigFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // The current file was never read nor copied: keep a copy or fail, but don't destroy it silently
            if (_unreadOriginalNeedsCopy && File.Exists(ConfigFilePath))
            {
                File.Copy(ConfigFilePath, GetCorruptCopyPath(), overwrite: true);
            }
            _unreadOriginalNeedsCopy = false;

            // Preserve a recoverable backup of the last valid config before replacing
            if (updateBackup && !_keepExistingBackup && File.Exists(ConfigFilePath) && !LastLoadFailed)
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

    public AppConfig ParseAndValidateImport(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            throw new FileNotFoundException(Lang.T("No se encontró el archivo de configuración a importar.", "The settings file to import was not found."), sourcePath);
        }

        string json = File.ReadAllText(sourcePath);
        ValidateRawConfigJson(json);

        AppConfig? imported;
        try
        {
            imported = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(Lang.T($"El archivo JSON tiene errores de sintaxis: {ex.Message}", $"The JSON file has syntax errors: {ex.Message}"), ex);
        }

        ValidateImportedConfig(imported);

        // Security: disable all imported launch/close app actions until the user explicitly reviews & enables them
        LastImportedDisabledAppActionCount = DisableAllAppActions(imported!);
        return imported!;
    }

    public AppConfig ImportFrom(string sourcePath)
    {
        var imported = ParseAndValidateImport(sourcePath);

        // Save only after full validation succeeds (preserves .bak of previous valid config)
        lock (_fileLock)
        {
            _lastImportedConfig = null;
        }
        Save(imported, updateBackup: true);
        lock (_fileLock)
        {
            _lastImportedConfig = imported;
        }
        return imported;
    }

    public static void ValidateRawConfigJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException(Lang.T("El archivo JSON está vacío.", "The JSON file is empty."));
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(Lang.T($"El archivo JSON tiene errores de sintaxis: {ex.Message}", $"The JSON file has syntax errors: {ex.Message}"), ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException(Lang.T("El archivo JSON debe contener un objeto de configuración de FrameShift.", "The JSON file must contain a FrameShift settings object."));
            }

            bool hasSettings = false;
            bool hasProfiles = false;

            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name.Equals("settings", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object)
                    {
                        throw new InvalidDataException(Lang.T("La sección 'settings' debe ser un objeto JSON válido.", "The 'settings' section must be a valid JSON object."));
                    }
                    hasSettings = true;
                }
                else if (prop.Name.Equals("profiles", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.Array)
                    {
                        throw new InvalidDataException(Lang.T("La sección 'profiles' debe ser una lista JSON válida.", "The 'profiles' section must be a valid JSON list."));
                    }
                    hasProfiles = true;
                }
                else if (prop.Name.Equals("xInputTrigger", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("gamingMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object)
                    {
                        throw new InvalidDataException(Lang.T($"La sección '{prop.Name}' debe ser un objeto JSON válido.", $"The '{prop.Name}' section must be a valid JSON object."));
                    }
                }
                else if (prop.Name.Equals("rules", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("processRules", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("knownMonitors", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.Array)
                    {
                        throw new InvalidDataException(Lang.T($"La sección '{prop.Name}' debe ser una lista JSON válida.", $"The '{prop.Name}' section must be a valid JSON list."));
                    }
                }
                else if (prop.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.Number)
                    {
                        throw new InvalidDataException(Lang.T("La propiedad 'schemaVersion' debe ser numérica.", "The 'schemaVersion' property must be a number."));
                    }
                }
            }

            if (!hasSettings || !hasProfiles)
            {
                throw new InvalidDataException(
                    Lang.T("El archivo JSON no contiene la estructura reconocida de FrameShift (faltan las secciones obligatorias 'settings' y 'profiles').", "The JSON file is not a FrameShift settings file (the required 'settings' and 'profiles' sections are missing)."));
            }
        }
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
            throw new InvalidDataException(Lang.T("El archivo JSON no contiene una configuración válida de FrameShift.", "The JSON file does not contain valid FrameShift settings."));
        }

        if (config.SchemaVersion < 1 || config.SchemaVersion > MaxSupportedSchemaVersion)
        {
            throw new InvalidDataException(Lang.T($"Versión de esquema no compatible ({config.SchemaVersion}).", $"Unsupported schema version ({config.SchemaVersion})."));
        }

        if (config.Settings is null)
        {
            throw new InvalidDataException(Lang.T("La sección 'settings' es obligatoria y no puede ser nula.", "The 'settings' section is required and can't be null."));
        }

        if (config.XInputTrigger is null)
        {
            throw new InvalidDataException(Lang.T("La sección 'xInputTrigger' es obligatoria y no puede ser nula.", "The 'xInputTrigger' section is required and can't be null."));
        }

        if (config.GamingMode is null)
        {
            throw new InvalidDataException(Lang.T("La sección 'gamingMode' es obligatoria y no puede ser nula.", "The 'gamingMode' section is required and can't be null."));
        }

        if (config.Profiles is null || config.Profiles.Any(p => p is null))
        {
            throw new InvalidDataException(Lang.T("La lista 'profiles' es inválida o contiene elementos nulos.", "The 'profiles' list is invalid or contains null items."));
        }

        if (config.Rules is null || config.Rules.Any(r => r is null))
        {
            throw new InvalidDataException(Lang.T("La lista 'rules' es inválida o contiene elementos nulos.", "The 'rules' list is invalid or contains null items."));
        }

        if (config.ProcessRules is null || config.ProcessRules.Any(r => r is null))
        {
            throw new InvalidDataException(Lang.T("La lista 'processRules' es inválida o contiene elementos nulos.", "The 'processRules' list is invalid or contains null items."));
        }

        if (config.KnownMonitors is null || config.KnownMonitors.Any(m => m is null))
        {
            throw new InvalidDataException(Lang.T("La lista 'knownMonitors' es inválida o contiene elementos nulos.", "The 'knownMonitors' list is invalid or contains null items."));
        }

        if (config.XInputTrigger.ControllerAssignments is null ||
            config.XInputTrigger.ControllerAssignments.Any(a => a is null))
        {
            throw new InvalidDataException(Lang.T("La lista 'controllerAssignments' es inválida o contiene elementos nulos.", "The 'controllerAssignments' list is invalid or contains null items."));
        }

        var profileIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in config.Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id))
            {
                throw new InvalidDataException(Lang.T("Cada perfil debe tener un identificador 'id' no vacío.", "Every profile must have a non-empty 'id'."));
            }

            if (!profileIds.Add(profile.Id))
            {
                throw new InvalidDataException(Lang.T($"Hay perfiles duplicados con el mismo ID ('{profile.Id}').", $"There are duplicate profiles with the same ID ('{profile.Id}')."));
            }

            if (string.IsNullOrWhiteSpace(profile.Name))
            {
                throw new InvalidDataException(Lang.T($"El perfil '{profile.Id}' debe tener un nombre válido.", $"Profile '{profile.Id}' must have a valid name."));
            }

            if (profile.Monitors is null || profile.Monitors.Any(m => m is null))
            {
                throw new InvalidDataException(Lang.T($"El perfil '{profile.Name}' contiene entradas de monitor nulas.", $"Profile '{profile.Name}' contains null monitor entries."));
            }

            if (profile.AppsToLaunch is null || profile.AppsToLaunch.Any(a => a is null))
            {
                throw new InvalidDataException(Lang.T($"El perfil '{profile.Name}' contiene acciones de apertura nulas.", $"Profile '{profile.Name}' contains null launch actions."));
            }

            if (profile.AppsToClose is null || profile.AppsToClose.Any(a => a is null))
            {
                throw new InvalidDataException(Lang.T($"El perfil '{profile.Name}' contiene acciones de cierre nulas.", $"Profile '{profile.Name}' contains null close actions."));
            }
        }

        foreach (var rule in config.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.TargetProfileId) || !profileIds.Contains(rule.TargetProfileId))
            {
                throw new InvalidDataException(Lang.T($"La regla de pantalla '{rule.Name}' apunta a un perfil inexistente ('{rule.TargetProfileId}').", $"Display rule '{rule.Name}' points to a missing profile ('{rule.TargetProfileId}')."));
            }

            if (rule.RevertMode == RuleRevertMode.ApplySpecificProfile &&
                !string.IsNullOrWhiteSpace(rule.RevertProfileId) &&
                !profileIds.Contains(rule.RevertProfileId))
            {
                throw new InvalidDataException(Lang.T($"La regla '{rule.Name}' referencia un perfil de reversión inexistente.", $"Rule '{rule.Name}' refers to a missing revert profile."));
            }
        }

        foreach (var procRule in config.ProcessRules)
        {
            if (string.IsNullOrWhiteSpace(procRule.TargetProfileId) || !profileIds.Contains(procRule.TargetProfileId))
            {
                throw new InvalidDataException(Lang.T($"La regla por app '{procRule.Name}' apunta a un perfil inexistente ('{procRule.TargetProfileId}').", $"App rule '{procRule.Name}' points to a missing profile ('{procRule.TargetProfileId}')."));
            }

            if (procRule.RevertMode == RuleRevertMode.ApplySpecificProfile &&
                !string.IsNullOrWhiteSpace(procRule.RevertProfileId) &&
                !profileIds.Contains(procRule.RevertProfileId))
            {
                throw new InvalidDataException(Lang.T($"La regla por app '{procRule.Name}' referencia un perfil de reversión inexistente.", $"App rule '{procRule.Name}' refers to a missing revert profile."));
            }
        }

        foreach (var assign in config.XInputTrigger.ControllerAssignments)
        {
            if (string.IsNullOrWhiteSpace(assign.TargetProfileId) || !profileIds.Contains(assign.TargetProfileId))
            {
                throw new InvalidDataException(Lang.T($"La asignación de control '{assign.ControllerName}' apunta a un perfil inexistente.", $"Controller assignment '{assign.ControllerName}' points to a missing profile."));
            }

            if (assign.RevertMode == RuleRevertMode.ApplySpecificProfile &&
                !string.IsNullOrWhiteSpace(assign.RevertProfileId) &&
                !profileIds.Contains(assign.RevertProfileId))
            {
                throw new InvalidDataException(Lang.T($"La asignación de control '{assign.ControllerName}' referencia un perfil de reversión inexistente.", $"Controller assignment '{assign.ControllerName}' refers to a missing revert profile."));
            }
        }

        if (!string.IsNullOrWhiteSpace(config.XInputTrigger.TargetProfileId) &&
            !profileIds.Contains(config.XInputTrigger.TargetProfileId))
        {
            throw new InvalidDataException(Lang.T("El perfil predeterminado de control referencia un perfil inexistente.", "The default controller profile refers to a missing profile."));
        }

        if (!string.IsNullOrWhiteSpace(config.XInputTrigger.RevertProfileId) &&
            !profileIds.Contains(config.XInputTrigger.RevertProfileId))
        {
            throw new InvalidDataException(Lang.T("El perfil de reversión de control referencia un perfil inexistente.", "The controller revert profile refers to a missing profile."));
        }

        if (!string.IsNullOrWhiteSpace(config.GamingMode.TargetProfileId) &&
            !profileIds.Contains(config.GamingMode.TargetProfileId))
        {
            throw new InvalidDataException(Lang.T("El perfil de modo consola referencia un perfil inexistente.", "The console mode profile refers to a missing profile."));
        }

        if (!string.IsNullOrWhiteSpace(config.GamingMode.RevertProfileId) &&
            !profileIds.Contains(config.GamingMode.RevertProfileId))
        {
            throw new InvalidDataException(Lang.T("El perfil de reversión de modo consola referencia un perfil inexistente.", "The console mode revert profile refers to a missing profile."));
        }
    }

    public sealed record ProfileReferenceSummary(
        IReadOnlyList<string> DisplayRuleTargets,
        IReadOnlyList<string> DisplayRuleReverts,
        IReadOnlyList<string> ProcessRuleTargets,
        IReadOnlyList<string> ProcessRuleReverts,
        IReadOnlyList<string> ControllerAssignmentTargets,
        IReadOnlyList<string> ControllerAssignmentReverts,
        bool IsDefaultControllerTarget,
        bool IsDefaultControllerRevert,
        bool IsGamingModeTarget,
        bool IsGamingModeRevert)
    {
        public int TotalReferences =>
            DisplayRuleTargets.Count + DisplayRuleReverts.Count +
            ProcessRuleTargets.Count + ProcessRuleReverts.Count +
            ControllerAssignmentTargets.Count + ControllerAssignmentReverts.Count +
            (IsDefaultControllerTarget ? 1 : 0) +
            (IsDefaultControllerRevert ? 1 : 0) +
            (IsGamingModeTarget ? 1 : 0) +
            (IsGamingModeRevert ? 1 : 0);

        public bool HasReferences => TotalReferences > 0;

        /// <summary>Una línea por cada tipo de regla o ajuste que usa el perfil.</summary>
        public IReadOnlyList<string> Describe()
        {
            var lines = new List<string>();
            Add(DisplayRuleTargets, Lang.T("Reglas de pantalla (destino)", "Display rules (target)"));
            Add(DisplayRuleReverts, Lang.T("Reglas de pantalla (reversión)", "Display rules (revert)"));
            Add(ProcessRuleTargets, Lang.T("Reglas de app/juego (destino)", "App/game rules (target)"));
            Add(ProcessRuleReverts, Lang.T("Reglas de app/juego (reversión)", "App/game rules (revert)"));
            Add(ControllerAssignmentTargets, Lang.T("Perfiles por control (destino)", "Controller profiles (target)"));
            Add(ControllerAssignmentReverts, Lang.T("Perfiles por control (reversión)", "Controller profiles (revert)"));
            if (IsDefaultControllerTarget || IsDefaultControllerRevert)
                lines.Add(Lang.T("• Disparador de control predeterminado", "• Default controller trigger"));
            if (IsGamingModeTarget || IsGamingModeRevert)
                lines.Add(Lang.T("• Modo consola / juego", "• Console / Gaming Mode"));
            return lines;

            void Add(IReadOnlyList<string> names, string label)
            {
                if (names.Count > 0) lines.Add($"• {label}: {string.Join(", ", names)}");
            }
        }
    }

    public static ProfileReferenceSummary FindProfileReferences(AppConfig config, string profileId)
    {
        ArgumentNullException.ThrowIfNull(config);

        var displayTargets = config.Rules
            .Where(r => string.Equals(r.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Name)
            .ToList();
        var displayReverts = config.Rules
            .Where(r => string.Equals(r.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Name)
            .ToList();

        var procTargets = config.ProcessRules
            .Where(r => string.Equals(r.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Name)
            .ToList();
        var procReverts = config.ProcessRules
            .Where(r => string.Equals(r.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Name)
            .ToList();

        var ctrlTargets = config.XInputTrigger.ControllerAssignments
            .Where(a => string.Equals(a.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            .Select(a => string.IsNullOrWhiteSpace(a.ControllerName) ? a.ControllerId : a.ControllerName)
            .ToList();
        var ctrlReverts = config.XInputTrigger.ControllerAssignments
            .Where(a => string.Equals(a.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            .Select(a => string.IsNullOrWhiteSpace(a.ControllerName) ? a.ControllerId : a.ControllerName)
            .ToList();

        return new ProfileReferenceSummary(
            displayTargets,
            displayReverts,
            procTargets,
            procReverts,
            ctrlTargets,
            ctrlReverts,
            string.Equals(config.XInputTrigger.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase),
            string.Equals(config.XInputTrigger.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase),
            string.Equals(config.GamingMode.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase),
            string.Equals(config.GamingMode.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Removes a profile and cleanly resolves every reference to it across display rules, process rules,
    /// controller assignments, default controller settings, and gaming mode settings so the resulting
    /// configuration stays internally consistent and round-trip importable.
    /// </summary>
    public static void RemoveProfileAndCleanupReferences(
        AppConfig config,
        string profileId,
        string? reassignToProfileId = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        config.Profiles.RemoveAll(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));

        bool hasValidReplacement = !string.IsNullOrWhiteSpace(reassignToProfileId) &&
            !string.Equals(reassignToProfileId, profileId, StringComparison.OrdinalIgnoreCase) &&
            config.Profiles.Any(p => string.Equals(p.Id, reassignToProfileId, StringComparison.OrdinalIgnoreCase));

        string? replacementId = hasValidReplacement ? reassignToProfileId : null;

        // 1. Display hardware rules
        if (replacementId is not null)
        {
            foreach (var rule in config.Rules)
            {
                if (string.Equals(rule.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    rule.TargetProfileId = replacementId;
                }

                if (string.Equals(rule.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    rule.RevertProfileId = replacementId;
                }
            }
        }
        else
        {
            config.Rules.RemoveAll(r => string.Equals(r.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase));
            foreach (var rule in config.Rules)
            {
                if (string.Equals(rule.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    rule.RevertProfileId = null;
                    if (rule.RevertMode == RuleRevertMode.ApplySpecificProfile)
                    {
                        rule.RevertMode = RuleRevertMode.RestorePreviousProfile;
                    }
                }
            }
        }

        // 2. Process (app) rules
        if (replacementId is not null)
        {
            foreach (var rule in config.ProcessRules)
            {
                if (string.Equals(rule.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    rule.TargetProfileId = replacementId;
                }

                if (string.Equals(rule.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    rule.RevertProfileId = replacementId;
                }
            }
        }
        else
        {
            config.ProcessRules.RemoveAll(r => string.Equals(r.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase));
            foreach (var rule in config.ProcessRules)
            {
                if (string.Equals(rule.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    rule.RevertProfileId = null;
                    if (rule.RevertMode == RuleRevertMode.ApplySpecificProfile)
                    {
                        rule.RevertMode = RuleRevertMode.RestorePreviousProfile;
                    }
                }
            }
        }

        // 3. XInput default & per-controller assignments
        if (string.Equals(config.XInputTrigger.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
        {
            config.XInputTrigger.TargetProfileId = replacementId ?? config.Profiles.FirstOrDefault()?.Id;
        }

        if (string.Equals(config.XInputTrigger.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
        {
            config.XInputTrigger.RevertProfileId = replacementId;
        }

        if (replacementId is not null)
        {
            foreach (var assignment in config.XInputTrigger.ControllerAssignments)
            {
                if (string.Equals(assignment.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    assignment.TargetProfileId = replacementId;
                }

                if (string.Equals(assignment.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    assignment.RevertProfileId = replacementId;
                }
            }
        }
        else
        {
            config.XInputTrigger.ControllerAssignments.RemoveAll(a =>
                string.Equals(a.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase));
            foreach (var assignment in config.XInputTrigger.ControllerAssignments)
            {
                if (string.Equals(assignment.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    assignment.RevertProfileId = null;
                    if (assignment.RevertMode == RuleRevertMode.ApplySpecificProfile)
                    {
                        assignment.RevertMode = RuleRevertMode.RestorePreviousProfile;
                    }
                }
            }
        }

        // 4. Console / Gaming Mode
        if (string.Equals(config.GamingMode.TargetProfileId, profileId, StringComparison.OrdinalIgnoreCase))
        {
            config.GamingMode.TargetProfileId = replacementId ?? config.Profiles.FirstOrDefault()?.Id;
        }

        if (string.Equals(config.GamingMode.RevertProfileId, profileId, StringComparison.OrdinalIgnoreCase))
        {
            config.GamingMode.RevertProfileId = replacementId;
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

    private string GetCorruptCopyPath() => $"{ConfigFilePath}.corrupt-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.bak";

    private bool TryCreateCorruptBackup()
    {
        try
        {
            File.Copy(ConfigFilePath, GetCorruptCopyPath(), overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
