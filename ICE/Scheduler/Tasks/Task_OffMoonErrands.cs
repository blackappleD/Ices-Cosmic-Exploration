using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.ExcelServices.Sheets;
using ECommons.GameFunctions;
using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using ICE.ConfigFiles;
using ICE.Utilities.Cosmic_Helper;
using Lumina.Excel.Sheets;
using System.Collections.Generic;
using ECommons.Automation.NeoTaskManager;
using static ECommons.UIHelpers.AddonMasterImplementations.AddonMaster;
using CabinetSheet = Lumina.Excel.Sheets.Cabinet;
using GrandCompany = ECommons.ExcelServices.GrandCompany;

namespace ICE.Scheduler.Tasks
{
    /// <summary>
    /// 接取任务前需要离开星球办的事：存入时装衣柜 / 幻化衣柜（Glamour Log）、军票上缴（AutoRetainer）。
    /// 一趟办完所有需要处理的事，顺序与角色动作列表一致：
    /// 旅馆（选定城市）→ 存衣柜，军队补给处 → 上缴；最后传送到最佳威兔洞 → 以太之光选择出发时的星球 → 交回 ICE。
    /// 任一步失败都会直接跳到返回星球，避免把角色留在城里。
    /// </summary>
    internal static unsafe class Task_OffMoonErrands
    {
        private const uint BestwayBurrowAetheryte = 175;
        private const string MoonTravelSheet = "transport/AetheryteBestwaysBurrow";
        // 兔洞里各星球的入口驾行威（ENpcResident RowId，即游戏内 BaseId）。
        // 兔洞（territory 959）内有两个驾行威 1052592 / 1052581，位于同一位置，
        // 与哪个对话都弹出包含各星球目的地的 SelectString 菜单，由 MoonOptionTexts() 选中目标星球；
        // Sinus 星球（1237）上的 1052582 是回程终点，不是兔洞里的交互对象。
        private static readonly uint[] BurrowWarpNpcIds = [1052592, 1052581];

        private const uint DresserEventId = 721347;
        private const uint ArmoireEventId = 720978;
        // 幻化衣柜需要完成任务「华丽的投影世界」后才能使用
        private const uint DresserUnlockQuest = 68553;
        private const byte MinGcRankForExpertDelivery = 6;
        // 利姆萨：军队补给处在上层甲板，以太之光在下层甲板，需要以太网到「冒险者行会前」
        private const uint LimsaAftcastleAethernet = 41;

        private const long TravelTimeoutMs = 3 * 60 * 1000;
        private const long InnTimeoutMs = 2 * 60 * 1000;
        private const long StoreTimeoutMs = 5 * 60 * 1000;
        private const long GcTimeoutMs = 10 * 60 * 1000;
        private const long GcStartTimeoutMs = 30_000;
        private const long IdleConfirmMs = 2_000;
        // AutoRetainer 在「上缴完成」与「用军票购物」两个阶段之间可能短暂空闲
        private const long GcIdleConfirmMs = 5_000;
        private const long CloseTimeoutMs = 15_000;
        private const long CleanupTimeoutMs = 20_000;

        private static readonly string[] ErrandAddons =
        [
            "GrandCompanySupplyReward", "GrandCompanySupplyList",
            "Cabinet", "MiragePrismPrismBoxCrystallize", "MiragePrismPrismBox", "MiragePrismMiragePlate",
            "SelectIconString", "SelectString", "SelectYesno", "WKSPlanetSelect",
        ];

        private static uint _originMoon;
        private static bool _doArmoire;
        private static bool _doDresser;
        private static bool _doGc;
        private static bool _returning;
        // Fail() 已清空队列并安排返回，当前步骤需立即结束
        private static bool _aborted;

        private static long _stepStartedAt;
        private static long _idleSince;
        private static bool _started;
        private static long _closeStartedAt;

        // 军票上缴后剩余格数：之后要比它更少才再次触发
        private static int _gcFreeSlotsAfterRun = -1;
        private static int _gcFreeSlotsBeforeRun = -1;
        // 接近目标时已发起过的寻路次数（目标在柜台后等走不到的位置时，走到尽头就直接尝试交互）
        private static int _approachPaths;
        // 上缴后空间没有增加（没有可交物品、AR 未开启该角色的军票上缴等），暂停到剩余格数回到阈值以上
        private static bool _gcNoProgress;
        // 本次运行中存不进去的物品（如 Glamour Log 跳过的套装中物品、棱镜不足），避免反复出行
        private static readonly HashSet<uint> _glamourSkipItems = new();

        private static HashSet<uint>? _cabinetItemIds;
        private static HashSet<uint> CabinetItemIds
            => _cabinetItemIds ??= Svc.Data.GetExcelSheet<CabinetSheet>().Select(c => c.Item.RowId).Where(id => id != 0).ToHashSet();

        private static ArmoireAction? ArmoireConfig => Player.Available ? Char_Info.Action<ArmoireAction>() : null;
        private static GlamourDresserAction? DresserConfig => Player.Available ? Char_Info.Action<GlamourDresserAction>() : null;
        private static GCTurninAction? GcConfig => Player.Available ? Char_Info.Action<GCTurninAction>() : null;
        private static bool GcUseTicket => GcConfig?.UseTicket ?? false;

        private static int FreeSlots => (int)InventoryManager.Instance()->GetEmptySlotsInBag();

        private static uint Territory => Svc.ClientState.TerritoryType;
        private static GrandCompany Gc => (GrandCompany)PlayerState.Instance()->GrandCompany;

        private static bool InTransit
            => Player.IsCasting
               || Svc.Condition[ConditionFlag.BetweenAreas]
               || Svc.Condition[ConditionFlag.BetweenAreas51]
               || !PlayerHelper.IsScreenReady();

        // 旅馆房间（2）或大国防联军军营（30），两处都有时装衣柜和幻化衣柜
        private static bool InStorageRoom
            => Svc.Data.GetExcelSheet<TerritoryType>().TryGetRow(Territory, out var row) && row.TerritoryIntendedUse.RowId is 2 or 30;

        // -------------------------------------------------------------------------
        // Trigger
        // -------------------------------------------------------------------------

        /// <summary>在角色动作列表中第一个已启用的出星球动作的位置，用于和自动雇员排先后。</summary>
        public static int ListIndex()
        {
            int index = Char_Info.Actions.FindIndex(a => a.Enabled && a is GCTurninAction or GlamourStorageAction);
            return index < 0 ? int.MaxValue : index;
        }

        /// <summary>
        /// 在接取任务前调用：没有进行中的任务、人在星球上，且至少有一项需要处理。
        /// </summary>
        public static bool ShouldRun()
        {
            if (!Player.Available || CosmicHelper.CurrentLunarMission != 0)
                return false;
            if (!CosmicMoonRegistry.ByTerritoryId.ContainsKey(Territory))
                return false;
            if (Gc == GrandCompany.Unemployed)
                return false;

            bool armoire = NeedsArmoire();
            bool dresser = NeedsDresser();
            bool gc = NeedsGcTurnin();
            if (!armoire && !dresser && !gc)
                return false;

            IceLogging.Info($"Leaving the moon before grabbing a mission | Armoire: {armoire} | Glamour Dresser: {dresser} | GC Turn-in: {gc}", "[Off-Moon Errands: Check]");
            return true;
        }

