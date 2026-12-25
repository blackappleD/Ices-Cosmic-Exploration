using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ECommons.Reflection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ICE.IPC;
using static ICE.Localization.L10n;

namespace ICE.Ui.MainUi.HelpFolder
{
    internal class helpSelect_Required
    {
        private const string AutoHookRepo = "https://love.puni.sh/ment.json";
        private const string AutoHookPluginName = "AutoHook";
        private const string MissFisherRepo = "https://raw.githubusercontent.com/BlackCleaverLoli/MissFisher/refs/heads/main/MissFisher.json";
        private const string MissFisherPluginName = "MissFisher";

        public static void Draw()
        {
ImGui.TextWrapped(T("These are a list of the following plugins that are required for the plugin to function. If you don't have these installed, it will not function properly"));

            ImGui.Separator();
            ImGuiEx.IconWithText(FontAwesomeIcon.Hammer, T("Crafting"));
            HasPlugin("https://love.puni.sh/ment.json", "Artisan");

            ImGui.Separator();
            ImGuiEx.IconWithText(FontAwesomeIcon.Feather, T("Gathering"));
ImGui.Text(T("For botanist/miner/fisher"));
            HasPlugin("https://puni.sh/api/repository/veyn", "vnavmesh");
            ImGui.Dummy(new Vector2(0, 10));
            DrawFishingPluginRequirement();

            ImGui.Separator();
            ImGuiEx.IconWithText(FontAwesomeIcon.Running, T("Automating Hub Activities"));
            HasPlugin("https://puni.sh/api/repository/veyn", "vnavmesh");

            ImGui.Separator();
ImGui.TextWrapped(T("This isn't required, but highly recommended for leveling up characters. It will auto equip gear from your armory/inventory, and swap it out when running Leveling Grind Mode"));
            ImGuiEx.IconWithText(FontAwesomeIcon.Leaf, T("Gearsetter"));
            HasPlugin("https://puni.sh/api/repository/vera", "Gearsetter");

            ImGui.Separator();
            ImGui.TextWrapped(T("Optional. Required for Auto Retainer (Character Settings). Install either the global or the CN version."));
            ImGuiEx.IconWithText(FontAwesomeIcon.Users, T("AutoRetainer"));
            DrawAutoRetainerRequirement();

            ImGui.Separator();
            ImGui.TextWrapped(T("Optional. Required for GatherBuddy Timed Gathering (Character Settings). Install the GatherBuddy Reborn build used by ICE."));
            ImGuiEx.IconWithText(FontAwesomeIcon.Clock, T("GatherBuddy Reborn"));
            HasPlugin(GatherBuddyIPC.Repo, GatherBuddyIPC.Name);

            ImGui.Separator();
            ImGui.TextWrapped(T("Optional. Required for Allagan Market (Auto Undercut) (Character Settings). Only the CN build has the IPC ICE needs."));
            ImGuiEx.IconWithText(FontAwesomeIcon.Coins, T("Allagan Market"));
            HasPlugin(AllaganMarketIPC.RepoCN, AllaganMarketIPC.Name);

            ImGui.Separator();
            ImGui.TextWrapped(T("Optional. Required for Glamour Dresser / Armoire (Character Settings). Install either the global or the CN version."));
            ImGuiEx.IconWithText(FontAwesomeIcon.Tshirt, T("Glamour Log"));
            DrawGlamourLogRequirement();

            ImGui.Separator();
            ImGui.TextWrapped(T("Optional. Used by GC Turn-in in Limsa Lominsa when no Grand Company aetheryte ticket is used (aethernet to the Upper Decks)."));
            ImGuiEx.IconWithText(FontAwesomeIcon.Route, T("Lifestream"));
            HasPlugin(LifestreamIPC.Repo, LifestreamIPC.Name);
        }

        private static void DrawGlamourLogRequirement()
        {
            // Both builds share the InternalName "GlamourLog", so only the repo differs.
            ImGui.TextDisabled(T("Glamour Log (Global)"));
            DrawRepo(GlamourLogIPC.Repo, "GlamourLog");
            ImGui.TextDisabled(T("Glamour Log (CN)"));
            DrawRepo(GlamourLogIPC.RepoCN, "GlamourLog-CN");

            var repo = DalamudReflector.HasRepo(GlamourLogIPC.RepoCN) ? GlamourLogIPC.RepoCN : GlamourLogIPC.Repo;
            DrawPlugin(repo, GlamourLogIPC.Name);
        }

