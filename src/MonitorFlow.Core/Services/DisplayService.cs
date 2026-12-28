using System.Runtime.InteropServices;
using MonitorFlow.Core.Interop;
using MonitorFlow.Core.Models;
using static MonitorFlow.Core.Interop.DisplayConfigNative;

namespace MonitorFlow.Core.Services;

public sealed class DisplayService : IDisplayService
{
    private readonly IHdrService _hdrService;
    private readonly IColorProfileService? _colorProfileService;

    public DisplayService(IHdrService hdrService, IColorProfileService? colorProfileService = null)
    {
        _hdrService = hdrService;
        _colorProfileService = colorProfileService;
    }

    public IReadOnlyList<MonitorInfo> GetMonitors(bool includeModes = true)
    {
        TryGetMonitors(includeModes, out var monitors);
        return monitors;
    }

    public bool TryGetMonitors(bool includeModes, out IReadOnlyList<MonitorInfo> monitors)
    {
        if (!TryQueryDisplayConfig(QDC_ALL_PATHS, out var paths, out var modes))
        {
            monitors = [];
            return false;
        }

        // Group all paths by physical target (adapterId + targetId).
        // Prefer active path first, otherwise first available path.
        var grouped = new Dictionary<(LUID Adapter, uint TargetId), DISPLAYCONFIG_PATH_INFO>();

        foreach (var path in paths)
        {
            var key = (path.targetInfo.adapterId, path.targetInfo.id);
            bool isActive = (path.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;
            bool isAvailable = path.targetInfo.targetAvailable;

            if (!isActive && !isAvailable)
            {
                continue;
            }

            if (!grouped.TryGetValue(key, out var existing))
            {
                grouped[key] = path;
            }
            else
            {
                bool existingActive = (existing.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;
                if (isActive && !existingActive)
                {
                    grouped[key] = path;
                }
            }
        }

        var result = new List<MonitorInfo>();

        foreach (var (_, path) in grouped)
        {
            var targetName = GetTargetDeviceName(path.targetInfo.adapterId, path.targetInfo.id);
            string devicePath = targetName?.monitorDevicePath?.Trim() ?? string.Empty;
            string friendly = targetName?.monitorFriendlyDeviceName?.Trim() ?? string.Empty;
            ushort mfg = targetName?.edidManufactureId ?? 0;
            ushort prod = targetName?.edidProductCodeId ?? 0;

            if (string.IsNullOrWhiteSpace(friendly))
            {
                friendly = targetName.HasValue
                    ? $"{DescribeOutputTechnology(targetName.Value.outputTechnology)} ({path.targetInfo.id})"
                    : Lang.T($"Pantalla {path.targetInfo.id}", $"Display {path.targetInfo.id}");
            }

            string monitorId = !string.IsNullOrWhiteSpace(devicePath)
                ? NormalizeDevicePath(devicePath)
                : $"EDID:{mfg:X4}:{prod:X4}:{path.targetInfo.id}";

            bool isActive = (path.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;
            string gdiName = isActive ? GetSourceGdiName(path.sourceInfo.adapterId, path.sourceInfo.id) : string.Empty;

            int width = 0;
            int height = 0;
            int posX = 0;
            int posY = 0;
            bool isPrimary = false;

            if (isActive && path.sourceInfo.modeInfoIdx < modes.Length)
            {
                var mode = modes[path.sourceInfo.modeInfoIdx];
                if (mode.infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                {
                    width = (int)mode.sourceMode.width;
                    height = (int)mode.sourceMode.height;
                    posX = mode.sourceMode.position.x;
                    posY = mode.sourceMode.position.y;
                    isPrimary = posX == 0 && posY == 0;
                }
            }
            else if (TryGetPreferredMode(path.targetInfo.adapterId, path.targetInfo.id, out uint prefW, out uint prefH))
            {
                width = (int)prefW;
                height = (int)prefH;
            }

            uint num = path.targetInfo.refreshRate.Numerator;
            uint den = path.targetInfo.refreshRate.Denominator == 0 ? 1u : path.targetInfo.refreshRate.Denominator;
            double hz = path.targetInfo.refreshRate.AsDouble();

            if (hz <= 0 && path.targetInfo.modeInfoIdx < modes.Length)
            {
                var tMode = modes[path.targetInfo.modeInfoIdx];
                if (tMode.infoType == DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
                {
                    num = tMode.targetMode.targetVideoSignalInfo.vSyncFreq.Numerator;
                    den = tMode.targetMode.targetVideoSignalInfo.vSyncFreq.Denominator == 0 ? 1u : tMode.targetMode.targetVideoSignalInfo.vSyncFreq.Denominator;
                    hz = tMode.targetMode.targetVideoSignalInfo.vSyncFreq.AsDouble();
                }
            }

            int dpiScale = isActive ? GetDpiScalePercent(path.sourceInfo.adapterId, path.sourceInfo.id) : 100;
            var (hdrSupported, hdrEnabled) = _hdrService.GetHdrStatus(
                path.targetInfo.adapterId.LowPart,
                path.targetInfo.adapterId.HighPart,
                path.targetInfo.id);

            string? currentHdrProfile = isActive && hdrSupported
                ? _colorProfileService?.GetDefaultHdrProfile(
                    path.sourceInfo.adapterId.LowPart,
                    path.sourceInfo.adapterId.HighPart,
                    path.sourceInfo.id)
                : null;

            var monitor = new MonitorInfo
            {
                MonitorId = monitorId,
                DevicePath = devicePath,
                FriendlyName = friendly,
                EdidManufactureId = mfg,
                EdidProductCodeId = prod,
                OutputTechnology = DescribeOutputTechnology(path.targetInfo.outputTechnology),
                AdapterLuidLow = path.targetInfo.adapterId.LowPart,
                AdapterLuidHigh = path.targetInfo.adapterId.HighPart,
                TargetId = path.targetInfo.id,
                SourceId = path.sourceInfo.id,
                GdiDeviceName = gdiName,
                IsAvailable = path.targetInfo.targetAvailable || isActive,
                IsActive = isActive,
                IsPrimary = isPrimary,
                Width = width,
                Height = height,
                RefreshRateHz = hz,
                RefreshRateNumerator = num,
                RefreshRateDenominator = den,
                PositionX = posX,
                PositionY = posY,
                DpiScalePercent = dpiScale,
                Rotation = (int)(path.targetInfo.rotation == 0 ? DISPLAYCONFIG_ROTATION_IDENTITY : path.targetInfo.rotation),
                HdrSupported = hdrSupported,
                HdrEnabled = hdrEnabled,
                CurrentHdrColorProfile = currentHdrProfile,
                AvailableModes = includeModes && isActive && !string.IsNullOrWhiteSpace(gdiName)
                    ? EnumerateDisplayModes(gdiName)
                    : []
            };

            result.Add(monitor);
        }

        monitors = result
            .OrderByDescending(m => m.IsPrimary)
            .ThenByDescending(m => m.IsActive)
            .ThenBy(m => m.PositionX)
            .ThenBy(m => m.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return true;
    }

    public OperationResult ApplyDisplayConfiguration(IReadOnlyList<MonitorProfileEntry> entries)
    {
        if (!TryQueryDisplayConfig(QDC_ALL_PATHS, out var allPaths, out var allModes))
        {
            return new OperationResult(false, Lang.T("No se pudo consultar la configuración actual de pantallas de Windows.", "Could not read the current Windows display configuration."));
        }

        var currentMonitors = GetMonitors(includeModes: false);
        if (currentMonitors.Count == 0)
        {
            return new OperationResult(false, Lang.T("No se detectaron pantallas conectadas.", "No connected displays were detected."));
        }

        // Determine desired state for every physically available monitor
        var desiredEnabled = new List<(MonitorInfo Monitor, MonitorProfileEntry? Entry)>();

        var availableMonitors = currentMonitors.Where(m => m.IsAvailable).ToList();

        foreach (var monitor in availableMonitors)
        {
            var match = MonitorMatchResolver.FindEntryForMonitor(monitor, entries, availableMonitors);
            if (match is null || match.Action == MonitorAction.Ignore)
            {
                if (monitor.IsActive)
                {
                    desiredEnabled.Add((monitor, null));
                }
            }
            else if (match.Action == MonitorAction.Enable)
            {
                desiredEnabled.Add((monitor, match));
            }
            // MonitorAction.Disconnect => omit from active paths
        }

        // Safety guard: NEVER allow 0 active displays!
        if (desiredEnabled.Count == 0)
        {
            return new OperationResult(
                false,
                Lang.T("Operación cancelada por seguridad: la configuración dejaría 0 pantallas activas disponibles.", "Cancelled for safety: this configuration would leave no active displays."));
        }

        // Choose which enabled monitor should be primary at (0, 0)
        var primaryItem = desiredEnabled.FirstOrDefault(x => x.Entry?.IsPrimary == true);
        bool explicitPrimaryRequested = primaryItem.Monitor is not null;
        if (primaryItem.Monitor is null)
        {
            primaryItem = desiredEnabled.FirstOrDefault(x => x.Monitor.IsPrimary);
        }
        if (primaryItem.Monitor is null)
        {
            primaryItem = desiredEnabled[0];
        }

        bool anyExplicitModeOverride = desiredEnabled.Any(x => x.Entry?.OverrideDisplaySettings == true);

        // =========================================================================================
        // FAST & SAFE PATH: No explicit resolution/Hz/position overrides!
        // Use SDC_TOPOLOGY_SUPPLIED first so Windows restores its OWN saved resolution, Hz,
        // scaling, color depth, HDR, and positions from the Display Persistence Database untouched.
        // =========================================================================================
        if (!anyExplicitModeOverride)
        {
            var orderedDesired = desiredEnabled
                .OrderByDescending(x => ReferenceEquals(x.Monitor, primaryItem.Monitor))
                .ToList();

            var topologyPaths = BuildTopologyOnlyPaths(orderedDesired, allPaths);

            int dbRc = SetDisplayConfig(
                (uint)topologyPaths.Count,
                topologyPaths.ToArray(),
                0,
                null,
                SDC_APPLY | SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES);

            if (dbRc == ERROR_SUCCESS)
            {
                if (explicitPrimaryRequested && orderedDesired.Count > 1)
                {
                    EnsurePrimaryPreservingExactModes(primaryItem.Monitor);
                }

                return new OperationResult(
                    true,
                    Lang.T($"Topología aplicada respetando resolución, Hz y HDR de Windows ({topologyPaths.Count} pantalla(s) activa(s)).", $"Layout applied, keeping the Windows resolution, Hz and HDR ({topologyPaths.Count} active display(s))."));
            }

            // Fallback when Windows has never saved this exact subset of monitors in its database yet:
            // Preserve exact source+target modes for already-active monitors and let Windows pick
            // native/saved modes for newly enabled monitors (modeInfoIdx = INVALID + SDC_ALLOW_CHANGES).
            int fallbackRc = ApplyTopologyPreservingLiveModes(orderedDesired, allPaths, allModes);
            if (fallbackRc == ERROR_SUCCESS)
            {
                if (explicitPrimaryRequested && orderedDesired.Count > 1)
                {
                    EnsurePrimaryPreservingExactModes(primaryItem.Monitor);
                }

                return new OperationResult(
                    true,
                    Lang.T($"Topología aplicada preservando configuración de Windows ({orderedDesired.Count} pantalla(s) activa(s)).", $"Layout applied, keeping the Windows configuration ({orderedDesired.Count} active display(s))."));
            }
        }

        // =========================================================================================
        // EXPLICIT OVERRIDE PATH: At least one monitor explicitly opted into OverrideDisplaySettings.
        // Non-overridden already-active monitors STILL keep their exact source+target modes verbatim!
        // =========================================================================================
        return ApplyWithExplicitOverrides(desiredEnabled, primaryItem.Monitor, allPaths, allModes);
    }

    private static List<DISPLAYCONFIG_PATH_INFO> BuildTopologyOnlyPaths(
        List<(MonitorInfo Monitor, MonitorProfileEntry? Entry)> orderedDesired,
        DISPLAYCONFIG_PATH_INFO[] allPaths)
    {
        var usedSourceIdsPerAdapter = new Dictionary<LUID, HashSet<uint>>();
        var paths = new List<DISPLAYCONFIG_PATH_INFO>();

        foreach (var (monitor, _) in orderedDesired)
        {
            var luid = new LUID { LowPart = monitor.AdapterLuidLow, HighPart = monitor.AdapterLuidHigh };
            if (!usedSourceIdsPerAdapter.TryGetValue(luid, out var usedSources))
            {
                usedSources = [];
                usedSourceIdsPerAdapter[luid] = usedSources;
            }

            var chosen = PickPathForTarget(luid, monitor.TargetId, allPaths, usedSources, out uint sourceId);
            usedSources.Add(sourceId);

            chosen.sourceInfo.adapterId = luid;
            chosen.sourceInfo.id = sourceId;
            chosen.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            chosen.sourceInfo.statusFlags = 0;

            chosen.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            chosen.flags = DISPLAYCONFIG_PATH_ACTIVE;

            paths.Add(chosen);
        }

        return paths;
    }

    private static int ApplyTopologyPreservingLiveModes(
        List<(MonitorInfo Monitor, MonitorProfileEntry? Entry)> orderedDesired,
        DISPLAYCONFIG_PATH_INFO[] allPaths,
        DISPLAYCONFIG_MODE_INFO[] allModes)
    {
        var usedSourceIdsPerAdapter = new Dictionary<LUID, HashSet<uint>>();
        var newPaths = new List<DISPLAYCONFIG_PATH_INFO>();
        var newModes = new List<DISPLAYCONFIG_MODE_INFO>();

        foreach (var (monitor, _) in orderedDesired)
        {
            var luid = new LUID { LowPart = monitor.AdapterLuidLow, HighPart = monitor.AdapterLuidHigh };
            if (!usedSourceIdsPerAdapter.TryGetValue(luid, out var usedSources))
            {
                usedSources = [];
                usedSourceIdsPerAdapter[luid] = usedSources;
            }

            var chosen = PickPathForTarget(luid, monitor.TargetId, allPaths, usedSources, out uint sourceId);
            usedSources.Add(sourceId);

            bool wasActive = (chosen.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;
            uint origSourceIdx = chosen.sourceInfo.modeInfoIdx;
            uint origTargetIdx = chosen.targetInfo.modeInfoIdx;

            chosen.sourceInfo.adapterId = luid;
            chosen.sourceInfo.id = sourceId;
            chosen.sourceInfo.statusFlags = 0;

            // Preserve exact source & target modes for already-active monitors so Hz/resolution NEVER change
            if (wasActive && origSourceIdx < allModes.Length && allModes[origSourceIdx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
            {
                var srcMode = allModes[origSourceIdx];
                srcMode.id = sourceId;
                chosen.sourceInfo.modeInfoIdx = (uint)newModes.Count;
                newModes.Add(srcMode);
            }
            else
            {
                chosen.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            }

            if (wasActive && origTargetIdx < allModes.Length && allModes[origTargetIdx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
            {
                chosen.targetInfo.modeInfoIdx = (uint)newModes.Count;
                newModes.Add(allModes[origTargetIdx]);
            }
            else
            {
                chosen.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                chosen.targetInfo.refreshRate = new DISPLAYCONFIG_RATIONAL { Numerator = 0, Denominator = 0 };
            }

            chosen.flags = DISPLAYCONFIG_PATH_ACTIVE;
            newPaths.Add(chosen);
        }

        // Notice: NO SDC_SAVE_TO_DATABASE here on fallback so we never overwrite saved modes in the DB
        return SetDisplayConfig(
            (uint)newPaths.Count,
            newPaths.ToArray(),
            (uint)newModes.Count,
            newModes.Count > 0 ? newModes.ToArray() : null,
            SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES);
    }

    /// <summary>
    /// Cambia únicamente la pantalla principal desplazando las coordenadas (X, Y) sin modificar
    /// ninguna resolución, frecuencia (Hz), formato de color ni target mode existente.
    /// </summary>
    private static void EnsurePrimaryPreservingExactModes(MonitorInfo desiredPrimary)
    {
        if (!TryQueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, out var activePaths, out var activeModes))
        {
            return;
        }

        var targetLuid = new LUID { LowPart = desiredPrimary.AdapterLuidLow, HighPart = desiredPrimary.AdapterLuidHigh };
        int primaryPathIdx = -1;
        for (int i = 0; i < activePaths.Length; i++)
        {
            if (activePaths[i].targetInfo.adapterId == targetLuid &&
                activePaths[i].targetInfo.id == desiredPrimary.TargetId)
            {
                primaryPathIdx = i;
                break;
            }
        }

        if (primaryPathIdx < 0) return;

        uint primarySourceModeIdx = activePaths[primaryPathIdx].sourceInfo.modeInfoIdx;
        if (primarySourceModeIdx >= activeModes.Length ||
            activeModes[primarySourceModeIdx].infoType != DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
        {
            return;
        }

        int offsetX = activeModes[primarySourceModeIdx].sourceMode.position.x;
        int offsetY = activeModes[primarySourceModeIdx].sourceMode.position.y;
        if (offsetX == 0 && offsetY == 0)
        {
            return; // Already primary!
        }

        for (int i = 0; i < activeModes.Length; i++)
        {
            if (activeModes[i].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
            {
                activeModes[i].sourceMode.position.x -= offsetX;
                activeModes[i].sourceMode.position.y -= offsetY;
            }
        }

        SetDisplayConfig(
            (uint)activePaths.Length,
            activePaths,
            (uint)activeModes.Length,
            activeModes,
            SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE);
    }

    private static OperationResult ApplyWithExplicitOverrides(
        List<(MonitorInfo Monitor, MonitorProfileEntry? Entry)> desiredEnabled,
        MonitorInfo primaryMonitor,
        DISPLAYCONFIG_PATH_INFO[] allPaths,
        DISPLAYCONFIG_MODE_INFO[] allModes)
    {
        var resolvedLayouts = new List<(MonitorInfo Monitor, MonitorProfileEntry? Entry, bool Override, int W, int H, int X, int Y, uint Num, uint Den, uint Rotation, bool IsPrimary)>();

        int autoNextX = 0;
        bool hasExplicitPositions = desiredEnabled.Any(x => x.Entry is { OverrideDisplaySettings: true } && (x.Entry.PositionX != 0 || x.Entry.PositionY != 0))
            || desiredEnabled.Count == 1;

        foreach (var (monitor, entry) in desiredEnabled)
        {
            bool isPrimary = ReferenceEquals(monitor, primaryMonitor);
            bool isOverride = entry?.OverrideDisplaySettings == true;

            int width = isOverride && entry?.Width is > 0 ? entry.Width.Value : monitor.Width;
            int height = isOverride && entry?.Height is > 0 ? entry.Height.Value : monitor.Height;

            if (width <= 0 || height <= 0)
            {
                var luid = new LUID { LowPart = monitor.AdapterLuidLow, HighPart = monitor.AdapterLuidHigh };
                if (TryGetPreferredMode(luid, monitor.TargetId, out uint pw, out uint ph))
                {
                    width = (int)pw;
                    height = (int)ph;
                }
                else
                {
                    width = 1920;
                    height = 1080;
                }
            }

            int posX;
            int posY;
            if (isOverride && entry is not null)
            {
                posX = entry.PositionX;
                posY = entry.PositionY;
            }
            else if (monitor.IsActive)
            {
                posX = monitor.PositionX;
                posY = monitor.PositionY;
            }
            else
            {
                posX = autoNextX;
                posY = 0;
            }

            if (!hasExplicitPositions && !isPrimary && posX == 0 && posY == 0)
            {
                posX = autoNextX;
            }
            autoNextX += width;

            uint num = 0;
            uint den = 0;
            if (isOverride && entry?.RefreshRateNumerator is > 0 && entry.RefreshRateDenominator is > 0)
            {
                num = entry.RefreshRateNumerator.Value;
                den = entry.RefreshRateDenominator.Value;
            }
            else if (isOverride && entry?.RefreshRateHz is > 0)
            {
                num = (uint)Math.Round(entry.RefreshRateHz.Value * 1000.0);
                den = 1000;
            }
            else if (monitor.IsActive && monitor.RefreshRateNumerator > 0 && monitor.RefreshRateDenominator > 0)
            {
                num = monitor.RefreshRateNumerator;
                den = monitor.RefreshRateDenominator;
            }

            uint rotation = (uint)(isOverride && entry?.Rotation is >= 1 and <= 4
                ? entry.Rotation.Value
                : (monitor.Rotation is >= 1 and <= 4 ? monitor.Rotation : 1));

            resolvedLayouts.Add((monitor, entry, isOverride, width, height, posX, posY, num, den, rotation, isPrimary));
        }

        var primaryLayout = resolvedLayouts.First(x => x.IsPrimary);
        int offsetX = primaryLayout.X;
        int offsetY = primaryLayout.Y;

        var usedPositions = new HashSet<(int, int)>();
        var normalizedLayouts = new List<(MonitorInfo Monitor, bool Override, int W, int H, int X, int Y, uint Num, uint Den, uint Rotation)>();

        foreach (var item in resolvedLayouts.OrderByDescending(x => x.IsPrimary))
        {
            int x = item.IsPrimary ? 0 : item.X - offsetX;
            int y = item.IsPrimary ? 0 : item.Y - offsetY;

            if (!item.IsPrimary && !usedPositions.Add((x, y)))
            {
                x = normalizedLayouts.Sum(l => l.W);
                y = 0;
                usedPositions.Add((x, y));
            }
            else if (item.IsPrimary)
            {
                usedPositions.Add((0, 0));
            }

            normalizedLayouts.Add((item.Monitor, item.Override, item.W, item.H, x, y, item.Num, item.Den, item.Rotation));
        }

        var usedSourceIdsPerAdapter = new Dictionary<LUID, HashSet<uint>>();
        var newPaths = new List<DISPLAYCONFIG_PATH_INFO>();
        var newModes = new List<DISPLAYCONFIG_MODE_INFO>();

        foreach (var item in normalizedLayouts)
        {
            var luid = new LUID { LowPart = item.Monitor.AdapterLuidLow, HighPart = item.Monitor.AdapterLuidHigh };
            if (!usedSourceIdsPerAdapter.TryGetValue(luid, out var usedSources))
            {
                usedSources = [];
                usedSourceIdsPerAdapter[luid] = usedSources;
            }

            var chosen = PickPathForTarget(luid, item.Monitor.TargetId, allPaths, usedSources, out uint sourceId);
            usedSources.Add(sourceId);

            bool wasActive = (chosen.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;
            uint origSourceIdx = chosen.sourceInfo.modeInfoIdx;
            uint origTargetIdx = chosen.targetInfo.modeInfoIdx;

            chosen.sourceInfo.adapterId = luid;
            chosen.sourceInfo.id = sourceId;
            chosen.sourceInfo.statusFlags = 0;

            if (!item.Override && wasActive && origSourceIdx < allModes.Length && allModes[origSourceIdx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
            {
                var preservedSrc = allModes[origSourceIdx];
                preservedSrc.id = sourceId;
                preservedSrc.sourceMode.position = new POINTL { x = item.X, y = item.Y };
                chosen.sourceInfo.modeInfoIdx = (uint)newModes.Count;
                newModes.Add(preservedSrc);

                if (origTargetIdx < allModes.Length && allModes[origTargetIdx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
                {
                    chosen.targetInfo.modeInfoIdx = (uint)newModes.Count;
                    newModes.Add(allModes[origTargetIdx]);
                }
                else
                {
                    chosen.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                }
            }
            else
            {
                uint sourceModeIdx = (uint)newModes.Count;
                newModes.Add(new DISPLAYCONFIG_MODE_INFO
                {
                    infoType = DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE,
                    id = sourceId,
                    adapterId = luid,
                    sourceMode = new DISPLAYCONFIG_SOURCE_MODE
                    {
                        width = (uint)item.W,
                        height = (uint)item.H,
                        pixelFormat = DISPLAYCONFIG_PIXELFORMAT_32BPP,
                        position = new POINTL { x = item.X, y = item.Y }
                    }
                });

                chosen.sourceInfo.modeInfoIdx = sourceModeIdx;
                chosen.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                chosen.targetInfo.rotation = item.Rotation;
                chosen.targetInfo.scaling = DISPLAYCONFIG_SCALING_PREFERRED;
                chosen.targetInfo.scanLineOrdering = DISPLAYCONFIG_SCANLINE_ORDERING_UNSPECIFIED;
                chosen.targetInfo.refreshRate = item.Num > 0 && item.Den > 0
                    ? new DISPLAYCONFIG_RATIONAL { Numerator = item.Num, Denominator = item.Den }
                    : new DISPLAYCONFIG_RATIONAL { Numerator = 0, Denominator = 0 };
            }

            chosen.flags = DISPLAYCONFIG_PATH_ACTIVE;
            newPaths.Add(chosen);
        }

        uint applyFlags = SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE;
        int rc = SetDisplayConfig(
            (uint)newPaths.Count,
            newPaths.ToArray(),
            (uint)newModes.Count,
            newModes.ToArray(),
            applyFlags);

        if (rc != ERROR_SUCCESS)
        {
            var relaxedPaths = newPaths.ToArray();
            for (int i = 0; i < relaxedPaths.Length; i++)
            {
                relaxedPaths[i].targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                relaxedPaths[i].targetInfo.refreshRate = new DISPLAYCONFIG_RATIONAL { Numerator = 0, Denominator = 0 };
            }

            rc = SetDisplayConfig(
                (uint)relaxedPaths.Length,
                relaxedPaths,
                (uint)newModes.Count,
                newModes.ToArray(),
                applyFlags);
        }

        return rc == ERROR_SUCCESS
            ? new OperationResult(true, Lang.T($"Configuración aplicada ({newPaths.Count} pantalla(s) activa(s)).", $"Configuration applied ({newPaths.Count} active display(s))."))
            : new OperationResult(false, Lang.T($"Windows rechazó la configuración de pantallas (SetDisplayConfig error {rc}).", $"Windows rejected the display configuration (SetDisplayConfig error {rc})."));
    }

    private static DISPLAYCONFIG_PATH_INFO PickPathForTarget(
        LUID luid,
        uint targetId,
        DISPLAYCONFIG_PATH_INFO[] allPaths,
        HashSet<uint> usedSources,
        out uint chosenSourceId)
    {
        var candidates = allPaths
            .Where(p => p.targetInfo.adapterId == luid && p.targetInfo.id == targetId)
            .OrderByDescending(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0)
            .ThenBy(p => p.sourceInfo.id)
            .ToList();

        var chosen = candidates.FirstOrDefault(p => !usedSources.Contains(p.sourceInfo.id));
        if (chosen.targetInfo.id != targetId && candidates.Count > 0)
        {
            chosen = candidates[0];
        }

        uint sourceId = chosen.sourceInfo.id;
        while (usedSources.Contains(sourceId))
        {
            sourceId++;
        }

        chosenSourceId = sourceId;
        return chosen;
    }

    public OperationResult SetDpiScale(MonitorInfo monitor, int scalePercent)
    {
        if (!monitor.IsActive)
        {
            return new OperationResult(false, Lang.T($"No se puede ajustar escala en '{monitor.FriendlyName}' porque está inactivo.", $"Can't change scaling on '{monitor.FriendlyName}' because it is inactive."));
        }

        var luid = new LUID { LowPart = monitor.AdapterLuidLow, HighPart = monitor.AdapterLuidHigh };

        var getPacket = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>(),
                adapterId = luid,
                id = monitor.SourceId
            }
        };

        int getRc = DisplayConfigGetDeviceInfo(ref getPacket);
        if (getRc != ERROR_SUCCESS)
        {
            return new OperationResult(false, Lang.T($"No se pudo leer la escala DPI de '{monitor.FriendlyName}' (error {getRc}).", $"Could not read the DPI scaling of '{monitor.FriendlyName}' (error {getRc})."));
        }

        int recommendedIndex = Math.Abs(getPacket.minScaleRel);
        int targetIndex = FindClosestDpiIndex(scalePercent);
        int desiredRel = targetIndex - recommendedIndex;
        desiredRel = Math.Clamp(desiredRel, getPacket.minScaleRel, getPacket.maxScaleRel);

        if (desiredRel == getPacket.curScaleRel)
        {
            return new OperationResult(true, Lang.T($"La escala de '{monitor.FriendlyName}' ya está en {scalePercent}%.", $"'{monitor.FriendlyName}' scaling is already {scalePercent}%."));
        }

        var setPacket = new DISPLAYCONFIG_SOURCE_DPI_SCALE_SET
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>(),
                adapterId = luid,
                id = monitor.SourceId
            },
            scaleRel = desiredRel
        };

        int setRc = DisplayConfigSetDeviceInfo(ref setPacket);
        return setRc == ERROR_SUCCESS
            ? new OperationResult(true, Lang.T($"Escala de '{monitor.FriendlyName}' ajustada a {StandardDpiValues[Math.Clamp(recommendedIndex + desiredRel, 0, StandardDpiValues.Length - 1)]}%.", $"'{monitor.FriendlyName}' scaling set to {StandardDpiValues[Math.Clamp(recommendedIndex + desiredRel, 0, StandardDpiValues.Length - 1)]}%."))
            : new OperationResult(false, Lang.T($"No se pudo ajustar escala DPI en '{monitor.FriendlyName}' (error {setRc}).", $"Could not set DPI scaling on '{monitor.FriendlyName}' (error {setRc})."));
    }

    public DisplayProfile CaptureCurrentProfile(
        string name,
        string? currentAudioId = null,
        string? currentAudioName = null,
        bool includeModeAndHdrOverrides = false)
    {
        var monitors = GetMonitors(includeModes: false);
        var profile = new DisplayProfile
        {
            Name = name,
            Description = includeModeAndHdrOverrides
                ? Lang.T($"Capturado con resolución/Hz/HDR el {DateTime.Now:dd/MM/yyyy HH:mm}", $"Captured with resolution/Hz/HDR on {DateTime.Now:yyyy-MM-dd HH:mm}")
                : Lang.T($"Capturado respetando resolución/Hz/HDR de Windows el {DateTime.Now:dd/MM/yyyy HH:mm}", $"Captured keeping the Windows resolution/Hz/HDR on {DateTime.Now:yyyy-MM-dd HH:mm}"),
            DefaultAudioDeviceId = currentAudioId,
            DefaultAudioDeviceName = currentAudioName
        };

        foreach (var m in monitors)
        {
            profile.Monitors.Add(new MonitorProfileEntry
            {
                MonitorId = m.MonitorId,
                MonitorFriendlyName = m.FriendlyName,
                EdidManufactureId = m.EdidManufactureId,
                EdidProductCodeId = m.EdidProductCodeId,
                Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
                IsPrimary = m.IsPrimary,
                OverrideDisplaySettings = includeModeAndHdrOverrides && m.IsActive,
                Width = includeModeAndHdrOverrides && m.Width > 0 ? m.Width : null,
                Height = includeModeAndHdrOverrides && m.Height > 0 ? m.Height : null,
                RefreshRateHz = includeModeAndHdrOverrides && m.RefreshRateHz > 0 ? Math.Round(m.RefreshRateHz, 2) : null,
                RefreshRateNumerator = includeModeAndHdrOverrides && m.RefreshRateNumerator > 0 ? m.RefreshRateNumerator : null,
                RefreshRateDenominator = includeModeAndHdrOverrides && m.RefreshRateDenominator > 0 ? m.RefreshRateDenominator : null,
                PositionX = includeModeAndHdrOverrides ? m.PositionX : 0,
                PositionY = includeModeAndHdrOverrides ? m.PositionY : 0,
                DpiScalePercent = includeModeAndHdrOverrides && m.IsActive ? m.DpiScalePercent : null,
                Rotation = includeModeAndHdrOverrides ? m.Rotation : null,
                HdrState = includeModeAndHdrOverrides && m.HdrSupported
                    ? (m.HdrEnabled ? HdrAction.Enable : HdrAction.Disable)
                    : HdrAction.Ignore,
                HdrColorProfileName = includeModeAndHdrOverrides ? m.CurrentHdrColorProfile : null
            });
        }

        // Safety guard: ensure captured profile always has at least 1 Enable monitor if any monitors exist
        if (profile.Monitors.Count > 0 && profile.Monitors.All(m => m.Action == MonitorAction.Disconnect))
        {
            profile.Monitors[0].Action = MonitorAction.Enable;
            profile.Monitors[0].IsPrimary = true;
        }

        return profile;
    }

    private static bool TryQueryDisplayConfig(
        uint flags,
        out DISPLAYCONFIG_PATH_INFO[] paths,
        out DISPLAYCONFIG_MODE_INFO[] modes)
    {
        paths = [];
        modes = [];

        for (int attempt = 0; attempt < 3; attempt++)
        {
            int sizeRc = GetDisplayConfigBufferSizes(flags, out uint pathCount, out uint modeCount);
            if (sizeRc != ERROR_SUCCESS)
            {
                return false;
            }

            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new DISPLAYCONFIG_MODE_INFO[modeCount];

            int queryRc = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (queryRc == ERROR_SUCCESS)
            {
                if (pathCount != paths.Length) Array.Resize(ref paths, (int)pathCount);
                if (modeCount != modes.Length) Array.Resize(ref modes, (int)modeCount);
                return true;
            }

            if (queryRc != ERROR_INSUFFICIENT_BUFFER)
            {
                return false;
            }
        }

        return false;
    }

    private static DISPLAYCONFIG_TARGET_DEVICE_NAME? GetTargetDeviceName(LUID adapterId, uint targetId)
    {
        var packet = new DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                adapterId = adapterId,
                id = targetId
            }
        };

        return DisplayConfigGetDeviceInfo(ref packet) == ERROR_SUCCESS ? packet : null;
    }

    private static string GetSourceGdiName(LUID adapterId, uint sourceId)
    {
        var packet = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                adapterId = adapterId,
                id = sourceId
            }
        };

        return DisplayConfigGetDeviceInfo(ref packet) == ERROR_SUCCESS
            ? packet.viewGdiDeviceName?.Trim() ?? string.Empty
            : string.Empty;
    }

    private static bool TryGetPreferredMode(LUID adapterId, uint targetId, out uint width, out uint height)
    {
        var packet = new DISPLAYCONFIG_TARGET_PREFERRED_MODE
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_PREFERRED_MODE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_PREFERRED_MODE>(),
                adapterId = adapterId,
                id = targetId
            }
        };

        if (DisplayConfigGetDeviceInfo(ref packet) == ERROR_SUCCESS && packet.width > 0 && packet.height > 0)
        {
            width = packet.width;
            height = packet.height;
            return true;
        }

        width = 0;
        height = 0;
        return false;
    }

    private static int GetDpiScalePercent(LUID adapterId, uint sourceId)
    {
        var packet = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>(),
                adapterId = adapterId,
                id = sourceId
            }
        };

        if (DisplayConfigGetDeviceInfo(ref packet) != ERROR_SUCCESS)
        {
            return 100;
        }

        int index = Math.Abs(packet.minScaleRel) + packet.curScaleRel;
        index = Math.Clamp(index, 0, StandardDpiValues.Length - 1);
        return StandardDpiValues[index];
    }

    private static int FindClosestDpiIndex(int scalePercent)
    {
        int bestIdx = 0;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < StandardDpiValues.Length; i++)
        {
            int diff = Math.Abs(StandardDpiValues[i] - scalePercent);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private static List<DisplayModeOption> EnumerateDisplayModes(string gdiDeviceName)
    {
        var seen = new HashSet<(int W, int H, int Hz)>();
        var list = new List<DisplayModeOption>();
        var devMode = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };

        int modeNum = 0;
        while (EnumDisplaySettingsExW(gdiDeviceName, modeNum++, ref devMode, 0))
        {
            if (devMode.dmBitsPerPel < 32 || devMode.dmPelsWidth < 800 || devMode.dmPelsHeight < 600)
            {
                continue;
            }

            int w = (int)devMode.dmPelsWidth;
            int h = (int)devMode.dmPelsHeight;
            int hz = (int)devMode.dmDisplayFrequency;
            if (hz <= 0) continue;

            if (seen.Add((w, h, hz)))
            {
                list.Add(new DisplayModeOption
                {
                    Width = w,
                    Height = h,
                    RefreshRateHz = hz,
                    Numerator = (uint)hz,
                    Denominator = 1
                });
            }
        }

        return list
            .OrderByDescending(m => m.Width * m.Height)
            .ThenByDescending(m => m.RefreshRateHz)
            .ToList();
    }

    private static string NormalizeDevicePath(string path) => path.Trim().ToUpperInvariant();
}
