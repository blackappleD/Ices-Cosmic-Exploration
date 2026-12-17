using System.Collections.Generic;

namespace ICE.ConfigFiles;

/// <summary>
/// 所有角色共享的少量设置（存放在 DefaultConfig.json）：界面布局、语言、已知角色列表和运行时长统计。
/// 其余设置都在 <see cref="Config"/> 里，每个角色一份，见 <see cref="CharacterConfigs"/>。
/// </summary>
public class GlobalConfig
{
    /// <summary>0 = 还没把旧的单文件配置拆成每角色一份；1 = 已拆分。</summary>
    public int PerCharacterVersion { get; set; } = 0;

    // 界面布局
    public WindowSelection SelectedTab { get; set; } = WindowSelection.MissionSetup;
    public SidebarTabs ExpandedTabs { get; set; } = SidebarTabs.None;
    public Dictionary<string, bool> Mission_Tabs { get; set; } = new();
    public bool UseChineseUi { get; set; } = true;
    public float LeftColumnWidth { get; set; } = 300f;
    public float MiddleColumnWidth { get; set; } = 1000f;

    /// <summary>登录过的角色（CID → 名字），角色设置页按此列出。</summary>
    public Dictionary<ulong, string> KnownCharacters { get; set; } = new();

    /// <summary>每个角色的实际运行时长，见 RuntimeTracker。删除角色配置时不会丢失。</summary>
    public Dictionary<ulong, Config.CharacterRuntime> CharacterRuntimes { get; set; } = new();

    /// <summary>实测到的任务技巧点（任务 ID → 分数），是游戏数据而非角色设置，所以全局共用。</summary>
    public Dictionary<uint, uint> ScoreKeeper { get; set; } = new();

    public void Save() => ECommons.Configuration.EzConfig.Save();
}
