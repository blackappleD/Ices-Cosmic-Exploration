using ECommons.EzIpcManager;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using ICE.Utilities.Cosmic_Helper;

#nullable disable
namespace ICE.IPC
{
    /// <summary>
    /// GatherBuddy Reborn（InternalName "GatherBuddyReborn-bld"，IPC 前缀 "GatherBuddyReborn"）的自动化 IPC。
    /// 只订阅 AutomationIpc（Timed.GetWindows / AutoGather.*）与旧的自动采集开关；调用方在框架线程上调用。
    /// </summary>
    public class GatherBuddyIPC
    {
        public const string Name = "GatherBuddyReborn-bld";
        public const string InternalName = "GatherBuddyReborn";
        public const string Repo = "https://raw.githubusercontent.com/blackappleD/DalamudPlugins/main/repo.json";

        public GatherBuddyIPC() => EzIPC.Init(this, InternalName, SafeWrapper.AnyException);

        public bool Installed => Utils.HasPlugin(Name) || Utils.HasPlugin(InternalName);

        // AutomationIpc
        [EzIPC("Automation.ApiVersion")] public Func<int> ApiVersion;
        [EzIPC("Automation.IsBusy")] public Func<bool> IsBusy;
        [EzIPC("Timed.GetWindows")] public Func<string, string> TimedGetWindows;
        [EzIPC("AutoGather.GetLists")] public Func<string> AutoGatherGetLists;
        [EzIPC("AutoGather.StartList")] public Func<string, string> AutoGatherStartList;
        [EzIPC("AutoGather.GetRunStatus")] public Func<string> AutoGatherGetRunStatus;
        [EzIPC("AutoGather.Stop")] public Func<bool> AutoGatherStop;
        /// <summary>GBR 的 IPC 采集任务结束时触发（在框架线程上），参数为 GetResult 同结构的 JSON。</summary>
        public event Action<string> AutoGatherRunFinished;

        [EzIPCEvent("AutoGather.RunFinished")]
        private void OnAutoGatherRunFinished(string resultJson) => AutoGatherRunFinished?.Invoke(resultJson);

        // 旧的自动采集开关（GatherBuddyIpc）
        [EzIPC("SetAutoGatherEnabled")] public Action<bool> SetAutoGatherEnabled;
        [EzIPC("IsAutoGatherEnabled")] public Func<bool> IsAutoGatherEnabled;
        [EzIPC("IsAutoGatherWaiting")] public Func<bool> IsAutoGatherWaiting;
        [EzIPC("GetAutoGatherStatusText")] public Func<string> GetAutoGatherStatusText;

        /// <summary>是否有 AutomationIpc（旧版本 GBR 可能只有 GatherBuddyIpc 的自动采集开关）。</summary>
        public bool HasAutomationIpc
        {
            get
            {
                try { return Installed && TimedGetWindows != null && ApiVersion != null && ApiVersion() >= 1; }
                catch { return false; }
            }
        }

        /// <summary>问 GBR 这些物品的当前/下一个采集窗口；GBR 没装或调用失败返回 null。</summary>
        public TimedWindowsResult QueryWindows(IEnumerable<uint> itemIds)
        {
            var ids = itemIds.Where(id => id != 0).Distinct().ToList();
            if (ids.Count == 0 || !HasAutomationIpc)
                return null;

            try
            {
                var reply = TimedGetWindows(JsonConvert.SerializeObject(new { itemIds = ids }));
                return Parse<TimedWindowsResult>(reply);
            }
            catch (Exception ex)
            {
                IceLogging.Warning($"Timed.GetWindows failed: {ex.Message}", "[GatherBuddy]");
                return null;
            }
        }

        /// <summary>让 GBR 用临时列表采集这些物品（exclusive 会暂时关掉用户自己的列表并在结束后恢复）。</summary>
        public StartListResult StartList(string name, IEnumerable<(uint ItemId, int Quantity)> items, bool exclusive = true, bool countRetainers = false)
        {
            if (!HasAutomationIpc)
                return null;

            try
            {
                var request = new
                {
                    name,
                    items = items.Select(i => new { itemId = i.ItemId, quantity = i.Quantity }).ToList(),
                    exclusive,
                    countRetainers,
                };
                var reply = AutoGatherStartList(JsonConvert.SerializeObject(request));
                return Parse<StartListResult>(reply);
            }
            catch (Exception ex)
            {
                IceLogging.Warning($"AutoGather.StartList failed: {ex.Message}", "[GatherBuddy]");
                return null;
            }
        }

        public AutoGatherListsResult GetAutoGatherLists()
        {
            if (!HasAutomationIpc || AutoGatherGetLists == null) return null;
            try { return Parse<AutoGatherListsResult>(AutoGatherGetLists()); }
            catch (Exception ex)
            {
                IceLogging.Warning($"AutoGather.GetLists failed: {ex.Message}", "[GatherBuddy]");
                return null;
            }
        }

        public StartListResult StartLists(string name, IEnumerable<string> listKeys, bool reduceAfterEachNode, bool exclusive = true, bool countRetainers = false)
        {
            if (!HasAutomationIpc) return null;
            try
            {
                var request = new { name, listKeys = listKeys.Distinct().ToList(), exclusive, countRetainers, reduceAfterEachNode };
                return Parse<StartListResult>(AutoGatherStartList(JsonConvert.SerializeObject(request)));
            }
            catch (Exception ex)
            {
                IceLogging.Warning($"AutoGather.StartList failed: {ex.Message}", "[GatherBuddy]");
                return null;
            }
        }

