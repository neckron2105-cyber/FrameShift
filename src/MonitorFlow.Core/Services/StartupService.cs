using System.Diagnostics;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace MonitorFlow.Core.Services;

/// <summary>
/// Configura el inicio automático instantáneo con Windows usando una Tarea Programada
/// por usuario (LogonTrigger sin retraso de inicio de 15-30s y con reinicio automático si falla),
/// evitando además bloqueos de OneDrive copiando un espejo local en %LocalAppData%\FrameShift\App.
/// </summary>
public sealed class StartupService : IStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "FrameShift";
    private const string LegacyAppValueName = "MonitorFlow";
    private const string TaskName = "FrameShift";
    private const string LegacyTaskName = "MonitorFlow";

    public static string LocalFastBootDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrameShift", "App");

    public bool IsEnabled() =>
        IsScheduledTaskPresent(TaskName) ||
        IsScheduledTaskPresent(LegacyTaskName) ||
        IsRegistryRunPresent(AppValueName) ||
        IsRegistryRunPresent(LegacyAppValueName);

    public void SetEnabled(bool enabled, string executablePath)
    {
        if (!enabled)
        {
            DeleteScheduledTask(TaskName);
            DeleteScheduledTask(LegacyTaskName);
            DeleteRegistryRun(AppValueName);
            DeleteRegistryRun(LegacyAppValueName);
            return;
        }

        string targetExe = PrepareFastLocalExecutable(executablePath);

        // Clean up legacy MonitorFlow startup entries on upgrade
        DeleteScheduledTask(LegacyTaskName);
        DeleteRegistryRun(LegacyAppValueName);

        // Prefer zero-delay Task Scheduler LogonTrigger; fallback cleanly to HKCU\Run if unavailable
        if (CreateOrUpdateScheduledTask(targetExe))
        {
            DeleteRegistryRun(AppValueName);
        }
        else
        {
            SetRegistryRun(targetExe);
        }
    }

    /// <summary>
    /// Si el inicio automático está activado, migra entradas antiguas (MonitorFlow / HKCU\Run) a la tarea
    /// instantánea de inicio de sesión de FrameShift y sincroniza la copia local fuera de OneDrive.
    /// </summary>
    public void UpgradeAndSyncIfEnabled(string executablePath)
    {
        if (!IsEnabled() || string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            return;
        }

        try
        {
            bool runningFromLocalMirror = executablePath.StartsWith(LocalFastBootDir, StringComparison.OrdinalIgnoreCase);
            bool hasLegacy = IsRegistryRunPresent(AppValueName) ||
                             IsRegistryRunPresent(LegacyAppValueName) ||
                             IsScheduledTaskPresent(LegacyTaskName);
            bool hasTask = IsScheduledTaskPresent(TaskName);

            if (!runningFromLocalMirror || hasLegacy || !hasTask)
            {
                SetEnabled(true, executablePath);
            }
        }
        catch
        {
            // Non-fatal background sync
        }
    }

    /// <summary>Quita el inicio con Windows solo si abre la copia indicada: otra copia portátil puede estar usando la misma entrada.</summary>
    public void RemoveEntriesOf(string executablePath)
    {
        if (Starts(GetScheduledTaskCommand(TaskName), executablePath)) DeleteScheduledTask(TaskName);
        if (Starts(GetRegistryRun(AppValueName), executablePath)) DeleteRegistryRun(AppValueName);
    }

    /// <summary>El comando puede llevar comillas y argumentos, como los de la clave Run.</summary>
    public static bool Starts(string? command, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;

        string text = command.Trim();
        string path = text.StartsWith('"') ? text[1..].Split('"')[0] : text;
        return string.Equals(path, executablePath, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(executablePath + " ", StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetScheduledTaskCommand(string taskName)
    {
        try
        {
            // schtasks writes the path in the console code page, which breaks user names with accents
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
            service.Connect();
            return service.GetFolder("\\").GetTask(taskName).Definition.Actions[1].Path as string;
        }
        catch
        {
            return null; // No task, or the Task Scheduler is unavailable
        }
    }

    private static string PrepareFastLocalExecutable(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            return executablePath;
        }

        // If launched from OneDrive (cloud-filtered folder that stalls early at Windows logon),
        // mirror the dist folder to %LocalAppData%\MonitorFlow\App on local SSD for instant startup!
        bool isInsideOneDrive = executablePath.Contains("OneDrive", StringComparison.OrdinalIgnoreCase);
        bool alreadyInLocalMirror = executablePath.StartsWith(LocalFastBootDir, StringComparison.OrdinalIgnoreCase);

        if (!isInsideOneDrive || alreadyInLocalMirror)
        {
            return executablePath;
        }

        try
        {
            string? sourceDir = Path.GetDirectoryName(executablePath);
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                return executablePath;
            }

            MirrorDirectory(sourceDir, LocalFastBootDir);
            string mirroredExe = Path.Combine(LocalFastBootDir, Path.GetFileName(executablePath));
            return File.Exists(mirroredExe) ? mirroredExe : executablePath;
        }
        catch
        {
            return executablePath;
        }
    }

    private static void MirrorDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (string dir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(destDir, rel));
        }

        foreach (string srcFile in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, srcFile);
            string dstFile = Path.Combine(destDir, rel);

            var srcInfo = new FileInfo(srcFile);
            var dstInfo = new FileInfo(dstFile);
            if (dstInfo.Exists &&
                dstInfo.Length == srcInfo.Length &&
                Math.Abs((dstInfo.LastWriteTimeUtc - srcInfo.LastWriteTimeUtc).TotalSeconds) < 2)
            {
                continue;
            }

            try
            {
                File.Copy(srcFile, dstFile, overwrite: true);
            }
            catch
            {
                // Skip locked file if mirrored instance is currently running
            }
        }
    }

    private static bool CreateOrUpdateScheduledTask(string executablePath)
    {
        string userId = string.IsNullOrWhiteSpace(Environment.UserDomainName)
            ? Environment.UserName
            : $"{Environment.UserDomainName}\\{Environment.UserName}";
        string workDir = Path.GetDirectoryName(executablePath) ?? string.Empty;

        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>FrameShift — Gestión inteligente de pantallas, HDR, audio y controles</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{SecurityElement.Escape(userId)}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{SecurityElement.Escape(userId)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>false</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
                <RestartOnFailure>
                  <Interval>PT1M</Interval>
                  <Count>3</Count>
                </RestartOnFailure>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(executablePath)}</Command>
                  <Arguments>--minimized</Arguments>
                  <WorkingDirectory>{SecurityElement.Escape(workDir)}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;

        string tempXml = Path.Combine(Path.GetTempPath(), $"FrameShift_Task_{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tempXml, xml, Encoding.Unicode);
            return RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXml}\" /F") == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            try { if (File.Exists(tempXml)) File.Delete(tempXml); } catch { }
        }
    }

    private static bool IsScheduledTaskPresent(string taskName)
    {
        try
        {
            return RunSchtasks($"/Query /TN \"{taskName}\"") == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void DeleteScheduledTask(string taskName)
    {
        try
        {
            RunSchtasks($"/Delete /TN \"{taskName}\" /F");
        }
        catch { }
    }

    private static int RunSchtasks(string arguments)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        if (proc is null) return -1;
        proc.WaitForExit(5000);
        return proc.HasExited ? proc.ExitCode : -1;
    }

    private static bool IsRegistryRunPresent(string valueName) => !string.IsNullOrWhiteSpace(GetRegistryRun(valueName));

    private static string? GetRegistryRun(string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(valueName) as string;
        }
        catch
        {
            return null;
        }
    }

    private static void SetRegistryRun(string executablePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
        key.SetValue(AppValueName, $"\"{executablePath}\" --minimized");
    }

    private static void DeleteRegistryRun(string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(valueName, throwOnMissingValue: false);
        }
        catch { }
    }
}
