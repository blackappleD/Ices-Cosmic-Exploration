using ICE.Utilities.Cosmic_Helper;
using ECommons.Configuration;
using ECommons.GameHelpers;
using System.Collections.Generic;
using System.IO;
using static ICE.ConfigFiles.Config;

namespace ICE.ConfigFiles;

/// <summary>
/// 每角色一份的配置文件管理：
/// <list type="bullet">
/// <item>Characters/&lt;CID&gt;.json：该角色的全部设置；</item>
/// <item>Characters/Template.json：新角色第一次登录时复制的初始设置（未登录时也编辑它）；</item>
/// <item>DefaultConfig.json：<see cref="GlobalConfig"/>，所有角色共享的少量设置。</item>
/// </list>
/// C 始终指向当前生效的那一份，登录其他角色时自动切换。
/// </summary>
internal static class CharacterConfigs
{
    /// <summary>旧版单文件配置：比 <see cref="Config"/> 多了角色覆写，只在迁移时使用。</summary>
    private sealed class LegacyConfig : Config
    {
        public Dictionary<ulong, CharacterOverride> CharacterOverrides { get; set; } = new();
    }

    private const string LegacyBackupName = "DefaultConfig.before-per-character.json";

    /// <summary>当前生效配置所属的角色；0 表示还没登录过角色，正在使用新角色模板。</summary>
    internal static ulong ActiveCid { get; private set; }

    /// <summary>任务表等游戏数据是否已载入；载入之后切换角色才能补齐任务配置等默认项。</summary>
    private static bool _dataReady;

    private static ISerializationFactory Factory => EzConfig.DefaultSerializationFactory;
    private static string ConfigDir => Svc.PluginInterface.GetPluginConfigDirectory();
    private static string CharacterDir => Path.Combine(ConfigDir, "Characters");
    internal static string PathFor(ulong cid) => Path.Combine(CharacterDir, $"{cid}.json");
    private static string TemplatePath => Path.Combine(CharacterDir, "Template.json");

    internal static bool HasConfig(ulong cid) => File.Exists(PathFor(cid));

    // ------------------------------------------------------------------
    // 启动 / 切换
    // ------------------------------------------------------------------

    /// <summary>
    /// 插件加载时调用（代替原来的 EzConfig.Init&lt;Config&gt;）：
    /// 载入全局配置，第一次运行新版本时把旧的单文件配置拆成每角色一份，然后载入当前角色的配置。
    /// </summary>
    internal static void Init()
    {
        EzConfig.Migrate<Config>();

        // 必须在 EzConfig.Init 之前读取：之后保存全局配置会覆盖掉 DefaultConfig.json 里的旧字段
        var defaultPath = Path.Combine(ConfigDir, "DefaultConfig.json");
        string? legacyText = null;
        if (File.Exists(defaultPath))
        {
            try
            {
                legacyText = File.ReadAllText(defaultPath);
            }
            catch (Exception ex)
            {
                IceLogging.Error($"[CharacterConfigs] Failed to read {defaultPath}: {ex}");
            }
        }

        P.globalConfig = EzConfig.Init<GlobalConfig>();
        Directory.CreateDirectory(CharacterDir);

        if (G.PerCharacterVersion < 1)
            MigrateFromSingleFile(legacyText, defaultPath);

        Activate(CurrentCid());
    }

    /// <summary>游戏数据载入完成后调用一次：补齐当前配置的默认项，之后每次切换角色都会补齐。</summary>
    internal static void MarkDataReady()
    {
        _dataReady = true;
        ApplyConfigFixups();
    }

    /// <summary>每帧调用：登录了另一个角色就切换配置，并记录角色名。</summary>
    internal static void Tick()
    {
        var cid = CurrentCid();
        if (cid != 0 && cid != ActiveCid)
            Activate(cid);

        if (cid != 0 && Player.Available && EzThrottler.Throttle("ICE.CharacterConfigs.Register", 5000))
        {
            var name = Player.Name;
            if (!string.IsNullOrEmpty(name) && (!G.KnownCharacters.TryGetValue(cid, out var known) || known != name))
            {
                G.KnownCharacters[cid] = name;
                G.Save();
            }
        }
    }

    /// <summary>插件卸载时把还没写盘的防抖保存写掉。</summary>
    internal static void Flush()
    {
        if (P.config != null)
            EzConfigExtensions.Flush(P.config);
    }

    private static ulong CurrentCid() => Player.CID != 0 ? (ulong)Player.CID : 0UL;

    private static void Activate(ulong cid)
    {
        Flush();

        var cfg = LoadOrCreate(cid);
        P.config = cfg;
        ActiveCid = cid;
        IceLogging.Info($"[CharacterConfigs] Active settings: {(cid == 0 ? "template (not logged in)" : cid.ToString())}");

        if (_dataReady)
            ApplyConfigFixups();
    }