        private static bool NeedsArmoire()
        {
            var config = ArmoireConfig;
            if (config == null || !GlamourLogReady("AutoArmoire") || FreeSlots > config.SlotsLeft)
                return false;
            return ArmoireCandidates().Any() && CanReachCity(InnCity(config.Inn));
        }

        private static bool NeedsDresser()
        {
            var config = DresserConfig;
            if (config == null || !GlamourLogReady("AutoGlamourDresser") || FreeSlots > config.SlotsLeft)
                return false;
            if (!QuestManager.IsQuestComplete(DresserUnlockQuest))
            {
                if (EzThrottler.Throttle("Errands_DresserLocked", 10 * 60 * 1000))
                    IceLogging.Warning("Auto Glamour Dresser is enabled but the glamour dresser is not unlocked on this character", "[Off-Moon Errands: Check]");
                return false;
            }
            return DresserCandidates().Any() && CanReachCity(InnCity(config.Inn));
        }

        private static bool NeedsGcTurnin()
        {
            var config = GcConfig;
            if (config == null)
                return false;
            if (!P.AutoRetainer.Installed)
            {
                if (EzThrottler.Throttle("Errands_ARNotInstalled", 60_000))
                    IceLogging.Warning("GC Turn-in is enabled but AutoRetainer is not installed", "[Off-Moon Errands: Check]");
                return false;
            }
            if (PlayerState.Instance()->GetGrandCompanyRank() < MinGcRankForExpertDelivery)
            {
                if (EzThrottler.Throttle("Errands_GcRank", 10 * 60 * 1000))
                    IceLogging.Warning("GC Turn-in requires Grand Company rank 6 or higher (Expert Delivery)", "[Off-Moon Errands: Check]");
                return false;
            }

            int free = FreeSlots;
            if (free > config.SlotsLeft)
            {
                _gcFreeSlotsAfterRun = -1;
                _gcNoProgress = false;
                return false;
            }
            if (_gcNoProgress)
                return false;
            if (_gcFreeSlotsAfterRun >= 0 && free >= _gcFreeSlotsAfterRun)
                return false;

            return CanReachCity(Gc);
        }

        /// <summary>
        /// 利姆萨不用传送券时需要 Lifestream 走以太网，没有就不出发，免得白跑一趟。
        /// </summary>
        private static bool CanReachCity(GrandCompany city)
        {
            if (city != GrandCompany.Maelstrom || P.Lifestream.Installed)
                return true;
            if (CanUseTicket(city))
                return true;

            if (EzThrottler.Throttle("Errands_NoLifestream", 10 * 60 * 1000))
                IceLogging.Warning("Limsa Lominsa needs Lifestream (aethernet to the Upper Decks) or a Maelstrom aetheryte ticket with \"Use GC Aetheryte Ticket\" enabled", "[Off-Moon Errands: Check]");
            return false;
        }

        private static bool GlamourLogReady(string throttleKey)
        {
            if (P.GlamourLog.Installed)
                return true;
            if (EzThrottler.Throttle($"Errands_{throttleKey}_NotInstalled", 60_000))
                IceLogging.Warning("Glamour storage is enabled but Glamour Log is not installed", "[Off-Moon Errands: Check]");
            return false;
        }

        private static List<uint> BagItemIds()
        {
            var ids = new List<uint>();
            var inventory = InventoryManager.Instance();
            foreach (var type in new[] { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4 })
            {
                var container = inventory->GetInventoryContainer(type);
                if (container == null)
                    continue;
                for (int i = 0; i < container->Size; i++)
                {
                    var slot = container->GetInventorySlot(i);
                    if (slot != null && slot->ItemId != 0)
                        ids.Add(slot->ItemId);
                }
            }
            return ids;
        }

        private static List<uint> ArmoireCandidates()
            => BagItemIds().Distinct()
                .Where(id => CabinetItemIds.Contains(id) && !_glamourSkipItems.Contains(id) && !P.GlamourLog.IsItemInArmoire(id))
                .ToList();

        private static List<uint> DresserCandidates()
        {
            var setLookup = Svc.Data.GetExcelSheet<MirageStoreSetItemLookup>();
            return BagItemIds().Distinct()
                .Where(id => setLookup.HasRow(id) && !_glamourSkipItems.Contains(id) && !P.GlamourLog.IsItemOwned(id))
                .ToList();
        }

        // -------------------------------------------------------------------------
        // Queue
        // -------------------------------------------------------------------------

        public static void Enqueue()
        {
            _originMoon = Territory;
            _doArmoire = NeedsArmoire();
            _doDresser = NeedsDresser();
            _doGc = NeedsGcTurnin();
            _gcFreeSlotsBeforeRun = FreeSlots;
            _returning = false;
            _aborted = false;
            ResetStep();

            if (!CosmicMoonRegistry.ByTerritoryId.ContainsKey(_originMoon) || (!_doArmoire && !_doDresser && !_doGc))
            {
                SchedulerMain.State = IceState.GrabMission;
                return;
            }

            if (P.Navmesh.Installed && P.Navmesh.IsRunning())
                P.Navmesh.Stop();

            // 按角色动作列表的顺序安排；同类动作只处理第一个已启用的
            var steps = new List<TaskManagerTask>();
            bool gc = _doGc, armoire = _doArmoire, dresser = _doDresser;
            foreach (var action in Char_Info.Actions.Where(a => a.Enabled))
            {
                if (action is GCTurninAction && gc)
                {
                    gc = false;
                    steps.Add(new(Timed(LeaveInnForGc, InnTimeoutMs, "Leave the inn room"), "Errands: Leaving the inn room"));
                    steps.Add(new(Timed(() => TravelToCity(Gc, innCounts: false), TravelTimeoutMs, "Travel to the Grand Company city"), "Errands: Travel to the Grand Company city"));
                    steps.Add(new(Timed(MoveToGcSupply, TravelTimeoutMs, "Move to the Grand Company supply officer"), "Errands: Moving to the GC supply officer"));
                    steps.Add(new(Timed(RunGcTurnin, GcTimeoutMs + GcStartTimeoutMs, "GC turn-in"), "Errands: AutoRetainer GC turn-in"));
                }
                else if (action is ArmoireAction armoireAction && armoire)
                {
                    armoire = false;
                    AddRoomSteps(steps, armoireAction.Inn);
                    steps.Add(new(Timed(StoreArmoire, StoreTimeoutMs, "Store items in the armoire"), "Errands: Storing items in the armoire"));
                }
                else if (action is GlamourDresserAction dresserAction && dresser)
                {
                    dresser = false;
                    AddRoomSteps(steps, dresserAction.Inn);
                    steps.Add(new(Timed(StoreDresser, StoreTimeoutMs, "Store items in the glamour dresser"), "Errands: Storing items in the glamour dresser"));
                }
            }

            // 同时写进 dalamud.log：ICE 自己的日志只在内存里，出问题后无从查证去了哪座城
            var ps = PlayerState.Instance();
            var hotbar = RaptureHotbarModule.Instance();
            string plan = $"Trip plan | GC: {Gc} ({(byte)Gc}) | StartTown: {ps->StartTown} | Hotbar GC: {(hotbar != null ? hotbar->GrandCompanyId : 0)}"
                          + $" | GC rank: {ps->GetGrandCompanyRank()} | GC ranks: {string.Join("/", ps->GCRanks.ToArray())} | Squadron: {QuestManager.IsQuestComplete(SquadronUnlockQuest(Gc))} | Glamour Dresser: {(_doDresser ? $"{DresserConfig?.Inn} -> {InnCity(DresserConfig?.Inn ?? InnLocation.GrandCompany)}" : "-")}"
                          + $" | Armoire: {(_doArmoire ? $"{ArmoireConfig?.Inn} -> {InnCity(ArmoireConfig?.Inn ?? InnLocation.GrandCompany)}" : "-")} | GC Turn-in: {_doGc}";
            IceLogging.Info(plan, "[Off-Moon Errands]");
            PluginLog.Information($"[Off-Moon Errands] {plan}");

            P.TaskManager.EnqueueMulti(steps.ToArray());
            EnqueueReturn();
        }

