namespace TradeRouter.Movements;

/// <summary>
/// One leg of a movement: from one location to another by one transport mode.
/// </summary>
public sealed class MovementLeg
{
    /// <summary>Start of the leg.</summary>
    public Location From { get; }

    /// <summary>End of the leg.</summary>
    public Location To { get; }

    /// <summary>Transport mode used for the leg.</summary>
    public TransportMode Mode { get; }

    /// <summary>Role of the leg within the movement.</summary>
    public LegKind Kind { get; }

    /// <summary>Declared semantic type of the start point.</summary>
    public WaypointKind FromKind { get; }

    /// <summary>Declared semantic type of the end point.</summary>
    public WaypointKind ToKind { get; }

    /// <summary>For an air leg, whether the cargo flies on a freighter or as belly freight; other modes ignore it.</summary>
    public AirCargoService AirService { get; }

    /// <summary>
    /// Name of the pickup or delivery run the leg belongs to: one truck, or other vehicle, making one or more stops.
    /// Pickup legs that share a run form one chain, such as a milk run collecting at several places; pickup runs with
    /// different names each end where main carriage starts. Delivery runs mirror this, each starting where main
    /// carriage ends. Legs without a name form a single run, as a single pickup or delivery always has. Main-carriage
    /// legs cannot belong to a run. Names are compared ordinally.
    /// </summary>
    public string? Run { get; init; }

    /// <summary>
    /// Cargo weight in kilograms handled at this leg's stop: collected at <see cref="From"/> on a pickup leg, or
    /// dropped at <see cref="To"/> on a delivery leg. The load on each leg of a run is worked out from its stops, so
    /// it grows along a milk run and shrinks along a multi-drop. Stops without a weight share whatever is left of the
    /// movement's total weight equally. Main-carriage legs take their cargo from the movement and cannot set it.
    /// </summary>
    public double? StopKg { get; init; }

    /// <summary>
    /// Container count in TEU handled at this leg's stop, for a full-container pickup or drop. Works like
    /// <see cref="StopKg"/>, except that a stop without one carries no containers: the movement's TEU count is not
    /// shared across stops, because collections and drops are usually loose cargo.
    /// </summary>
    public double? StopTeu { get; init; }

    /// <summary>
    /// Initializes a new leg.
    /// </summary>
    public MovementLeg(
        Location from,
        Location to,
        TransportMode mode,
        LegKind kind = LegKind.Main,
        WaypointKind fromKind = WaypointKind.Unspecified,
        WaypointKind toKind = WaypointKind.Unspecified,
        AirCargoService airService = AirCargoService.Unknown)
    {
        From = from ?? throw new ArgumentNullException(nameof(from));
        To = to ?? throw new ArgumentNullException(nameof(to));
        Mode = mode;
        Kind = kind;
        FromKind = fromKind;
        ToKind = toKind;
        AirService = airService;
    }

    /// <summary>Convenience constructor from two location codes.</summary>
    public MovementLeg(
        string fromCode,
        string toCode,
        TransportMode mode,
        LegKind kind = LegKind.Main,
        WaypointKind fromKind = WaypointKind.Unspecified,
        WaypointKind toKind = WaypointKind.Unspecified,
        AirCargoService airService = AirCargoService.Unknown)
        : this(Location.FromCode(fromCode), Location.FromCode(toCode), mode, kind, fromKind, toKind, airService)
    {
    }

    /// <inheritdoc />
    public override string ToString() => Run is null
        ? $"{Kind} {From} to {To} {Mode}"
        : $"{Kind}[{Run}] {From} to {To} {Mode}";
}
