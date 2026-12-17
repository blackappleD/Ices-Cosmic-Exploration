using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Pictomancy;
using System.Collections.Generic;
using ICE.ConfigFiles;
using static ICE.ConfigFiles.Config;
using static ICE.Localization.L10n;

namespace ICE.Ui.MainUi.Settings
{
    internal class Character_Settings
    {
        public static void Draw()
        {
            ProfileManager();
            ImGui.Separator();

            if (ImGui.BeginChild(T("Character Settings")))
            {
                ActionSettings();
                ImGui.Separator();
                ArtisanSettingsV2();
                ImGui.Separator();
                MountSelection();
                ImGui.Separator();
                PersonalReturnSpot();
                ImGui.Separator();
                RelicJobSwap();
            }
            ImGui.EndChild();
        }

        // -------------------------------------------------------------------------
        // Per-character settings files: which one is active, copy between characters
        // -------------------------------------------------------------------------
        private static string CharacterName(ulong cid)
            => G.KnownCharacters.TryGetValue(cid, out var name) && !string.IsNullOrEmpty(name) ? name : cid.ToString();

        private static bool CtrlButton(string label, string tooltip, bool disabled = false)
        {
            bool clicked;
            using (ImRaii.Disabled(disabled || !ImGui.GetIO().KeyCtrl))
                clicked = ImGui.Button(label);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(tooltip + "\n" + T("Hold CTRL and click."));
            return clicked;
        }

        private static void ProfileManager()
        {
            ImGuiEx.IconWithText(FontAwesomeIcon.Users, T("Character Profiles"));
            ImGuiEx.HelpMarker(T("Every character has its own copy of all ICE settings (missions, priorities, shopping, gathering, actions and so on). Logging into another character switches to that character's settings automatically.\nA character that logs in for the first time starts from the template for new characters."));
            ImGui.Dummy(new Vector2(0, 5));

            var active = CharacterConfigs.ActiveCid;
            if (active == 0)
            {
                ImGui.TextColored(EColor.YellowBright, T("Not logged in: you are editing the template for new characters."));
            }
            else
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(T("Editing settings for:"));
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(0.4f, 0.9f, 0.4f, 1f), CharacterName(active));

                ImGui.SameLine(0, 20);
                if (CtrlButton(T("Save as template for new characters"),
                    T("Characters that log in for the first time will start from a copy of the current settings (mission statistics are not copied).")))
                    CharacterConfigs.SaveCurrentAsTemplate();

                ImGui.SameLine();
                if (CtrlButton(T("Reset to template"),
                    T("Replaces all settings of this character with the template for new characters. Mission statistics are kept.")))
                    CharacterConfigs.ResetCurrentToTemplate();

                RuntimeStats(active);
            }

            var others = G.KnownCharacters.Keys.Where(cid => cid != active).OrderBy(CharacterName).ToList();
            if (others.Count == 0)
                return;

