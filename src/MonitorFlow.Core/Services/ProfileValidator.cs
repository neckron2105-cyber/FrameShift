using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

/// <summary>
/// Valida que ninguna configuración o acción pueda dejar al equipo sin pantallas activas,
/// y evalúa si el estado físico actual coincide con un perfil guardado.
/// </summary>
public static class ProfileValidator
{
    public static OperationResult ValidateProfile(DisplayProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return ValidateMonitorEntries(profile.Monitors);
    }

    public static OperationResult ValidateMonitorEntries(IReadOnlyList<MonitorProfileEntry> entries)
    {
        if (entries.Count == 0)
        {
            return new OperationResult(true, Lang.T("Configuración válida.", "Valid configuration."));
        }

        int enableCount = entries.Count(m => m.Action == MonitorAction.Enable);
        int disconnectCount = entries.Count(m => m.Action == MonitorAction.Disconnect);
        int ignoreCount = entries.Count(m => m.Action == MonitorAction.Ignore);

        if (disconnectCount > 0 && enableCount == 0)
        {
            if (ignoreCount == 0)
            {
                return new OperationResult(
                    false,
                    Lang.T("No se pueden desactivar todos los monitores. Al menos una pantalla debe quedar en 'Activar'.", "You can't turn off every monitor. At least one display must stay on 'Enable'."));
            }

            return new OperationResult(
                false,
                Lang.T("Si desconectas monitores en un perfil, al menos una pantalla debe estar marcada como 'Activar' para evitar quedarte sin imagen.", "If a profile disconnects monitors, at least one display must be set to 'Enable' so you don't lose the picture."));
        }

        return new OperationResult(true, Lang.T("Configuración de pantallas válida.", "Valid display configuration."));
    }

    public static OperationResult ValidateLiveDeactivation(
        IReadOnlyList<MonitorInfo> currentMonitors,
        MonitorInfo targetToDeactivate)
    {
        if (targetToDeactivate.IsActive && currentMonitors.Count(m => m.IsActive) <= 1)
        {
            return new OperationResult(
                false,
                Lang.T("No puedes desactivar la única pantalla activa. Al menos un monitor debe permanecer encendido.", "You can't turn off the only active display. At least one monitor must stay on."));
        }

        return new OperationResult(true, Lang.T("Operación permitida.", "Operation allowed."));
    }

    /// <summary>
    /// Devuelve true si al menos un monitor marcado como Enable en el perfil está físicamente conectado/disponible.
    /// </summary>
    public static bool HasAvailableEnabledMonitor(DisplayProfile profile, IReadOnlyList<MonitorInfo> liveMonitors)
    {
        var enabledEntries = profile.Monitors.Where(m => m.Action == MonitorAction.Enable).ToList();
        if (enabledEntries.Count == 0)
        {
            return liveMonitors.Any(m => m.IsAvailable && m.IsActive);
        }

        var available = liveMonitors.Where(m => m.IsAvailable).ToList();
        return enabledEntries.Any(entry =>
            MonitorMatchResolver.FindMonitorForEntry(entry, available, profile.Monitors) is not null);
    }

    /// <summary>
    /// Devuelve las entradas marcadas como Enable en el perfil cuyos monitores NO están disponibles
    /// físicamente en este momento (apagados o desconectados).
    /// </summary>
    public static IReadOnlyList<MonitorProfileEntry> GetUnavailableEnabledMonitors(
        DisplayProfile profile,
        IReadOnlyList<MonitorInfo> liveMonitors)
    {
        var available = liveMonitors.Where(m => m.IsAvailable).ToList();
        return profile.Monitors
            .Where(entry => entry.Action == MonitorAction.Enable &&
                            MonitorMatchResolver.FindMonitorForEntry(entry, available, profile.Monitors) is null)
            .ToList();
    }

    /// <summary>
    /// Devuelve true si TODOS los monitores marcados como Enable en el perfil están físicamente disponibles.
    /// </summary>
    public static bool AreAllEnabledMonitorsAvailable(
        DisplayProfile profile,
        IReadOnlyList<MonitorInfo> liveMonitors)
        => GetUnavailableEnabledMonitors(profile, liveMonitors).Count == 0;

