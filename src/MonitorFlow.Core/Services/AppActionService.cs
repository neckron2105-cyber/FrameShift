using System.Diagnostics;
using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class AppActionService : IAppActionService
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(3);

    public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct = default)
    {
        var enabledActions = actions.Where(a => a is not null && a.Enabled).ToList();
        if (enabledActions.Count == 0)
        {
            return Task.FromResult(new OperationResult(true, Lang.T("Sin aplicaciones habilitadas por abrir.", "No enabled apps to open.")));
        }

        var launched = new List<string>();
        var errors = new List<string>();

        foreach (var action in enabledActions)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(action.ExecutablePath))
            {
                continue;
            }

            try
            {
                string target = action.ExecutablePath.Trim();

                if (action.SkipIfAlreadyRunning && !target.Contains("://", StringComparison.Ordinal))
                {
                    string procName = Path.GetFileNameWithoutExtension(target);
                    if (!string.IsNullOrWhiteSpace(procName))
                    {
                        var existing = Process.GetProcessesByName(procName);
                        bool alreadyRunning = existing.Length > 0;
                        foreach (var p in existing) p.Dispose();
                        if (alreadyRunning) continue;
                    }
                }

                var psi = new ProcessStartInfo
                {
                    FileName = target,
                    Arguments = action.Arguments ?? string.Empty,
                    UseShellExecute = true
                };

                using var started = Process.Start(psi);
                launched.Add(target);
            }
            catch (Exception ex)
            {
                errors.Add($"{action.ExecutablePath}: {ex.Message}");
            }
        }

        if (errors.Count > 0)
        {
            return Task.FromResult(new OperationResult(false, Lang.T($"Errores al abrir apps: {string.Join("; ", errors)}", $"Errors opening apps: {string.Join("; ", errors)}")));
        }

        return Task.FromResult(new OperationResult(true,
            launched.Count > 0 ? Lang.T($"Aplicaciones iniciadas: {string.Join(", ", launched)}.", $"Apps started: {string.Join(", ", launched)}.") : Lang.T("Las aplicaciones ya estaban abiertas.", "The apps were already open.")));
    }

    public async Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct = default)
    {
        var enabledActions = actions.Where(a => a is not null && a.Enabled).ToList();
        if (enabledActions.Count == 0)
        {
            return new OperationResult(true, Lang.T("Sin aplicaciones habilitadas por cerrar.", "No enabled apps to close."));
        }

        var targets = new List<(string Name, bool Force, Process Process)>();
        var errors = new List<string>();

        try
        {
            // Ask every app to close first and only then wait, so the total delay doesn't grow with the process count
            var closing = new List<Process>();
            foreach (var action in enabledActions)
            {
                ct.ThrowIfCancellationRequested();

                string name = action.ProcessName.Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;

                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^4];
                }

                var processes = Process.GetProcessesByName(name);
                targets.AddRange(processes.Select(p => (name, action.ForceKill, p)));

                bool requested = false;
                foreach (var proc in processes)
                {
                    try
                    {
                        if (action.ForceKill)
                        {
                            proc.Kill(entireProcessTree: true);
                            requested = true;
                        }
                        else
                        {
                            requested |= proc.CloseMainWindow();
                        }
                    }
                    catch (Exception ex)
                    {
                        // Closing one process often takes its siblings down before their turn
                        if (!HasExited(proc)) errors.Add($"{name}: {ex.Message}");
                    }
                }

                // Helper processes without a window exit with the main one; if no window took the request, nothing will
                if (requested) closing.AddRange(processes);
            }

            await WaitForExitAsync(closing, ct);

            var groups = targets
                .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, Force: g.Any(t => t.Force), Alive: g.Count(t => !HasExited(t.Process))))
                .ToList();
            var closed = groups.Where(g => g.Alive == 0).Select(g => g.Name).ToList();
            var stillOpen = groups.Where(g => g.Alive > 0).ToList();

            var parts = new List<string>();
            if (closed.Count > 0)
            {
                parts.Add(Lang.T($"Procesos cerrados: {string.Join(", ", closed)}.", $"Processes closed: {string.Join(", ", closed)}."));
            }
            if (stillOpen.Count > 0)
            {
                parts.Add(Lang.T($"Siguen abiertos: {string.Join(", ", stillOpen.Select(g => $"{g.Name} ({g.Alive})"))}.", $"Still open: {string.Join(", ", stillOpen.Select(g => $"{g.Name} ({g.Alive})"))}."));
                if (stillOpen.Any(g => !g.Force)) parts.Add(Lang.T("Activa 'Forzar cierre' si deben cerrarse siempre.", "Turn on 'Force close' if they must always be closed."));
            }
            if (errors.Count > 0)
            {
                parts.Add(Lang.T($"Errores al cerrar apps: {string.Join("; ", errors.Distinct())}", $"Errors closing apps: {string.Join("; ", errors.Distinct())}"));
            }

            return new OperationResult(stillOpen.Count == 0 && errors.Count == 0,
                parts.Count > 0 ? string.Join(" ", parts) : Lang.T("No había procesos coincidentes activos.", "No matching processes were running."));
        }
        finally
        {
            foreach (var target in targets) target.Process.Dispose();
        }
    }

    private static async Task WaitForExitAsync(IReadOnlyList<Process> processes, CancellationToken ct)
    {
        if (processes.Count == 0) return;

        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitCts.CancelAfter(CloseTimeout);
        try
        {
            await Task.WhenAll(processes.Select(p => p.WaitForExitAsync(waitCts.Token)));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Timed out, or a protected process can't be waited on; the caller checks what is still running
        }
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return false; // Access denied: it exists, but belongs to an elevated or protected process
        }
    }
}
