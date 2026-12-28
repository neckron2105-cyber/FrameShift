using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

/// <summary>
/// Perfil que se propone cuando el usuario todavía no eligió uno, según su nombre o sus pantallas.
/// </summary>
public static class ProfileSuggestions
{
    private static readonly string[] TvWords = ["TV", "Sala", "Living Room"];
    private static readonly string[] ConsoleWords = ["Juego", "Game", "Sala", "Living Room"];

    /// <summary>Índice del perfil propuesto para los controles; -1 si no hay perfiles.</summary>
    public static int ControllerProfileIndex(IReadOnlyList<DisplayProfile> profiles) =>
        IndexOrFirst(profiles, p => HasAny(p.Name, TvWords) || p.Monitors.Count(m => m.Action == MonitorAction.Enable) == 1);

    /// <summary>Índice del perfil propuesto para el modo consola; -1 si no hay perfiles.</summary>
    public static int ConsoleProfileIndex(IReadOnlyList<DisplayProfile> profiles) =>
        IndexOrFirst(profiles, p => HasAny(p.Name, ConsoleWords));

    /// <summary>Perfil cuyo nombre indica modo consola, o null si ninguno lo indica.</summary>
    public static DisplayProfile? FindConsoleProfile(IEnumerable<DisplayProfile> profiles) =>
        profiles.FirstOrDefault(p => HasAny(p.Name, ConsoleWords));

    private static bool HasAny(string name, string[] words) =>
        words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static int IndexOrFirst(IReadOnlyList<DisplayProfile> profiles, Func<DisplayProfile, bool> matches)
    {
        for (int i = 0; i < profiles.Count; i++)
        {
            if (matches(profiles[i])) return i;
        }
        return profiles.Count > 0 ? 0 : -1;
    }
}