        public RunStatusResult GetRunStatus()
        {
            if (!HasAutomationIpc)
                return null;

            try
            {
                return Parse<RunStatusResult>(AutoGatherGetRunStatus());
            }
            catch (Exception ex)
            {
                IceLogging.Warning($"AutoGather.GetRunStatus failed: {ex.Message}", "[GatherBuddy]");
                return null;
            }
        }

        /// <summary>停止当前的 IPC 采集任务；没有 IPC 采集任务时返回 false。</summary>
        public bool StopAutomationRun()
        {
            if (!HasAutomationIpc)
                return false;

            try { return AutoGatherStop(); }
            catch (Exception ex)
            {
                IceLogging.Warning($"AutoGather.Stop failed: {ex.Message}", "[GatherBuddy]");
                return false;
            }
        }

        public bool IsAutoGatherEnabledSafe()
        {
            try { return IsAutoGatherEnabled != null && IsAutoGatherEnabled(); }
            catch { return false; }
        }

        public bool IsAutoGatherWaitingSafe()
        {
            try { return IsAutoGatherWaiting != null && IsAutoGatherWaiting(); }
            catch { return false; }
        }

        public void SetAutoGatherEnabledSafe(bool enabled)
        {
            try { SetAutoGatherEnabled?.Invoke(enabled); }
            catch (Exception ex) { IceLogging.Warning($"SetAutoGatherEnabled failed: {ex.Message}", "[GatherBuddy]"); }
        }

        private static T Parse<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            var jo = JObject.Parse(json);
            if (jo["ok"]?.Value<bool>() == false)
            {
                var error = jo["error"]?.Value<string>() ?? "unknown error";
                IceLogging.Warning($"GBR replied with an error: {error}", "[GatherBuddy]");
                return null;
            }

            return jo.ToObject<T>();
        }

        public sealed class TimedWindowsResult
        {
            [JsonProperty("ok")] public bool Ok { get; set; }
            [JsonProperty("now")] public long Now { get; set; }
            [JsonProperty("precog")] public int Precog { get; set; }
            [JsonProperty("items")] public List<TimedWindowItem> Items { get; set; } = [];
            [JsonProperty("rejected")] public List<RejectedItem> Rejected { get; set; } = [];
        }

        public sealed class AutoGatherListsResult
        {
            [JsonProperty("ok")] public bool Ok { get; set; }
            [JsonProperty("lists")] public List<AutoGatherListInfo> Lists { get; set; } = [];
        }

        public sealed class AutoGatherListInfo
        {
            [JsonProperty("key")] public string Key { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("folderPath")] public string FolderPath { get; set; }
            [JsonProperty("enabled")] public bool Enabled { get; set; }
            [JsonProperty("items")] public List<AutoGatherListItem> Items { get; set; } = [];
        }

        public sealed class AutoGatherListItem
        {
            [JsonProperty("itemId")] public uint ItemId { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("quantity")] public uint Quantity { get; set; }
        }

        public sealed class TimedWindowItem
        {
            [JsonProperty("itemId")] public uint ItemId { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("kind")] public string Kind { get; set; }
            [JsonProperty("timed")] public bool Timed { get; set; }
            /// <summary>always | active | upcoming | never</summary>
            [JsonProperty("state")] public string State { get; set; }
            [JsonProperty("nodeType")] public string NodeType { get; set; }
            [JsonProperty("territoryId")] public uint TerritoryId { get; set; }
            [JsonProperty("territory")] public string Territory { get; set; }
            [JsonProperty("start")] public long? Start { get; set; }
            [JsonProperty("end")] public long? End { get; set; }
            [JsonProperty("startInSeconds")] public long? StartInSeconds { get; set; }
            [JsonProperty("endInSeconds")] public long? EndInSeconds { get; set; }
        }

        public sealed class RejectedItem
        {
            [JsonProperty("itemId")] public uint ItemId { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("reason")] public string Reason { get; set; }
        }

        public sealed class StartListResult
        {
            [JsonProperty("ok")] public bool Ok { get; set; }
            [JsonProperty("runId")] public string RunId { get; set; }
            /// <summary>running | completed | stopped</summary>
            [JsonProperty("state")] public string State { get; set; }
            [JsonProperty("items")] public List<StartListItem> Items { get; set; } = [];
            [JsonProperty("rejected")] public List<RejectedItem> Rejected { get; set; } = [];
        }

        public sealed class StartListItem
        {
            [JsonProperty("itemId")] public uint ItemId { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("isFish")] public bool IsFish { get; set; }
            [JsonProperty("target")] public int Target { get; set; }
            [JsonProperty("have")] public int Have { get; set; }
            [JsonProperty("remaining")] public int Remaining { get; set; }
        }

        public sealed class RunStatusResult
        {
            [JsonProperty("ok")] public bool Ok { get; set; }
            [JsonProperty("active")] public bool Active { get; set; }
            [JsonProperty("runId")] public string RunId { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("autoGatherEnabled")] public bool AutoGatherEnabled { get; set; }
            [JsonProperty("waiting")] public bool Waiting { get; set; }
            [JsonProperty("statusText")] public string StatusText { get; set; }
            [JsonProperty("items")] public List<StartListItem> Items { get; set; }
        }

        public sealed class RunResult
        {
            [JsonProperty("ok")] public bool Ok { get; set; }
            [JsonProperty("runId")] public string RunId { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            /// <summary>completed | stopped</summary>
            [JsonProperty("state")] public string State { get; set; }
            [JsonProperty("reason")] public string Reason { get; set; }
            [JsonProperty("stoppedByCaller")] public bool StoppedByCaller { get; set; }
            [JsonProperty("durationSeconds")] public double DurationSeconds { get; set; }
            [JsonProperty("items")] public List<StartListItem> Items { get; set; }
        }
    }
}
