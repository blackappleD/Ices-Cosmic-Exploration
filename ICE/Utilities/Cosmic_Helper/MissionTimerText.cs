using System.Globalization;
using System.Text.RegularExpressions;

namespace ICE.Utilities.Cosmic_Helper;

internal static partial class MissionTimerText
{
    // Match the remaining/total time pair, including clients using full-width separators.
    [GeneratedRegex(@"(?<![\d:：])(?<minutes>[0-9]{1,3})[:：](?<seconds>[0-5][0-9])\s*[/／]\s*(?<totalMinutes>[0-9]{1,3})[:：](?<totalSeconds>[0-5][0-9])(?![\d:：])")]
    private static partial Regex TimerPattern();

    internal static bool? IsTimedOut(string text)
    {
        var match = TimerPattern().Match(text);
        if (!match.Success)
            return null;

        int Number(string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
        var remaining = Number("minutes") * 60 + Number("seconds");
        var total = Number("totalMinutes") * 60 + Number("totalSeconds");
        return total > 0 && remaining <= total ? remaining == 0 : null;
    }
}