        private static void AddRoomSteps(List<TaskManagerTask> steps, InnLocation inn)
        {
            var city = InnCity(inn);
            if (UseBarracks(inn))
            {
                steps.Add(new(Timed(() => TravelToCity(city), TravelTimeoutMs, "Travel to the Grand Company city"), "Errands: Travel to the Grand Company city"));
                steps.Add(new(Timed(() => EnterBarracks(city), InnTimeoutMs, "Enter the barracks"), "Errands: Entering the barracks"));
                return;
            }
            steps.Add(new(Timed(() => TravelToCity(city), TravelTimeoutMs, "Travel to the inn's city"), "Errands: Travel to the inn's city"));
            steps.Add(new(Timed(() => EnterInn(city), InnTimeoutMs, "Enter the inn room"), "Errands: Entering the inn room"));
        }

        /// <summary>选了军营且已解锁冒险者小队时去军营，否则退回所属大国防联军主城的旅馆。</summary>
        private static bool UseBarracks(InnLocation inn)
        {
            if (inn != InnLocation.Barracks)
                return false;
            if (QuestManager.IsQuestComplete(SquadronUnlockQuest(Gc)))
                return true;
            IceLogging.Warning("The squadron is not unlocked on this character, using the inn of your Grand Company city instead of the barracks", "[Off-Moon Errands]");
            return false;
        }

        private static void EnqueueReturn()
        {
            P.TaskManager.EnqueueMulti
                (
                    new(() => { _returning = true; ResetStep(); return true; }, "Errands: Start returning to the moon"),
                    new(CleanupBeforeReturn, "Errands: Closing windows before returning"),
                    new(() => { MarkAttempted(); return true; }, "Errands: Recording the results"),
                    new(Timed(TeleportToBestwayBurrow, TravelTimeoutMs, "Teleport to Bestway Burrow"), "Errands: Teleporting to Bestway Burrow"),
                    new(Timed(TravelToMoon, TravelTimeoutMs, "Travel back to the moon"), "Errands: Travelling back to the moon"),
                    new(Finish, "Errands: Handing control back to ICE")
                );
        }

        /// <summary>
        /// 无论成功或中途失败，都记录这次出行的结果，避免下次接任务前因同样的原因再次出行。
        /// </summary>
        private static void MarkAttempted()
        {
            string tag = "[Off-Moon Errands]";

            if (_doGc)
            {
                _gcFreeSlotsAfterRun = FreeSlots;
                _gcNoProgress = _gcFreeSlotsAfterRun <= _gcFreeSlotsBeforeRun;
                if (_gcNoProgress)
                    IceLogging.Warning($"GC turn-in freed no inventory space ({_gcFreeSlotsAfterRun} free). Paused until free slots go above the threshold again. Check that GC delivery is enabled for this character in AutoRetainer.", tag);
                else
                    IceLogging.Info($"{_gcFreeSlotsAfterRun} free inventory slot(s) after the GC turn-in", tag);
            }

            if (!P.GlamourLog.Installed)
                return;

            var left = new HashSet<uint>();
            if (_doArmoire)
                left.UnionWith(ArmoireCandidates());
            if (_doDresser)
                left.UnionWith(DresserCandidates());
            if (left.Count == 0)
                return;

            _glamourSkipItems.UnionWith(left);
            IceLogging.Warning($"{left.Count} item(s) could not be stored by Glamour Log, they will be ignored until ICE is reloaded", tag);
        }

        private static Func<bool?> Timed(Func<bool?> step, long timeoutMs, string what) => () =>
        {
            if (_stepStartedAt == 0)
                _stepStartedAt = Environment.TickCount64;

            var result = step();
            if (_aborted)
            {
                _aborted = false;
                ResetStep();
                return true;
            }
            if (result != false)
            {
                ResetStep();
                return result;
            }

            if (Environment.TickCount64 - _stepStartedAt > timeoutMs)
            {
                Fail($"{what} timed out");
                _aborted = false;
                return true;
            }

            return false;
        };

        private static void ResetStep()
        {
            _stepStartedAt = 0;
            _idleSince = 0;
            _started = false;
            _closeStartedAt = 0;
            _approachPaths = 0;
        }

        private static bool? Fail(string reason)
        {
            ResetStep();
            _aborted = true;
            StopHelpers();
            P.TaskManager.Tasks.Clear();
            if (P.Navmesh.Installed && P.Navmesh.IsRunning())
                P.Navmesh.Stop();

            if (_returning)
            {
                IceLogging.Error($"{reason}. Could not get back to the moon, stopping ICE", "[Off-Moon Errands]");
                SchedulerMain.DisablePlugin();
                return true;
            }

            IceLogging.Error($"{reason}. Skipping the remaining errands and returning to the moon", "[Off-Moon Errands]");
            EnqueueReturn();
            return true;
        }

        private static void StopHelpers()
        {
            if (P.AutoRetainer.Installed && P.AutoRetainer.IsBusy())
            {
                IceLogging.Info("Stopping AutoRetainer", "[Off-Moon Errands]");
                P.AutoRetainer.AbortAllTasks();
            }
            if (P.GlamourLog.Installed && P.GlamourLog.IsBusy())
            {
                IceLogging.Info("Stopping Glamour Log", "[Off-Moon Errands]");
                Svc.Commands.ProcessCommand("/glamourlog stop");
            }
        }

