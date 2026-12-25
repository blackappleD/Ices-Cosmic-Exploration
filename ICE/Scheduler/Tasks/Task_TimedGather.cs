using ECommons.GameHelpers;
using ICE.ConfigFiles;
using ICE.Utilities.Cosmic_Helper;
using System.Collections.Generic;

namespace ICE.Scheduler.Tasks;

internal static class Task_TimedGather
{
    private static readonly List<(uint ItemId, int Quantity)> Targets = [];
    private static uint _originMoon;
    private static string? _runId;
    private static long _deadline;
    private static bool _active;
    private static bool _shouldReturn;
    private static bool _startNeeded;

    private static GatherBuddyTimedAction? Config => Player.Available ? Char_Info.Action<GatherBuddyTimedAction>() : null;

    public static int ListIndex()
    {
        int index = Char_Info.Actions.FindIndex(a => a.Enabled && a is GatherBuddyTimedAction);
        return index < 0 ? int.MaxValue : index;
    }

    public static bool ShouldRun()
    {
        var config = Config;
        if (config == null || !Player.Available || CosmicHelper.CurrentLunarMission != 0)
            return false;
        uint territory = Svc.ClientState.TerritoryType;
        if (!CosmicMoonRegistry.ByTerritoryId.ContainsKey(territory)) return false;
        if (!P.GatherBuddy.Installed || !P.GatherBuddy.HasAutomationIpc || config.Items.Count == 0) return false;

        var candidates = config.Items.Where(i => i.ItemId != 0 && i.Quantity > 0)
            .GroupBy(i => i.ItemId).Select(g => (ItemId: g.Key, Quantity: g.Max(i => i.Quantity)))
            .Where(i => !PlayerHelper.GetItemCount(i.ItemId, out int count) || count < i.Quantity).ToList();
        if (candidates.Count == 0) return false;
        var windows = P.GatherBuddy.QueryWindows(candidates.Select(i => i.ItemId));
        if (windows == null) return false;
        var ids = windows.Items.Where(w => w.State == "active" || w.State == "upcoming" && w.StartInSeconds <= Math.Max(config.LeadSeconds, windows.Precog))
            .Select(w => w.ItemId).ToHashSet();
        var triggered = candidates.Where(i => ids.Contains(i.ItemId)).ToList();
        if (triggered.Count == 0) return false;

        Targets.Clear();
        Targets.AddRange(candidates);
        _originMoon = territory;
        IceLogging.Info($"Timed gathering window detected. Starting GBR for {triggered.Count} configured item(s).", "[Timed Gather]");
        if (EzThrottler.Throttle("TimedGather_GbrSettings", 30 * 60 * 1000))
            IceLogging.Warning("Check GatherBuddy Reborn settings: GoHomeWhenDone and GoHomeWhenIdle should be off, and TeleportToNextNode should be on.", "[Timed Gather]");
        return true;
    }

    public static void Enqueue()
    {
        _active = true;
        _runId = null;
        _shouldReturn = false;
        _startNeeded = true;
        _deadline = Environment.TickCount64 + Math.Clamp(Config?.MaxWaitMinutes ?? 25, 1, 25) * 60_000L;
        if (P.Navmesh.Installed && P.Navmesh.IsRunning()) P.Navmesh.Stop();
        P.TaskManager.EnqueueMulti(
            new(Prepare, "Timed Gather: Stop existing GBR activity"),
            new(StartGather, "Timed Gather: Start GatherBuddy Reborn"),
            new(WaitForGather, "Timed Gather: Wait for GatherBuddy Reborn"),
            new(FinishRun, "Timed Gather: Clean up GatherBuddy Reborn")
        );
    }

    private static bool Prepare()
    {
        var existing = P.GatherBuddy.GetRunStatus();
        if (P.GatherBuddy.IsAutoGatherEnabledSafe() || existing?.Active == true)
        {
            P.GatherBuddy.StopAutomationRun();
            P.GatherBuddy.SetAutoGatherEnabledSafe(false);
            return false;
        }
        return true;
    }

    private static bool StartGather()
    {
        if (!_startNeeded) return true;
        _startNeeded = false;
        var result = P.GatherBuddy.StartList("ICE Timed Gather", Targets, exclusive: true, countRetainers: false);
        if (result == null || !result.Ok)
        {
            IceLogging.Warning("GatherBuddy Reborn did not accept the timed gathering list.", "[Timed Gather]");
            _shouldReturn = true;
            return true;
        }
        _runId = result.RunId;
        if (result.State == "completed")
        {
            IceLogging.Info("GatherBuddy Reborn already has the configured quantities.", "[Timed Gather]");
            _shouldReturn = true;
        }
        else if (result.State != "running")
        {
            IceLogging.Warning($"GatherBuddy Reborn returned run state '{result.State}'.", "[Timed Gather]");
            _shouldReturn = true;
        }
        return true;
    }

    private static bool WaitForGather()
    {
        if (_shouldReturn) return true;
        if (Environment.TickCount64 > _deadline)
        {
            IceLogging.Warning("Timed gathering reached its configured maximum wait. Stopping GatherBuddy Reborn.", "[Timed Gather]");
            P.GatherBuddy.StopAutomationRun();
            P.GatherBuddy.SetAutoGatherEnabledSafe(false);
            _shouldReturn = true;
            return true;
        }
        var status = P.GatherBuddy.GetRunStatus();
        if (status == null) return false;
        if (!status.Active || _runId != null && status.RunId != _runId)
        {
            _shouldReturn = true;
            return true;
        }
        return false;
    }

    private static bool FinishRun()
    {
        if (P.GatherBuddy.IsAutoGatherEnabledSafe())
        {
            P.GatherBuddy.StopAutomationRun();
            P.GatherBuddy.SetAutoGatherEnabledSafe(false);
            return false;
        }
        _active = false;
        if (Svc.ClientState.TerritoryType == _originMoon)
        {
            SchedulerMain.State = IceState.GrabMission;
            return true;
        }
        Task_OffMoonErrands.EnqueueTimedGatherReturn(_originMoon);
        // The helper replaced the live task list. Keep this callback pending so the
        // freshly queued teleport step is not shifted off the front of that list.
        return false;
    }

    public static void Abort()
    {
        if (_active)
        {
            P.GatherBuddy.StopAutomationRun();
            P.GatherBuddy.SetAutoGatherEnabledSafe(false);
        }
        _active = false;
        Targets.Clear();
        _runId = null;
    }
}
