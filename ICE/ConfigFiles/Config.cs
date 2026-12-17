using ECommons.Configuration;
using Newtonsoft.Json;

namespace ICE.ConfigFiles;

/// <summary>
/// 单个角色的全部设置。每个角色一个文件（Characters/&lt;CID&gt;.json），
/// 另有 Characters/Template.json 作为新角色的初始设置，见 <see cref="CharacterConfigs"/>。
/// </summary>
public partial class Config
{
    public int ConfigVersion = 1;
    public int Config_Versioning { get; set; } = 2;
    public bool OldConfigMigrateV1 = false;

    /// <summary>该配置对应的文件（完整路径）；null 表示只在内存中，不写盘。</summary>
    [JsonIgnore] internal string? FilePath { get; set; }

    /// <summary>保存本角色配置，同时保存全局配置（界面布局、已知角色等）。</summary>
    public void Save()
    {
        if (FilePath != null)
            EzConfig.SaveConfiguration(this, FilePath, prettyPrint: true, appendConfigDirectory: false);
        EzConfig.Save();
    }

    public void SaveDebounced()
    {
        EzConfigExtensions.SaveDebounced(this);
    }
}
