using ECommons.EzIpcManager;
using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using ICE.Utilities.Cosmic_Helper;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ICE.IPC;

public class IceCosmicExplorationIPC
{
    public IceCosmicExplorationIPC()
    {
        EzIPC.Init(this);
    }

    /// <summary>
    /// Fires whenever a mission is completed.
    /// </summary>
    [EzIPCEvent("MissionCompleted")] public Action MissionCompleted = null!;

    // Function to fire off whenever I complete the mission
    public void NotifyMissionCompleted()
    {
        if (MissionCompleted == null)
        {
            IceLogging.Error("MissionCompleted IPC event was not initialized by EzIPC.Init");
            return;
        }

        try
        {
            MissionCompleted.Invoke();
        }
        catch (Exception ex)
        {
            IceLogging.Error($"A subscriber threw on MissionCompleted: {ex.Message}");
        }
    }


    [EzIPC] public bool IsRunning()
    {
        return SchedulerMain.State != IceState.Idle;
    }
    [EzIPC] public void Enable()
    {
        SchedulerMain.EnablePlugin();
    }
    [EzIPC] public void Disable()
    {
        IceLogging.Info("We were told to stop via IPC");
        SchedulerMain.DisablePlugin();
    }
    /// <summary>
    /// Adds the following missions to your mission list
    /// </summary>
    /// <param name="missionId"></param>
    [EzIPC] public void AddMissions(HashSet<uint> missionId)
    {
        foreach (var id in missionId)
        {
            C.MissionConfig[id].Enabled = true;
        }
        C.Save();
    }

    /// <summary>
    /// Disables/Removes the missions from being selected
    /// </summary>
    /// <param name="missionIds"></param>
    [EzIPC] public void RemoveMissions(HashSet<uint> missionIds)
    {
        foreach (var id in missionIds)
        {
            C.MissionConfig[id].Enabled = false;
        }
        C.Save();
    }

    /// <summary>
    /// Toggle the following missions states
    /// </summary>
    /// <param name="missionIds"></param>
    [EzIPC] public void ToggleMissions(HashSet<uint> missionIds)
    {
        foreach (var id in missionIds)
        {
            C.MissionConfig[id].Enabled = !C.MissionConfig[id].Enabled;
        }
        C.Save();
    }
    /// <summary>
    /// Sets only the missions in the hashset to enabled, everything else will be false
    /// </summary>
    /// <param name="missionIds"></param>
    [EzIPC] public void OnlyMissions(HashSet<uint> missionIds)
    {
        foreach (var mission in C.MissionConfig.Where(x => x.Value.Enabled))
        {
            mission.Value.Enabled = false;
        }

        foreach (var id in missionIds)
        {
            if (C.MissionConfig.TryGetValue(id, out var mission))
            {
                mission.Enabled = true;
            }
        }
        C.Save();
    }

    /// <summary>
    /// Clears all missions that you have enabled
    /// </summary>
    [EzIPC] public void ClearAllMissions()
    {
        foreach (var mission in C.MissionConfig)
        {
            mission.Value.Enabled = false;
        }
        C.Save();
    }

    /// <summary>
    /// Opens the map and flags/shows a radius of where the mission's gathering point is
    /// </summary>
    /// <param name="id"></param>
    [EzIPC] public void FlagMissionArea(uint id)
    {
        var info = CosmicHelper.SheetMissionDict.FirstOrDefault(x => x.Key == id);
        if (info.Value == default) return;
        if (info.Value.MarkerId == 0) return;

        Utils.SetGatheringRing(info.Value.TerritoryId, (int)info.Value.MapPosition.X, (int)info.Value.MapPosition.Y, info.Value.Radius, info.Value.Name);
    }

    /// <summary>
    /// General way of changing settings states. 
    /// </summary>
    /// <param name="config"></param>
    /// <param name="state"></param>
    [EzIPC] public void ChangeSetting(string config, bool state)
    {
        IceLogging.Info($"Setting: {config}, state: {state}");
        switch (config)
        {
            case "OnlyGrabMission": C.OnlyGrabMission_Debug = state; break;
            case "StopAfterCurrent": Mission_Settings.StopAfterCurrent = state; break;
            case "StopOnceHitCosmoCredits": C.StopOnceHitCosmoCredits = state; break;
            case "StopOnceHitLunarCredits": C.StopOnceHitLunarCredits = state; break;
            case "XPRelicGrind": C.SelectedMode = ModeSelect.RelicMode; break;
            default: return;
        }
        C.Save();
    }

    /// <summary>
    /// Ability to change the amounts on certain things.
    /// </summary>
    /// <param name="config"></param>
    /// <param name="amount"></param>
    [EzIPC] public void ChangeSettingAmount(string config, int amount)
    {
        switch (config)
        {
            case "CosmoCreditsCap": C.CosmoCreditsCap = amount; break;
            case "LunarCreditsCap": C.LunarCreditsCap = amount; break;
            default: return;
        }
        C.Save();
    }