    /// <summary>
    /// Devuelve el conjunto de IDs de perfiles que tienen al menos un monitor Enable no disponible ahora mismo.
    /// </summary>
    public static HashSet<string> GetUnavailableProfileIds(
        IReadOnlyList<DisplayProfile> profiles,
        IReadOnlyList<MonitorInfo> liveMonitors)
    {
        var unavailable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in profiles)
        {
            if (!AreAllEnabledMonitorsAvailable(profile, liveMonitors))
            {
                unavailable.Add(profile.Id);
            }
        }
        return unavailable;
    }

    /// <summary>
    /// Busca el siguiente índice seleccionable avanzando en la dirección indicada (+1 o -1)
    /// y saltándose los perfiles deshabilitados (sin monitor disponible).
    /// Devuelve -1 si ningún perfil de la lista está disponible.
    /// </summary>
    public static int FindNextSelectableProfileIndex(
        IReadOnlyList<DisplayProfile> profiles,
        int currentIndex,
        int direction,
        IReadOnlySet<string> disabledProfileIds)
    {
        if (profiles.Count == 0) return -1;

        int step = direction < 0 ? -1 : 1;
        int start = currentIndex < 0 || currentIndex >= profiles.Count
            ? (step > 0 ? -1 : 0)
            : currentIndex;

        for (int offset = 1; offset <= profiles.Count; offset++)
        {
            int candidate = ((start + (step * offset)) % profiles.Count + profiles.Count) % profiles.Count;
            if (!disabledProfileIds.Contains(profiles[candidate].Id))
            {
                return candidate;
            }
        }

        return -1;
    }

    /// <summary>
    /// Elige el siguiente perfil disponible distinto al activo (saltando perfiles con pantallas apagadas/desconectadas).
    /// </summary>
    public static DisplayProfile? PickNextAvailableProfile(
        IReadOnlyList<DisplayProfile> profiles,
        string? activeProfileId,
        IReadOnlyList<MonitorInfo> liveMonitors)
    {
        if (profiles.Count == 0) return null;

        var unavailable = GetUnavailableProfileIds(profiles, liveMonitors);
        int activeIdx = -1;
        if (!string.IsNullOrWhiteSpace(activeProfileId))
        {
            for (int i = 0; i < profiles.Count; i++)
            {
                if (string.Equals(profiles[i].Id, activeProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    activeIdx = i;
                    break;
                }
            }
        }

        int nextIdx = FindNextSelectableProfileIndex(profiles, activeIdx, direction: +1, unavailable);
        return nextIdx >= 0 ? profiles[nextIdx] : null;
    }

    /// <summary>
    /// Devuelve monitores conocidos previamente que no están conectados/disponibles físicamente ahora.
    /// </summary>
    public static IReadOnlyList<KnownMonitorRecord> GetOfflineKnownMonitors(
        IReadOnlyList<KnownMonitorRecord> knownMonitors,
        IReadOnlyList<MonitorInfo> liveMonitors)
    {
        var available = liveMonitors.Where(m => m.IsAvailable).ToList();
        return knownMonitors
            .Where(known =>
                MonitorMatchResolver.FindMonitorForTarget(
                    known.MonitorId, known.EdidManufactureId, known.EdidProductCodeId, available) is null)
            .OrderBy(k => k.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Comprueba si la topología activa actual (pantallas encendidas/apagadas y pantalla principal)
    /// difiere de lo que exige el perfil para los monitores físicamente disponibles.
    /// </summary>
    public static bool HasDisplayTopologyDiverged(DisplayProfile profile, IReadOnlyList<MonitorInfo> liveMonitors)
    {
        var available = liveMonitors.Where(m => m.IsAvailable).ToList();
        if (available.Count == 0)
        {
            return false;
        }

        foreach (var entry in profile.Monitors)
        {
            var live = MonitorMatchResolver.FindMonitorForEntry(entry, available, profile.Monitors);

            if (live is null)
            {
                continue;
            }

            if (entry.Action == MonitorAction.Disconnect && live.IsActive)
            {
                return true;
            }

            if (entry.Action == MonitorAction.Enable)
            {
                if (!live.IsActive)
                {
                    return true;
                }

                if (entry.IsPrimary && !live.IsPrimary)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Detecta si el estado actual de monitores coincide de forma inequívoca con uno de los perfiles guardados.
    /// </summary>
    public static string? DetectMatchingProfileId(
        IReadOnlyList<DisplayProfile> profiles,
        IReadOnlyList<MonitorInfo> liveMonitors)
    {
        var available = liveMonitors.Where(m => m.IsAvailable).ToList();
        if (available.Count == 0 || profiles.Count == 0)
        {
            return null;
        }

        var matches = new List<DisplayProfile>();

        foreach (var profile in profiles)
        {
            var enabledEntries = profile.Monitors.Where(m => m.Action == MonitorAction.Enable).ToList();
            if (enabledEntries.Count == 0)
            {
                continue;
            }

            if (!HasAvailableEnabledMonitor(profile, available))
            {
                continue;
            }

            // For exact startup detection, every Enable entry in the profile must be currently active
            // (so a 2-monitor profile doesn't falsely match when only 1 monitor is connected/active).
            bool allEnabledActive = enabledEntries.All(entry =>
                MonitorMatchResolver.FindMonitorForEntry(entry, available, profile.Monitors)?.IsActive == true);

            if (!allEnabledActive)
            {
                continue;
            }

            if (!HasDisplayTopologyDiverged(profile, available))
            {
                matches.Add(profile);
            }
        }

        return matches.Count == 1 ? matches[0].Id : null;
    }
}
