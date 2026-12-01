using TradeRouter.GeoJson;

namespace TradeRouter.Movements;

/// <summary>
/// Routed result for one leg of a movement.
/// </summary>
public sealed class LegResult
{
    /// <summary>1-based position of the leg in the movement.</summary>
    public int Sequence { get; }

    /// <summary>The leg as requested.</summary>
    public MovementLeg Leg { get; }

    /// <summary>Resolved start location.</summary>
    public ResolvedLocation From { get; }

    /// <summary>Resolved end location.</summary>
    public ResolvedLocation To { get; }

    /// <summary>Route geometry and properties for the leg.</summary>
    public GeoJsonFeature Feature { get; }

    /// <summary>Leg length in the movement's units.</summary>
    public double Length => Feature.Properties.Length;

    /// <summary>Travelling time in hours, calculated according to the request's duration policy.</summary>
    public double DurationHours => Feature.Properties.DurationHours;

    /// <summary>Port time in hours: dwell at each end of a sea leg, zero for road, rail and air.</summary>
    public double PortHours => Feature.Properties.PortHours ?? 0.0;

    /// <summary>Normal sea-service operational allowance in hours, zero for non-sea legs.</summary>
    public double OperationalAllowanceHours => Feature.Properties.OperationalAllowanceHours ?? 0.0;

    /// <summary>Transshipment connection time before this leg in hours.</summary>
    public double ConnectionHours => Feature.Properties.ConnectionHours ?? 0.0;

    /// <summary>Rail terminal time in hours: origin and destination dwell on a rail leg, zero for other modes.</summary>
    public double RailTerminalHours => Feature.Properties.RailTerminalHours ?? 0.0;

    /// <summary>Time for changes between Class I railroads on a rail leg in hours, zero for other modes.</summary>
    public double RailInterchangeHours => Feature.Properties.RailInterchangeHours ?? 0.0;

    /// <summary>Border-crossing time on a rail leg in hours, zero for other modes.</summary>
    public double BorderHours => Feature.Properties.BorderHours ?? 0.0;

    /// <summary>Modelled minimum time in hours, including all configured allowances.</summary>
    public double TransitHours => Feature.Properties.TransitHours ?? DurationHours;

    /// <summary>Well-to-wheel CO2e intensity applied, in grams per tonne-kilometre.</summary>
    public double Co2eGramsPerTonneKm => Feature.Properties.Co2eGramsPerTonneKm ?? 0.0;

    /// <summary>CO2e per tonne of cargo for this leg, in kilograms.</summary>
    public double Co2eKgPerTonne => Feature.Properties.Co2eKgPerTonne ?? 0.0;

    /// <summary>
    /// CO2e rate per container in grams per TEU-kilometre, on sea, road and rail legs when the movement states a TEU
    /// count; see <see cref="GeoJson.TradeRouterProperties.Co2eGramsPerTeuKm"/>.
    /// </summary>
    public double? Co2eGramsPerTeuKm => Feature.Properties.Co2eGramsPerTeuKm;

    /// <summary>CO2e for this leg in kilograms, when the movement states a cargo weight or TEU count.</summary>
    public double? Co2eKg => Feature.Properties.Co2eKg;

    /// <summary>
    /// Basis of <see cref="Co2eKg"/>: "tonnes", "teu", or "teu_average_weight" when the leg was charged at the GLEC
    /// average of 10 t per TEU (no weight given, or a road or rail leg whose stated weight is below that average).
    /// </summary>
    public string? Co2eBasis => Feature.Properties.Co2eBasis;

    /// <summary>Name of the pickup or delivery run the leg belongs to, or null when it has none.</summary>
    public string? Run => Leg.Run;

    /// <summary>
    /// Cargo weight the leg was charged on, in kilograms: the load worked out from its run's stops, or the movement's
    /// weight. Null when neither gives a weight.
    /// </summary>
    public double? CargoKg { get; }

    /// <summary>Container count the leg was charged on, in TEU, or null when none applies.</summary>
    public double? CargoTeu { get; }

    internal LegResult(
        int sequence,
        MovementLeg leg,
        ResolvedLocation from,
        ResolvedLocation to,
        GeoJsonFeature feature,
        double? cargoKg = null,
        double? cargoTeu = null)
    {
        Sequence = sequence;
        Leg = leg;
        From = from;
        To = to;
        Feature = feature;
        CargoKg = cargoKg;
        CargoTeu = cargoTeu;
    }
}

/// <summary>
/// Routed result for one pickup or delivery run: the legs one truck, or other vehicle, covers between the hub and its
/// stops.
/// </summary>
public sealed class RunResult
{
    /// <summary><see cref="LegKind.Pickup"/> or <see cref="LegKind.Delivery"/>.</summary>
    public LegKind Kind { get; }

    /// <summary>The run's name, or null for the unnamed run.</summary>
    public string? Name { get; }

    /// <summary>The run's legs in travel order.</summary>
    public IReadOnlyList<LegResult> Legs { get; }

    /// <summary>Sum of the run's leg lengths.</summary>
    public double Length { get; }