        /// <summary>
        /// 返回前停掉外部插件的自动化并关闭所有相关界面，否则一直处于 occupied 状态无法传送。
        /// </summary>
        private static bool? CleanupBeforeReturn()
        {
            if (_closeStartedAt == 0)
                _closeStartedAt = Environment.TickCount64;

            if (Environment.TickCount64 - _closeStartedAt > CleanupTimeoutMs)
            {
                IceLogging.Warning("Could not close every window, trying to return to the moon anyway", "[Off-Moon Errands: Return]");
                _closeStartedAt = 0;
                return true;
            }

            if ((P.AutoRetainer.Installed && P.AutoRetainer.IsBusy()) || (P.GlamourLog.Installed && P.GlamourLog.IsBusy()))
            {
                if (EzThrottler.Throttle("Errands_StopHelpers", 2000))
                    StopHelpers();
                return false;
            }

            if (GenericHelpers.TryGetAddonMaster<Talk>("Talk", out var talk) && talk.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_CleanupTalk", 200))
                    talk.Click();
                return false;
            }

            if (!InTransit && TryCloseOne(ErrandAddons))
                return false;

            if (InTransit || GenericHelpers.IsOccupied())
                return false;

            _closeStartedAt = 0;
            return true;
        }

        private static bool? Finish()
        {
            IceLogging.Info("Back on the moon, handing control back to ICE", "[Off-Moon Errands: Finish]");
            _returning = false;
            SchedulerMain.State = IceState.GrabMission;
            return true;
        }

        // -------------------------------------------------------------------------
        // Grand Company city / inn
        // -------------------------------------------------------------------------

        // 城市用所在大国防联军表示：Maelstrom = 利姆萨·罗敏萨，TwinAdder = 格里达尼亚，ImmortalFlames = 乌尔达哈
        private static GrandCompany InnCity(InnLocation inn) => inn switch
        {
            InnLocation.Limsa => GrandCompany.Maelstrom,
            InnLocation.Gridania => GrandCompany.TwinAdder,
            InnLocation.Uldah => GrandCompany.ImmortalFlames,
            _ => Gc,
        };

        // 军队补给处 / 旅馆老板所在的区域（利姆萨为上层甲板）
        private static uint CityTerritory(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 128u,
            GrandCompany.TwinAdder => 132u,
            _ => 130u,
        };

        private static uint CityAetheryte(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 8u,
            GrandCompany.TwinAdder => 2u,
            _ => 9u,
        };

        private static uint TicketItemId(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 21069u,
            GrandCompany.TwinAdder => 21070u,
            _ => 21071u,
        };

        // 传送券只能传到自己所属的军队总部
        private static bool CanUseTicket(GrandCompany city)
            => city == Gc && GcUseTicket && InventoryManager.Instance()->GetInventoryItemCount(TicketItemId(city)) > 0;

        private static Vector3 GcSupplyLocation => Gc switch
        {
            GrandCompany.Maelstrom => new(94.02f, 40.28f, 74.48f),
            GrandCompany.TwinAdder => new(-68.68f, -0.50f, -8.47f),
            _ => new(-142.83f, 4.10f, -106.31f),
        };

        private static uint InnTerritory(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 177u,
            GrandCompany.TwinAdder => 179u,
            _ => 178u,
        };

        // 冒险者小队解锁任务「荣光与分队同在」
        private static uint SquadronUnlockQuest(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 67926u,
            GrandCompany.TwinAdder => 67925u,
            _ => 67927u,
        };

        private static uint BarracksTerritory(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 536u,
            GrandCompany.TwinAdder => 534u,
            _ => 535u,
        };

        // 主城里军营入口的门（在军队补给处旁）
        private static uint BarracksEntranceDataId(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 2007527u,
            GrandCompany.TwinAdder => 2006962u,
            _ => 2007529u,
        };

        private static Vector3 BarracksEntranceLocation(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => new(98.02f, 41.29f, 62.82f),
            GrandCompany.TwinAdder => new(-80.22f, 0.50f, -6.99f),
            _ => new(-153.29f, 5.24f, -98.03f),
        };

        private static uint BarracksExitDoorDataId(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 2007528u,
            GrandCompany.TwinAdder => 2006963u,
            _ => 2007530u,
        };

        private static uint InnExitDoorDataId(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 2001010u,
            GrandCompany.TwinAdder => 2000087u,
            _ => 2001011u,
        };

        // 旅馆老板本身的坐标（在柜台后，导航只能走到柜台前）
        private static Vector3 InnkeeperLocation(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => new(15.43f, 40.00f, 12.47f),
            GrandCompany.TwinAdder => new(23.70f, -8.07f, 100.08f),
            _ => new(28.86f, 7.00f, -80.13f),
        };

        private static uint InnkeeperDataId(GrandCompany city) => city switch
        {
            GrandCompany.Maelstrom => 1000974u,
            GrandCompany.TwinAdder => 1000102u,
            _ => 1001976u,
        };

        // 与 NPC / 物体交互的距离
        private const float InnkeeperRange = 6f;
        private const float EObjRange = 3f;
        private const float AetheryteRange = 8f;
        // 驾行威（ENpc）距离比以太之光更近才能交互
        private const float WarpNpcRange = 4f;

        /// <summary>到达该城市；innCounts 为 true 时已在该城市的旅馆房间里也算到达。</summary>
        private static bool? TravelToCity(GrandCompany city, bool innCounts = true)
        {
            string tag = "[Off-Moon Errands: Travel]";

            if (Territory == CityTerritory(city) || (innCounts && (Territory == InnTerritory(city) || Territory == BarracksTerritory(city))))
                return !InTransit;

            if (InTransit || GenericHelpers.IsOccupied() || Player.IsAnimationLocked)
                return false;

            if (CanUseTicket(city))
            {
                if (EzThrottler.Throttle("Errands_Teleport", 8000))
                {
                    IceLogging.Info("Using the Grand Company aetheryte ticket", tag);
                    AgentInventoryContext.Instance()->UseItem(TicketItemId(city));
                }
                return false;
            }

            // 利姆萨：以太之光在下层甲板，补给处和旅馆在上层甲板
            if (city == GrandCompany.Maelstrom && Territory == Svc.Data.GetExcelSheet<Aetheryte>().GetRow(CityAetheryte(city)).Territory.RowId)
            {
                if (!P.Lifestream.Installed)
                    return Fail("Lifestream is required to use the Limsa Lominsa aethernet (or enable the Grand Company aetheryte ticket)");
                if (P.Lifestream.IsBusy())
                    return false;
                if (EzThrottler.Throttle("Errands_Teleport", 8000))
                {
                    IceLogging.Info("Using the aethernet to get to the Upper Decks", tag);
                    P.Lifestream.AethernetTeleportById(LimsaAftcastleAethernet);
                }
                return false;
            }

            Teleport(CityAetheryte(city), tag);
            return false;
        }