    /// <summary>
    /// Returns the current state(s) that ICE is currently in a string format. 
    /// </summary>
    /// <returns></returns>
    [EzIPC] public string CurrentState()
    {
        return SchedulerMain.State.ToString();
    }

    [EzIPC] public uint CurrentMission()
    {
        return CosmicHelper.CurrentLunarMission;
    }

    // Bumped when the relic-run calls below change shape.
    [EzIPC] public int ApiVersion() => 1;

    /// <summary>
    /// Runs relic mode for one class up to a tool stage, including the Researchingway turn-in with a swap to
    /// <paramref name="battleJob"/> (the tool can't be handed in while equipped). Nothing is saved: the user's
    /// agenda and settings are untouched. Call on the framework thread. Returns false (with the reason in
    /// <see cref="RelicRunStatus"/>) when the run can't start.
    /// </summary>
    [EzIPC] public bool StartRelicRun(uint job, int targetStage, uint battleJob)
    {
        var refusal = RelicRunRefusal(job, targetStage, battleJob);
        if (refusal != null)
        {
            Mission_Settings.RelicRunResult = $"Stopped: {refusal}";
            IceLogging.Info($"已拒绝 IPC 工具升级请求：{refusal}");
            return false;
        }

        Mission_Settings.RelicRun = new(job, targetStage, battleJob);
        Mission_Settings.RelicRunResult = "Running";
        IceLogging.Info($"IPC 已启动工具升级：职业 {job}，目标阶段 {targetStage}，交付时切换至职业 {battleJob}");
        SchedulerMain.EnablePlugin(relicRun: true);
        return true;
    }

    /// <summary>
    /// "Idle", "Running", "Done" (the target stage was reached) or "Stopped: reason".
    /// </summary>
    [EzIPC] public string RelicRunStatus()
    {
        CheckRelicRunEnded();
        return Mission_Settings.RelicRunResult;
    }

    /// <summary>
    /// Stops ICE only if the current run was started by <see cref="StartRelicRun"/>.
    /// </summary>
    [EzIPC] public void StopRelicRun()
    {
        if (Mission_Settings.RelicRun == null)
        {
            return;
        }

        IceLogging.Info("已通过 IPC 停止工具升级");
        SchedulerMain.DisablePlugin();
        EndRelicRun("Stopped: 调用方已停止任务");
    }

    // ICE goes idle from many places, so the end of a run is read here, from the always-running tick and the status call.
    internal static void CheckRelicRunEnded()
    {
        if (Mission_Settings.RelicRun is not { } run || SchedulerMain.State != IceState.Idle)
        {
            return;
        }

        var stage = CosmicHelper.Cosmic_ClassInfo().TryGetValue(run.Job, out var info) ? info.Stage_Current : 0;
        EndRelicRun(stage >= run.TargetStage ? "Done" : $"Stopped: ICE 在阶段 {stage} 停止（请查看 ICE 日志）");
    }

    private static void EndRelicRun(string result)
    {
        Mission_Settings.RelicRun = null;
        Mission_Settings.RelicRunResult = result;
    }

    // Everything that would otherwise make the run loop forever is refused up front.
    private static unsafe string? RelicRunRefusal(uint job, int targetStage, uint battleJob)
    {
        if (SchedulerMain.State != IceState.Idle)
            return "ICE 正在运行";
        if (job is < 8 or > 18)
            return "目标职业不是能工巧匠或大地使者";
        if (!Player.Available || (uint)Player.Job != job)
            return "请先切换至目标职业";
        if (!PlayerHelper.IsInCosmicZone())
            return "当前不在宇宙探索区域";
        if (battleJob is 0 or (>= 8 and <= 18))
            return "交付时需要切换至战斗职业以卸下工具";

        var gearsets = RaptureGearsetModule.Instance();
        var hasGearset = false;
        foreach (ref var gearset in gearsets->Entries)
        {
            if (gearsets->IsValidGearset(gearset.Id) && gearset.ClassJob == battleJob)
            {
                hasGearset = true;
                break;
            }
        }

        if (!hasGearset)
            return "未找到该战斗职业的套装";
        if (!CosmicHelper.Cosmic_ClassInfo().TryGetValue(job, out var info) || info.Stage_Current < 1 || info.CurrentExp.Count == 0)
            return "该职业尚未取得宇宙工具，或研究进度尚未加载";
        if (targetStage <= info.Stage_Current)
            return "该职业已达到目标阶段";
        if (targetStage > CosmicMoonRegistry.GetMaxRelicStage((uint)Svc.ClientState.TerritoryType))
            return "当前区域无法将工具升级至目标阶段";
        return null;
    }
}
