using ECommons.GameHelpers;
using ICE.ConfigFiles;
using System;
using System.Collections.Generic;
using System.Text;
using static ICE.ConfigFiles.Config;

namespace ICE.Utilities
{
    /// <summary>
    /// 当前角色的部分设置的便捷访问。设置本身已经是每角色一份（见 CharacterConfigs），这里只是转发到 C。
    /// </summary>
    public static class Char_Info
    {
        // Character actions (repair / materia / retainer / GC turn-in / glamour storage)
        public static List<CharacterAction> Actions => C.CharacterActions ?? [];

        /// <summary>当前角色列表中第一个已启用的该类动作；没有或未启用时为 null。</summary>
        public static T? Action<T>() where T : CharacterAction
            => Actions.OfType<T>().FirstOrDefault(a => a.Enabled);

        // Repair — 列表中没有已启用的「修理装备」时不修理
        private static RepairAction? Repair => Action<RepairAction>();
        public static bool RepairEnabled => Repair != null;
        public static bool SelfRepairGather => Repair?.SelfRepairGather ?? false;
        public static bool SelfRepairCrafter => Repair?.SelfRepairCrafter ?? false;
        public static bool RepairAtVendor => Repair?.RepairAtVendor ?? false;
        public static int RepairPercent => Repair?.RepairPercent ?? 0;
        public static bool RepairAllGear => Repair?.RepairAllGear ?? false;
        public static bool Stop_DarkMatter => Repair?.StopDarkMatter ?? false;
        public static int Minimum_DarkMatter => Repair?.MinimumDarkMatter ?? 0;

        // Materia
        public static bool AutoExtractMateria => Action<ExtractMateriaAction>() != null;

        // Artisan
        public static Global_Artisan Artisan_GlobalStandard => C.Artisan_GlobalStandard;
        public static Global_Artisan Artisan_GlobalExpert => C.Artisan_GlobalExpert;

        // Mount
        public static uint MountId => C.MountId;
        public static string MountName => C.MountName;
        public static bool UseMountOutsideMission => C.UseMountOutsideMission;
        public static bool UseMountInMission => C.UseMountInMission;
        public static float MountRadius => C.MountRadius;
        public static float DismountRadius => C.DismountRadius;

        // Personal return spot
        public static bool PersonalReturnSpot => C.PersonalReturnSpot;
        public static Dictionary<uint, Vector3> CrafterLocations => C.CrafterLocations;

        // Relic
        public static bool Relic_SwapJob => Mission_Settings.RelicRun != null || C.Relic_SwapJob;
        public static uint Relic_BattleJob => Mission_Settings.RelicRun?.BattleJob ?? C.Relic_BattleJob;
        public static bool Relic_Stylist => C.Relic_Stylist;
    }
}
