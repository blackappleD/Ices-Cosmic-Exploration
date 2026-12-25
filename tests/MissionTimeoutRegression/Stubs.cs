// These fakes exercise the linked production code without loading Dalamud or a game client.
using System.Runtime.InteropServices;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game.WKS;

namespace Regression
{
    internal static class TestContext
    {
        public static readonly TestPlugin P = new();
        public static readonly TestConfig C = new();
    }

    internal sealed class TestPlugin
    {
        public TestTaskManager TaskManager = new();
        public TestNavmesh Navmesh = new();
        public TestTimer MissionTimer = new();
        public TestAutoHook AutoHook = new();
    }
    internal sealed class TestTaskManager
    {
        public List<Func<bool?>> Tasks = new();
        public int Aborts;
        public void Abort() { Tasks.Clear(); Aborts++; }
        public void Enqueue(Func<bool?> task, string name) => Tasks.Add(task);
        public void EnqueueDelay(int delay) => Tasks.Add(() => true);
    }
    internal sealed class TestNavmesh
    {
        public bool Installed = true;
        public bool Running;
        public int Stops;
        public bool IsRunning() => Running;
        public void Stop() { Running = false; Stops++; }
    }
    internal sealed class TestTimer
    {
        public int Completed, Abandoned;
        public void CompleteMission() => Completed++;
        public void AbandonMission() => Abandoned++;
    }
    internal sealed class TestAutoHook
    {
        public bool Installed = true;
        public int Deleted;
        public void DeleteAllAnonymousPresets() => Deleted++;
    }
    internal sealed class TestConfig
    {
        public bool DelayGrabMission { get; set; }
        public int DelayIncrease { get; set; }
    }
    internal enum TurninState { None, Bronze, Silver, Gold }
    internal static class Mission_Settings { public static TurninState TurninState; }
    internal static class IceLogging
    {
        public static readonly List<string> Errors = new();
        public static void Info(string message, string tag) { }
        public static void Debug(string message, string tag) { }
        public static void ChatError(string message, string tag) => Errors.Add(message);
    }
    internal static class EzThrottler
    {
        public static bool Allow = true;
        public static bool Throttle(string key, int interval = 0) => Allow;
    }
    internal static class Svc { public static TestCondition Condition = new(); }
    internal sealed class TestCondition
    {
        public bool Gathering;
        public bool this[Dalamud.Game.ClientState.Conditions.ConditionFlag flag] => Gathering;
    }
    internal static class GenericHelpers
    {
        public static readonly Dictionary<string, TestAddon> Addons = new();
        public static bool TryGetAddonMaster<T>(out T addon) where T : TestAddon => TryGetAddonMaster(typeof(T).Name, out addon);
        public static bool TryGetAddonMaster<T>(string name, out T addon) where T : TestAddon
        {
            addon = Addons.TryGetValue(name, out var value) ? value as T ?? null! : null!;
            return addon != null;
        }
    }
    public class TestAddon { public bool IsAddonReady = true; }
    public unsafe struct TestButton
    {
        public bool IsEnabled;
        public TestNode Node;
        public TestNode* AtkResNode => (TestNode*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref Node);
    }
    public struct TestNode
    {
        public bool Visible;
        public bool IsVisible() => Visible;
    }
}
namespace Dalamud.Game.ClientState.Conditions { public enum ConditionFlag { Gathering } }
namespace ECommons.GameHelpers
{
    public enum Job { ALC = 14, FSH = 18 }
    public static class Player
    {
        public static Job Job = Job.ALC;
        public static bool IsBusy;
    }
}
namespace ECommons.UIHelpers.AddonMasterImplementations
{
    public class AddonMaster
    {
        public class Gathering : TestAddon { }
        public class GatheringMasterpiece : TestAddon { }
        public class WKSRecipeNotebook : TestAddon { }
        public class SelectYesno : TestAddon { }
        public unsafe class WKSMissionInfomation : TestAddon, IDisposable
        {
            public TestButton* ReportResultsButton = (TestButton*)NativeMemory.AllocZeroed((nuint)sizeof(TestButton));
            public int Reports;
            public WKSMissionInfomation() => ReportResultsButton->Node.Visible = true;
            public void Report() => Reports++;
            public void Dispose() => NativeMemory.Free(ReportResultsButton);
        }
    }
}
namespace FFXIVClientStructs.FFXIV.Client.Game.WKS
{
    public unsafe struct WKSManager
    {
        public WKSMissionModule* MissionModule;
        public static WKSManager* Pointer;
        public static WKSManager* Instance() => Pointer;
    }
    public struct WKSMissionModule
    {
        public enum MissionRank { None = 0, Bronze = 1, Silver = 2, Gold = 3, Failed = 5 }
        public static int Reports, Abandons;
        public void ReportMission() => Reports++;
        public void AbandonMission() => Abandons++;
    }
}
namespace ICE.Utilities.Cosmic_Helper
{
    internal static class CosmicHelper
    {
        public static uint CurrentLunarMission;
        public static int PanelOpens;
        public static void Task_UpdateRelicMissionInfo() { }
        public static void OpenStellarMission() => PanelOpens++;
    }
}
namespace ICE.Utilities
{
    internal static class CosmicHandler
    {
        public static bool TimedOut;
        public static bool IsMissionTimedOut() => TimedOut;
    }
}
namespace ICE.Localization
{
    internal static class L10n { public static string T(string message, params object[] args) => string.Format(message, args); }
}
namespace ICE.Scheduler
{
    internal static class SchedulerMain
    {
        public static IceState State;
        public static bool DisablePlugin()
        {
            State = IceState.Idle;
            P.TaskManager.Abort();
            return true;
        }
    }
}
namespace ICE.Scheduler.Handlers
{
    internal static class GenericHandlers
    {
        public static List<string> Closed = new();
        public static void FireCallback(string name, bool visible, int callback) => Closed.Add(name);
    }
}
namespace ICE.Scheduler.Tasks
{
    internal static class Task_CheckScore
    {
        public static WKSMissionModule.MissionRank Rank;
        public static WKSMissionModule.MissionRank CurrentRank() => Rank;
    }
    internal static class Task_Craft
    {
        public static int StopRequests;
        public static void StopRepeatCrafting() => StopRequests++;
    }
    internal static class Task_DualClass
    {
        public static int StopRequests;
        public static void StopFishing() => StopRequests++;
    }
    internal static class Task_TurninMission
    {
        public static uint PreviousMissionId;
        public static bool GoldCheck() => true;
        public static bool CommandCheck() => true;
        public static int ScoreCheck() => 0;
    }
}
