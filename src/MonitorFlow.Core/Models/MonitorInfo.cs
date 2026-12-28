namespace MonitorFlow.Core.Models;

public sealed class MonitorInfo
{
    /// <summary>
    /// Identificador persistente basado en MonitorDevicePath (hardware + puerto) o EDID.
    /// </summary>
    public string MonitorId { get; set; } = string.Empty;
    public string DevicePath { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = "Monitor desconocido";
    public ushort EdidManufactureId { get; set; }
    public ushort EdidProductCodeId { get; set; }
    public string OutputTechnology { get; set; } = "Desconocido";

    public uint AdapterLuidLow { get; set; }
    public int AdapterLuidHigh { get; set; }
    public uint TargetId { get; set; }
    public uint SourceId { get; set; }
    public string GdiDeviceName { get; set; } = string.Empty;

    /// <summary>
    /// True cuando Windows detecta físicamente la pantalla conectada/encendida (incluso si está desconectada del escritorio).
    /// </summary>
    public bool IsAvailable { get; set; }

    /// <summary>
    /// True cuando la pantalla forma parte activa del escritorio de Windows.
    /// </summary>
    public bool IsActive { get; set; }

    public bool IsPrimary { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double RefreshRateHz { get; set; }
    public uint RefreshRateNumerator { get; set; }
    public uint RefreshRateDenominator { get; set; } = 1;
    public int PositionX { get; set; }
    public int PositionY { get; set; }
    public int DpiScalePercent { get; set; } = 100;
    public int Rotation { get; set; } = 1; // 1 = Identity (0°)

    public bool HdrSupported { get; set; }
    public bool HdrEnabled { get; set; }
    public string? CurrentHdrColorProfile { get; set; }

    public List<DisplayModeOption> AvailableModes { get; set; } = [];

    public string ResolutionSummary =>
        IsActive && Width > 0 && Height > 0
            ? $"{Width} × {Height} @ {Math.Round(RefreshRateHz)} Hz"
            : IsAvailable
                ? Lang.T("Conectado (Desactivado en Windows)", "Connected (turned off in Windows)")
                : Lang.T("Desconectado / Apagado", "Disconnected / off");

    public string EdidKey => $"{EdidManufactureId:X4}-{EdidProductCodeId:X4}";

    public bool MatchesExactId(string monitorId) =>
        !string.IsNullOrWhiteSpace(monitorId) &&
        string.Equals(MonitorId, monitorId, StringComparison.OrdinalIgnoreCase);

    public bool MatchesEdidModel(ushort edidMfg, ushort edidProd) =>
        edidMfg != 0 && edidProd != 0 &&
        EdidManufactureId == edidMfg && EdidProductCodeId == edidProd;

    public bool Matches(string monitorId, ushort edidMfg = 0, ushort edidProd = 0)
    {
        if (MatchesExactId(monitorId))
        {
            return true;
        }

        if (MatchesEdidModel(edidMfg, edidProd))
        {
            return true;
        }

        return false;
    }
}

/// <summary>
/// Resolución inequívoca de monitores: siempre prioriza el identificador exacto (MonitorId)
/// sobre toda la colección y solo recurre al modelo EDID cuando no existe ambigüedad
/// (evitando cruzar acciones entre dos monitores físicos del mismo modelo).
/// </summary>
public static class MonitorMatchResolver
{
    public static MonitorProfileEntry? FindEntryForMonitor(
        MonitorInfo monitor,
        IReadOnlyList<MonitorProfileEntry> entries,
        IReadOnlyList<MonitorInfo>? allLiveMonitors = null)
    {
        // Pass 1: exact MonitorId match across all entries
        var exact = entries.FirstOrDefault(e => monitor.MatchesExactId(e.MonitorId));
        if (exact is not null)
        {
            return exact;
        }

        // Pass 2: unambiguous EDID fallback (only if neither entries nor live monitors have ambiguity for this model)
        if (monitor.EdidManufactureId == 0 || monitor.EdidProductCodeId == 0)
        {
            return null;
        }

        var liveList = allLiveMonitors ?? [monitor];
        var unmatchedEntries = entries
            .Where(e =>
                monitor.MatchesEdidModel(e.EdidManufactureId, e.EdidProductCodeId) &&
                !liveList.Any(l => l.MatchesExactId(e.MonitorId)))
            .ToList();

        if (unmatchedEntries.Count != 1)
        {
            return null;
        }

        int unmatchedLiveSameModel = liveList.Count(l =>
            l.MatchesEdidModel(monitor.EdidManufactureId, monitor.EdidProductCodeId) &&
            !entries.Any(e => l.MatchesExactId(e.MonitorId)));

        return unmatchedLiveSameModel == 1 ? unmatchedEntries[0] : null;
    }

    public static MonitorInfo? FindMonitorForEntry(
        MonitorProfileEntry entry,
        IReadOnlyList<MonitorInfo> candidates,
        IReadOnlyList<MonitorProfileEntry>? allEntries = null)
    {
        // Pass 1: exact MonitorId match across all candidates
        var exact = candidates.FirstOrDefault(m => m.MatchesExactId(entry.MonitorId));
        if (exact is not null)
        {
            return exact;
        }

        // Pass 2: unambiguous EDID fallback
        if (entry.EdidManufactureId == 0 || entry.EdidProductCodeId == 0)
        {
            return null;
        }

        var entriesList = allEntries ?? [entry];
        var unmatchedCandidates = candidates
            .Where(m =>
                m.MatchesEdidModel(entry.EdidManufactureId, entry.EdidProductCodeId) &&
                !entriesList.Any(e => m.MatchesExactId(e.MonitorId)))
            .ToList();

        if (unmatchedCandidates.Count != 1)
        {
            return null;
        }

        int unmatchedEntriesSameModel = entriesList.Count(e =>
            e.EdidManufactureId == entry.EdidManufactureId &&
            e.EdidProductCodeId == entry.EdidProductCodeId &&
            !candidates.Any(m => m.MatchesExactId(e.MonitorId)));

        return unmatchedEntriesSameModel == 1 ? unmatchedCandidates[0] : null;
    }

    public static MonitorInfo? FindMonitorForTarget(
        string monitorId,
        ushort edidMfg,
        ushort edidProd,
        IReadOnlyList<MonitorInfo> candidates,
        IReadOnlyList<MonitorInfo>? allLiveContext = null)
    {
        var exact = candidates.FirstOrDefault(m => m.MatchesExactId(monitorId));
        if (exact is not null)
        {
            return exact;
        }

        if (edidMfg == 0 || edidProd == 0)
        {
            return null;
        }

        var context = allLiveContext ?? candidates;
        if (context.Any(m => m.MatchesExactId(monitorId)))
        {
            // The exact physical unit exists in the broader context (e.g. disconnected/inactive),
            // so do NOT borrow a different same-model monitor.
            return null;
        }

        var sameModel = candidates.Where(m => m.MatchesEdidModel(edidMfg, edidProd)).ToList();
        return sameModel.Count == 1 ? sameModel[0] : null;
    }
}

public sealed class DisplayModeOption
{
    public int Width { get; set; }
    public int Height { get; set; }
    public double RefreshRateHz { get; set; }
    public uint Numerator { get; set; }
    public uint Denominator { get; set; } = 1;

    public string DisplayLabel => $"{Width} × {Height} @ {Math.Round(RefreshRateHz)} Hz";

    public override string ToString() => DisplayLabel;
}

public sealed class AudioDeviceInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }

    public override string ToString() => Name;
}
