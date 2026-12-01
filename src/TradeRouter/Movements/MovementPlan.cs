using System.Collections.ObjectModel;
using TradeRouter.Common;

namespace TradeRouter.Movements;

/// <summary>
/// A typed endpoint in a movement plan. The factory method records both the location code and its transport role.
/// </summary>
public sealed class Waypoint
{
    internal Location Location { get; }

    /// <summary>The endpoint's declared transport role.</summary>
    public WaypointKind Kind { get; }

    /// <summary>The endpoint's UN/LOCODE, or null for a coordinate-only waypoint.</summary>
    public string? Code => Location.Code;

    private Waypoint(Location location, WaypointKind kind)
    {
        Location = location;
        Kind = kind;
    }

    /// <summary>Creates a general place identified by UN/LOCODE.</summary>
    public static Waypoint Place(string unLocode) => FromCode(unLocode, WaypointKind.Place);

    /// <summary>Creates a maritime port identified by UN/LOCODE.</summary>
    public static Waypoint Port(string unLocode) => FromCode(unLocode, WaypointKind.Port);

    /// <summary>Creates an airport identified by UN/LOCODE.</summary>
    public static Waypoint Airport(string unLocode) => FromCode(unLocode, WaypointKind.Airport);

    /// <summary>Creates a rail station identified by UN/LOCODE.</summary>
    public static Waypoint Station(string unLocode) => FromCode(unLocode, WaypointKind.Station);

    /// <summary>Creates a transport terminal identified by UN/LOCODE.</summary>
    public static Waypoint Terminal(string unLocode) => FromCode(unLocode, WaypointKind.Terminal);

    /// <summary>Creates a depot identified by UN/LOCODE.</summary>
    public static Waypoint Depot(string unLocode) => FromCode(unLocode, WaypointKind.Depot);

    /// <summary>Creates an unclassified waypoint at an exact coordinate.</summary>
    public static Waypoint At(Coordinate coordinate, string? name = null) =>
        new(Location.FromCoordinate(coordinate, name), WaypointKind.Unspecified);

    /// <summary>Creates a typed waypoint from a location supplied by the caller.</summary>
    public static Waypoint From(Location location, WaypointKind kind = WaypointKind.Unspecified)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown waypoint kind.");
        return new Waypoint(location, kind);
    }

    private static Waypoint FromCode(string unLocode, WaypointKind kind) =>
        new(Location.FromCode(unLocode), kind);
}

/// <summary>
/// An immutable, fluent description of a multi-leg movement: one or more pickup runs, main carriage, then one or more
/// delivery runs.
/// </summary>
/// <example>
/// <code>
/// var plan = MovementPlan
///     .FromPickups(
///         // Run 1: single collection, GBMNC straight to the hub
///         PickupRun.CollectFrom(Waypoint.Place("GBMNC"), kg: 450)
///             .To(Waypoint.Port("GBFXT"), TransportMode.Road),
///
///         // Run 2: milk run, collects at GBBHM, then GBCVT, then to the hub
///         PickupRun.CollectFrom(Waypoint.Place("GBBHM"), kg: 1200)                  // first collection
///             .CollectFrom(Waypoint.Place("GBCVT"), TransportMode.Road, kg: 830)    // second collection
///             .To(Waypoint.Port("GBFXT"), TransportMode.Road))                      // into the hub
///
///     // Main carriage from the hub
///     .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
///
///     .DeliverToEach(
///         // Run 1: single drop, CNSHA straight to CNSZX
///         DeliveryRun.DropAt(Waypoint.Place("CNSZX"), TransportMode.Road),
///
///         // Run 2: multi-drop, CNSHA to CNHGH, then on to CNNGB
///         DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road)       // first drop
///                    .DropAt(Waypoint.Place("CNNGB"), TransportMode.Road));     // second drop
/// </code>
/// </example>
public sealed class MovementPlan
{
    private readonly ReadOnlyCollection<MovementLeg> _legs;
    private readonly Waypoint _current;
    private readonly bool _isComplete;

