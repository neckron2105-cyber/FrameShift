using System.Diagnostics;
using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class AppActionService : IAppActionService
{
    public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct = default)
    {
        var enabledActions = actions.Where(a => a is not null && a.Enabled).ToList();
        if (enabledActions.Count == 0)
        {
            return Task.FromResult(new OperationResult(true, "Sin aplicaciones habilitadas por abrir."));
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
            return Task.FromResult(new OperationResult(false, $"Errores al abrir apps: {string.Join("; ", errors)}"));
        }

        return Task.FromResult(new OperationResult(true,
            launched.Count > 0 ? $"Aplicaciones iniciadas: {string.Join(", ", launched)}." : "Las aplicaciones ya estaban abiertas."));
    }

    public async Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct = default)
    {
        var enabledActions = actions.Where(a => a is not null && a.Enabled).ToList();
        if (enabledActions.Count == 0)
        {
            return new OperationResult(true, "Sin aplicaciones habilitadas por cerrar.");
        }

        var closed = new List<string>();
        var errors = new List<string>();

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
            if (processes.Length == 0) continue;

            foreach (var proc in processes)
            {
                try
                {
                    if (!action.ForceKill)
                    {
                        proc.CloseMainWindow();
                        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        waitCts.CancelAfter(TimeSpan.FromSeconds(2));
                        try
                        {
                            await proc.WaitForExitAsync(waitCts.Token);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            // Window didn't close gracefully within 2s
                        }
                    }

                    if (!proc.HasExited && action.ForceKill)
                    {
                        proc.Kill(entireProcessTree: true);
                    }

                    closed.Add(name);
                }
                catch (Exception ex)
                {
                    errors.Add($"{name}: {ex.Message}");
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        if (errors.Count > 0)
        {
            return new OperationResult(false, $"Errores al cerrar apps: {string.Join("; ", errors)}");
        }

        return new OperationResult(true,
            closed.Count > 0 ? $"Procesos cerrados: {string.Join(", ", closed.Distinct())}." : "No había procesos coincidentes activos.");
    }
}