            ImGui.Dummy(new Vector2(0, 3));
            if (ImGui.BeginTable("CharacterProfiles", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
            {
                ImGui.TableSetupColumn(T("Other characters"));
                ImGui.TableSetupColumn(T("Total runtime"));
                ImGui.TableSetupColumn("");
                ImGui.TableHeadersRow();

                foreach (var cid in others)
                {
                    bool hasFile = CharacterConfigs.HasConfig(cid);

                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(CharacterName(cid));
                    if (!hasFile)
                    {
                        ImGui.SameLine();
                        ImGui.TextDisabled(T("(uses the template on first login)"));
                    }

                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(RuntimeTracker.Format(RuntimeTracker.TotalSeconds(cid)));

                    ImGui.TableNextColumn();
                    using var id = ImRaii.PushId($"cid_{cid}");

                    if (CtrlButton(T("Copy my settings to this character"),
                        T("Replaces all settings of this character with a copy of the current character's settings. Its mission statistics are kept."),
                        active == 0))
                        CharacterConfigs.CopyCurrentTo(cid);

                    ImGui.SameLine();
                    if (CtrlButton(T("Use this character's settings"),
                        T("Replaces all settings of the current character with a copy of this character's settings. Your mission statistics are kept."),
                        active == 0 || !hasFile))
                        CharacterConfigs.CopyToCurrent(cid);

                    ImGui.SameLine();
                    using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
                    {
                        if (ImGuiEx.IconButton(FontAwesomeIcon.Trash, "##delete"))
                        {
                            CharacterConfigs.Delete(cid);
                            break;
                        }
                    }
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(T("Deletes this character's settings file and removes it from the list. It starts from the template again on its next login. Runtime statistics are kept.") + "\n" + T("Hold CTRL and click."));
                }

                ImGui.EndTable();
            }
        }

        // -------------------------------------------------------------------------
        // Runtime stats (actual time the plugin was running on this character)
        // -------------------------------------------------------------------------
        private static void RuntimeStats(ulong cid)
        {
            double session = RuntimeTracker.SessionSeconds(cid);
            double total = RuntimeTracker.TotalSeconds(cid);
            bool running = RuntimeTracker.IsRunningFor(cid);

            ImGuiEx.IconWithText(FontAwesomeIcon.Clock, T("Runtime"));
            ImGuiEx.HelpMarker(T("Only counts time while ICE is actually running on this character. The current run keeps counting across stops and leaving the cosmic map, and only resets when the plugin or the game is closed."));

            ImGui.SameLine(0, 20);
            ImGui.TextUnformatted(T("Current run:"));
            ImGui.SameLine();
            if (running)
                ImGui.TextColored(new Vector4(0.4f, 0.9f, 0.4f, 1f), RuntimeTracker.Format(session));
            else
                ImGui.TextUnformatted(RuntimeTracker.Format(session));

            ImGui.SameLine(0, 20);
            ImGui.TextUnformatted(T("Total:"));
            ImGui.SameLine();
            ImGui.TextUnformatted(RuntimeTracker.Format(total));

            ImGui.SameLine(0, 20);
            using (ImRaii.Disabled(running || (session <= 0 && total <= 0) || !ImGui.GetIO().KeyCtrl))
            {
                if (ImGuiEx.IconButton(FontAwesomeIcon.Undo, $"##ResetRuntime_{cid}"))
                    RuntimeTracker.Reset(cid);
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(T("Hold CTRL and click to reset runtime stats"));
        }

        // -------------------------------------------------------------------------
        // Character actions (repair / materia / retainer / GC turn-in / glamour storage)
        // -------------------------------------------------------------------------
        private static void ActionSettings()
        {
            ImGuiEx.IconWithText(FontAwesomeIcon.ListUl, T("Character Actions"));
            ImGuiEx.HelpMarker(T("Add, remove and reorder the actions ICE runs for this character. The order decides whether the retainer bell or the off-moon trip comes first, and the order of the stops during one off-moon trip."));
            ImGui.Dummy(new Vector2(0, 5));

            C.CharacterActions ??= CharacterAction.DefaultList();
            CharacterActionList.Draw("CharacterActions", C.CharacterActions);
        }

        // -------------------------------------------------------------------------
        // Artisan Settings
        // -------------------------------------------------------------------------
        private static void ArtisanSettingsV2()
        {
            ImGuiEx.IconWithText(FontAwesomeIcon.Wrench, T("Artisan Settings"));
            ImGui.Dummy(new Vector2(0, 5));

            var craft_Standard = C.Artisan_GlobalStandard;
            var craft_Expert = C.Artisan_GlobalExpert;

            List<ArtisanCraftType> global_StandardModes = new()
            {
                ArtisanCraftType.Default,
                ArtisanCraftType.ProgressOnly,
                ArtisanCraftType.Standard,
                ArtisanCraftType.Raphael,
            };
            List<ArtisanCraftType> global_ExpertModes = new()
            {
                ArtisanCraftType.Default,
                ArtisanCraftType.Expert,
                ArtisanCraftType.Raphael,
            };

            #region Labels

            string GetSolverLabel(ArtisanCraftType type) => type switch
            {
                ArtisanCraftType.Default => T("Default"),
                ArtisanCraftType.Raphael => T("Raphael Solver"),
                ArtisanCraftType.ProgressOnly => T("Progress Only Solver"),
                ArtisanCraftType.Standard => T("Standard Solver"),
                ArtisanCraftType.Expert => T("Expert Recipe Solver"),
                _ => T("Unknown")
            };

            string GetFoodLabel(uint foodId)
            {
                if (foodId == 0) return T("Default");
                var item = ConsumableInfo.CrafterFood.FirstOrDefault(x => x.Id == foodId);
                PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                PlayerHelper.GetItemCount(item.Id, out var hq, includeHq: true, includeNq: false);
                return BuildItemLabel(item.Name, nq, hq);
            }
            string GetPotionLabel(uint potionId)
            {
                if (potionId == 0) return T("Default");
                var item = ConsumableInfo.Pots.FirstOrDefault(x => x.Id == potionId);
                PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                PlayerHelper.GetItemCount(item.Id, out var hq, includeHq: true, includeNq: false);
                return BuildItemLabel(item.Name, nq, hq);
            }
            string GetManualLabel(uint manualId)
            {
                if (manualId == 0) return T("Default");
                var item = ConsumableInfo.Manuals.FirstOrDefault(x => x.Id == manualId);
                PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                return BuildItemLabel(item.Name, nq, 0);
            }
            string GetSquadManualLabel(uint squadManualId)
            {
                if (squadManualId == 0) return T("Default");
                var item = ConsumableInfo.SquadronManuals.FirstOrDefault(x => x.Id == squadManualId);
                PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                return BuildItemLabel(item.Name, nq, 0);
            }
            string BuildItemLabel(string name, int nqCount, int hqCount)
            {
                var parts = new List<string>();
                if (hqCount > 0) parts.Add($"{(char)0xE03C} {name} [x{hqCount}]");
                if (nqCount > 0) parts.Add($"{name} [x{nqCount}]");
                return string.Join(" / ", parts);
            }

            var std_FoodLabel = GetFoodLabel(craft_Standard.FoodId);
            var exp_FoodLabel = GetFoodLabel(craft_Expert.FoodId);
            var std_PotionLabel = GetPotionLabel(craft_Standard.PotionId);
            var exp_PotionLabel = GetPotionLabel(craft_Expert.PotionId);
            var std_ManualLabel = GetManualLabel(craft_Standard.ManualId);
            var exp_ManualLabel = GetManualLabel(craft_Expert.ManualId);
            var std_SquadLabel = GetSquadManualLabel(craft_Standard.SquadronManual);
            var exp_SquadLabel = GetSquadManualLabel(craft_Expert.SquadronManual);

            float std_ComboWidth = new[]
            {
                std_FoodLabel, std_PotionLabel, std_ManualLabel, std_SquadLabel,
                GetSolverLabel(craft_Standard.SolverType),
            }.Max(l => ImGui.CalcTextSize(l).X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ScrollbarSize + 10);

            float exp_ComboWidth = new[]
            {
                exp_FoodLabel, exp_PotionLabel, exp_ManualLabel, exp_SquadLabel,
                GetSolverLabel(craft_Expert.SolverType),
            }.Max(l => ImGui.CalcTextSize(l).X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ScrollbarSize + 10);

            #endregion

            {
                if (ImGui.BeginTable("ArtisanSettings", 3,
                    ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
                {
                    ImGui.TableSetupColumn("");
                    ImGui.TableSetupColumn(T("Standard Craft Settings"));
                    ImGui.TableSetupColumn(T("Expert Craft Settings"));
                    ImGui.TableHeadersRow();

                    void SaveArtisan() => C.Save();

                    #region Solver Row
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    ImGui.AlignTextToFramePadding();
                    ImGui.Text(T("Solver Type"));

                    ImGui.TableNextColumn();
                    // standard
                    {
                        ImGui.SetNextItemWidth(std_ComboWidth);
                        if (ImGui.BeginCombo("##StandardSolverType", GetSolverLabel(craft_Standard.SolverType)))
                        {
                            foreach (var type in global_StandardModes)
                            {
                                bool sel = craft_Standard.SolverType == type;
                                if (ImGui.Selectable(GetSolverLabel(type), sel))
                                { 
                                    craft_Standard.SolverType = type; 
                                    SaveArtisan(); 
                                }
                                if (sel) ImGui.SetItemDefaultFocus();
                            }
                            ImGui.EndCombo();
                        }
                    }

                    ImGui.TableNextColumn();
                    // expert
                    {
                        ImGui.SetNextItemWidth(exp_ComboWidth);
                        if (ImGui.BeginCombo("##ExpertSolverType", GetSolverLabel(craft_Expert.SolverType)))
                        {
                            foreach (var type in global_ExpertModes)
                            {
                                bool sel = craft_Expert.SolverType == type;
                                if (ImGui.Selectable(GetSolverLabel(type), sel))
                                { 
                                    craft_Expert.SolverType = type; 
                                    SaveArtisan(); 
                                }
                                if (sel) 
                                    ImGui.SetItemDefaultFocus();
                            }
                            ImGui.EndCombo();
                        }
                    }
                    #endregion

                    bool supportedArtisan = P.Artisan.UpdatedArtisan();
                    if (supportedArtisan)
                    {
                        #region Food Row
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        ImGui.AlignTextToFramePadding();
                        ImGui.Text(T("Food"));

                        ImGui.TableNextColumn();
                        // standard
                        {
                            ImGui.SetNextItemWidth(std_ComboWidth);
                            if (ImGui.BeginCombo("##StandardFood", std_FoodLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Standard.FoodId == 0))
                                { 
                                    craft_Standard.FoodId = 0; 
                                    craft_Standard.FoodHQ = false; 
                                    SaveArtisan(); 
                                }
                                if (craft_Standard.FoodId == 0) 
                                    ImGui.SetItemDefaultFocus();
                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.CrafterFood)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    PlayerHelper.GetItemCount(item.Id, out var hq, includeHq: true, includeNq: false);
                                    if (nq == 0 && hq == 0) 
                                        continue;
                                    bool sel = craft_Standard.FoodId == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, hq) + $"###{item.Id}", sel))
                                    { 
                                        craft_Standard.FoodId = item.Id; 
                                        craft_Standard.FoodHQ = hq > 0; 
                                        SaveArtisan(); 
                                    }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }

                        ImGui.TableNextColumn();
                        // expert
                        {
                            ImGui.SetNextItemWidth(exp_ComboWidth);
                            if (ImGui.BeginCombo("##ExpertFood", exp_FoodLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Expert.FoodId == 0))
                                { 
                                    craft_Expert.FoodId = 0; 
                                    craft_Expert.FoodHQ = false; 
                                    SaveArtisan(); 
                                }
                                if (craft_Expert.FoodId == 0) 
                                    ImGui.SetItemDefaultFocus();
                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.CrafterFood)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    PlayerHelper.GetItemCount(item.Id, out var hq, includeHq: true, includeNq: false);
                                    if (nq == 0 && hq == 0) 
                                        continue;
                                    bool sel = craft_Expert.FoodId == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, hq) + $"###{item.Id}", sel))
                                    { 
                                        craft_Expert.FoodId = item.Id; 
                                        craft_Expert.FoodHQ = hq > 0; 
                                        SaveArtisan(); 
                                    }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }
                        #endregion

