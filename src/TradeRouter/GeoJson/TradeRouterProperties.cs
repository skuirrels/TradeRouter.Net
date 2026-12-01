using System.Text.Json.Serialization;
using TradeRouter.Ports;
using TradeRouter.SeaAreas;

namespace TradeRouter.GeoJson;

/// <summary>
/// Properties associated with a calculated sea route GeoJSON feature.
/// </summary>
public sealed class TradeRouterProperties
{
    /// <summary>Total route length in the requested units.</summary>
    [JsonPropertyName("length")]
    public double Length { get; set; }

    /// <summary>Unit used for the length measurement (e.g. "km", "naut", "mi").</summary>
    [JsonPropertyName("units")]
    public string Units { get; set; } = "km";

    /// <summary>Travelling duration in hours, derived according to the request's duration policy.</summary>
    [JsonPropertyName("duration_hours")]
    public double DurationHours { get; set; }

    /// <summary>How the distance was obtained, for example "road_network", "rail_network", "supplied", "circuity_estimate" or "great_circle".</summary>
    [JsonPropertyName("distance_basis")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DistanceBasis { get; set; }

    /// <summary>Great-circle lower bound in the requested units when a road distance was supplied, routed or estimated, or a rail leg was supplied or routed on the rail network.</summary>
    [JsonPropertyName("straight_line_length")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StraightLineLength { get; set; }

    /// <summary>Provider, estimator or caller provenance for the distance.</summary>
    [JsonPropertyName("distance_source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DistanceSource { get; set; }

    /// <summary>Routing profile used for a road-network result.</summary>
    [JsonPropertyName("routing_profile")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RoutingProfile { get; set; }

    /// <summary>Version identifier configured for the road-network dataset.</summary>
    [JsonPropertyName("routing_data_version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RoutingDataVersion { get; set; }

    /// <summary>How travelling duration was derived, such as "provider" or "assumed_speed".</summary>
    [JsonPropertyName("duration_basis")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DurationBasis { get; set; }

    /// <summary>How the emitted geometry was obtained, such as "road_network", "rail_network" or "great_circle".</summary>
    [JsonPropertyName("geometry_basis")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GeometryBasis { get; set; }

    /// <summary>
    /// Warning attached to an estimated road distance, a provider fallback, a rail leg left at great-circle distance,
    /// or a sea route whose origin or destination lies further than <see cref="TradeRouterOptions.NetworkAccessWarningKm"/>
    /// from the maritime network.
    /// </summary>
    [JsonPropertyName("distance_warning")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DistanceWarning { get; set; }

    /// <summary>
    /// Whether <see cref="DistanceWarning"/> reports a fallback: a road-route provider returned Unavailable or
    /// OutsideCoverage and the leg was estimated, or a rail leg the rail network could not route was left at
    /// great-circle distance. The movement text report prints these warnings. Not serialised.
    /// </summary>
    [JsonIgnore]
    internal bool DistanceFallback { get; set; }

    /// <summary>Distance in km from a sea route's requested origin to the network node it starts at. Not serialised.</summary>
    [JsonIgnore]
    internal double OriginNetworkAccessKm { get; set; }

    /// <summary>Distance in km from a sea route's requested destination to the network node it ends at. Not serialised.</summary>
    [JsonIgnore]
    internal double DestinationNetworkAccessKm { get; set; }

    /// <summary>Whether both ends of a sea route snap to the same network node. Not serialised.</summary>
    [JsonIgnore]
    internal bool NetworkAccessSingleNode { get; set; }

    /// <summary>
    /// Warning about a leg's start or end position: coordinates given with a code that lie far from the code's listed
    /// position, or a (0, 0) placeholder, which is replaced by the code's own position when there is a code.
    /// </summary>
    [JsonPropertyName("location_warning")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LocationWarning { get; set; }

    /// <summary>Origin port details if ports are included.</summary>
    [JsonPropertyName("port_origin")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Port? PortOrigin { get; set; }

    /// <summary>Destination port details if ports are included.</summary>
    [JsonPropertyName("port_dest")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Port? PortDest { get; set; }

    /// <summary>List of passages, straits, or canals traversed along the route.</summary>
    [JsonPropertyName("traversed_passages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? TraversedPassages { get; set; }

    /// <summary>
    /// Named sea areas the route passes through, in the order it enters them, with where it enters and leaves each
    /// in kilometres from the start of the route. Water outside every listed area is not reported.
    /// </summary>
    [JsonPropertyName("traversed_sea_areas")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SeaAreaTraversal>? TraversedSeaAreas { get; set; }

    /// <summary>
    /// Reporting marks of the railroads owning the track of a rail leg routed on the rail network, in route order,
    /// such as "BNSF" or "UP". Trackage rights let other railroads run over it too.
    /// </summary>
    [JsonPropertyName("railroads")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Railroads { get; set; }

    /// <summary>1-based leg number when the feature is part of a multi-leg movement.</summary>
    [JsonPropertyName("leg")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Leg { get; set; }

    /// <summary>Transport mode of the leg: "sea", "road", "rail" or "air".</summary>
    [JsonPropertyName("mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; set; }

    /// <summary>Role of the leg: "main", "pickup" or "delivery".</summary>
    [JsonPropertyName("kind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }

    /// <summary>
    /// Name of the pickup or delivery run the leg belongs to, when the movement names its runs. Movement legs only.
    /// </summary>
    [JsonPropertyName("run")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Run { get; set; }

    /// <summary>Code or name of the leg's start location.</summary>
    [JsonPropertyName("from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? From { get; set; }

    /// <summary>Code or name of the leg's end location.</summary>
    [JsonPropertyName("to")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? To { get; set; }

    /// <summary>Port time for the leg in hours: dwell at each end of a sea leg, zero for other modes. Movement legs only.</summary>
    [JsonPropertyName("port_hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PortHours { get; set; }

    /// <summary>Sea-service operational allowance in hours. Zero for non-sea movement legs.</summary>
    [JsonPropertyName("operational_allowance_hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? OperationalAllowanceHours { get; set; }

    /// <summary>
    /// Fraction of sea travelling time added as the operational allowance for this leg. Chosen from the
    /// corridor table unless the request sets <c>SeaOperationalAllowance</c>. Sea movement legs only.
    /// </summary>
    [JsonPropertyName("operational_allowance_fraction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? OperationalAllowanceFraction { get; set; }

    /// <summary>
    /// Trade corridor the operational allowance was taken from, for example "asia-north-europe" or
    /// "transpacific"; "override" when the request set its own fraction. Sea movement legs only.
    /// </summary>
    [JsonPropertyName("operational_allowance_corridor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationalAllowanceCorridor { get; set; }

    /// <summary>Transshipment connection time before the leg in hours. Movement legs only.</summary>
    [JsonPropertyName("connection_hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ConnectionHours { get; set; }

    /// <summary>
    /// Rail terminal time for the leg in hours: the request's origin and destination terminal dwell. Rail movement
    /// legs only.
    /// </summary>
    [JsonPropertyName("rail_terminal_hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RailTerminalHours { get; set; }

    /// <summary>
    /// Changes from one Class I railroad to another along a rail leg routed on the rail network. Other track owners
    /// are skipped; see <c>RailServiceAllowance.ClassIRailroads</c>.
    /// </summary>
    [JsonPropertyName("rail_interchanges")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RailInterchanges { get; set; }

    /// <summary>Interchange time for the leg in hours: the interchange count times the request's hours per interchange. Rail movement legs only.</summary>
    [JsonPropertyName("rail_interchange_hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RailInterchangeHours { get; set; }

    /// <summary>Crossings of the US–Canada or US–Mexico border, counted from the countries of the leg's ends. Rail movement legs only.</summary>
    [JsonPropertyName("border_crossings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BorderCrossings { get; set; }

    /// <summary>Border time for the leg in hours: the crossing count times the request's hours per crossing. Rail movement legs only.</summary>
    [JsonPropertyName("border_hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BorderHours { get; set; }

    /// <summary>
    /// Modelled minimum time for the leg in hours: travel, operational allowance, port handling, connection time
    /// and, on rail legs, terminal, interchange and border time. This is not a carrier-scheduled or guaranteed
    /// transit time. Movement legs only.
    /// </summary>
    [JsonPropertyName("transit_hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TransitHours { get; set; }

    /// <summary>Well-to-wheel CO2e intensity applied to the leg, in grams per tonne-kilometre.</summary>
    [JsonPropertyName("co2e_g_per_tonne_km")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Co2eGramsPerTonneKm { get; set; }

    /// <summary>CO2e for the leg per tonne of cargo, in kilograms: intensity times leg length in kilometres.</summary>
    [JsonPropertyName("co2e_kg_per_tonne")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Co2eKgPerTonne { get; set; }

    /// <summary>
    /// CO2e rate per container, in grams per TEU-kilometre, present on sea, road and rail legs when the movement states
    /// a TEU count. On sea it is the per-container intensity. On road and rail it is <see cref="Co2eGramsPerTonneKm"/>
    /// times the tonnes charged per TEU, the greater of the stated weight per TEU and
    /// <see cref="Movements.EmissionFactors.AverageTonnesPerTeu"/> (10 t by default): 1,250 for road at the default
    /// 125 g per tonne-km and 10 t. On each of these legs <see cref="Co2eKg"/> is this rate times the TEU count times
    /// the leg length in kilometres, divided by 1,000. Air legs are not charged per container and leave it out.
    /// </summary>
    [JsonPropertyName("co2e_g_per_teu_km")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Co2eGramsPerTeuKm { get; set; }

    /// <summary>CO2e for the leg in kilograms, present when the movement states a cargo weight or TEU count.</summary>
    [JsonPropertyName("co2e_kg")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Co2eKg { get; set; }

    /// <summary>
    /// How <see cref="Co2eKg"/> was derived: "tonnes", "teu", or "teu_average_weight" when the leg was charged at the
    /// GLEC average of 10 t per TEU (no weight given, or a road or rail leg whose stated weight is below that average).
    /// "even_split" marks a pickup or delivery leg whose load includes an equal share of the movement's weight, given
    /// to stops that state none.
    /// </summary>
    [JsonPropertyName("co2e_basis")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Co2eBasis { get; set; }

    /// <summary>
    /// Load the leg was charged on, in kilograms, when it was worked out from the stops of a pickup or delivery run
    /// rather than taken from the movement. Movement legs only.
    /// </summary>
    [JsonPropertyName("cargo_kg")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CargoKg { get; set; }

    /// <summary>
    /// Containers the leg was charged on, in TEU, when worked out from the stops of a pickup or delivery run. Movement
    /// legs only.
    /// </summary>
    [JsonPropertyName("cargo_teu")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CargoTeu { get; set; }

    /// <summary>For an air leg, the service its emission intensity was taken for: "freighter", "belly" or "unknown".</summary>
    [JsonPropertyName("air_service")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AirService { get; set; }
}
