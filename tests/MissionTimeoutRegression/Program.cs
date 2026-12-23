using System.Runtime.InteropServices;
using ECommons.GameHelpers;
using ECommons.UIHelpers.AddonMasterImplementations;
using ICE.Utilities.Cosmic_Helper;
using FFXIVClientStructs.FFXIV.Client.Game.WKS;
using MissionRank = FFXIVClientStructs.FFXIV.Client.Game.WKS.WKSMissionModule.MissionRank;

internal static unsafe class Program
{
    private static int assertions;
    private static readonly WKSManager* Manager = (WKSManager*)NativeMemory.AllocZeroed((nuint)sizeof(WKSManager));
    private static readonly WKSMissionModule* Module = (WKSMissionModule*)NativeMemory.AllocZeroed((nuint)sizeof(WKSMissionModule));

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        assertions++;
    }

    private static void Reset()
    {
        CosmicHelper.CurrentLunarMission = 0;
        Task_AbandonMission.AbandonMission();
        CosmicHelper.CurrentLunarMission = 100;
        CosmicHelper.PanelOpens = 0;
        CosmicHandler.TimedOut = false;
        Task_CheckScore.Rank = MissionRank.None;
        SchedulerMain.State = IceState.Craft;
        Mission_Settings.TurninState = TurninState.None;
        P.TaskManager = new();
        P.Navmesh = new();
        P.MissionTimer = new();
        P.AutoHook = new();
        GenericHelpers.Addons.Clear();
        GenericHandlers.Closed.Clear();
        Task_Craft.StopRequests = Task_DualClass.StopRequests = 0;
        WKSMissionModule.Reports = WKSMissionModule.Abandons = 0;
        Manager->MissionModule = Module;
        WKSManager.Pointer = Manager;
        EzThrottler.Allow = true;
        Player.Job = Job.ALC;
        Svc.Condition.Gathering = false;
    }

    private static void Main()
    {
        foreach (var text in new[] { "0:00/20:00", "00:00 / 20:00", "\uE0BB0:00/20:00", "限时 0：00／20：00", "0:00\u00A0/\u202F20:00" })
            Check(MissionTimerText.IsTimedOut(text) == true, $"Expired timer {text}");
        foreach (var text in new[] { "0:01/20:00", "20:00/20:00", "100:00/120:00" })
            Check(MissionTimerText.IsTimedOut(text) == false, $"Active timer {text}");
        foreach (var text in new[] { "", "0", "0/3000", "0:00/0:00", "0:00/20:60", "0:00/", "21:00/20:00", "1:00:00/20:00" })
            Check(MissionTimerText.IsTimedOut(text) == null, $"Unknown timer {text}");

        IceState[] activeStates = [IceState.Start, IceState.ExecutingMission, IceState.ScoreCheck, IceState.Craft, IceState.Gather, IceState.Fish, IceState.DualClass];
        foreach (var state in activeStates)
        foreach (var rank in new[] { MissionRank.None, MissionRank.Bronze, MissionRank.Silver, MissionRank.Gold, MissionRank.Failed })
        {
            Reset();
            SchedulerMain.State = state;
            CosmicHandler.TimedOut = true;
            Task_CheckScore.Rank = rank;
            P.TaskManager.Tasks.Add(() => false);
            P.Navmesh.Running = true;
            Check(MissionTimeoutHandler.TryRecover(), $"Recover {state}/{rank} while queued task waits");
            var expected = rank > MissionRank.None && rank != MissionRank.Failed ? IceState.TurninMission : IceState.AbandonMission;
            Check(SchedulerMain.State == expected, $"Destination {state}/{rank}");
            Check(P.TaskManager.Aborts == 1 && P.TaskManager.Tasks.Count == 0, "Queued work cleared");
            Check(P.Navmesh.Stops == 1, "Movement stopped");
            Check(!MissionTimeoutHandler.TryRecover() && P.TaskManager.Aborts == 1, "Ending queue remains intact on subsequent ticks");
        }
        foreach (var state in Enum.GetValues<IceState>().Except(activeStates))
        {
            Reset();
            SchedulerMain.State = state;
            CosmicHandler.TimedOut = true;
            Check(!MissionTimeoutHandler.TryRecover() && P.TaskManager.Aborts == 0, $"Preserve {state}");
        }
        Reset();
        Check(!MissionTimeoutHandler.TryRecover(), "Live mission keeps running");
        CosmicHelper.CurrentLunarMission = 0;
        CosmicHandler.TimedOut = true;
        Check(!MissionTimeoutHandler.TryRecover(), "Ignore stale timer without an active mission");
        Reset();
        Task_CheckScore.Rank = MissionRank.Failed;
        P.Navmesh.Installed = false;
        Check(MissionTimeoutHandler.TryRecover() && P.Navmesh.Stops == 0, "Failed mission exits without a timer or navmesh");

        foreach (var rank in new[] { MissionRank.None, MissionRank.Failed, MissionRank.Bronze, MissionRank.Silver, MissionRank.Gold })
        {
            Reset();
            CosmicHandler.TimedOut = true;
            Task_CheckScore.Rank = rank;
            var panel = new AddonMaster.WKSMissionInfomation();
            panel.ReportResultsButton->IsEnabled = true;
            GenericHelpers.Addons["WKSMissionInfomation"] = panel;
            Check(Task_AbandonMission.AbandonMission() == false, "Wait for game acknowledgement");
            Check(panel.Reports == 1 && WKSMissionModule.Reports == 0 && WKSMissionModule.Abandons == 0, $"Use report button after timeout {rank}");
            Check(Task_Craft.StopRequests == 1, "Stop repeat crafting before report");
            CosmicHelper.CurrentLunarMission = 0;
            Check(Task_AbandonMission.AbandonMission() == true, "Finish only after mission clears");
            Check(P.AutoHook.Deleted == 1, "Clean up fishing presets");
            Check(rank is MissionRank.None or MissionRank.Failed ? P.MissionTimer.Abandoned == 1 : P.MissionTimer.Completed == 1, "Preserve failed/successful accounting");
            NativeMemory.Free(panel.ReportResultsButton);
        }
        Reset();
        Task_AbandonMission.AbandonMission();
        Check(WKSMissionModule.Abandons == 1 && WKSMissionModule.Reports == 0, "Non-expired unranked mission can still be abandoned");
        Reset();
        for (var i = 0; i < 5; i++) Task_AbandonMission.AbandonMission();
        Check(WKSMissionModule.Abandons == 4 && WKSMissionModule.Reports == 1, "Repeated rejected abandons fall back to reporting");

        foreach (var name in new[] { "Gathering", "GatheringMasterpiece", "WKSRecipeNotebook" })
        {
            Reset();
            CosmicHandler.TimedOut = true;
            GenericHelpers.Addons[name] = name switch
            {
                "Gathering" => new AddonMaster.Gathering(),
                "GatheringMasterpiece" => new AddonMaster.GatheringMasterpiece(),
                _ => new AddonMaster.WKSRecipeNotebook(),
            };
            Task_AbandonMission.AbandonMission();
            Check(GenericHandlers.Closed.SequenceEqual([name]) && WKSMissionModule.Reports == 0, $"Close blocking window {name}");
        }
        Reset();
        CosmicHandler.TimedOut = true;
        Player.Job = Job.FSH;
        Svc.Condition.Gathering = true;
        Task_AbandonMission.AbandonMission();
        Check(Task_DualClass.StopRequests == 1 && WKSMissionModule.Reports == 0, "Stop fishing before reporting");
        Reset();
        CosmicHandler.TimedOut = true;
        Task_AbandonMission.AbandonMission();
        Check(CosmicHelper.PanelOpens == 1 && WKSMissionModule.Reports == 1, "Open missing panel and fall back to native report");
        foreach (var ready in new[] { false, true })
        {
            Reset();
            CosmicHandler.TimedOut = true;
            var panel = new AddonMaster.WKSMissionInfomation { IsAddonReady = ready };
            GenericHelpers.Addons["WKSMissionInfomation"] = panel;
            Task_AbandonMission.AbandonMission();
            Check(panel.Reports == 0 && WKSMissionModule.Reports == 1, "Unavailable or disabled report button uses native fallback");
            NativeMemory.Free(panel.ReportResultsButton);
        }
        Reset();
        CosmicHandler.TimedOut = true;
        WKSManager.Pointer = null;
        Check(Task_AbandonMission.AbandonMission() == false, "Null manager remains pending safely");
        Reset();
        CosmicHandler.TimedOut = true;
        Manager->MissionModule = null;
        Check(Task_AbandonMission.AbandonMission() == false, "Null module remains pending safely");
        Reset();
        CosmicHandler.TimedOut = true;
        EzThrottler.Allow = false;
        Task_AbandonMission.AbandonMission();
        Check(WKSMissionModule.Reports == 0 && WKSMissionModule.Abandons == 0, "Throttle prevents repeated requests");

        NativeMemory.Free(Module);
        NativeMemory.Free(Manager);
        Console.WriteLine($"Passed {assertions} regression assertions.");
    }
}
