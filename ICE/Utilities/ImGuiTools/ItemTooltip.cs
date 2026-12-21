using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace ICE.Utilities.ImGuiTools;

/// <summary>
/// 在 ImGui 窗口里悬停道具时弹出游戏自带的物品详情框。
/// 绘制代码在道具控件后调用 <see cref="HoverLastItem"/>；主窗口每帧绘制前调用 <see cref="Update"/>，
/// 用上一帧的悬停结果把详情框挂在 _ScreenText 上，鼠标离开后下一帧收起。
/// </summary>
internal static unsafe class ItemTooltip
{
    private const string HostAddon = "_ScreenText";

    private static uint hovered;
    private static bool shown;

    public static void Hover(uint itemId) => hovered = itemId;

    /// <summary>上一个 ImGui 控件被悬停时，为该道具显示游戏物品详情框。</summary>
    public static void HoverLastItem(uint itemId)
    {
        if (itemId != 0 && ImGui.IsItemHovered())
            hovered = itemId;
    }

    public static void Update()
    {
        if (hovered != 0)
            Show(hovered);
        else
            Hide();

        hovered = 0;
    }

    public static void Hide()
    {
        hovered = 0;
        if (!shown)
            return;

        shown = false;
        if (GenericHelpers.TryGetAddonByName<AtkUnitBase>(HostAddon, out var host))
            AtkStage.Instance()->TooltipManager.HideTooltip(host->Id);
    }

    private static void Show(uint itemId)
    {
        if (!GenericHelpers.TryGetAddonByName<AtkUnitBase>(HostAddon, out var host))
            return;

        var args = stackalloc AtkTooltipManager.AtkTooltipArgs[1];
        args->Ctor();
        args->ItemArgs.Kind = DetailKind.ItemId;
        args->ItemArgs.ItemId = (int)itemId;
        AtkStage.Instance()->TooltipManager.ShowTooltip(AtkTooltipType.Item, host->Id, host->RootNode, args);
        shown = true;
    }
}
