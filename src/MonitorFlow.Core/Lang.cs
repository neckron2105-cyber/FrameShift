using MonitorFlow.Core.Models;

namespace MonitorFlow.Core;

/// <summary>
/// Idioma de los textos que genera el motor (registro, avisos y nombres por defecto). La app lo fija al cambiar de idioma.
/// </summary>
public static class Lang
{
    public static bool English { get; set; }

    public static string T(string es, string en) => English ? en : es;

    /// <summary>
    /// "System" usa español solo si Windows está en español; para cualquier otro idioma, inglés.
    /// </summary>
    public static bool UsesEnglish(AppLanguage language, string windowsLanguage) => language switch
    {
        AppLanguage.English => true,
        AppLanguage.Spanish => false,
        _ => !windowsLanguage.Equals("es", StringComparison.OrdinalIgnoreCase)
    };
}