                        #region Potion Row
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        ImGui.AlignTextToFramePadding();
                        ImGui.Text(T("Potions"));

                        ImGui.TableNextColumn();
                        // standard
                        {
                            ImGui.SetNextItemWidth(std_ComboWidth);
                            if (ImGui.BeginCombo("##StandardPotion", std_PotionLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Standard.PotionId == 0))
                                { 
                                    craft_Standard.PotionId = 0; 
                                    craft_Standard.PotionHQ = false; 
                                    SaveArtisan(); 
                                }
                                if (craft_Standard.PotionId == 0) 
                                    ImGui.SetItemDefaultFocus();
                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.Pots)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    PlayerHelper.GetItemCount(item.Id, out var hq, includeHq: true, includeNq: false);
                                    if (nq == 0 && hq == 0) 
                                        continue;
                                    bool sel = craft_Standard.PotionId == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, hq) + $"###{item.Id}", sel))
                                    { 
                                        craft_Standard.PotionId = item.Id; 
                                        craft_Standard.PotionHQ = hq > 0; 
                                        SaveArtisan(); 
                                    }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }

                        ImGui.TableNextColumn();
                        // expert
                        {
                            ImGui.SetNextItemWidth(exp_ComboWidth);
                            if (ImGui.BeginCombo("##ExpertPotion", exp_PotionLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Expert.PotionId == 0))
                                { 
                                    craft_Expert.PotionId = 0; 
                                    craft_Expert.PotionHQ = false; 
                                    SaveArtisan(); 
                                }
                                if (craft_Expert.PotionId == 0) 
                                    ImGui.SetItemDefaultFocus();
                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.Pots)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    PlayerHelper.GetItemCount(item.Id, out var hq, includeHq: true, includeNq: false);
                                    if (nq == 0 && hq == 0) 
                                        continue;
                                    bool sel = craft_Expert.PotionId == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, hq) + $"###{item.Id}", sel))
                                    { 
                                        craft_Expert.PotionId = item.Id; 
                                        craft_Expert.PotionHQ = hq > 0; 
                                        SaveArtisan(); 
                                    }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }
                        #endregion

                        #region Manual Row
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        ImGui.AlignTextToFramePadding();
                        ImGui.Text(T("Manual"));

                        ImGui.TableNextColumn();
                        // standard
                        {
                            ImGui.SetNextItemWidth(std_ComboWidth);
                            if (ImGui.BeginCombo("##StandardManual", std_ManualLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Standard.ManualId == 0))
                                { 
                                    craft_Standard.ManualId = 0; 
                                    SaveArtisan(); 
                                }
                                if (craft_Standard.ManualId == 0) 
                                    ImGui.SetItemDefaultFocus();
                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.Manuals)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    if (nq == 0) 
                                        continue;
                                    bool sel = craft_Standard.ManualId == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, 0) + $"###{item.Id}", sel))
                                    { 
                                        craft_Standard.ManualId = item.Id; 
                                        SaveArtisan(); }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }

                        ImGui.TableNextColumn();
                        // expert
                        {
                            ImGui.SetNextItemWidth(exp_ComboWidth);
                            if (ImGui.BeginCombo("##ExpertManual", exp_ManualLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Expert.ManualId == 0))
                                { 
                                    craft_Expert.ManualId = 0; 
                                    SaveArtisan(); 
                                }
                                if (craft_Expert.ManualId == 0) 
                                    ImGui.SetItemDefaultFocus();
                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.Manuals)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    if (nq == 0) continue;
                                    bool sel = craft_Expert.ManualId == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, 0) + $"###{item.Id}", sel))
                                    { 
                                        craft_Expert.ManualId = item.Id; 
                                        SaveArtisan(); 
                                    }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }
                        #endregion

                        #region Squadron Manual Row
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        ImGui.AlignTextToFramePadding();
                        ImGui.Text(T("Squadron Manual"));

                        ImGui.TableNextColumn();
                        // standard
                        {
                            ImGui.SetNextItemWidth(std_ComboWidth);
                            if (ImGui.BeginCombo("##StandardSquadManual", std_SquadLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Standard.SquadronManual == 0))
                                { 
                                    craft_Standard.SquadronManual = 0; 
                                    SaveArtisan(); 
                                }
                                if (craft_Standard.SquadronManual == 0) 
                                    ImGui.SetItemDefaultFocus();
                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.SquadronManuals)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    if (nq == 0) continue;
                                    bool sel = craft_Standard.SquadronManual == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, 0) + $"###{item.Id}", sel))
                                    { 
                                        craft_Standard.SquadronManual = item.Id; 
                                        SaveArtisan(); 
                                    }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }

                        ImGui.TableNextColumn();
                        // expert
                        {
                            ImGui.SetNextItemWidth(exp_ComboWidth);
                            if (ImGui.BeginCombo("##ExpertSquadManual", exp_SquadLabel))
                            {
                                if (ImGui.Selectable(T("Default"), craft_Expert.SquadronManual == 0))
                                { 
                                    craft_Expert.SquadronManual = 0; 
                                    SaveArtisan(); 
                                }
                                if (craft_Expert.SquadronManual == 0) 
                                    ImGui.SetItemDefaultFocus();

                                ImGui.Separator();
                                foreach (var item in ConsumableInfo.SquadronManuals)
                                {
                                    PlayerHelper.GetItemCount(item.Id, out var nq, includeHq: false, includeNq: true);
                                    if (nq == 0) continue;
                                    bool sel = craft_Expert.SquadronManual == item.Id;
                                    if (ImGui.Selectable(BuildItemLabel(item.Name, nq, 0) + $"###{item.Id}", sel))
                                    { 
                                        craft_Expert.SquadronManual = item.Id; 
                                        SaveArtisan(); 
                                    }
                                    if (sel) 
                                        ImGui.SetItemDefaultFocus();
                                }
                                ImGui.EndCombo();
                            }
                        }
                        #endregion
                    }

                    ImGui.EndTable();
                }
            }
        }

        // -------------------------------------------------------------------------
        // Mount Selection
        // -------------------------------------------------------------------------
        private static bool _visualizeRadius = false;
        private static bool _visualizeDismountRadius = false;
        private static Dictionary<uint, string> _availableMounts = new();
        private static string _mountSearchText = "";
        private static int _mountDisplayOffset = 0;
        private static int _mountItemsPerPage = 10;

        private static unsafe void MountSelection()
        {
            ImGuiEx.IconWithText(FontAwesomeIcon.Feather, T("Mount Settings"));
            ImGui.Dummy(new Vector2(0, 5));

            if (ImGui.Button(T("Select Mounting Option")))
                OpenMountPopup();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.Text(T("Mount: {0}", T(C.MountName)));

            if (ImGui.BeginPopup("Mount Options"))
            {
                ImGui.InputText(T("Search"), ref _mountSearchText, 100);

                var filtered = _availableMounts
                    .Where(kvp => string.IsNullOrEmpty(_mountSearchText) ||
                                  kvp.Value.Contains(_mountSearchText, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                int total = filtered.Count;
                int maxOffset = Math.Max(0, total - _mountItemsPerPage);
                _mountDisplayOffset = Math.Min(_mountDisplayOffset, maxOffset);

                foreach (var mount in filtered.Skip(_mountDisplayOffset).Take(_mountItemsPerPage))
                {
                    if (ImGui.Selectable($"{mount.Value}##{mount.Key}"))
                    {
                        C.MountId = mount.Key;
                        C.MountName = mount.Value;
                        C.Save();
                        ImGui.CloseCurrentPopup();
                    }
                }

                ImGui.Separator();
                if (ImGui.Button(T("Previous")) && _mountDisplayOffset > 0)
                    _mountDisplayOffset = Math.Max(0, _mountDisplayOffset - _mountItemsPerPage);
                ImGui.SameLine();
                ImGui.Text(T("{0}-{1} of {2}", _mountDisplayOffset + 1, Math.Min(_mountDisplayOffset + _mountItemsPerPage, total), total));
                ImGui.SameLine();
                if (ImGui.Button(T("Next")) && _mountDisplayOffset < maxOffset)
                    _mountDisplayOffset = Math.Min(maxOffset, _mountDisplayOffset + _mountItemsPerPage);

                ImGui.EndPopup();
            }

            bool mountOutside = C.UseMountOutsideMission;
            if (ImGui.Checkbox(T("Use mount outside mission"), ref mountOutside))
            { C.UseMountOutsideMission = mountOutside; C.Save(); }

            bool mountInMission = C.UseMountInMission;
            if (ImGui.Checkbox(T("Use mount in mission"), ref mountInMission))
            { C.UseMountInMission = mountInMission; C.Save(); }

            float minRange = C.MountRadius;
            ImGui.SetNextItemWidth(100);
            if (ImGui.DragFloat(T("Minimum Mounting Range"), ref minRange, 1))
            { C.MountRadius = minRange; C.Save(); }
            ImGui.SameLine();
            ImGui.Checkbox(T("Visualize radius"), ref _visualizeRadius);

            float dismount = C.DismountRadius;
            ImGui.SetNextItemWidth(100);
            if (ImGui.DragFloat(T("Dismount Target Range"), ref dismount, 1))
            { C.DismountRadius = dismount; C.Save(); }
            ImGui.SameLine();
            ImGui.Checkbox(T("Visualize Dismount Radius"), ref _visualizeDismountRadius);

            // Pictomancy visualisation (always uses resolved values)
            using (var drawList = PctService.Draw())
            {
                if (drawList == null) return;
                var playerPos = Player.Position;
                if (_visualizeRadius)
                    PctService.VfxRenderer.AddCircle("Mount_Radius Circle", playerPos,
                        C.MountRadius, Utils.FromUintABGR(2616716297));
                if (_visualizeDismountRadius)
                    PctService.VfxRenderer.AddCircle("Dismount_Radius Circle", playerPos,
                        C.DismountRadius, Utils.FromUintABGR(2601121571));
            }
        }

        private static unsafe void OpenMountPopup()
        {
            _availableMounts.Clear();
            _availableMounts[0] = T("Mount Roulette");
            var mountSheet = Svc.Data.GetExcelSheet<Mount>();
            foreach (var mountItem in mountSheet)
            {
                if (!PlayerState.Instance()->IsMountUnlocked(mountItem.RowId)) continue;
                string name = System.Globalization.CultureInfo.CurrentCulture.TextInfo
                    .ToTitleCase(mountItem.Singular.ToString().ToLower());
                _availableMounts[mountItem.RowId] = name;
            }
            _mountSearchText = "";
            _mountDisplayOffset = 0;
            ImGui.OpenPopup("Mount Options");
        }

        // -------------------------------------------------------------------------
        // Personal return spot (where crafter missions go back to)
        // -------------------------------------------------------------------------
        private static void PersonalReturnSpot()
        {
            ImGuiEx.IconWithText(FontAwesomeIcon.MapPin, T("Crafting Return Spot"));
            ImGui.Dummy(new(0, 5));

            DrawReturnSpot("cfg", C.PersonalReturnSpot, v => C.PersonalReturnSpot = v, C.CrafterLocations,
                CharacterConfigs.ActiveCid != 0 && Player.Available ? null : T("Only the currently logged-in character can set its location"));
        }

        private static void DrawReturnSpot(string id, bool enabled, Action<bool> setEnabled, Dictionary<uint, Vector3> locations, string? setDisabledReason)
        {
            if (ImGui.Checkbox(T("Use personal return spots") + $"##returnSpot_{id}", ref enabled))
            {
                setEnabled(enabled);
                C.Save();
            }
            if (!enabled)
                return;

            var territory = Player.Territory.RowId;
            bool hasLocation = locations.TryGetValue(territory, out var location);

            ImGui.SameLine();
            using (ImRaii.Disabled(setDisabledReason != null))
            {
                if (ImGui.Button((hasLocation ? T("Set to current location") : T("Add Location")) + $"##returnSpotSet_{id}"))
                {
                    locations[territory] = Player.Position;
                    C.Save();
                }
            }
            if (setDisabledReason != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(setDisabledReason);

            ImGui.SameLine();
            ImGui.Text(hasLocation ? $"({location.X:N1}, {location.Y:N1}, {location.Z:N1})" : T("No location set"));
        }

        // -------------------------------------------------------------------------
        // Relic Job Swap
        // -------------------------------------------------------------------------
        private static void RelicJobSwap()
        {
            ImGuiEx.IconWithText(FontAwesomeIcon.Toolbox, T("Class Swap"));
            ImGui.Dummy(new(0, 5));
            bool swapJobs = C.Relic_SwapJob;
            if (ImGui.Checkbox(T("Swap jobs when turning in relic"), ref swapJobs))
            { 
                C.Relic_SwapJob = swapJobs; 
                C.Save(); 
            }

            string currentJobName = T(BattleJobs.FirstOrDefault(x => x.Value == C.Relic_BattleJob).Key ?? "None");
            ImGui.SetNextItemWidth(200);
            if (ImGui.BeginCombo(T("Battle Job") + "##relicJob", currentJobName))
            {
                foreach (var (jobName, jobId) in BattleJobs)
                {
                    bool sel = C.Relic_BattleJob == jobId;
                    if (ImGui.Selectable(T(jobName), sel))
                    { 
                        C.Relic_BattleJob = jobId; 
                        C.Save(); 
                    }
                    if (sel) 
                        ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }

            bool useStylist = C.Relic_Stylist;
            if (ImGui.Checkbox(T("Use Gearsetter to re-equip recommended gear"), ref useStylist))
            {
                C.Relic_Stylist = useStylist;
                C.Save();
            }
        }

        // -------------------------------------------------------------------------
        // Battle job lookup table
        // -------------------------------------------------------------------------
        private static readonly Dictionary<string, uint> BattleJobs = new()
        {
            // Tanks
            { "Paladin",    19 }, { "Warrior",     21 }, { "Dark Knight", 32 }, { "Gunbreaker",  37 },
            // Healers
            { "White Mage", 24 }, { "Scholar",     28 }, { "Astrologian", 33 }, { "Sage",        40 },
            // Melee DPS
            { "Monk",       20 }, { "Dragoon",     22 }, { "Ninja",       30 }, { "Samurai",     34 },
            { "Reaper",     39 }, { "Viper",       41 },
            // Physical Ranged DPS
            { "Bard",       23 }, { "Machinist",   31 }, { "Dancer",      38 },
            // Magical Ranged DPS
            { "Black Mage", 25 }, { "Summoner",    27 }, { "Red Mage",    35 }, { "Pictomancer", 42 },
        };
    }
}