        private static void DrawAutoRetainerRequirement()
        {
            // Both builds share the InternalName "AutoRetainer", so only the repo differs.
            ImGui.TextDisabled(T("AutoRetainer (Global)"));
            DrawRepo(AutoRetainerIPC.Repo, "AutoRetainer");
            ImGui.TextDisabled(T("AutoRetainer-CN"));
            DrawRepo(AutoRetainerIPC.RepoCN, "AutoRetainer-CN");

            var repo = DalamudReflector.HasRepo(AutoRetainerIPC.RepoCN) ? AutoRetainerIPC.RepoCN : AutoRetainerIPC.Repo;
            DrawPlugin(repo, AutoRetainerIPC.Name);
        }

        private static void DrawFishingPluginRequirement()
        {
            // CN-MAINT: Keep this UI in sync with Task_Fishing conflict policy (both installed => conflict warning).
            ImGui.Text(T("Fishing only (choose one: AutoHook or MissFisher)"));

            ImGui.TextDisabled(T("AutoHook"));
            HasPlugin(AutoHookRepo, AutoHookPluginName);

            ImGui.TextDisabled(T("MissFisher"));
            HasPlugin(MissFisherRepo, MissFisherPluginName);

            bool hasAutoHook = Utils.HasPlugin(AutoHookPluginName);
            bool hasMissFisher = Utils.HasPlugin(MissFisherPluginName);

            if (hasAutoHook && hasMissFisher)
            {
                ImGui.TextWrapped(T("Detected both AutoHook and MissFisher installed. Disable one."));
            }
            else if (!hasAutoHook && !hasMissFisher)
            {
                ImGui.TextWrapped(T("No fishing plugin detected. Install AutoHook or MissFisher."));
            }
            else if (hasAutoHook)
            {
                ImGui.TextWrapped(T("Fishing plugin check passed (current: AutoHook)."));
            }
            else
            {
                ImGui.TextWrapped(T("Fishing plugin check passed (current: MissFisher)."));
            }
        }

        public static void HasPlugin(string repo, string pluginName)
        {
            DrawRepo(repo, pluginName);
            DrawPlugin(repo, pluginName);
        }

        private static void DrawRepo(string repo, string pluginName)
        {
            bool isInstalled = DalamudReflector.HasRepo($"{repo}");
            if (isInstalled)
            {
                FontAwesome.Print(EColor.Green, FontAwesome.Check);
                ImGui.SameLine();
                ImGui.Text(T("{0} Repo is Installed", pluginName));
            }
            else
            {
                FontAwesome.Print(EColor.Red, FontAwesome.Cross);
                ImGui.SameLine();
                if (ImGui.Button(T("Install {0} Repo", pluginName)))
                {
                    DalamudReflector.AddRepo(repo, true);
                    DalamudReflector.SaveDalamudConfig();
                }
            }
        }

        private static void DrawPlugin(string repo, string pluginName)
        {
            bool hasPlugin = Utils.HasPlugin($"{pluginName}");

            if (hasPlugin)
            {
                FontAwesome.Print(EColor.Green, FontAwesome.Check);
                ImGui.SameLine();
                ImGui.Text(T("{0} is installed", pluginName));
            }
            else
            {
                FontAwesome.Print(EColor.Red, FontAwesome.Cross);
                ImGui.SameLine();
                using (ImRaii.Disabled(installingPlugin))
                {
                    if (ImGui.Button(T("Install {0}", pluginName)))
                    {
                        _ = InstallPlugin(repo, pluginName);
                    }
                }
            }
        }

        private static bool installingPlugin = false;
        private static async Task InstallPlugin(string repo, string pluginName)
        {
            if (installingPlugin) return; // Already installing

            installingPlugin = true;
            try
            {
                await DalamudReflector.AddPlugin(repo, pluginName);
                DalamudReflector.SaveDalamudConfig();
            }
            finally
            {
                installingPlugin = false;
            }
        }
    }
}
