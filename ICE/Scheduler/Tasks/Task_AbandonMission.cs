using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.Game.WKS;
using ECommons.UIHelpers.AddonMasterImplementations;
using ICE.Utilities.Cosmic_Helper;
using static ICE.Localization.L10n;
using MissionRank = FFXIVClientStructs.FFXIV.Client.Game.WKS.WKSMissionModule.MissionRank;

namespace ICE.Scheduler.Tasks
{
    internal static class Task_AbandonMission
    {
        public static void Enqueue()
        {
            P.TaskManager.Enqueue(() => AbandonMission(), "Abandoning the current mission");
            P.TaskManager.Enqueue(() => Task_TurninMission.GoldCheck(), "Checking post mission state + gold state condition");
            P.TaskManager.Enqueue(() => Task_TurninMission.CommandCheck(), "Checking for post mission commands");
            if (C.DelayGrabMission)
                P.TaskManager.EnqueueDelay(C.DelayIncrease);
        }

        public static bool WasAbandoned = false;
        public static bool ForceAbandon = false;

        private const int AttemptIntervalMs = 1500;
        private const int ExpiredRecoveryLimitMs = 30000;
        private static uint trackedMissionId;
        private static int attemptCount;
        private static bool expired;
        private static long recoveryDeadline;
        private static RecoveryStep recoveryStep;

        private enum RecoveryStep
        {
            OpenOrReport,
            ReportFromPanel,
            ReportFromModule,
            AbandonFromModule,
            WaitForClear,
        }

        internal static void ResetAttempts()
        {
            trackedMissionId = 0;
            attemptCount = 0;
            expired = false;
            recoveryDeadline = 0;
            recoveryStep = RecoveryStep.OpenOrReport;
        }

        private static void TrackMission(uint missionId)
        {
            if (trackedMissionId == missionId)
                return;

            ResetAttempts();
            trackedMissionId = missionId;
        }

        internal static void MarkExpired(uint missionId)
        {
            if (missionId == 0)
                return;

            TrackMission(missionId);
            expired = true;
        }

        public static bool? AbandonMission() => AbandonMission(Environment.TickCount64);

        internal static bool? AbandonMission(long now)
        {
            string tag = "Abandon Mission";
            var missionId = CosmicHelper.CurrentLunarMission;
            TrackMission(missionId);

            if (missionId == 0)
            {
                if (!ForceAbandon)
                {
                    if (Mission_Settings.TurninState > TurninState.None)
                        P.MissionTimer.CompleteMission();
                    else
                        P.MissionTimer.AbandonMission();

                    Mission_Settings.TurninState = TurninState.None;

                    CosmicHelper.Task_UpdateRelicMissionInfo();
                }

                ForceAbandon = false;
                WasAbandoned = false;

                if (P.AutoHook.Installed)
                    P.AutoHook.DeleteAllAnonymousPresets();

                IceLogging.Info("Current mission is 0, checking to see where we need to be now", tag);
                return true;
            }
            else
            {
                Task_Craft.StopRepeatCrafting();
                Task_TurninMission.PreviousMissionId = missionId;
                if (EzThrottler.Throttle("Score Check Update"))
                    Task_TurninMission.ScoreCheck();

                var rank = Task_CheckScore.CurrentRank();
                bool hasRank = rank > MissionRank.None && rank != MissionRank.Failed;
                // The panel can disappear after a report, taking the only available timer with it.
                if (!expired && (rank == MissionRank.Failed || CosmicHandler.IsMissionTimedOut()))
                    expired = true;
                if (expired)
                {
                    if (recoveryDeadline == 0)
                        recoveryDeadline = now + ExpiredRecoveryLimitMs;
                    else if (now >= recoveryDeadline)
                        return StopExpiredRecovery(missionId, tag);
                }

                if (Player.Job == (Job)18 && Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Gathering])
                {
                    if (EzThrottler.Throttle("Stop fishing so we can turn in this mission!", 2000))
                        Task_DualClass.StopFishing();

                    return false;
                }

                // 采集/收藏品/制作笔记窗口开着时汇报或放弃都会被拒，先关掉
                if (GenericHelpers.TryGetAddonMaster<AddonMaster.Gathering>("Gathering", out var gather) && gather.IsAddonReady)
                {
                    if (EzThrottler.Throttle("[Abandon] Closing the gathering window"))
                        GenericHandlers.FireCallback("Gathering", true, -1);
                    return false;
                }
                if (GenericHelpers.TryGetAddonMaster<AddonMaster.GatheringMasterpiece>("GatheringMasterpiece", out var masterpiece) && masterpiece.IsAddonReady)
                {
                    if (EzThrottler.Throttle("[Abandon] Closing the collectable menu"))
                        GenericHandlers.FireCallback("GatheringMasterpiece", true, -1);
                    return false;
                }
                if (GenericHelpers.TryGetAddonMaster<AddonMaster.WKSRecipeNotebook>("WKSRecipeNotebook", out var recipe) && recipe.IsAddonReady)
                {
                    if (EzThrottler.Throttle("[Abandon] Closing the crafting menu"))
                        GenericHandlers.FireCallback("WKSRecipeNotebook", true, -1);
                    return false;
                }

                if (hasRank)
                {
                    Mission_Settings.TurninState = rank switch
                    {
                        MissionRank.Gold => TurninState.Gold,
                        MissionRank.Silver => TurninState.Silver,
                        MissionRank.Bronze => TurninState.Bronze,
                        _ => TurninState.Bronze,
                    };
                }

                if (expired)
                    return RecoverExpiredMission(missionId, hasRank, tag);

                if (!EzThrottler.Throttle("[Abandon] Report/Abandon attempt", AttemptIntervalMs))
                    return false;

                // 放弃多次未生效时，交替尝试汇报。
                bool report = hasRank || (attemptCount >= 4 && attemptCount % 2 == 0);
                attemptCount++;
                if (report)
                {
                    IceLogging.Debug("Reporting the mission", tag);
                    if (!TryReportFromPanel())
                        ReportMissionFromModule();
                    WasAbandoned = false;
                }
                else
                {
                    IceLogging.Debug("Abandoning the mission", tag);
                    AbandonMissionInstance();
                    WasAbandoned = true;
                }
            }

