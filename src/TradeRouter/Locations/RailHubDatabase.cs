using System.Collections.ObjectModel;
using TradeRouter.Common;
using TradeRouter.Spatial;

namespace TradeRouter.Locations;

/// <summary>
/// A freight rail hub: an intermodal terminal where trailers and containers move between rail and road or ship, never
/// a passenger station.
/// </summary>
/// <param name="Id">The source's own identifier, stable across rebuilds of the data: "ntad-17" for NTAD's OBJECTID 17.</param>
/// <param name="Name">The terminal's name as the source gives it, such as "Chicago, IL - Corwith" or "Seaport".</param>
/// <param name="Country">Two-letter ISO country code.</param>
/// <param name="Code">The UN/LOCODE of the city the hub serves (USCHI for each Chicago terminal), or null when none was found.</param>
/// <param name="City">The city of the terminal's address, or null.</param>
/// <param name="State">The state or province of the terminal's address, or null.</param>
/// <param name="Railroads">The railroads serving the hub as the source writes them, such as "BNSF, UP via OYLO", or null.</param>
/// <param name="Coordinate">The terminal's position.</param>
public sealed record RailHub(
    string Id,
    string Name,
    string Country,
    string? Code,
    string? City,
    string? State,
    string? Railroads,
    Coordinate Coordinate);

/// <summary>
/// The freight rail hubs, indexed spatially, as <see cref="Ports.PortDatabase"/> holds the sea ports and
/// <see cref="AirportDatabase"/> the airports. The embedded hubs are the United States' rail TOFC/COFC terminals in
/// the BTS National Transportation Atlas Database.
/// </summary>
public sealed class RailHubDatabase
{
    private readonly ReadOnlyCollection<RailHub> _hubs;
    private readonly Dictionary<string, RailHub> _byId;
    private readonly Dictionary<string, ReadOnlyCollection<RailHub>> _byCode;
    private readonly KdTree<RailHub> _kdTree;

    /// <summary>Number of rail hubs.</summary>
    public int Count => _hubs.Count;

    /// <summary>Every rail hub, in the order first given.</summary>
    public IReadOnlyList<RailHub> All => _hubs;

    /// <summary>
    /// Initializes a new instance over the given hubs. A later hub with the same identifier replaces an earlier one
    /// in its place; identifiers and codes are matched case-insensitively.
    /// </summary>
    public RailHubDatabase(IEnumerable<RailHub> hubs)
    {
        ArgumentNullException.ThrowIfNull(hubs);
        _byId = new Dictionary<string, RailHub>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var hub in hubs)
        {
            ArgumentNullException.ThrowIfNull(hub);
            ArgumentException.ThrowIfNullOrWhiteSpace(hub.Id, nameof(hubs));
            string id = hub.Id.Trim();
            if (!_byId.ContainsKey(id))
                order.Add(id);
            _byId[id] = hub;
        }

        _hubs = Array.AsReadOnly(order.Select(id => _byId[id]).ToArray());
        _byCode = _hubs
            .Where(hub => !string.IsNullOrWhiteSpace(hub.Code))
            .GroupBy(hub => hub.Code!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => Array.AsReadOnly(group.ToArray()), StringComparer.OrdinalIgnoreCase);
        // One point per position, holding the first hub there, so hubs that share a position resolve by rule rather
        // than by the tree's layout. Adding 0.0 folds -0.0 into 0.0.
        _kdTree = new KdTree<RailHub>(_hubs
            .GroupBy(hub => (hub.Coordinate.Longitude + 0.0, hub.Coordinate.Latitude + 0.0))
            .Select(position => (position.First().Coordinate, position.First())));
    }

    /// <summary>Gets a rail hub by its identifier, case-insensitively, or null when there is none.</summary>
    public RailHub? GetById(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return _byId.TryGetValue(id.Trim(), out var hub) ? hub : null;
    }

    /// <summary>
    /// Gets the rail hubs serving the city a UN/LOCODE names, case-insensitively, in the order of <see cref="All"/>;
    /// empty when none does. A city can have several, as Chicago (USCHI) does.
    /// </summary>
    public IReadOnlyList<RailHub> GetByCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return _byCode.TryGetValue(code.Trim(), out var hubs) ? hubs : [];
    }

    /// <summary>
    /// Finds the rail hub nearest to a geographic coordinate, or null when there are none. Of hubs that share a
    /// position, the first in <see cref="All"/> is returned.
    /// </summary>
    public RailHub? FindNearestRailHub(Coordinate coordinate) => _kdTree.Query(coordinate)?.Value;
}