    /// <summary>The legs added to the plan so far.</summary>
    public IReadOnlyList<MovementLeg> Legs => _legs;

    private MovementPlan(Waypoint current, IEnumerable<MovementLeg> legs, bool isComplete)
    {
        _current = current;
        _legs = new List<MovementLeg>(legs).AsReadOnly();
        _isComplete = isComplete;
    }

    /// <summary>Starts a movement plan at the given waypoint.</summary>
    public static MovementPlan From(Waypoint origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        return new MovementPlan(origin, [], isComplete: false);
    }

    /// <summary>
    /// Starts a movement plan with one or more pickup runs, one per truck or other vehicle. Every run must end at the
    /// same hub, where the next leg, usually main carriage, starts. Runs are named "1", "2" and so on in the order
    /// given.
    /// </summary>
    public static MovementPlan FromPickups(params PickupRun[] runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        if (runs.Length == 0)
            throw new ArgumentException("At least one pickup run is needed.", nameof(runs));

        var legs = new List<MovementLeg>();
        Waypoint? hub = null;
        for (int r = 0; r < runs.Length; r++)
        {
            var run = runs[r] ?? throw new ArgumentException($"Pickup run {r + 1} is null.", nameof(runs));
            var end = run.Hub ?? throw new ArgumentException(
                $"Pickup run {r + 1} has no hub. End it with To(hub, mode).", nameof(runs));
            if (hub is not null && !SamePlace(hub, end.Waypoint))
                throw new ArgumentException(
                    $"Pickup run {r + 1} ends at {Describe(end.Waypoint)}, but pickup run 1 ends at {Describe(hub)}. Every pickup run must end at the same hub.",
                    nameof(runs));
            hub ??= end.Waypoint;

            string name = (r + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var stops = run.Stops;
            for (int i = 0; i < stops.Count; i++)
            {
                var from = stops[i];
                var (to, mode) = i + 1 < stops.Count ? (stops[i + 1].Waypoint, stops[i + 1].Mode) : (end.Waypoint, end.Mode);
                legs.Add(new MovementLeg(from.Waypoint.Location, to.Location, mode, LegKind.Pickup, from.Waypoint.Kind, to.Kind)
                {
                    Run = name,
                    StopKg = from.Kg,
                    StopTeu = from.Teu
                });
            }
        }

        return new MovementPlan(hub!, legs, isComplete: false);
    }

    /// <summary>
    /// Adds a first-mile pickup leg. Calling it again before any other leg makes one pickup run with several stops,
    /// such as a milk run. Use <see cref="FromPickups"/> for pickups by separate trucks.
    /// </summary>
    public MovementPlan PickupTo(Waypoint destination, TransportMode by)
    {
        if (_legs.Any(leg => leg.Kind != LegKind.Pickup || leg.Run is not null))
            throw new InvalidOperationException(
                "Pickup legs must be the first legs in a movement plan, and PickupTo cannot follow FromPickups.");
        return Append(destination, by, LegKind.Pickup, completesPlan: false);
    }

    /// <summary>Adds a main-carriage leg from the previous destination.</summary>
    public MovementPlan ThenTo(Waypoint destination, TransportMode by)
    {
        if (_legs.Any(leg => leg.Kind == LegKind.Delivery))
            throw new InvalidOperationException("No leg can be added after the delivery leg.");
        return Append(destination, by, LegKind.Main, completesPlan: false);
    }

    /// <summary>
    /// Adds a final delivery leg. Calling it again makes one delivery run with several drops, a multi-drop. Use
    /// <see cref="DeliverToEach"/> for deliveries by separate trucks.
    /// </summary>
    public MovementPlan DeliverTo(Waypoint destination, TransportMode by) =>
        Append(destination, by, LegKind.Delivery, completesPlan: false);

    /// <summary>
    /// Adds one or more delivery runs, one per truck or other vehicle, each starting where the plan has reached and
    /// completes the plan. Runs are named "1", "2" and so on in the order given.
    /// </summary>
    public MovementPlan DeliverToEach(params DeliveryRun[] runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        if (runs.Length == 0)
            throw new ArgumentException("At least one delivery run is needed.", nameof(runs));
        if (_isComplete || _legs.Any(leg => leg.Kind == LegKind.Delivery))
            throw new InvalidOperationException("No leg can be added after the delivery leg.");

        var legs = new List<MovementLeg>(_legs);
        Waypoint last = _current;
        for (int r = 0; r < runs.Length; r++)
        {
            var run = runs[r] ?? throw new ArgumentException($"Delivery run {r + 1} is null.", nameof(runs));
            string name = (r + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var from = _current;
            foreach (var stop in run.Stops)
            {
                legs.Add(new MovementLeg(from.Location, stop.Waypoint.Location, stop.Mode, LegKind.Delivery, from.Kind, stop.Waypoint.Kind)
                {
                    Run = name,
                    StopKg = stop.Kg,
                    StopTeu = stop.Teu
                });
                from = stop.Waypoint;
            }
            last = from;
        }

        return new MovementPlan(last, legs, isComplete: true);
    }

    private MovementPlan Append(Waypoint destination, TransportMode mode, LegKind kind, bool completesPlan)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (_isComplete)
            throw new InvalidOperationException("No leg can be added after the delivery leg.");
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown transport mode.");

        var leg = new MovementLeg(
            _current.Location,
            destination.Location,
            mode,
            kind,
            _current.Kind,
            destination.Kind);
        var legs = new List<MovementLeg>(_legs) { leg };
        return new MovementPlan(destination, legs, completesPlan);
    }

    private static bool SamePlace(Waypoint a, Waypoint b) =>
        a.Code is not null && b.Code is not null
            ? string.Equals(a.Code, b.Code, StringComparison.OrdinalIgnoreCase)
            : a.Location.Coordinate is { } ca && b.Location.Coordinate is { } cb ? ca.Equals(cb) : true;

    private static string Describe(Waypoint waypoint) => waypoint.Location.ToString();
}

/// <summary>One stop on a pickup or delivery run, with the mode used to reach it and the cargo handled there.</summary>
internal readonly record struct RunStop(Waypoint Waypoint, TransportMode Mode, double? Kg, double? Teu);

/// <summary>
/// One pickup run: a truck, or other vehicle, collecting at one or more stops and taking the cargo to the hub where
/// main carriage starts. One <c>CollectFrom</c> is a direct collection; several are a milk run, in the order given.
/// Pass runs to <see cref="MovementPlan.FromPickups"/>. Instances are immutable.
/// </summary>
public sealed class PickupRun
{
    internal IReadOnlyList<RunStop> Stops { get; }