        private static bool? EnterInn(GrandCompany city)
        {
            string tag = "[Off-Moon Errands: Inn]";

            if (Territory == InnTerritory(city))
                return !InTransit && Player.Interactable;

            if (InTransit)
                return false;

            if (Territory == BarracksTerritory(city))
            {
                if (!ExitRoom(BarracksExitDoorDataId(city), tag))
                    TravelToCity(city, innCounts: false);
                return false;
            }

            if (Territory != CityTerritory(city))
            {
                TravelToCity(city);
                return false;
            }

            if (GenericHelpers.TryGetAddonMaster<SelectYesno>("SelectYesno", out var yesno) && yesno.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_InnYesno", 500))
                    yesno.Yes();
                return false;
            }
            if (GenericHelpers.TryGetAddonMaster<SelectString>("SelectString", out var select) && select.IsAddonReady)
            {
                if (select.Entries.Length > 0 && EzThrottler.Throttle("Errands_InnSelect", 500))
                    select.Entries[0].Select();
                return false;
            }
            if (GenericHelpers.TryGetAddonMaster<Talk>("Talk", out var talk) && talk.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_InnTalk", 200))
                    talk.Click();
                return false;
            }

            Utils.TryGetObjectByDataId(InnkeeperDataId(city), out var innkeeper);
            var target = innkeeper?.Position ?? InnkeeperLocation(city);
            if (!Approach(target, InnkeeperRange) || innkeeper == null)
                return false;

            if (!GenericHelpers.IsOccupied() && EzThrottler.Throttle("Errands_InnInteract", 3000))
            {
                IceLogging.Info($"Talking to the innkeeper ({Player.DistanceTo(innkeeper.Position):F1}y away)", tag);
                PluginLog.Information($"{tag} Talking to innkeeper {InnkeeperDataId(city)} in territory {Territory} for {city}");
                Svc.Targets.Target = innkeeper;
                Utils.InteractWithObject(innkeeper);
            }
            return false;
        }

        private static bool? EnterBarracks(GrandCompany city)
        {
            string tag = "[Off-Moon Errands: Barracks]";

            if (Territory == BarracksTerritory(city))
                return !InTransit && Player.Interactable;

            if (InTransit)
                return false;

            if (Territory == InnTerritory(city))
            {
                if (!ExitRoom(InnExitDoorDataId(city), tag))
                    TravelToCity(city, innCounts: false);
                return false;
            }

            if (Territory != CityTerritory(city))
            {
                TravelToCity(city);
                return false;
            }

            if (GenericHelpers.TryGetAddonMaster<SelectYesno>("SelectYesno", out var yesno) && yesno.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_BarracksYesno", 500))
                    yesno.Yes();
                return false;
            }
            if (GenericHelpers.TryGetAddonMaster<SelectString>("SelectString", out var select) && select.IsAddonReady)
            {
                if (select.Entries.Length > 0 && EzThrottler.Throttle("Errands_BarracksSelect", 500))
                    select.Entries[0].Select();
                return false;
            }
            if (GenericHelpers.TryGetAddonMaster<Talk>("Talk", out var talk) && talk.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_BarracksTalk", 200))
                    talk.Click();
                return false;
            }

            Utils.TryGetObjectByDataId(BarracksEntranceDataId(city), out var door);
            var target = door?.Position ?? BarracksEntranceLocation(city);
            if (!Approach(target, EObjRange) || door == null)
                return false;

            if (!GenericHelpers.IsOccupied() && EzThrottler.Throttle("Errands_BarracksInteract", 3000))
            {
                IceLogging.Info("Entering the barracks", tag);
                PluginLog.Information($"{tag} Entering barracks door {BarracksEntranceDataId(city)} in territory {Territory} for {city}");
                Svc.Targets.Target = door;
                Utils.InteractWithObject(door);
            }
            return false;
        }

        /// <summary>在本国主城的旅馆或军营里时走门出去；在别处交给 TravelToCity 直接传送。</summary>
        private static bool? LeaveInnForGc()
        {
            uint exitDoor;
            if (Territory == InnTerritory(Gc))
                exitDoor = InnExitDoorDataId(Gc);
            else if (Territory == BarracksTerritory(Gc))
                exitDoor = BarracksExitDoorDataId(Gc);
            else
                return true;

            if (InTransit)
                return false;

            // 找不到门就交给 TravelToCity 传送
            return !ExitRoom(exitDoor, "[Off-Moon Errands: Inn]");
        }

        /// <summary>走到出口门交互并确认离开。返回 false 表示找不到门。</summary>
        private static bool ExitRoom(uint doorDataId, string tag)
        {
            if (GenericHelpers.TryGetAddonMaster<SelectYesno>("SelectYesno", out var yesno) && yesno.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_DoorYesno", 500))
                    yesno.Yes();
                return true;
            }

            if (!Utils.TryGetObjectByDataId(doorDataId, out var door) || door == null)
                return false;

            if (Approach(door.Position, EObjRange) && !GenericHelpers.IsOccupied() && EzThrottler.Throttle("Errands_DoorInteract", 3000))
            {
                IceLogging.Info("Leaving the room", tag);
                Svc.Targets.Target = door;
                Utils.InteractWithObject(door);
            }
            return true;
        }

        // -------------------------------------------------------------------------
        // Armoire / Glamour Dresser (Glamour Log)
        // -------------------------------------------------------------------------

        private static bool CabinetReady
            => GenericHelpers.TryGetAddonByName<AtkUnitBase>("Cabinet", out var addon) && GenericHelpers.IsAddonReady(addon)
               && UIState.Instance()->Cabinet.IsCabinetLoaded();

        private static bool DresserReady
            => GenericHelpers.TryGetAddonByName<AtkUnitBase>("MiragePrismPrismBox", out var box) && GenericHelpers.IsAddonReady(box)
               && GenericHelpers.TryGetAddonByName<AtkUnitBase>("MiragePrismPrismBoxCrystallize", out var crystallize) && GenericHelpers.IsAddonReady(crystallize)
               && MirageManager.Instance()->PrismBoxLoaded;

        private static bool? StoreArmoire()
        {
            return StoreWithGlamourLog("Armoire", ArmoireEventId, () => CabinetReady,
                ["Cabinet", "SelectString", "SelectYesno"]);
        }

        private static bool? StoreDresser()
        {
            return StoreWithGlamourLog("Glamour Dresser", DresserEventId, () => DresserReady,
                ["MiragePrismPrismBoxCrystallize", "MiragePrismPrismBox", "MiragePrismMiragePlate", "SelectString", "SelectYesno"]);
        }

        /// <summary>
        /// 走到衣柜旁打开界面 → Glamour Log EntrustAll → 等待其空闲 → 关闭界面。
        /// </summary>
        private static bool? StoreWithGlamourLog(string name, uint eventId, Func<bool> uiReady, string[] addonsToClose)
        {
            string tag = $"[Off-Moon Errands: {name}]";

            if (_closeStartedAt != 0)
                return CloseAddons(addonsToClose);

            if (_started)
            {
                if (P.GlamourLog.IsBusy())
                {
                    _idleSince = 0;
                    return false;
                }
                if (_idleSince == 0)
                    _idleSince = Environment.TickCount64;
                if (Environment.TickCount64 - _idleSince < IdleConfirmMs)
                    return false;

                IceLogging.Info($"Glamour Log finished storing into the {name}", tag);
                _closeStartedAt = Environment.TickCount64;
                return false;
            }

            if (!InStorageRoom)
                return Fail($"Not in an inn room or the barracks, can not use the {name}");

            // Glamour Log 会遍历所有可存物品（不依赖界面当前分类），没有可存的会立即结束
            if (uiReady())
            {
                if (EzThrottler.Throttle("Errands_EntrustAll", 1000))
                {
                    IceLogging.Info($"Asking Glamour Log to store everything into the {name}", tag);
                    P.GlamourLog.EntrustAll();
                    _started = true;
                    _idleSince = 0;
                }
                return false;
            }

            if (GenericHelpers.TryGetAddonMaster<SelectYesno>("SelectYesno", out var yesno) && yesno.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_GlamourYesno", 500))
                    yesno.Yes();
                return false;
            }
            // 时装衣柜交互后先弹出选项（第一项为打开时装衣柜）
            if (GenericHelpers.TryGetAddonMaster<SelectString>("SelectString", out var select) && select.IsAddonReady)
            {
                if (select.Entries.Length > 0 && EzThrottler.Throttle("Errands_GlamourSelect", 500))
                    select.Entries[0].Select();
                return false;
            }

            var target = FindByEventId(eventId);
            if (target == null)
                return Fail($"Could not find the {name} in the room");

            if (Approach(target.Position, EObjRange) && !GenericHelpers.IsOccupied() && EzThrottler.Throttle("Errands_GlamourInteract", 3000))
            {
                IceLogging.Info($"Opening the {name}", tag);
                Svc.Targets.Target = target;
                Utils.InteractWithObject(target);
            }
            return false;
        }