    /// <summary>Modelled minimum hours for the run.</summary>
    public double TransitHours { get; }

    /// <summary>Sum of the run's leg CO2e per tonne of cargo, in kilograms.</summary>
    public double Co2eKgPerTonne { get; }

    /// <summary>Sum of the run's leg CO2e in kilograms, when its legs have a cargo weight or TEU count.</summary>
    public double? Co2eKg { get; }

    internal RunResult(LegKind kind, string? name, IReadOnlyList<LegResult> legs)
    {
        Kind = kind;
        Name = name;
        Legs = legs;
        Length = legs.Sum(leg => leg.Length);
        TransitHours = legs.Sum(leg => leg.TransitHours);
        Co2eKgPerTonne = legs.Sum(leg => leg.Co2eKgPerTonne);
        Co2eKg = legs.Any(leg => leg.Co2eKg.HasValue) ? legs.Sum(leg => leg.Co2eKg ?? 0.0) : null;
    }
}

/// <summary>
/// Routed result for a whole movement.
/// </summary>
public sealed class MovementResult
{
    /// <summary>Per-leg results in order.</summary>
    public IReadOnlyList<LegResult> Legs { get; }

    /// <summary>Unit identifier shared by every length in the result.</summary>
    public string Units { get; }

    /// <summary>Sum of leg lengths.</summary>
    public double TotalLength { get; }

    /// <summary>Sum of leg travelling hours along <see cref="CriticalPath"/>.</summary>
    public double TotalDurationHours { get; }

    /// <summary>Sum of port hours across sea legs along <see cref="CriticalPath"/>.</summary>
    public double TotalPortHours { get; }

    /// <summary>Sum of sea-service operational allowances along <see cref="CriticalPath"/>.</summary>
    public double TotalOperationalAllowanceHours { get; }

    /// <summary>Sum of transshipment connection hours along <see cref="CriticalPath"/>.</summary>
    public double TotalConnectionHours { get; }

    /// <summary>Sum of rail terminal hours along <see cref="CriticalPath"/>.</summary>
    public double TotalRailTerminalHours { get; }

    /// <summary>Sum of rail interchange hours along <see cref="CriticalPath"/>.</summary>
    public double TotalRailInterchangeHours { get; }

    /// <summary>Sum of rail border-crossing hours along <see cref="CriticalPath"/>.</summary>
    public double TotalBorderHours { get; }

    /// <summary>
    /// Modelled minimum hours for the movement: the slowest pickup run, then main carriage, then the slowest delivery
    /// run. For a movement that is one chain of legs, this is the sum over every leg.
    /// </summary>
    public double TotalTransitHours { get; }

    /// <summary>
    /// One-based sequences of the legs the time totals are taken along: every leg of a movement that is one chain,
    /// otherwise the slowest pickup run, main carriage and the slowest delivery run.
    /// </summary>
    public IReadOnlyList<int> CriticalPath { get; }

    /// <summary>The movement's pickup runs, then its delivery runs, in leg order.</summary>
    public IReadOnlyList<RunResult> Runs { get; }

    /// <summary>Length per transport mode.</summary>
    public IReadOnlyDictionary<TransportMode, double> LengthByMode { get; }

    /// <summary>
    /// CO2e per tonne of cargo, in kilograms, along the highest-emitting path: the pickup run with the most CO2e per
    /// tonne, then main carriage, then the delivery run with the most. A tonne of cargo travels only one pickup and one
    /// delivery run, so the runs are not added together. For a movement that is one chain of legs, this is the sum
    /// over every leg.
    /// </summary>
    public double TotalCo2eKgPerTonne { get; }

    /// <summary>Cargo weight in tonnes, when stated on the request.</summary>
    public double? CargoTonnes { get; }

    /// <summary>Container count in TEU, when stated on the request.</summary>
    public double? CargoTeu { get; }

    /// <summary>Sum of CO2e in kilograms over every leg, when a cargo weight or TEU count is stated.</summary>
    public double? TotalCo2eKg { get; }