    internal (Waypoint Waypoint, TransportMode Mode)? Hub { get; }

    private PickupRun(IReadOnlyList<RunStop> stops, (Waypoint, TransportMode)? hub)
    {
        Stops = stops;
        Hub = hub;
    }

    /// <summary>Starts a pickup run with its first collection.</summary>
    /// <param name="origin">Where the run starts and makes its first collection.</param>
    /// <param name="kg">Cargo weight collected here, in kilograms.</param>
    /// <param name="teu">Containers collected here, in TEU, for a full-container pickup.</param>
    public static PickupRun CollectFrom(Waypoint origin, double? kg = null, double? teu = null)
    {
        ArgumentNullException.ThrowIfNull(origin);
        RunCargo.Validate(kg, teu);
        // The first stop is not reached by any mode; the value is never read.
        return new PickupRun([new RunStop(origin, TransportMode.Road, kg, teu)], hub: null);
    }

    /// <summary>Adds another collection to the run, reached from the previous stop by <paramref name="by"/>.</summary>
    /// <param name="stop">Where the next collection is made.</param>
    /// <param name="by">Mode used from the previous stop to this one.</param>
    /// <param name="kg">Cargo weight collected here, in kilograms.</param>
    /// <param name="teu">Containers collected here, in TEU, for a full-container pickup.</param>
    public PickupRun CollectFrom(Waypoint stop, TransportMode by, double? kg = null, double? teu = null)
    {
        ArgumentNullException.ThrowIfNull(stop);
        RunCargo.ValidateMode(by);
        RunCargo.Validate(kg, teu);
        if (Hub is not null)
            throw new InvalidOperationException("No collection can be added after the run has gone to the hub.");
        return new PickupRun([.. Stops, new RunStop(stop, by, kg, teu)], hub: null);
    }