        private static IGameObject? FindByEventId(uint eventId)
            => Svc.Objects.OrderBy(Player.DistanceTo).FirstOrDefault(o =>
            {
                var handler = o.Struct()->EventHandler;
                return handler != null && handler->Info.EventId.Id == eventId;
            });

        /// <summary>关闭列表中第一个打开着的界面，返回是否还有界面开着。</summary>
        private static bool TryCloseOne(string[] addons)
        {
            foreach (var name in addons)
            {
                if (GenericHelpers.TryGetAddonByName<AtkUnitBase>(name, out var addon) && GenericHelpers.IsAddonReady(addon))
                {
                    if (EzThrottler.Throttle($"Errands_Close_{name}", 500))
                        GenericHandlers.FireCallback(name, true, -1);
                    return true;
                }
            }
            return false;
        }

        private static bool? CloseAddons(string[] addons)
        {
            bool anyOpen = TryCloseOne(addons);

            // 超时也继续：剩下的界面会在返回前统一再关一次
            if ((!anyOpen && !GenericHelpers.IsOccupied()) || Environment.TickCount64 - _closeStartedAt > CloseTimeoutMs)
            {
                _closeStartedAt = 0;
                return true;
            }
            return false;
        }

        // -------------------------------------------------------------------------
        // GC turn-in (AutoRetainer)
        // -------------------------------------------------------------------------

        private static bool? MoveToGcSupply()
        {
            if (Territory != CityTerritory(Gc))
            {
                TravelToCity(Gc, innCounts: false);
                return false;
            }

            if (InTransit)
                return false;

            return Approach(GcSupplyLocation, 4f);
        }

        private static bool? RunGcTurnin()
        {
            string tag = "[Off-Moon Errands: GC Turn-in]";

            if (_closeStartedAt != 0)
                return CloseAddons(["GrandCompanySupplyReward", "SelectYesno", "SelectString", "GrandCompanySupplyList"]);

            if (!_started)
            {
                IceLogging.Info("Starting AutoRetainer's GC turn-in", tag);
                P.AutoRetainer.EnqueueGCInitiation();
                _started = true;
                _idleSince = 0;
                _stepStartedAt = Environment.TickCount64;
                return false;
            }

            bool busy = P.AutoRetainer.IsBusy();
            long elapsed = Environment.TickCount64 - _stepStartedAt;

            if (busy)
            {
                // 用 _idleSince = -1 标记「已经开始工作过」
                _idleSince = -1;
                if (elapsed > GcTimeoutMs)
                {
                    IceLogging.Error("AutoRetainer GC turn-in did not finish in time, stopping it", tag);
                    P.AutoRetainer.AbortAllTasks();
                    _closeStartedAt = Environment.TickCount64;
                }
                return false;
            }

            if (_idleSince == 0)
            {
                if (elapsed > GcStartTimeoutMs)
                {
                    IceLogging.Warning("AutoRetainer did not start the GC turn-in, continuing", tag);
                    _closeStartedAt = Environment.TickCount64;
                }
                return false;
            }

            if (_idleSince < 0)
                _idleSince = Environment.TickCount64;
            else if (Environment.TickCount64 - _idleSince > GcIdleConfirmMs)
            {
                IceLogging.Info("AutoRetainer finished the GC turn-in", tag);
                _closeStartedAt = Environment.TickCount64;
            }

            return false;
        }

        // -------------------------------------------------------------------------
        // Return to the moon
        // -------------------------------------------------------------------------

        private static uint BestwayBurrowTerritory
            => Svc.Data.GetExcelSheet<Aetheryte>().GetRow(BestwayBurrowAetheryte).Territory.RowId;

        private static IGameObject? BestwayAetheryte
            => Svc.Objects.FirstOrDefault(o => o.ObjectKind == ObjectKind.Aetheryte && o.BaseId == BestwayBurrowAetheryte);

        /// <summary>
        /// 兔洞内的驾行威（ENpc）。WKSWarp 表里的 DataID 不是游戏内对象的 BaseId，
        /// 实际要用 ENpcResident RowId 匹配；两个 RowId 都在场景里时取最近的一个。
        /// </summary>
        private static IGameObject? BurrowWarpNpc
            => Svc.Objects.OrderBy(Player.DistanceTo).FirstOrDefault(o => BurrowWarpNpcIds.Contains(o.BaseId));

        private static bool? TeleportToBestwayBurrow()
        {
            if (Territory == _originMoon)
                return true;

            if (Territory == BestwayBurrowTerritory)
                return !InTransit;

            if (InTransit || GenericHelpers.IsOccupied() || Player.IsAnimationLocked)
                return false;

            Teleport(BestwayBurrowAetheryte, "[Off-Moon Errands: Return]");
            return false;
        }