    internal MovementResult(
        IReadOnlyList<LegResult> legs,
        string units,
        double? cargoTonnes,
        double? cargoTeu,
        MovementTopology topology)
    {
        Legs = legs;
        Units = units;
        CargoTonnes = cargoTonnes;
        CargoTeu = cargoTeu;

        var runs = new List<RunResult>(topology.PickupRuns.Count + topology.DeliveryRuns.Count);
        foreach (var run in topology.PickupRuns.Concat(topology.DeliveryRuns))
            runs.Add(new RunResult(run.Kind, run.Name, run.Legs.Select(index => legs[index]).ToArray()));
        Runs = runs;

        // Time follows the slowest run on each side; CO2e per tonne follows the highest-emitting one. The first run
        // wins a tie, so a movement that is one chain takes every leg in order.
        var slowestPickup = Slowest(runs, LegKind.Pickup, run => run.TransitHours);
        var slowestDelivery = Slowest(runs, LegKind.Delivery, run => run.TransitHours);
        var critical = PathThrough(slowestPickup, slowestDelivery);
        CriticalPath = critical.Select(leg => leg.Sequence).ToArray();

        // Summed in leg order, as earlier releases did, so a chain's total is unchanged to the last digit.
        double totalCo2ePerTonne = 0.0;
        foreach (var leg in PathThrough(
            Slowest(runs, LegKind.Pickup, run => run.Co2eKgPerTonne),
            Slowest(runs, LegKind.Delivery, run => run.Co2eKgPerTonne)))
        {
            totalCo2ePerTonne += leg.Co2eKgPerTonne;
        }

        double totalLength = 0.0;
        double totalCo2eKg = 0.0;
        bool anyAbsolute = false;
        var byMode = new Dictionary<TransportMode, double>(4);
        foreach (var leg in legs)
        {
            totalLength += leg.Length;
            if (leg.Co2eKg.HasValue)
            {
                totalCo2eKg += leg.Co2eKg.Value;
                anyAbsolute = true;
            }
            byMode.TryGetValue(leg.Leg.Mode, out double soFar);
            byMode[leg.Leg.Mode] = soFar + leg.Length;
        }

        double totalHours = 0.0;
        double totalPortHours = 0.0;
        double totalOperationalAllowanceHours = 0.0;
        double totalConnectionHours = 0.0;
        double totalRailTerminalHours = 0.0;
        double totalRailInterchangeHours = 0.0;
        double totalBorderHours = 0.0;
        double totalTransitHours = 0.0;
        foreach (var leg in critical)
        {
            totalHours += leg.DurationHours;
            totalPortHours += leg.PortHours;
            totalOperationalAllowanceHours += leg.OperationalAllowanceHours;
            totalConnectionHours += leg.ConnectionHours;
            totalRailTerminalHours += leg.RailTerminalHours;
            totalRailInterchangeHours += leg.RailInterchangeHours;
            totalBorderHours += leg.BorderHours;
            totalTransitHours += leg.TransitHours;
        }

        TotalLength = totalLength;
        TotalDurationHours = totalHours;
        TotalPortHours = totalPortHours;
        TotalOperationalAllowanceHours = totalOperationalAllowanceHours;
        TotalConnectionHours = totalConnectionHours;
        TotalRailTerminalHours = totalRailTerminalHours;
        TotalRailInterchangeHours = totalRailInterchangeHours;
        TotalBorderHours = totalBorderHours;
        TotalTransitHours = totalTransitHours;
        LengthByMode = byMode;
        TotalCo2eKgPerTonne = totalCo2ePerTonne;
        TotalCo2eKg = anyAbsolute ? totalCo2eKg : null;
    }

    /// <summary>The legs of a path through the movement: one pickup run, main carriage, then one delivery run.</summary>
    private List<LegResult> PathThrough(RunResult? pickup, RunResult? delivery)
    {
        var path = new List<LegResult>(Legs.Count);
        if (pickup is not null) path.AddRange(pickup.Legs);
        path.AddRange(Legs.Where(leg => leg.Leg.Kind == LegKind.Main));
        if (delivery is not null) path.AddRange(delivery.Legs);
        return path;
    }

    private static RunResult? Slowest(List<RunResult> runs, LegKind kind, Func<RunResult, double> measure)
    {
        RunResult? best = null;
        foreach (var run in runs)
        {
            if (run.Kind == kind && (best is null || measure(run) > measure(best)))
                best = run;
        }
        return best;
    }

    /// <summary>
    /// Builds a GeoJSON FeatureCollection with one feature per leg and the totals as foreign members.
    /// </summary>
    public GeoJsonFeatureCollection ToFeatureCollection()
    {
        var features = new List<GeoJsonFeature>(Legs.Count);
        foreach (var leg in Legs)
            features.Add(leg.Feature);

        return new GeoJsonFeatureCollection
        {
            Features = features,
            Properties = new MovementProperties
            {
                TotalLength = TotalLength,
                Units = Units,
                TotalDurationHours = TotalDurationHours,
                TotalPortHours = TotalPortHours,
                TotalOperationalAllowanceHours = TotalOperationalAllowanceHours,
                TotalConnectionHours = TotalConnectionHours,
                TotalRailTerminalHours = TotalRailTerminalHours,
                TotalRailInterchangeHours = TotalRailInterchangeHours,
                TotalBorderHours = TotalBorderHours,
                TotalTransitHours = TotalTransitHours,
                LegCount = Legs.Count,
                TotalCo2eKgPerTonne = TotalCo2eKgPerTonne,
                CargoTonnes = CargoTonnes,
                CargoTeu = CargoTeu,
                TotalCo2eKg = TotalCo2eKg
            }
        };
    }

    /// <summary>
    /// Serialises the movement as a GeoJSON FeatureCollection.
    /// </summary>
    public string ToJson(bool writeIndented = false) => ToFeatureCollection().ToJson(writeIndented);

    /// <summary>
    /// Formats the complete movement as a human-readable text table with leg details, totals, transit time,
    /// emissions and traversed choke points.
    /// </summary>
    /// <param name="includeExplanations">Whether to append short explanations of the emissions columns.</param>
    public string ToText(bool includeExplanations = true) =>
        MovementTextFormatter.Format(this, includeExplanations);
}
