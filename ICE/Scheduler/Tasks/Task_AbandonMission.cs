using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.Game.WKS;
using ECommons.UIHelpers.AddonMasterImplementations;
using ICE.Utilities.Cosmic_Helper;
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

        public static bool? AbandonMission()
        {
            string tag = "Abandon Mission";

            if (CosmicHelper.CurrentLunarMission == 0)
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
                AttemptCount = 0;

                if (P.AutoHook.Installed)
                    P.AutoHook.DeleteAllAnonymousPresets();

                IceLogging.Info("Current mission is 0, checking to see where we need to be now", tag);
                return true;
            }
            else
            {
                Task_Craft.StopRepeatCrafting();
                Task_TurninMission.PreviousMissionId = CosmicHelper.CurrentLunarMission;
                if (EzThrottler.Throttle("Score Check Update"))
                    Task_TurninMission.ScoreCheck();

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

                if (!EzThrottler.Throttle("[Abandon] Report/Abandon attempt", 1500))
                    return false;

                var rank = Task_CheckScore.CurrentRank();
                bool hasRank = rank > MissionRank.None && rank != MissionRank.Failed;
                bool timedOut = rank == MissionRank.Failed || CosmicHandler.IsMissionTimedOut();

                // 计时归零后走"汇报"（无评级时结果为失败）。
                // 另外放弃连续多次没生效时，也交替尝试汇报，避免读计时出错时卡死。
                bool report = hasRank || timedOut || (AttemptCount >= 4 && AttemptCount % 2 == 0);
                AttemptCount++;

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

                if (report)
                {
                    if (hasRank)
                        IceLogging.Debug("Reporting the mission", tag);
                    else
                        IceLogging.Info($"Mission timer has run out without a rank (rank: {rank}). Reporting it as a failed mission so we can move on", tag);

                    ReportMissionInstance();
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

        private static int AttemptCount = 0;

        private static unsafe void AbandonMissionInstance()
        {
            var WKSInstance = WKSManager.Instance();
            if (WKSInstance != null && WKSInstance->MissionModule != null)
                WKSInstance->MissionModule->AbandonMission();
        }

        private static unsafe void ReportMissionInstance()
        {
            // Use the same enabled button as a manual report, including the panel's
            // timeout handling. Keep the module call for when the panel is unavailable.
            if (GenericHelpers.TryGetAddonMaster<AddonMaster.WKSMissionInfomation>(out var missionInfo) && missionInfo.IsAddonReady &&
                missionInfo.ReportResultsButton != null && missionInfo.ReportResultsButton->IsEnabled)
            {
                missionInfo.Report();
                return;
            }

            CosmicHelper.OpenStellarMission();
            var WKSInstance = WKSManager.Instance();
            if (WKSInstance != null && WKSInstance->MissionModule != null)
                WKSInstance->MissionModule->ReportMission();
        }

        private static string NormalizeWhitespace(string text)
        {
            return text.Trim()
                       .Replace('\u00A0', ' ')  // Non-breaking space to regular space
                       .Replace('\u2009', ' ')  // Thin space to regular space
                       .Replace('\u202F', ' ')  // Narrow no-break space to regular space
                       .Replace('\u3000', ' '); // Ideographic space to regular space
        }
    }
}
