using System.Collections.ObjectModel;
using TradeRouter.Common;
using TradeRouter.Spatial;

namespace TradeRouter.Locations;

/// <summary>
/// The UN/LOCODEs with the airport function and a coordinate, indexed spatially, as <see cref="Ports.PortDatabase"/>
/// holds the sea ports. UNECE gives the airport function to some city codes that share their IATA code with the
/// airport, such as Rotterdam (NLRTM), so those cities are airports here too, placed at the city.
/// </summary>
public sealed class AirportDatabase
{
    private readonly ReadOnlyCollection<UnLocode> _airports;
    private readonly Dictionary<string, UnLocode> _byCode;
    private readonly KdTree<UnLocode> _kdTree;

    /// <summary>Number of airports.</summary>
    public int Count => _airports.Count;

    /// <summary>Every airport, ordered by code.</summary>
    public IReadOnlyList<UnLocode> All => _airports;

    /// <summary>
    /// Initializes a new instance over the given entries, keeping those with the airport function and a coordinate.
    /// Later duplicates replace earlier ones; codes are matched case-insensitively.
    /// </summary>
    public AirportDatabase(IEnumerable<UnLocode> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _byCode = new Dictionary<string, UnLocode>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry);
            string code = entry.Code.Trim();
            if (entry.IsAirport && entry.Coordinate.HasValue)
                _byCode[code] = entry;
            else
                _byCode.Remove(code);
        }

        _airports = Array.AsReadOnly(_byCode.Values
            .OrderBy(entry => entry.Code.Trim().ToUpperInvariant(), StringComparer.Ordinal)
            .ToArray());
        // One point per position, holding the lowest code there, so airports that share a position resolve by
        // rule rather than by the tree's layout. Adding 0.0 folds -0.0 into 0.0.
        _kdTree = new KdTree<UnLocode>(_airports
            .GroupBy(airport => (airport.Coordinate.GetValueOrDefault().Longitude + 0.0, airport.Coordinate.GetValueOrDefault().Latitude + 0.0))
            .Select(position => (position.First().Coordinate.GetValueOrDefault(), position.First())));
    }

    /// <summary>Builds the airport database from a UN/LOCODE list.</summary>
    public static AirportDatabase FromUnLocodes(UnLocodeDatabase unLocodes)
    {
        ArgumentNullException.ThrowIfNull(unLocodes);
        return new AirportDatabase(unLocodes.Entries);
    }

    /// <summary>Gets an airport by its UN/LOCODE, case-insensitively, or null when the code is not an airport.</summary>
    public UnLocode? GetByCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return _byCode.TryGetValue(code.Trim(), out var airport) ? airport : null;
    }

    /// <summary>
    /// Finds the airport nearest to a geographic coordinate, or null when there are none. Of airports that share a
    /// position, the one with the lowest code is returned.
    /// </summary>
    public UnLocode? FindNearestAirport(Coordinate coordinate) => _kdTree.Query(coordinate)?.Value;
}
