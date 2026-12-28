using System.Diagnostics;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Xunit;

namespace MonitorFlow.Core.Tests;

/// <summary>Regresiones de la auditoría de fiabilidad: pérdida de configuración y cierre de apps.</summary>
public sealed class ReliabilityAuditTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fs-reliability-").FullName;
    private string ConfigPath => Path.Combine(_dir, "config.json");
    private string BackupPath => ConfigPath + ".bak";

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static AppConfig ConfigWithProfile(string name) => new() { Profiles = [new DisplayProfile { Name = name }] };

    private void SaveConfigAndBackup()
    {
        var store = new ConfigStore(ConfigPath);
        store.Save(ConfigWithProfile("Trabajo"));
        store.Save(ConfigWithProfile("Trabajo"));
        Assert.Contains("Trabajo", File.ReadAllText(BackupPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"profiles\": [")]
    public void DamagedConfig_IsRestoredFromBackup_AndProfilesSurviveLaterSaves(string damaged)
    {
        SaveConfigAndBackup();
        File.WriteAllText(ConfigPath, damaged);

        var store = new ConfigStore(ConfigPath);
        var config = store.Load();

        Assert.True(store.LastLoadRecoveredFromBackup);
        Assert.False(store.LastLoadFailed); // Repaired on disk, so automatic saves are safe again
        Assert.Equal("Trabajo", Assert.Single(config.Profiles).Name);
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "config.json.corrupt-*.bak"))));

        store.Save(config);
        store.Save(config);
        Assert.Contains("Trabajo", File.ReadAllText(ConfigPath));
        Assert.Contains("Trabajo", File.ReadAllText(BackupPath));

        var nextStart = new ConfigStore(ConfigPath);
        Assert.Single(nextStart.Load().Profiles);
        Assert.False(nextStart.LastLoadRecoveredFromBackup);
    }

    [Fact]
    public void DamagedConfigAndBackup_StartsEmptyWithoutOverwritingTheBackup()
    {
        const string damagedBackup = "{ \"profiles\": [ { \"name\": \"Trabajo\"";
        File.WriteAllText(ConfigPath, "");
        File.WriteAllText(BackupPath, damagedBackup);

        var store = new ConfigStore(ConfigPath);
        var config = store.Load();
        Assert.True(store.LastLoadFailed);
        Assert.False(store.LastLoadRecoveredFromBackup);
        Assert.Empty(config.Profiles);

        store.Save(config);
        store.Save(config);
        Assert.Equal(damagedBackup, File.ReadAllText(BackupPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfigLockedDuringLoad_KeepsACopyOfTheOriginalBeforeSavingOverIt(bool hasBackup)
    {
        if (hasBackup) new ConfigStore(BackupPath).Save(ConfigWithProfile("Anterior"));
        new ConfigStore(ConfigPath).Save(ConfigWithProfile("Reciente"));

        var store = new ConfigStore(ConfigPath);
        AppConfig config;
        using (new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            config = store.Load();
        }

        Assert.True(store.LastLoadFailed); // The locked file may be newer than the backup: no automatic saves
        Assert.Equal(hasBackup, store.LastLoadRecoveredFromBackup);
        Assert.Equal(hasBackup ? 1 : 0, config.Profiles.Count);
        Assert.Contains("Reciente", File.ReadAllText(ConfigPath));

        store.Save(config);
        Assert.Contains("Reciente", File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "config.json.corrupt-*.bak"))));
    }

    [Theory]
    [InlineData(@"C:\Users\José\Programs\FrameShift\FrameShift.exe", true)]
    [InlineData(@"""c:\users\josé\programs\frameshift\FRAMESHIFT.EXE"" --minimized", true)]
    [InlineData(@"C:\Users\José\Programs\FrameShift\FrameShift.exe --minimized", true)]
    [InlineData(@"D:\Portable\FrameShift\app\FrameShift.exe", false)]
    [InlineData(@"C:\Users\José\Programs\FrameShift\FrameShift.exe.old", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void UninstallRemovesOnlyTheStartupEntryOfItsOwnCopy(string? command, bool expected) =>
        Assert.Equal(expected, StartupService.Starts(command, @"C:\Users\José\Programs\FrameShift\FrameShift.exe"));

    [Fact]
    public void ConfigLockedForAnInstant_LoadsNormally()
    {
        new ConfigStore(ConfigPath).Save(ConfigWithProfile("Trabajo"));
        var store = new ConfigStore(ConfigPath);

        var locked = new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None);
        // Its own thread: with few cores, the other tests can keep the thread pool busy for longer than the retries last
        var release = new Thread(() =>
        {
            Thread.Sleep(150);
            locked.Dispose();
        });
        release.Start();
        var config = store.Load();
        release.Join();

        Assert.False(store.LastLoadFailed);
        Assert.False(store.LastLoadRecoveredFromBackup);
        Assert.Single(config.Profiles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloseApps_ReportsWhatReallyHappened_WithoutWaitingPerProcess(bool forceKill)
    {
        // A renamed ping.exe: three console processes with no window that could accept a polite close request
        string name = $"fsdummy{Guid.NewGuid():N}";
        string exe = Path.Combine(_dir, name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        var processes = Enumerable.Range(0, 3)
            .Select(_ => Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!)
            .ToList();
        try
        {
            var elapsed = Stopwatch.StartNew();
            var result = await new AppActionService().ExecuteCloseActionsAsync(
                [new AppCloseAction { ProcessName = name + ".exe", ForceKill = forceKill }]);
            elapsed.Stop();

            Assert.Equal(forceKill, result.Success);
            Assert.All(processes, p => Assert.Equal(forceKill, p.HasExited));
            Assert.Contains(forceKill ? $"Procesos cerrados: {name}." : $"Siguen abiertos: {name} (3).", result.Message);
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5), $"Tardó {elapsed.Elapsed.TotalSeconds:F1} s");
        }
        finally
        {
            foreach (var p in processes)
            {
                try { p.Kill(); p.WaitForExit(); } catch { }
                p.Dispose();
            }
        }
    }
}
