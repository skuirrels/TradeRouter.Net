using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TradeRouter.Movements;

/// <summary>
/// Parses leg lines in the form
/// <c>[Pickup|Delivery][[run]] [from] [port|place|airport|station|terminal|depot] CODE to [...] CODE MODE [N kg] [N TEU]</c>.
/// Mode and kind words are validated against <see cref="TransportModeExtensions"/>. A run label in square brackets,
/// such as <c>Pickup[A]</c>, sets <see cref="MovementLeg.Run"/>; a trailing weight or TEU count, in either order, sets
/// <see cref="MovementLeg.StopKg"/> or <see cref="MovementLeg.StopTeu"/>, the cargo collected at the start of a pickup
/// leg or dropped at the end of a delivery leg.
/// </summary>
public static partial class MovementParser
{
    [GeneratedRegex(
        @"^\s*(?:(?<kind>[a-z]+)(?:\[(?<run>[^\[\]]+)\])?\s+)??(?:from\s+)?(?:(?<from_kind>port|place|airport|station|terminal|depot)\s+)?(?<from>[A-Z]{2}[A-Z0-9]{3})\s+to\s+(?:(?<to_kind>port|place|airport|station|terminal|depot)\s+)?(?<to>[A-Z]{2}[A-Z0-9]{3})\s+(?<mode>[a-z]+)(?:\s+(?<kg>(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?)\s*kg)?(?:\s+(?<teu>(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?)\s*teu)?(?:\s+(?<kg>(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?)\s*kg)?\s*\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LegLine();

    private const string ExpectedForm = "[Pickup|Delivery][[run]] [port|place|airport|station|terminal|depot] CODE to [port|place|airport|...] CODE Sea|Road|Rail|Air [N kg] [N TEU], weight and TEU in either order";

    /// <summary>
    /// Parses one leg per non-blank line. Throws <see cref="FormatException"/> naming the first line, by its
    /// position in the input text, that does not parse.
    /// </summary>
    public static List<MovementLeg> Parse(string legsText)
    {
        ArgumentNullException.ThrowIfNull(legsText);

        var legs = new List<MovementLeg>();
        var lines = legsText.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r').Trim();
            if (line.Length == 0)
                continue;

            var leg = ParseLine(line, i + 1);
            legs.Add(leg);
        }

        if (legs.Count == 0)
            throw new FormatException("No legs found.");

        return legs;
    }

    /// <summary>
    /// Parses a single leg line, returning null when it is not a recognised leg.
    /// </summary>
    public static MovementLeg? TryParseLine(string line)
    {
        try
        {
            return string.IsNullOrWhiteSpace(line) ? null : ParseLine(line.Trim(), lineNumber: 1);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static MovementLeg ParseLine(string line, int lineNumber)
    {
        // Adjacent whitespace patterns backtrack quadratically over a long run of spaces, so a padded line that does
        // not parse could take seconds to reject. Every run of whitespace is one separator to the pattern anyway.
        var match = LegLine().Match(CollapseWhitespace(line));
        if (!match.Success)
            throw new FormatException($"Line {lineNumber} is not a recognised leg: \"{line}\". Expected \"{ExpectedForm}\".");

        var kind = LegKind.Main;
        var kindGroup = match.Groups["kind"];
        if (kindGroup.Success && !TransportModeExtensions.TryParseKind(kindGroup.Value, out kind))
            throw new FormatException($"Line {lineNumber}: unknown leg kind \"{kindGroup.Value}\". Expected Pickup, Delivery or Main.");

        if (match.Groups["kg"].Captures.Count > 1)
            throw new FormatException($"Line {lineNumber} gives a stop weight twice: \"{line}\".");

        var modeText = match.Groups["mode"].Value;
        if (!TransportModeExtensions.TryParseMode(modeText, out var mode))
            throw new FormatException($"Line {lineNumber}: unknown transport mode \"{modeText}\". Expected Sea, Road, Rail or Air.");

        return new MovementLeg(
            match.Groups["from"].Value,
            match.Groups["to"].Value,
            mode,
            kind,
            ParseWaypointKind(match.Groups["from_kind"].Value),
            ParseWaypointKind(match.Groups["to_kind"].Value))
        {
            Run = match.Groups["run"].Success ? match.Groups["run"].Value.Trim() : null,
            StopKg = ParseAmount(match.Groups["kg"], lineNumber, "kg"),
            StopTeu = ParseAmount(match.Groups["teu"], lineNumber, "TEU")
        };
    }

    private static string CollapseWhitespace(string line)
    {
        var collapsed = new System.Text.StringBuilder(line.Length);
        bool inWhitespace = false;
        foreach (char c in line)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!inWhitespace)
                    collapsed.Append(' ');
                inWhitespace = true;
            }
            else
            {
                collapsed.Append(c);
                inWhitespace = false;
            }
        }
        return collapsed.ToString();
    }

    private static double? ParseAmount(Group group, int lineNumber, string unit)
    {
        if (!group.Success)
            return null;
        // The pattern only admits commas in groups of three, so a typo such as "12,00" fails to match.
        if (!double.TryParse(group.Value, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out double amount) || amount <= 0)
            throw new FormatException($"Line {lineNumber}: \"{group.Value} {unit}\" is not a positive amount.");
        return amount;
    }

    private static WaypointKind ParseWaypointKind(string value) => value.ToLowerInvariant() switch
    {
        "" => WaypointKind.Unspecified,
        "place" => WaypointKind.Place,
        "port" => WaypointKind.Port,
        "airport" => WaypointKind.Airport,
        "station" => WaypointKind.Station,
        "terminal" => WaypointKind.Terminal,
        "depot" => WaypointKind.Depot,
        _ => throw new UnreachableException()
    };
}