        private static bool? TravelToMoon()
        {
            string tag = "[Off-Moon Errands: Return]";

            if (Territory == _originMoon)
                return !InTransit && Player.Interactable;

            if (InTransit)
                return false;

            if (Territory != BestwayBurrowTerritory)
            {
                TeleportToBestwayBurrow();
                return false;
            }

            if (GenericHelpers.TryGetAddonMaster<SelectString>("SelectString", out var select) && select.IsAddonReady)
            {
                var entries = select.Entries;

                // 非奥克塞西亚：驾行威弹出「移动到探索场景 / 对话 / 取消」时，直接选第0项
                if (_originMoon != CosmicMoonRegistry.Auxesia.TerritoryId)
                {
                    int moveIdx = Array.FindIndex(entries, e => e.Text.Trim().Contains("移动到探索场景", StringComparison.OrdinalIgnoreCase));
                    if (moveIdx >= 0)
                    {
                        if (EzThrottler.Throttle("Errands_WarpNpcMoveMenu", 1000))
                        {
                            IceLogging.Info($"SelectString (驾行威): selecting entry {moveIdx} ({entries[moveIdx].Text.Trim()}) to travel to {CosmicMoonRegistry.ByTerritoryId[_originMoon].DisplayName}", tag);
                            entries[moveIdx].Select();
                        }
                        return false;
                    }
                }

                var options = MoonOptionTexts();
                int index = Array.FindIndex(entries, e => options.Any(o => e.Text.Trim().Contains(o, StringComparison.OrdinalIgnoreCase)));
                if (index < 0)
                {
                    // 可能是别的菜单，关掉后重新交互，直到步骤超时
                    if (EzThrottler.Throttle("Errands_MoonOptionMissing", 3000))
                    {
                        IceLogging.Warning($"Could not find the travel option for {CosmicMoonRegistry.ByTerritoryId[_originMoon].DisplayName} ({string.Join(" / ", options)}) in [{string.Join(" | ", entries.Select(e => e.Text.Trim()))}], retrying", tag);
                        GenericHandlers.FireCallback("SelectString", true, -1);
                    }
                    return false;
                }

                if (EzThrottler.Throttle("Errands_MoonSelect", 1000))
                {
                    IceLogging.Info($"Travelling back to {CosmicMoonRegistry.ByTerritoryId[_originMoon].DisplayName}: {entries[index].Text.Trim()}", tag);
                    entries[index].Select();
                }
                return false;
            }
            if (GenericHelpers.TryGetAddonMaster<SelectYesno>("SelectYesno", out var yesno) && yesno.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_MoonYesno", 500))
                    yesno.Yes();
                return false;
            }
            if (GenericHelpers.TryGetAddonMaster<Talk>("Talk", out var talk) && talk.IsAddonReady)
            {
                if (EzThrottler.Throttle("Errands_MoonTalk", 200))
                    talk.Click();
                return false;
            }

            // 奥克塞西亚：兔洞大水晶（以太之光）可直接传送。
            // 其他星球：大水晶只有前往奥克塞西亚的选项，必须改走兔洞内的驾行威。
            // 交互流程：交互驾行威 → SelectString「移动到探索场景 / 对话 / 取消」
            //           → WKSPlanetSelect「选择目的地」→ FireCallback 选目标星球行。
            if (_originMoon == CosmicMoonRegistry.Auxesia.TerritoryId)
            {
                var aetheryte = BestwayAetheryte;
                if (aetheryte == null)
                    return false;

                if (Approach(aetheryte.Position, AetheryteRange) && !GenericHelpers.IsOccupied() && EzThrottler.Throttle("Errands_AetheryteInteract", 3000))
                {
                    IceLogging.Info("Interacting with the Bestway Burrow aetheryte", tag);
                    Svc.Targets.Target = aetheryte;
                    Utils.InteractWithObject(aetheryte);
                }
            }
            else
            {
                // 步骤2：WKSPlanetSelect「选择目的地」弹窗 —— 切换到目标星球后点移动
                // 界面为轮播式，默认选中奥克塞西亚（ExpeditionTabIndex=3，位于最右侧）。
                // callback: 0=确认（移动），2=向左翻，3=向右翻（待实测；翻页用 false 避免关闭界面）。
                // 确认（移动）仍用 true 触发传送。
                if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("WKSPlanetSelect", out var planetSelect) && GenericHelpers.IsAddonReady(planetSelect))
                {
                    var moon = CosmicMoonRegistry.ByTerritoryId[_originMoon];

                    // 收集所有已知星球名（英文 DisplayName + 本地化 PlaceName，兼容国服/国际服）
                    var allMoonNames = CosmicMoonRegistry.All.Select(m => m.DisplayName).ToList();
                    foreach (var m2 in CosmicMoonRegistry.All)
                    {
                        if (Svc.Data.GetExcelSheet<TerritoryType>().TryGetRow(m2.TerritoryId, out var territory2))
                        {
                            var pn = territory2.PlaceName.Value.Name.GetText().Trim();
                            if (pn.Length > 0 && !allMoonNames.Contains(pn)) allMoonNames.Add(pn);
                        }
                    }

                    // 从 AtkValues[0] 尝试读当前选中星球的索引（WKS 界面通常在此存选中项）
                    int currentAtkIndex = planetSelect->AtkValuesCount > 0 ? planetSelect->AtkValues[0].Int : -1;

                    // 遍历平铺节点表，找到内容包含已知星球名的第一个 TextNode
                    int nodeCount = planetSelect->UldManager.NodeListCount;
                    string currentName = "";
                    for (int ni = 0; ni < nodeCount; ni++)
                    {
                        var n = planetSelect->UldManager.NodeList[ni];
                        if (n == null || n->Type != NodeType.Text) continue;
                        var tn = n->GetAsAtkTextNode();
                        if (tn == null) continue;
                        var txt = tn->NodeText.ToString().Trim();
                        if (txt.Length == 0) continue;
                        if (allMoonNames.Any(mn => txt.Contains(mn, StringComparison.OrdinalIgnoreCase)))
                        {
                            currentName = txt;
                            break;
                        }
                    }

                    // 诊断日志（每10s）：打出当前 AtkValues[0..7] 和所有文本节点，帮助确认 callback 和节点结构
                    if (EzThrottler.Throttle("Errands_PlanetSelectDiag", 10000))
                    {
                        var textDump = new System.Text.StringBuilder();
                        for (int ni = 0; ni < nodeCount; ni++)
                        {
                            var n = planetSelect->UldManager.NodeList[ni];
                            if (n == null) continue;
                            if (n->Type == NodeType.Text)
                            {
                                var tn = n->GetAsAtkTextNode();
                                var txt = tn != null ? tn->NodeText.ToString().Trim() : "";
                                textDump.Append($"[{ni}:Id={n->NodeId}='{txt}'] ");
                            }
                        }
                        int atkMax = Math.Min(8, (int)planetSelect->AtkValuesCount);
                        var atkDump = string.Join(",", Enumerable.Range(0, atkMax).Select(i => $"[{i}]={planetSelect->AtkValues[i].Int}(t={planetSelect->AtkValues[i].Type})"));
                        IceLogging.Info($"WKSPlanetSelect diag: name='{currentName}' atkValues[0]={currentAtkIndex} | {atkDump} | textNodes:{textDump}", tag);
                    }

                    // 检查当前显示的是不是目标星球
                    var targetTexts = MoonOptionTexts();
                    bool onTarget = currentName.Length > 0
                                    && (targetTexts.Any(t => currentName.Contains(t, StringComparison.OrdinalIgnoreCase))
                                        || currentName.Contains(moon.DisplayName, StringComparison.OrdinalIgnoreCase));

                    if (onTarget)
                    {
                        // 当前就是目标星球，点移动（true = 确认并传送）
                        if (EzThrottler.Throttle("Errands_PlanetSelect", 1000))
                        {
                            IceLogging.Info($"WKSPlanetSelect: on target '{currentName}', clicking 移动 → {moon.DisplayName}", tag);
                            GenericHandlers.FireCallback("WKSPlanetSelect", true, 0);
                        }
                    }
                    else
                    {
                        // 根据 ExpeditionTabIndex 决定翻页方向：目标在左侧（index 更小）就向左翻（2），否则向右（3）。
                        // 读不到 currentName 时回退 AtkValues[0]；再读不到就假设当前是奥克塞西亚（tabIndex=3）。
                        int targetTabIdx = moon.ExpeditionTabIndex;
                        int currentTabIdx = currentAtkIndex >= 0 ? currentAtkIndex
                                            : (int)CosmicMoonRegistry.Auxesia.ExpeditionTabIndex;
                        int scrollCb = targetTabIdx < currentTabIdx ? 2 : 3;

                        // 翻页用 false，不关闭界面
                        if (EzThrottler.Throttle("Errands_PlanetSelectScroll", 800))
                        {
                            IceLogging.Info($"WKSPlanetSelect: name='{currentName}'(atkIdx={currentAtkIndex}) → cb={scrollCb} to find {moon.DisplayName}(tabIdx={targetTabIdx})", tag);
                            GenericHandlers.FireCallback("WKSPlanetSelect", false, scrollCb);
                        }
                    }
                    return false;
                }

                // 步骤1：走到驾行威并交互 → 触发 SelectString「移动到探索场景 / 对话 / 取消」
                // SelectString 分支在函数更上面统一处理，这里只负责到达 & 交互
                var warpNpc = BurrowWarpNpc;
                if (warpNpc == null)
                {
                    // NPC 刚传送过来时可能还没加载，先走到 NPC 预设坐标附近等候。
                    // 坐标来自 Lumina Level sheet ENpcResident 1052592 in territory 959：X=25.69 Y=-137.44 Z=-411.30。
                    var npcApproachPos = new Vector3(25.69f, -137.44f, -411.30f);
                    if (!Approach(npcApproachPos, WarpNpcRange + 2f))
                        return false;
                    if (EzThrottler.Throttle("Errands_WarpNpcMissing", 5000))
                        IceLogging.Warning($"Waiting for burrow warp NPC (驾行威) to appear for {CosmicMoonRegistry.ByTerritoryId[_originMoon].DisplayName}", tag);
                    return false;
                }

                if (Approach(warpNpc.Position, WarpNpcRange) && !GenericHelpers.IsOccupied() && EzThrottler.Throttle("Errands_WarpNpcInteract", 3000))
                {
                    IceLogging.Info($"Interacting with burrow warp NPC (驾行威, BaseId {warpNpc.BaseId}) to return to {CosmicMoonRegistry.ByTerritoryId[_originMoon].DisplayName}", tag);
                    Svc.Targets.Target = warpNpc;
                    Utils.InteractWithObject(warpNpc);
                }
            }
            return false;
        }