    private static Config LoadOrCreate(ulong cid)
    {
        var path = cid == 0 ? TemplatePath : PathFor(cid);
        bool created = false;

        Config? cfg = null;
        if (File.Exists(path))
        {
            try
            {
                cfg = EzConfig.LoadConfiguration<Config>(path, appendConfigDirectory: false);
            }
            catch (Exception ex)
            {
                IceLogging.Error($"[CharacterConfigs] Failed to load {path}, starting from the template: {ex}");
                GenericHelpers.Safe(() => File.Copy(path, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}", true));
            }
        }

        if (cfg == null)
        {
            created = true;
            if (cid != 0 && LoadTemplate() is { } template)
            {
                cfg = template;
                ResetStatistics(cfg, null);
            }
            else
            {
                cfg = new Config();
            }
        }

        cfg.FilePath = path;
        if (cfg.MigrateCharacterActions() || created)
            Write(cfg);
        return cfg;
    }

    private static Config? LoadTemplate()
    {
        if (ActiveCid == 0 && P.config != null && P.config.FilePath == TemplatePath)
            return Clone(P.config);
        if (!File.Exists(TemplatePath))
            return null;
        try
        {
            return EzConfig.LoadConfiguration<Config>(TemplatePath, appendConfigDirectory: false);
        }
        catch (Exception ex)
        {
            IceLogging.Error($"[CharacterConfigs] Failed to load the template: {ex}");
            return null;
        }
    }

    /// <summary>只写该角色的文件（不写全局配置）。</summary>
    private static void Write(Config cfg)
    {
        if (cfg.FilePath != null)
            EzConfig.SaveConfiguration(cfg, cfg.FilePath, prettyPrint: true, appendConfigDirectory: false);
    }

    private static Config Clone(Config source)
        => Factory.Deserialize<Config>(Factory.Serialize(source, false)!) ?? new Config();

    // ------------------------------------------------------------------
    // 旧版单文件配置 → 每角色一份
    // ------------------------------------------------------------------

    private static void MigrateFromSingleFile(string? legacyText, string defaultPath)
    {
        LegacyConfig? legacy = null;
        if (legacyText != null)
        {
            try
            {
                var backup = Path.Combine(ConfigDir, LegacyBackupName);
                if (!File.Exists(backup))
                    File.WriteAllText(backup, legacyText);
            }
            catch (Exception ex)
            {
                IceLogging.Error($"[CharacterConfigs] Failed to back up {defaultPath}: {ex}");
            }

            try
            {
                legacy = Factory.Deserialize<LegacyConfig>(legacyText);
            }
            catch (Exception ex)
            {
                IceLogging.Error($"[CharacterConfigs] Failed to read the old settings, starting fresh: {ex}");
            }
        }
        legacy ??= new LegacyConfig();
        legacy.MigrateCharacterActions();

        // 旧的「全局」设置 = 新角色模板；去掉 CharacterOverrides 等旧版专用字段
        var templateJson = Factory.Serialize(legacy, false)!;
        Config NewFromTemplate() => Factory.Deserialize<Config>(templateJson) ?? new Config();

        if (!File.Exists(TemplatePath))
        {
            var template = NewFromTemplate();
            template.FilePath = TemplatePath;
            Write(template);
        }

        var cids = new HashSet<ulong>(G.KnownCharacters.Keys);
        cids.UnionWith(legacy.CharacterOverrides.Keys);
        cids.Remove(0);

        int count = 0;
        foreach (var cid in cids)
        {
            if (File.Exists(PathFor(cid)))
                continue;

            var cfg = NewFromTemplate();
            if (legacy.CharacterOverrides.TryGetValue(cid, out var ov))
                ApplyLegacyOverride(legacy, cfg, ov);
            cfg.FilePath = PathFor(cid);
            Write(cfg);
            count++;
        }

        G.PerCharacterVersion = 1;
        G.Save();
        IceLogging.Info($"[CharacterConfigs] Split the old settings into {count} character file(s) plus the template.");
    }

    private static void ApplyLegacyOverride(LegacyConfig legacy, Config cfg, CharacterOverride ov)
    {
        if (ov.Actions != null)
        {
            ov.Actions.RemoveAll(a => a == null);
            cfg.CharacterActions = ov.Actions;
        }
        else if (HasLegacyActionOverride(ov))
        {
            cfg.CharacterActions = legacy.BuildLegacyActions(ov);
        }

        if (ov.Artisan_GlobalStandard != null)
            cfg.Artisan_GlobalStandard = ov.Artisan_GlobalStandard;
        if (ov.Artisan_GlobalExpert != null)
            cfg.Artisan_GlobalExpert = ov.Artisan_GlobalExpert;

        if (ov.MountId.HasValue)
        {
            cfg.MountId = ov.MountId.Value;
            cfg.MountName = ov.MountName ?? cfg.MountName;
        }

        if (ov.CrafterLocations != null)
        {
            cfg.PersonalReturnSpot = ov.PersonalReturnSpot ?? false;
            cfg.CrafterLocations = ov.CrafterLocations;
        }

        if (ov.Relic_SwapJob.HasValue)
            cfg.Relic_SwapJob = ov.Relic_SwapJob.Value;
        if (ov.Relic_BattleJob.HasValue)
            cfg.Relic_BattleJob = ov.Relic_BattleJob.Value;
        if (ov.Relic_Stylist.HasValue)
            cfg.Relic_Stylist = ov.Relic_Stylist.Value;
    }

    // ------------------------------------------------------------------
    // 角色之间复制 / 模板
    // ------------------------------------------------------------------

    /// <summary>
    /// 复制设置时保留目标原有的任务统计（完成次数、用时记录），不跟着设置一起覆盖；
    /// <paramref name="keepFrom"/> 为 null 时清零。
    /// </summary>
    private static void ResetStatistics(Config target, Config? keepFrom)
    {
        foreach (var (id, mission) in target.MissionConfig)
        {
            var old = keepFrom?.MissionConfig.GetValueOrDefault(id);
            mission.TotalCompletions = old?.TotalCompletions ?? 0;
            mission.BronzeCompletion = old?.BronzeCompletion ?? 0;
            mission.SilverCompletions = old?.SilverCompletions ?? 0;
            mission.GoldCompletions = old?.GoldCompletions ?? 0;
            mission.CriticalCompletions = old?.CriticalCompletions ?? 0;
            mission.Master_Completion = old?.Master_Completion ?? 0;
            mission.FailedCounters = old?.FailedCounters ?? 0;
            mission.TotalAttempts = old?.TotalAttempts ?? 0;
            mission.TurninRecords = old?.TurninRecords ?? new();
        }
    }

    /// <summary>把当前角色的设置复制给另一个角色（覆盖其设置，保留其任务统计）。</summary>
    internal static void CopyCurrentTo(ulong targetCid)
    {
        if (targetCid == 0 || targetCid == ActiveCid)
            return;

        Config? oldTarget = null;
        if (HasConfig(targetCid))
        {
            try { oldTarget = EzConfig.LoadConfiguration<Config>(PathFor(targetCid), appendConfigDirectory: false); }
            catch (Exception ex) { IceLogging.Error($"[CharacterConfigs] Failed to load {targetCid}: {ex}"); }
        }

        var copy = Clone(C);
        ResetStatistics(copy, oldTarget);
        copy.FilePath = PathFor(targetCid);
        Write(copy);
    }

    /// <summary>用另一个角色的设置覆盖当前角色（保留当前角色的任务统计）。</summary>
    internal static void CopyToCurrent(ulong sourceCid)
    {
        if (sourceCid == 0 || sourceCid == ActiveCid || !HasConfig(sourceCid))
            return;

        Config source;
        try { source = EzConfig.LoadConfiguration<Config>(PathFor(sourceCid), appendConfigDirectory: false); }
        catch (Exception ex) { IceLogging.Error($"[CharacterConfigs] Failed to load {sourceCid}: {ex}"); return; }

        ReplaceCurrent(source);
    }

    /// <summary>把当前设置存为新角色模板（不含任务统计）。</summary>
    internal static void SaveCurrentAsTemplate()
    {
        if (ActiveCid == 0)
            return;
        var copy = Clone(C);
        ResetStatistics(copy, null);
        copy.FilePath = TemplatePath;
        Write(copy);
    }

    /// <summary>把当前角色重置为新角色模板的设置（保留当前角色的任务统计）。</summary>
    internal static void ResetCurrentToTemplate()
    {
        if (ActiveCid == 0 || LoadTemplate() is not { } template)
            return;
        ReplaceCurrent(template);
    }

    private static void ReplaceCurrent(Config source)
    {
        var copy = Clone(source);
        ResetStatistics(copy, C);
        copy.FilePath = C.FilePath;
        copy.MigrateCharacterActions();

        EzConfigExtensions.Flush(C);
        P.config = copy;
        if (_dataReady)
            ApplyConfigFixups();
        C.Save();
    }

    /// <summary>删除某个角色的配置文件（不能删当前角色）；运行时长统计保留。</summary>
    internal static void Delete(ulong cid)
    {
        if (cid == 0 || cid == ActiveCid)
            return;
        try
        {
            if (File.Exists(PathFor(cid)))
                File.Delete(PathFor(cid));
        }
        catch (Exception ex)
        {
            IceLogging.Error($"[CharacterConfigs] Failed to delete {PathFor(cid)}: {ex}");
        }
        G.KnownCharacters.Remove(cid);
        G.Save();
    }
}
