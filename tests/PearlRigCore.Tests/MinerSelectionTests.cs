using PearlRigCore.Models;
using PearlRigCore.Services;
using Xunit;

namespace PearlRigCore.Tests;

public sealed class MinerSelectionTests
{
    private const string Wallet = "prl1pqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq";

    [Theory]
    [InlineData(null, MinerKinds.OneZero)]
    [InlineData("", MinerKinds.OneZero)]
    [InlineData("unknown", MinerKinds.OneZero)]
    [InlineData("PERYN", MinerKinds.Peryn)]
    [InlineData(" custom ", MinerKinds.Custom)]
    public void Normalize_FallsBackToOneZeroMiner(string? input, string expected) =>
        Assert.Equal(expected, MinerKinds.Normalize(input));

    [Fact]
    public void DefaultConfig_UsesOneZeroMiner_AndKeepsOriginalArguments()
    {
        var config = new RigConfig { WalletAddress = Wallet, WorkerName = "rig1" };

        Assert.True(config.IsOneZeroMiner);
        var args = MinerControlService.BuildArguments(config, "C:\\logs\\miner.log", useBackupPool: false, gpuCount: 2);
        Assert.StartsWith("-a pearl -w ", args);
        Assert.Contains("--worker \"rig1\"", args);
        Assert.Equal("onezerominer", MinerControlService.ResolveProcessName(config));
    }

    [Fact]
    public void ExternalMiner_SubstitutesTemplatePlaceholders()
    {
        var config = new RigConfig
        {
            MinerType = MinerKinds.Custom,
            ExternalMinerPath = "C:\\Miners\\MyMiner.exe",
            ExternalMinerArgs = "--pool {pool} --user {wallet}.{worker} --api {api_port}",
            WalletAddress = Wallet,
            WorkerName = "rig1",
            PrimaryPool = "stratum+tcp://st-petersburg.pool.peryn.ai:3333",
            BackupPool = "stratum+tcp://pool.peryn.ai:3333",
            ApiPort = 3001
        };

        var primary = MinerControlService.BuildArguments(config, "log.txt", useBackupPool: false, gpuCount: 2);
        var backup = MinerControlService.BuildArguments(config, "log.txt", useBackupPool: true, gpuCount: 2);

        Assert.Equal($"--pool stratum+tcp://st-petersburg.pool.peryn.ai:3333 --user {Wallet}.rig1 --api 3001", primary);
        Assert.Contains("stratum+tcp://pool.peryn.ai:3333", backup);
        Assert.Equal("MyMiner", MinerControlService.ResolveProcessName(config));
    }

    [Fact]
    public void ExternalMiner_WithEmptyTemplate_StartsWithoutArguments()
    {
        var config = new RigConfig { MinerType = MinerKinds.Peryn, ExternalMinerPath = "C:\\Peryn\\PerynMiner.exe" };

        Assert.Equal(string.Empty, MinerControlService.BuildArguments(config, "log.txt", false, 2));
    }

    [Fact]
    public void ExternalMiner_WithMissingFile_ResolvesToNull()
    {
        var config = new RigConfig { MinerType = MinerKinds.Peryn, ExternalMinerPath = "C:\\definitely\\missing\\PerynMiner.exe" };

        Assert.Null(MinerControlService.ResolveMinerPathFor(config));
    }

    [Fact]
    public void ChangingMinerSettings_RequiresMinerRestart()
    {
        var before = new RigConfig();

        Assert.True(MinerControlService.RequiresMinerRestartForSettings(before, before with { MinerType = MinerKinds.Peryn }));
        Assert.True(MinerControlService.RequiresMinerRestartForSettings(before, before with { ExternalMinerPath = "C:\\a.exe" }));
        Assert.True(MinerControlService.RequiresMinerRestartForSettings(before, before with { ExternalMinerArgs = "--x" }));
        Assert.False(MinerControlService.RequiresMinerRestartForSettings(before, before with { }));
    }

    [Fact]
    public void Migrate_NormalizesUnknownMinerType()
    {
        var migrated = RigConfig.Migrate(new RigConfig { MinerType = "что-то странное", ExternalMinerPath = "  \"C:\\a.exe\" " });

        Assert.Equal(MinerKinds.OneZero, migrated.MinerType);
        Assert.Equal("C:\\a.exe", migrated.ExternalMinerPath);
    }

    [Fact]
    public void Watchdog_DoesNotRestartExternalMiner_WhenHashrateUnknown()
    {
        var watchdog = new WatchdogService();
        var now = DateTimeOffset.UtcNow;
        var config = new RigConfig { MinerType = MinerKinds.Peryn, ZeroHashrateRestartSeconds = 30 };
        var gpus = new[] { new GpuLiveMetrics { Id = 0, Name = "NVIDIA GeForce RTX 4070 Ti", TempC = 60d } };
        var snapshot = new TelemetrySnapshot(
            now, false, "Unavailable", true, "NVML", true, "stratum+tcp://st-petersburg.pool.peryn.ai:3333",
            null, null, null, null, null, gpus);

        // Первое наблюдение и спустя время, заметно большее порога 0 TH/s.
        _ = watchdog.Evaluate(snapshot, true, true, false, false, false, config, now);
        var later = watchdog.Evaluate(snapshot, true, true, false, false, false, config, now.AddMinutes(10));

        Assert.NotEqual(WatchdogActionType.ZeroHashrateRestart, later.Action);
        Assert.NotEqual(WatchdogActionType.ZeroHashrateCountdown, later.Action);
    }

    [Fact]
    public void Peryn_FindsSetupFileNextToApplication()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "PerynMinerSetup-test.exe");
        File.WriteAllText(file, "stub");
        try
        {
            var config = new RigConfig { MinerType = MinerKinds.Peryn };

            Assert.Equal(file, MinerControlService.ResolveMinerPathFor(config), ignoreCase: true);
            Assert.Equal("PerynMinerSetup-test", MinerControlService.ResolveProcessName(config));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