            return false;
        }

        private static bool RecoverExpiredMission(uint missionId, bool hasRank, string tag)
        {
            if (Player.IsBusy ||
                (GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>(out var dialog) && dialog.IsAddonReady) ||
                !EzThrottler.Throttle("[Abandon] Expired mission recovery", AttemptIntervalMs))
                return false;

            switch (recoveryStep)
            {
                case RecoveryStep.OpenOrReport:
                    if (!GenericHelpers.TryGetAddonMaster<AddonMaster.WKSMissionInfomation>(out var panel) || !panel.IsAddonReady)
                    {
                        recoveryStep = RecoveryStep.ReportFromPanel;
                        CosmicHelper.OpenStellarMission();
                        break;
                    }
                    goto case RecoveryStep.ReportFromPanel;

                case RecoveryStep.ReportFromPanel:
                    if (TryReportFromPanel())
                    {
                        IceLogging.Info($"Reported expired mission {missionId} from its task card. Waiting for the game to clear it.", tag);
                        WasAbandoned = false;
                        recoveryStep = RecoveryStep.ReportFromModule;
                        break;
                    }
                    goto case RecoveryStep.ReportFromModule;

                case RecoveryStep.ReportFromModule:
                    IceLogging.Info($"Trying the game mission module to report expired mission {missionId}.", tag);
                    ReportMissionFromModule();
                    WasAbandoned = false;
                    recoveryStep = RecoveryStep.AbandonFromModule;
                    break;

                case RecoveryStep.AbandonFromModule:
                    if (!hasRank)
                    {
                        IceLogging.Info($"Report did not clear expired mission {missionId}. Trying to abandon it once.", tag);
                        AbandonMissionInstance();
                        WasAbandoned = true;
                    }
                    recoveryStep = RecoveryStep.WaitForClear;
                    break;

                case RecoveryStep.WaitForClear:
                    return StopExpiredRecovery(missionId, tag);
            }

            return false;
        }

        private static bool StopExpiredRecovery(uint missionId, string tag)
        {
            IceLogging.ChatError(T("The game has not cleared the expired mission ({0}). I.C.E. has stopped. Clear the mission in game before restarting.", missionId), tag);
            SchedulerMain.DisablePlugin();
            return false;
        }

        private static unsafe void AbandonMissionInstance()
        {
            var WKSInstance = WKSManager.Instance();
            if (WKSInstance != null && WKSInstance->MissionModule != null)
                WKSInstance->MissionModule->AbandonMission();
        }

        private static unsafe bool TryReportFromPanel()
        {
            if (GenericHelpers.TryGetAddonMaster<AddonMaster.WKSMissionInfomation>(out var missionInfo) && missionInfo.IsAddonReady &&
                missionInfo.ReportResultsButton != null && missionInfo.ReportResultsButton->IsEnabled &&
                missionInfo.ReportResultsButton->AtkResNode->IsVisible())
            {
                missionInfo.Report();
                return true;
            }

            return false;
        }

        private static unsafe void ReportMissionFromModule()
        {
            var WKSInstance = WKSManager.Instance();
            if (WKSInstance != null && WKSInstance->MissionModule != null)
                WKSInstance->MissionModule->ReportMission();
        }
    }
}
