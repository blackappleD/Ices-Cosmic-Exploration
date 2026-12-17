namespace ICE.Utilities.ImGuiTools;

public static partial class ImGui_Ice
{
    private static uint sliderEditId;
    private static string sliderEditBuffer = string.Empty;
    private static bool sliderEditFocusPending;
    private static int sliderEditLastFrame;
    private static int sliderPreClickValue;

    /// <summary>
    /// SliderInt that switches into a numeric text box when double-clicked.
    /// Enter or losing focus commits the typed number (clamped to min..max); Escape cancels.
    /// </summary>
    public static bool SliderIntEditable(string label, ref int v, int min, int max, string format = "%d")
    {
        var id = ImGui.GetID(label);
        var frame = ImGui.GetFrameCount();

        // Edit box was not drawn last frame (page switched / window closed) -> drop edit state
        if (sliderEditId == id && sliderEditLastFrame < frame - 1)
            sliderEditId = 0;

        if (sliderEditId == id)
        {
            sliderEditLastFrame = frame;
            if (sliderEditFocusPending)
            {
                ImGui.SetKeyboardFocusHere();
                sliderEditFocusPending = false;
            }

            bool enter = ImGui.InputText(label + "##sliderEdit", ref sliderEditBuffer, 16,
                ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
            bool deactivated = ImGui.IsItemDeactivated();

            if (enter || deactivated)
            {
                sliderEditId = 0;
                if (!ImGui.IsKeyPressed(ImGuiKey.Escape) && int.TryParse(sliderEditBuffer.Trim(), out var parsed))
                {
                    parsed = Math.Clamp(parsed, min, Math.Max(min, max));
                    if (parsed != v)
                    {
                        v = parsed;
                        return true;
                    }
                }
            }
            return false;
        }

        int before = v;
        bool changed = ImGui.SliderInt(label, ref v, min, max, format);
        // Remember the value from before the first click; the second click of a double-click must not overwrite it
        if (ImGui.IsItemActivated() && !ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            sliderPreClickValue = before;

        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            // The clicks of the double-click moved the slider; restore the value it had before
            v = sliderPreClickValue;
            changed = true;
            sliderEditId = id;
            sliderEditBuffer = v.ToString();
            sliderEditFocusPending = true;
            sliderEditLastFrame = frame;
        }

        return changed;
    }
}