    /// <summary>Ends the run at the hub where main carriage starts, reached from the last stop by <paramref name="by"/>.</summary>
    public PickupRun To(Waypoint hub, TransportMode by)
    {
        ArgumentNullException.ThrowIfNull(hub);
        RunCargo.ValidateMode(by);
        if (Hub is not null)
            throw new InvalidOperationException("The run already ends at a hub.");
        return new PickupRun(Stops, (hub, by));
    }
}

/// <summary>
/// One delivery run: a truck, or other vehicle, leaving the hub where main carriage ends and dropping at one or more
/// stops. One <c>DropAt</c> is a direct delivery; several are a multi-drop, in the order given. Pass runs to
/// <see cref="MovementPlan.DeliverToEach"/>. Instances are immutable.
/// </summary>
public sealed class DeliveryRun
{
    internal IReadOnlyList<RunStop> Stops { get; }

    private DeliveryRun(IReadOnlyList<RunStop> stops) => Stops = stops;

    /// <summary>Starts a delivery run with its first drop, reached from the hub by <paramref name="by"/>.</summary>
    /// <param name="stop">Where the first drop is made.</param>
    /// <param name="by">Mode used from the hub to this stop.</param>
    /// <param name="kg">Cargo weight dropped here, in kilograms.</param>
    /// <param name="teu">Containers dropped here, in TEU, for a full-container delivery.</param>
    public static DeliveryRun DropAt(Waypoint stop, TransportMode by, double? kg = null, double? teu = null) =>
        new([CreateStop(stop, by, kg, teu)]);

    internal DeliveryRun Then(Waypoint stop, TransportMode by, double? kg, double? teu) =>
        new([.. Stops, CreateStop(stop, by, kg, teu)]);

    private static RunStop CreateStop(Waypoint stop, TransportMode by, double? kg, double? teu)
    {
        ArgumentNullException.ThrowIfNull(stop);
        RunCargo.ValidateMode(by);
        RunCargo.Validate(kg, teu);
        return new RunStop(stop, by, kg, teu);
    }
}

/// <summary>
/// Adds further drops to a <see cref="DeliveryRun"/>. C# cannot give a type a static and an instance method with the
/// same parameters, so the instance form of <c>DropAt</c> is an extension method.
/// </summary>
public static class DeliveryRunExtensions
{
    /// <summary>Adds another drop to the run, reached from the previous stop by <paramref name="by"/>.</summary>
    /// <param name="run">The run so far.</param>
    /// <param name="stop">Where the next drop is made.</param>
    /// <param name="by">Mode used from the previous stop to this one.</param>
    /// <param name="kg">Cargo weight dropped here, in kilograms.</param>
    /// <param name="teu">Containers dropped here, in TEU, for a full-container delivery.</param>
    public static DeliveryRun DropAt(this DeliveryRun run, Waypoint stop, TransportMode by, double? kg = null, double? teu = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Then(stop, by, kg, teu);
    }
}

internal static class RunCargo
{
    public static void ValidateMode(TransportMode mode)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown transport mode.");
    }

    public static void Validate(double? kg, double? teu)
    {
        if (kg is { } weight && (!double.IsFinite(weight) || weight <= 0))
            throw new ArgumentOutOfRangeException(nameof(kg), weight, "Stop weight must be finite and positive.");
        if (teu is { } count && (!double.IsFinite(count) || count <= 0))
            throw new ArgumentOutOfRangeException(nameof(teu), count, "Stop TEU count must be finite and positive.");
    }
}
