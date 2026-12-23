using ICE.Utilities.Cosmic_Helper;
using MissionRank = FFXIVClientStructs.FFXIV.Client.Game.WKS.WKSMissionModule.MissionRank;

namespace ICE.Scheduler.Handlers;

internal static class MissionTimeoutHandler
{
    internal static bool TryRecover()
    {
        // Run even while a queued task is waiting for crafting, fishing or navigation.
        // Leave manual mode and the mission-ending queues in control of their own work.
        if (SchedulerMain.State is not (IceState.Start or IceState.ExecutingMission or
            IceState.ScoreCheck or IceState.Craft or IceState.Gather or IceState.Fish or IceState.DualClass))
            return false;

        if (CosmicHelper.CurrentLunarMission == 0)
            return false;

        var rank = Task_CheckScore.CurrentRank();
        if (rank != MissionRank.Failed && !CosmicHandler.IsMissionTimedOut())
            return false;

        var nextState = rank > MissionRank.None && rank != MissionRank.Failed
            ? IceState.TurninMission
            : IceState.AbandonMission;

        IceLogging.Info($"Mission ended while in {SchedulerMain.State} (rank: {rank}). Clearing queued work and switching to {nextState}", "Mission timeout");
        P.TaskManager.Abort();
        if (P.Navmesh.Installed && P.Navmesh.IsRunning())
            P.Navmesh.Stop();
        SchedulerMain.State = nextState;
        return true;
    }
}