        /// <summary>
        /// SelectString 菜单中前往目标星球的选项候选文本。
        /// 奥克塞西亚时用于兔洞以太之光菜单（transport/AetheryteBestwaysBurrow 行 4）；
        /// 其他星球时用于兔洞驾行威的 SelectString 菜单，选项含各星球地名。
        /// 两种情况均以 TerritoryType PlaceName 兜底。
        /// </summary>
        private static List<string> MoonOptionTexts()
        {
            var texts = new List<string>();
            var moon = CosmicMoonRegistry.ByTerritoryId[_originMoon];

            try
            {
                if (Svc.Data.GetExcelSheet<QuestDialogueText>(name: MoonTravelSheet).TryGetRow((uint)moon.ExpeditionTabIndex + 1, out var row))
                {
                    var text = row.Value.GetText().Trim();
                    if (text.Length > 0)
                        texts.Add(text);
                }
            }
            catch (Exception ex)
            {
                IceLogging.Error($"Could not read {MoonTravelSheet}: {ex.Message}", "[Off-Moon Errands: Return]");
            }

            if (Svc.Data.GetExcelSheet<TerritoryType>().TryGetRow(_originMoon, out var territory))
            {
                var placeName = territory.PlaceName.Value.Name.GetText().Trim();
                if (placeName.Length > 0)
                    texts.Add(placeName);
            }

            return texts;
        }

        // -------------------------------------------------------------------------
        // Movement helpers (outside the moon, no mount / cosmoliner handling)
        // -------------------------------------------------------------------------

        private static void Teleport(uint aetheryteId, string tag)
        {
            if (!EzThrottler.Throttle("Errands_Teleport", 8000))
                return;

            IceLogging.Info($"Teleporting to aetheryte {aetheryteId}", tag);
            PluginLog.Information($"{tag} Teleporting to aetheryte {aetheryteId} from territory {Territory}");
            Telepo.Instance()->Teleport(aetheryteId, 0);
        }

        /// <summary>
        /// 走到目标附近（range 以内）。目标在柜台后、墙边等导航到不了的地方时，
        /// 导航走到尽头后只要离得不太远也返回 true，让调用方直接尝试交互。
        /// </summary>
        private static bool Approach(Vector3 position, float range)
        {
            float distance = Player.DistanceTo(position);
            bool navBusy = P.Navmesh.Installed && (P.Navmesh.PathfindInProgress() || P.Navmesh.IsRunning());

            if (distance <= range)
            {
                if (P.Navmesh.Installed && P.Navmesh.IsRunning())
                    P.Navmesh.Stop();
                return !Player.IsMoving;
            }

            if (navBusy)
                return false;

            if (_approachPaths > 0 && distance <= range + 3f && !Player.IsMoving)
                return true;

            if (!P.Navmesh.Installed || !P.Navmesh.IsReady() || InTransit || GenericHelpers.IsOccupied())
                return false;

            if (EzThrottler.Throttle("Errands_Pathfind", 2000))
            {
                P.Navmesh.PathfindAndMoveCloseTo(position, false, Math.Max(range - 1f, 1f));
                _approachPaths++;
            }

            return false;
        }

        // -------------------------------------------------------------------------
        // 独立导航入口（供 UI 右键菜单直接触发，不走完整出行流程）
        // -------------------------------------------------------------------------

        /// <summary>
        /// 直接导航到指定月球：先传送至最佳威兔洞，再通过驾行威/以太之光前往目标星球。
        /// 会清除当前 TaskManager 队列，不执行衣柜/军票等出行步骤。
        /// </summary>
        public static void EnqueueNavigateTo(uint targetMoonTerritoryId)
        {
            if (!CosmicMoonRegistry.ByTerritoryId.ContainsKey(targetMoonTerritoryId))
                return;

            if (P.TaskManager.IsBusy)
                P.TaskManager.Tasks.Clear();

            _originMoon = targetMoonTerritoryId;
            _returning = false;
            _stepStartedAt = 0;
            _aborted = false;

            var moonName = CosmicMoonRegistry.ByTerritoryId[targetMoonTerritoryId].DisplayName;
            IceLogging.Info($"EnqueueNavigateTo: navigating to {moonName} ({targetMoonTerritoryId})", "[Navigate]");

            P.TaskManager.EnqueueMulti(
                new TaskManagerTask(Timed(TeleportToBestwayBurrow, TravelTimeoutMs, "Teleport to Bestway Burrow"), "Navigate: Teleport to Bestway Burrow"),
                new TaskManagerTask(Timed(TravelToMoon, TravelTimeoutMs, $"Travel to {moonName}"), $"Navigate: Travel to {moonName}")
            );
        }
    }
}
