using System.Globalization;
using TradeRouter.Common;
using TradeRouter.Data;
using TradeRouter.GeoJson;
using TradeRouter.Graph;
using TradeRouter.Locations;
using TradeRouter.Movements;
using TradeRouter.Passages;
using TradeRouter.Ports;
using TradeRouter.SeaAreas;

namespace TradeRouter;

/// <summary>
/// Default implementation of the <see cref="ITradeRouterEngine"/> maritime navigation engine.
/// Thread-safe and designed for high-concurrency routing.
/// </summary>
public sealed class TradeRouterEngine : ITradeRouterEngine
{
    private static readonly Lazy<TradeRouterEngine> LazyDefault = new(() => new TradeRouterEngine());

    /// <summary>
    /// Default global instance of <see cref="TradeRouterEngine"/> with embedded Marnet and Ports datasets.
    /// </summary>
    public static TradeRouterEngine Default => LazyDefault.Value;

    private readonly Lazy<MaritimeGraph> _lazyGraph;
    private readonly Lazy<PortDatabase> _lazyPorts;
    private readonly string _maritimeDistanceSource;
    private readonly Lazy<UnLocodeDatabase> _lazyUnLocodes = new(EmbeddedResources.LoadUnLocodes, LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly Lazy<AirportDatabase> _lazyAirports;
    private readonly Lazy<IReadOnlyDictionary<string, string>> _lazyPortCodeAliases = new(EmbeddedResources.LoadPortCodeAliases, LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly Lazy<MaritimeGraph> _lazyRailGraph = new(EmbeddedResources.LoadRailGraph, LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly Lazy<RailHubDatabase> _lazyRailHubs = new(EmbeddedResources.LoadRailHubs, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <inheritdoc />
    public MaritimeGraph Graph => _lazyGraph.Value;

    /// <inheritdoc />
    public PortDatabase Ports => _lazyPorts.Value;

    /// <summary>
    /// Gets the embedded UN/LOCODE list, used to resolve movement locations that are not sea ports.
    /// </summary>
    public UnLocodeDatabase UnLocodes => _lazyUnLocodes.Value;

    /// <summary>
    /// Gets the airports: the embedded UN/LOCODEs with the airport function and a coordinate, indexed as
    /// <see cref="Ports"/> indexes the sea ports.
    /// </summary>
    public AirportDatabase Airports => _lazyAirports.Value;

    /// <summary>
    /// Gets the freight rail hubs: the United States' rail TOFC/COFC terminals in the BTS National Transportation
    /// Atlas Database, each with the UN/LOCODE of the city it serves, indexed as <see cref="Ports"/> indexes the sea
    /// ports.
    /// </summary>
    public RailHubDatabase RailHubs => _lazyRailHubs.Value;

    /// <summary>
    /// Gets the embedded North American rail graph, the main line of the BTS North American Rail Network, used to
    /// route rail legs. Edge labels are the reporting marks of the railroads owning the track.
    /// </summary>
    public MaritimeGraph RailGraph => _lazyRailGraph.Value;

    /// <summary>
    /// Creates a new instance of <see cref="TradeRouterEngine"/> using default embedded datasets.
    /// </summary>
    public TradeRouterEngine()
        : this(EmbeddedResources.LoadMaritimeGraph, EmbeddedResources.LoadPortDatabase, "marnet")
    {
    }

    /// <summary>
    /// Creates a new instance of <see cref="TradeRouterEngine"/> with custom graph and port instances.
    /// </summary>
    public TradeRouterEngine(MaritimeGraph graph, PortDatabase ports)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(ports);
        if (!graph.IsReadOnly)
            throw new ArgumentException("The custom graph must be finalized with BuildIndex() before it is used by an engine.", nameof(graph));
        _lazyGraph = new Lazy<MaritimeGraph>(() => graph);
        _lazyPorts = new Lazy<PortDatabase>(() => ports);
        _maritimeDistanceSource = "custom_graph";
        _lazyAirports = new Lazy<AirportDatabase>(() => AirportDatabase.FromUnLocodes(UnLocodes), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// Creates a new instance of <see cref="TradeRouterEngine"/> with custom factory delegates.
    /// </summary>
    public TradeRouterEngine(Func<MaritimeGraph> graphFactory, Func<PortDatabase> portsFactory)
        : this(graphFactory, portsFactory, "custom_graph")
    {
    }

    private TradeRouterEngine(
        Func<MaritimeGraph> graphFactory,
        Func<PortDatabase> portsFactory,
        string maritimeDistanceSource)
    {
        ArgumentNullException.ThrowIfNull(graphFactory);
        ArgumentNullException.ThrowIfNull(portsFactory);
        _lazyGraph = new Lazy<MaritimeGraph>(() => ValidateGraph(graphFactory()), LazyThreadSafetyMode.ExecutionAndPublication);
        _lazyPorts = new Lazy<PortDatabase>(() => portsFactory() ?? throw new InvalidOperationException("The port factory returned null."), LazyThreadSafetyMode.ExecutionAndPublication);
        _maritimeDistanceSource = maritimeDistanceSource;
        _lazyAirports = new Lazy<AirportDatabase>(() => AirportDatabase.FromUnLocodes(UnLocodes), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public GeoJsonFeature CalculateRoute(Coordinate origin, Coordinate destination, TradeRouterOptions? options = null)
    {
        var routes = CalculateRoutes(origin, destination, options);
        return routes[0];
    }

    /// <inheritdoc />
    public GeoJsonFeature CalculateRoute(double originLon, double originLat, double destLon, double destLat, TradeRouterOptions? options = null)
    {
        return CalculateRoute(new Coordinate(originLon, originLat), new Coordinate(destLon, destLat), options);
    }

    /// <inheritdoc />
    public GeoJsonFeature CalculateRoute(string originPortCode, string destPortCode, TradeRouterOptions? options = null)
    {
        var originPort = GetPortByCodeOrAlias(originPortCode)
            ?? throw new ArgumentException($"Port '{originPortCode}' not found in port database.", nameof(originPortCode));
        var destPort = GetPortByCodeOrAlias(destPortCode)
            ?? throw new ArgumentException($"Port '{destPortCode}' not found in port database.", nameof(destPortCode));

        var feature = CalculateRoute(originPort.Coordinate, destPort.Coordinate, options);
        feature.Properties.PortOrigin = originPort;
        feature.Properties.PortDest = destPort;
        return feature;
    }

    /// <summary>
    /// Finds a port by its code. A code the port list does not hold is looked up in the reviewed alias list,
    /// which maps official UN/LOCODEs such as AGSJO to the port list's own code for the same port, here AGSJS.
    /// </summary>
    private Port? GetPortByCodeOrAlias(string portCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portCode);
        string code = portCode.Trim();
        var port = SelectPortRecord(code, UnLocodes.GetByCode(code));
        if (port != null)
            return port;
        return _lazyPortCodeAliases.Value.TryGetValue(code, out var alias) ? SelectPortRecord(alias, UnLocodes.GetByCode(alias)) : null;
    }

    /// <summary>
    /// Picks the port-list record for a code. Some codes have more than one record: the one nearest the code's
    /// UN/LOCODE position is taken, or, when UN/LOCODE has no position, the first terminal record of a group lying
    /// within <see cref="PortListNamesakeKm"/>, since that is one port listed twice, as Nhava Sheva and Jawaharlal
    /// Nehru Port are under INNSA.
    /// </summary>
    private Port? SelectPortRecord(string code, UnLocode? unLocode)
    {
        var candidates = Ports.GetByCodeCandidates(code);
        if (candidates.Count <= 1)
            return candidates.Count == 0 ? null : candidates[0];
        if (unLocode?.Coordinate is { } listed)
            return Ports.GetByCode(code, listed);

        double spread = candidates.Max(a => candidates.Max(b => Haversine.DistanceKm(a.Coordinate, b.Coordinate)));
        if (spread > PortListNamesakeKm)
        {
            throw new ArgumentException(
                $"Port code '{code.ToUpperInvariant()}' has {candidates.Count} port-list records up to {spread:N0} km apart, " +
                "and UN/LOCODE publishes no position to choose between them. Supply the location as a coordinate.");
        }
        return candidates.FirstOrDefault(port => port.IsTerminal) ?? candidates[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<GeoJsonFeature> CalculateRoutes(Coordinate origin, Coordinate destination, TradeRouterOptions? options = null)
    {
        origin.Validate();
        destination.Validate();

        options = (options ?? new TradeRouterOptions()).Clone();
        options.Validate();
        var units = options.Units;
        double speedKnots = options.SpeedKnots;
        bool appendOrigDest = options.AppendOriginDestination;
        bool includePorts = options.IncludePorts;
        bool returnPassages = options.ReturnPassages;
        bool returnSeaAreas = options.ReturnSeaAreas;
        var restrictions = options.GetClosedPassages();
        string algorithm = options.Algorithm;

        List<(Port? OriginPort, Port? DestPort)> portMatrix;
        if (includePorts)
        {
            var matrix = Ports.GetSelectedPortMatrix(origin, destination, options.PortParameters);
            if (matrix.Count == 0)
            {
                portMatrix = [(null, null)];
            }
            else
            {
                portMatrix = matrix.Select(m => ((Port?)m.OriginPort, (Port?)m.DestPort)).ToList();
            }
        }
        else
        {
            portMatrix = [(null, null)];
        }

        var results = new List<GeoJsonFeature>(portMatrix.Count);

        foreach (var (pFrom, pTo) in portMatrix)
        {
            var routedOrigin = pFrom != null ? pFrom.Coordinate : origin;
            var routedDest = pTo != null ? pTo.Coordinate : destination;

            var (lengthKm, shortestPath) = Graph.ShortestPath(routedOrigin, routedDest, restrictions, algorithm);

            // How far each requested end lies from the network node the route starts or ends at. Measured before the
            // endpoints below are inserted into the path, which the route coordinates take over.
            bool routed = shortestPath is { Count: > 0 } && double.IsFinite(lengthKm);
            double originAccessKm = routed ? Haversine.DistanceKm(origin, shortestPath![0]) : 0.0;
            double destinationAccessKm = routed ? Haversine.DistanceKm(destination, shortestPath![^1]) : 0.0;
            bool singleNode = routed && shortestPath!.Count == 1;

            List<Coordinate> routeCoords;
            if (shortestPath == null || double.IsInfinity(lengthKm) || shortestPath.Count == 0)
            {
                routeCoords = [];
            }
            else
            {
                // A one-node path means both endpoints snap to the same network node. Emit a straight line
                // between the routed endpoints so the LineString always has two positions and a real length.
                routeCoords = shortestPath.Count == 1
                    ? [routedOrigin, routedDest]
                    : shortestPath; // freshly allocated per query, safe to take ownership

                if (includePorts && routeCoords.Count > 0)
                {
                    if (routeCoords[0] != routedOrigin)
                        routeCoords.Insert(0, routedOrigin);
                    if (routeCoords[^1] != routedDest)
                        routeCoords.Add(routedDest);
                }

                if (appendOrigDest && routeCoords.Count > 0)
                {
                    if (routeCoords[0] != origin)
                        routeCoords.Insert(0, origin);
                    if (routeCoords[^1] != destination)
                        routeCoords.Add(destination);
                }
            }

            var (normalizedCoords, traversedPassages) = RouteNormalizer.ProcessRoute(routeCoords, Graph, returnPassages);

            double totalLength = normalizedCoords.Count > 1
                ? Haversine.CalculatePathLength(normalizedCoords, units)
                : 0.0;
            double duration = totalLength > 0 ? Haversine.CalculateDurationHours(speedKnots, totalLength, units) : 0.0;

            var feature = new GeoJsonFeature
            {
                Geometry = GeoJsonGeometry.FromCoordinates(normalizedCoords),
                Properties = new TradeRouterProperties
                {
                    Length = totalLength,
                    Units = units.ToUnitString(),
                    DurationHours = duration,
                    DistanceBasis = "maritime_network",
                    DistanceSource = _maritimeDistanceSource,
                    DistanceWarning = DescribeNetworkAccess(null, originAccessKm, null, destinationAccessKm,
                        options.NetworkAccessWarningKm, singleNode, appendOrigDest),
                    OriginNetworkAccessKm = originAccessKm,
                    DestinationNetworkAccessKm = destinationAccessKm,
                    NetworkAccessSingleNode = singleNode,
                    DurationBasis = "assumed_speed",
                    GeometryBasis = "maritime_network",
                    PortOrigin = includePorts && pFrom != null ? pFrom : null,
                    PortDest = includePorts && pTo != null ? pTo : null,
                    TraversedPassages = returnPassages ? Passage.FilterValidPassages(traversedPassages) : null,
                    // Measured on the continuous path, connectors included, before the antimeridian split.
                    TraversedSeaAreas = returnSeaAreas ? SeaAreaIndex.Default.Traverse(normalizedCoords) : null
                }
            };

            results.Add(feature);
        }

        return results;
    }

    /// <inheritdoc />
    public MovementResult CalculateMovement(MovementRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMovement(request);
        bool hasRoadLegWithoutOverride = request.Legs
            .Select((leg, index) => (Leg: leg, Sequence: index + 1))
            .Any(item => item.Leg.Mode == TransportMode.Road && !request.RoadRouteOverrides.ContainsKey(item.Sequence));
        if (request.RoadRouteProvider != null &&
            request.RoadRoutingMode != RoadRoutingMode.EstimateOnly &&
            hasRoadLegWithoutOverride)
        {
            throw new InvalidOperationException(
                "This movement is configured to call a road-route provider. Use CalculateMovementAsync so provider I/O does not block the calling thread.");
        }

        return CalculateMovementCoreAsync(request, allowProvider: false, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public async ValueTask<MovementResult> CalculateMovementAsync(
        MovementRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMovement(request);
        return await CalculateMovementCoreAsync(request, allowProvider: true, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<MovementResult> CalculateMovementCoreAsync(
        MovementRequest request,
        bool allowProvider,
        CancellationToken cancellationToken)
    {
        // Movement legs always include their resolved endpoints so consecutive legs join end to end.
        var seaOptions = (request.SeaOptions ?? new TradeRouterOptions()).Clone();
        seaOptions.AppendOriginDestination = true;
        var units = seaOptions.Units;

        var resolvedByCode = new Dictionary<(string Code, Coordinate? Coordinate, string? Name), (ResolvedLocation, string?)>();
        var legResults = new List<LegResult>(request.Legs.Count);
        var seaPortCodes = CodesUsedOnlyAsSeaPorts(request);
        var topology = MovementTopology.Build(request.Legs, nameof(request));
        var legCargo = MovementCargo.Resolve(request, topology);
        bool isChain = topology.PickupRuns.Count <= 1 && topology.DeliveryRuns.Count <= 1;

        // Runs that do not meet are rejected before any leg is routed, so no road-route provider is called for them.
        // A single chain keeps checking leg by leg, as it always has, so its errors arrive in the same order.
        if (!isChain)
            CheckRunsJoin(request, topology, resolvedByCode, seaPortCodes);

        for (int i = 0; i < request.Legs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var leg = request.Legs[i];
            int sequence = i + 1;
            var (from, fromWarning) = ResolveLocation(leg.From, request, resolvedByCode, seaPortCodes);
            var (to, toWarning) = ResolveLocation(leg.To, request, resolvedByCode, seaPortCodes);
            ValidateWaypoint(sequence, "from", leg.FromKind, leg.Mode, from, request.AdditionalLocationFunctions);
            ValidateWaypoint(sequence, "to", leg.ToKind, leg.Mode, to, request.AdditionalLocationFunctions);

            foreach (int p in topology.Predecessors[i])
                CheckJoin(topology, isChain, p, legResults[p].To, i, from);

            GeoJsonFeature feature;
            if (leg.Mode == TransportMode.Sea)
            {
                feature = CalculateSeaLeg(sequence, leg, from, to, seaOptions);
                feature.Properties.DistanceBasis = "maritime_network";
                feature.Properties.DistanceSource = _maritimeDistanceSource;
                feature.Properties.GeometryBasis = "maritime_network";
                feature.Properties.DurationBasis = "assumed_speed";
            }
            else if (leg.Mode == TransportMode.Road)
            {
                feature = await CalculateRoadLegAsync(
                    sequence,
                    from,
                    to,
                    units,
                    request,
                    allowProvider,
                    cancellationToken).ConfigureAwait(false);
            }
            else if (leg.Mode == TransportMode.Rail)
            {
                feature = request.RailRouteOverrides.TryGetValue(sequence, out var railRoute)
                    ? CreateSuppliedRailLeg(from, to, units, request.SpeedsKmh, railRoute)
                    : CalculateRailLeg(from, to, units, request);
            }
            else
            {
                feature = CalculateStraightLeg(from, to, leg.Mode, units, request.SpeedsKmh);
            }

            feature.Properties.Leg = sequence;
            feature.Properties.Mode = leg.Mode.ToWireString();
            feature.Properties.Kind = leg.Kind.ToWireString();
            feature.Properties.From = from.Label;
            feature.Properties.To = to.Label;
            feature.Properties.LocationWarning = fromWarning == toWarning ? fromWarning : Join(fromWarning, toWarning);
            bool isSea = leg.Mode == TransportMode.Sea;
            bool followsSeaLeg = isSea && topology.Predecessors[i].Any(p => request.Legs[p].Mode == TransportMode.Sea);
            feature.Properties.PortHours = isSea ? 2.0 * request.PortDwellHours : 0.0;
            if (isSea)
            {
                var (corridor, fraction) = request.SeaOperationalAllowance is { } fixedFraction
                    ? (SeaServiceAllowance.OverrideCorridor, fixedFraction)
                    : SeaServiceAllowance.Resolve(feature.Properties.TraversedPassages, from.Coordinate, to.Coordinate);
                feature.Properties.OperationalAllowanceFraction = fraction;
                feature.Properties.OperationalAllowanceCorridor = corridor;
                feature.Properties.OperationalAllowanceHours = feature.Properties.DurationHours * fraction;
                if (!seaOptions.ReturnPassages)
                {
                    feature.Properties.TraversedPassages = null;
                }
            }
            else
            {
                feature.Properties.OperationalAllowanceHours = 0.0;
            }
            feature.Properties.ConnectionHours = followsSeaLeg ? request.TransshipmentConnectionHours : 0.0;
            double railAllowanceHours = 0.0;
            if (leg.Mode == TransportMode.Rail)
            {
                int crossings = RailServiceAllowance.CountBorderCrossings(
                    RailServiceAllowance.CountryOf(from),
                    RailServiceAllowance.CountryOf(to));
                if (request.RailInterchangeCounts.TryGetValue(sequence, out int interchanges))
                    feature.Properties.RailInterchanges = interchanges;
                feature.Properties.RailTerminalHours = request.RailOriginTerminalHours + request.RailDestinationTerminalHours;
                feature.Properties.RailInterchangeHours = (feature.Properties.RailInterchanges ?? 0) * request.RailInterchangeHours;
                feature.Properties.BorderCrossings = crossings;
                feature.Properties.BorderHours = crossings * request.RailBorderCrossingHours;
                railAllowanceHours = feature.Properties.RailTerminalHours.Value
                    + feature.Properties.RailInterchangeHours.Value
                    + feature.Properties.BorderHours.Value;
            }
            feature.Properties.TransitHours = feature.Properties.DurationHours
                + feature.Properties.PortHours
                + feature.Properties.OperationalAllowanceHours
                + feature.Properties.ConnectionHours
                + railAllowanceHours;
            bool northAmericanRail = leg.Mode == TransportMode.Rail && IsNorthAmericanRail(from, to, request);
            var cargo = legCargo[i];
            // Movement cargo is passed as stated, so a chain's figures are unchanged to the last digit.
            double? cargoTonnes = cargo.FromMovement ? request.CargoTonnes : cargo.Kg / 1000.0;
            ApplyEmissions(feature, leg, units, request.Emissions, cargoTonnes, cargo.Teu, northAmericanRail);
            if (cargo.EvenSplit && feature.Properties.Co2eKg.HasValue)
                feature.Properties.Co2eBasis = "even_split";
            feature.Properties.Run = leg.Run;
            if (!cargo.FromMovement)
            {
                feature.Properties.CargoKg = cargo.Kg;
                feature.Properties.CargoTeu = cargo.Teu;
            }

            legResults.Add(new LegResult(sequence, leg, from, to, feature, cargo.Kg, cargo.Teu));
        }

        return new MovementResult(legResults, units.ToUnitString(), request.CargoTonnes, request.CargoTeu, topology);
    }

    /// <summary>
    /// Resolves every leg's ends and checks that each leg starts where the legs before it end, that pickup runs with
    /// no main carriage or delivery after them all end at one place, and that delivery runs with nothing before them
    /// all start at one place. Nothing is routed, so a mismatch is reported before any provider is called.
    /// </summary>
    private void CheckRunsJoin(
        MovementRequest request,
        MovementTopology topology,
        Dictionary<(string Code, Coordinate? Coordinate, string? Name), (ResolvedLocation, string?)> resolvedByCode,
        HashSet<string> seaPortCodes)
    {
        var from = new ResolvedLocation[request.Legs.Count];
        var to = new ResolvedLocation[request.Legs.Count];
        for (int i = 0; i < request.Legs.Count; i++)
        {
            from[i] = ResolveLocation(request.Legs[i].From, request, resolvedByCode, seaPortCodes).Resolved;
            to[i] = ResolveLocation(request.Legs[i].To, request, resolvedByCode, seaPortCodes).Resolved;
        }

        for (int i = 0; i < request.Legs.Count; i++)
        {
            foreach (int p in topology.Predecessors[i])
                CheckJoin(topology, isChain: false, p, to[p], i, from[i]);
        }

        if (topology.MainLegs.Count == 0 && topology.DeliveryRuns.Count == 0)
            CheckSamePlace(topology.PickupRuns.Select(run => run.Legs[^1]).ToArray(), to, "ends", "Every pickup run must end at the same place.");
        if (topology.MainLegs.Count == 0 && topology.PickupRuns.Count == 0)
            CheckSamePlace(topology.DeliveryRuns.Select(run => run.Legs[0]).ToArray(), from, "starts", "Every delivery run must start at the same place.");

        static void CheckSamePlace(int[] legs, ResolvedLocation[] places, string verb, string rule)
        {
            for (int j = 1; j < legs.Length; j++)
            {
                var first = places[legs[0]];
                var other = places[legs[j]];
                if (Haversine.DistanceKm(first.Coordinate, other.Coordinate) > SamePlaceKm)
                {
                    throw new ArgumentException(
                        $"Leg {legs[j] + 1} {verb} at {other.Label}, but leg {legs[0] + 1} {verb} at {first.Label}. {rule}",
                        "request");
                }
            }
        }
    }

    /// <summary>Throws when leg <paramref name="index"/> does not start where leg <paramref name="prior"/> ends.</summary>
    private static void CheckJoin(
        MovementTopology topology,
        bool isChain,
        int prior,
        ResolvedLocation priorEnd,
        int index,
        ResolvedLocation start)
    {
        if (Haversine.DistanceKm(priorEnd.Coordinate, start.Coordinate) <= SamePlaceKm)
            return;

        throw new ArgumentException(
            $"Leg {index + 1} starts at {start.Label}, but leg {prior + 1} ends at {priorEnd.Label}. " +
            (isChain || ReferenceEquals(topology.RunOf[prior], topology.RunOf[index])
                ? "Movement legs must form one continuous chain."
                : "Every pickup run must end, and every delivery run start, where main carriage meets them."),
            "request");
    }

    /// <summary>
    /// Stamps the leg with its GLEC-style CO2e figures: intensity in g per tonne-km, kg per tonne of cargo for
    /// the leg, and absolute kg when the leg has a cargo weight or TEU count. Length is converted to kilometres first.
    /// </summary>
    private static void ApplyEmissions(
        GeoJsonFeature feature,
        MovementLeg leg,
        DistanceUnit units,
        EmissionFactors factors,
        double? cargoTonnes,
        double? cargoTeu,
        bool northAmericanRail)
    {
        var mode = leg.Mode;
        double lengthKm = feature.Properties.Length / (units.GetConversionFactorFromMeters() * 1000.0);
        double gramsPerTonneKm = northAmericanRail
            ? factors.RailNorthAmericaGramsPerTonneKm
            : factors.GramsPerTonneKm(mode, lengthKm, leg.AirService);
        if (mode == TransportMode.Air) feature.Properties.AirService = leg.AirService.ToString().ToLowerInvariant();
        double kgPerTonne = gramsPerTonneKm * lengthKm / 1000.0;

        feature.Properties.Co2eGramsPerTonneKm = gramsPerTonneKm;
        feature.Properties.Co2eKgPerTonne = kgPerTonne;

        if (mode == TransportMode.Sea && cargoTeu.HasValue)
        {
            // Sea legs are charged per container when a TEU count is known: a light box still moves a whole slot.
            feature.Properties.Co2eGramsPerTeuKm = factors.SeaGramsPerTeuKm;
            feature.Properties.Co2eKg = factors.SeaGramsPerTeuKm * cargoTeu.Value * lengthKm / 1000.0;
            feature.Properties.Co2eBasis = "teu";
            return;
        }

        // Road and rail legs of a containerised movement are charged per container too: a light box still needs a
        // whole truck or wagon slot, and the per-tonne default factors assume an average load, so these legs are
        // charged on at least the GLEC average weight per TEU. The stated weight is used only when it exceeds that.
        // Air is not containerised in TEU terms and keeps the stated weight.
        double? containerTonnes = cargoTeu.HasValue && mode is TransportMode.Road or TransportMode.Rail
            ? cargoTeu.Value * factors.AverageTonnesPerTeu
            : null;

        if (cargoTonnes.HasValue && !(containerTonnes > cargoTonnes.Value))
        {
            feature.Properties.Co2eKg = kgPerTonne * cargoTonnes.Value;
            feature.Properties.Co2eBasis = "tonnes";
        }
        else if (cargoTeu.HasValue)
        {
            feature.Properties.Co2eKg = kgPerTonne * cargoTeu.Value * factors.AverageTonnesPerTeu;
            feature.Properties.Co2eBasis = "teu_average_weight";
        }

        // A road or rail leg with a TEU count also states its rate per container: the per-tonne rate times the tonnes
        // charged per TEU. Then co2e_kg = co2e_g_per_teu_km × TEU × km / 1000 on every containerised leg, as at sea.
        if (containerTonnes.HasValue)
        {
            double chargedTonnes = Math.Max(containerTonnes.Value, cargoTonnes ?? 0.0);
            feature.Properties.Co2eGramsPerTeuKm = gramsPerTonneKm * chargedTonnes / cargoTeu!.Value;
        }
    }

    private GeoJsonFeature CalculateSeaLeg(int sequence, MovementLeg leg, ResolvedLocation from, ResolvedLocation to, TradeRouterOptions options)
    {
        // Passages are always collected for a movement leg: the corridor allowance is chosen from them.
        // CalculateMovement drops them again when the caller did not ask for ReturnPassages.
        var routingOptions = options.ReturnPassages ? options : options.Clone();
        routingOptions.ReturnPassages = true;
        var feature = CalculateRoute(from.Coordinate, to.Coordinate, routingOptions);

        if (feature.Geometry is null || feature.Geometry.Positions.Count < 2)
        {
            throw new InvalidOperationException(
                $"Leg {sequence} ({leg}) has no sea route between {from.Label} and {to.Label} under the current passage restrictions.");
        }

        feature.Properties.PortOrigin ??= from.Port;
        feature.Properties.PortDest ??= to.Port;
        // Name the leg's own ends in the warning rather than "the origin" and "the destination".
        feature.Properties.DistanceWarning = DescribeNetworkAccess(from.Label, feature.Properties.OriginNetworkAccessKm,
            to.Label, feature.Properties.DestinationNetworkAccessKm, routingOptions.NetworkAccessWarningKm,
            feature.Properties.NetworkAccessSingleNode, joinedInLength: true);
        return feature;
    }

    /// <summary>
    /// Describes each end of a sea route that lies further than <paramref name="limitKm"/> from the network node the
    /// route starts or ends at, or returns null when neither does. A null label stands for "the origin" or "the
    /// destination"; a given label is used as it is. <paramref name="singleNode"/> says both ends snap to one node, so
    /// the route never uses the network. <paramref name="joinedInLength"/> says whether the straight connector to that
    /// node is part of the route's geometry and length. Numbers are formatted with the invariant culture so the
    /// warning reads the same on every host.
    /// </summary>
    private static string? DescribeNetworkAccess(
        string? originLabel, double originKm, string? destinationLabel, double destinationKm, double limitKm,
        bool singleNode, bool joinedInLength)
    {
        var ends = new List<string>(2);
        if (originKm > limitKm)
            ends.Add(string.Create(CultureInfo.InvariantCulture, $"{originLabel ?? "The origin"} is {originKm:N0} km"));
        if (destinationKm > limitKm)
        {
            string label = destinationLabel ?? (ends.Count == 0 ? "The destination" : "the destination");
            ends.Add(string.Create(CultureInfo.InvariantCulture, $"{label} is {destinationKm:N0} km"));
        }
        if (ends.Count == 0)
            return null;

        string connector = singleNode
            ? "Both ends snap to the same node, so the route is a straight line between them, which may cross land and is not a sailed track."
            : joinedInLength
                ? "The route joins the network there in a straight line, counted in the length, which may cross land and is not a sailed track."
                : "The route does not run to the requested point, so its length leaves part or all of the gap out.";
        return string.Create(CultureInfo.InvariantCulture,
            $"{string.Join(" and ", ends)} from the nearest node of the maritime network, beyond the {limitKm:N0} km NetworkAccessWarningKm. {connector}");
    }

    private static GeoJsonFeature CalculateStraightLeg(
        ResolvedLocation from,
        ResolvedLocation to,
        TransportMode mode,
        DistanceUnit units,
        IReadOnlyDictionary<TransportMode, double> speedsKmh)
    {
        if (!speedsKmh.TryGetValue(mode, out double speedKmh) || speedKmh <= 0)
            throw new ArgumentException($"No positive speed configured for mode {mode}. Set MovementRequest.SpeedsKmh[{mode}].");

        var coords = RouteNormalizer.NormalizeRoute([from.Coordinate, to.Coordinate]);
        double length = Haversine.CalculatePathLength(coords, units);

        // Reuse the sea-leg duration helper by expressing the configured non-sea speed in knots.
        double speedKnots = speedKmh / DistanceUnit.Km.GetSpeedCoefficient();

        return new GeoJsonFeature
        {
            Geometry = GeoJsonGeometry.FromCoordinates(coords),
            Properties = new TradeRouterProperties
            {
                Length = length,
                Units = units.ToUnitString(),
                DurationHours = Haversine.CalculateDurationHours(speedKnots, length, units),
                DistanceBasis = "great_circle",
                DistanceSource = "built_in",
                DurationBasis = "assumed_speed",
                GeometryBasis = "great_circle",
                PortOrigin = from.Port,
                PortDest = to.Port
            }
        };
    }

    /// <summary>
    /// Routes a rail leg on the embedded North American rail network when both ends lie within the request's snap
    /// distance of one connected main line; the gap at each end is added as straight-line distance. Any other rail
    /// leg keeps great-circle distance and carries a warning saying why.
    /// </summary>
    private GeoJsonFeature CalculateRailLeg(ResolvedLocation from, ResolvedLocation to, DistanceUnit units, MovementRequest request)
    {
        // A leg that starts and ends at the same place is exactly zero, wherever it is.
        if (request.RailRoutingMode == RailRoutingMode.GreatCircleOnly
            || Haversine.DistanceKm(from.Coordinate, to.Coordinate) <= SamePlaceKm)
            return CalculateStraightLeg(from, to, TransportMode.Rail, units, request.SpeedsKmh);

        var graph = RailGraph;
        int origin = graph.FindNearestNode(from.Coordinate);
        int destination = graph.FindNearestNode(to.Coordinate);
        double accessKm = Haversine.DistanceKm(from.Coordinate, graph.GetCoordinate(origin));
        double egressKm = Haversine.DistanceKm(graph.GetCoordinate(destination), to.Coordinate);

        string reason;
        if ((accessKm > request.RailNetworkSnapKm && IsListedOutsideRailNetworkCountries(from))
            || (egressKm > request.RailNetworkSnapKm && IsListedOutsideRailNetworkCountries(to)))
        {
            reason = $"{from.Label} to {to.Label} is outside the United States, Canada and Mexico, the only countries the embedded rail network covers.";
        }
        else if (accessKm > request.RailNetworkSnapKm || egressKm > request.RailNetworkSnapKm)
        {
            var (label, gapKm) = accessKm >= egressKm ? (from.Label, accessKm) : (to.Label, egressKm);
            reason = $"{label} is {gapKm:N0} km from the nearest main line of the embedded North American rail network, " +
                $"beyond the {request.RailNetworkSnapKm:N0} km limit.";
        }
        else
        {
            var (networkKm, path) = BidirectionalDijkstra.FindPath(graph, origin, destination, null);
            if (path.Count > 0 && double.IsFinite(networkKm))
                return CreateRailNetworkFeature(graph, from, to, units, request.SpeedsKmh, accessKm + networkKm + egressKm, path);
            reason = $"No connected main line joins {from.Label} and {to.Label} on the embedded North American rail network.";
        }

        var feature = CalculateStraightLeg(from, to, TransportMode.Rail, units, request.SpeedsKmh);
        feature.Properties.DistanceWarning = reason +
            " Great-circle distance used: a straight-line lower bound, shorter than the shortest feasible rail distance that ISO 14083 and GLEC call for." +
            " Supply the distance in MovementRequest.RailRouteOverrides where it is known.";
        feature.Properties.DistanceFallback = true;
        return feature;
    }

    /// <summary>
    /// Whether a location is a listed UN/LOCODE or port in a country other than the United States, Canada or Mexico,
    /// the countries the embedded rail network covers. Used only to word a rail warning; routing is decided by
    /// distance from the network alone, so a caller's own site code that happens to start with another country's
    /// letters cannot change the route.
    /// </summary>
    private static bool IsListedOutsideRailNetworkCountries(ResolvedLocation location) =>
        location.Functions is not null
        && RailServiceAllowance.CountryOf(location) is { } country
        && country is not ("US" or "CA" or "MX");

    /// <summary>Two positions this close are the same place: the same tolerance the leg-chaining check uses.</summary>
    private const double SamePlaceKm = 0.001;

    /// <summary>
    /// A rail leg is North American when both ends lie within the request's snap distance of the embedded North
    /// American rail network: the coverage test the rail router uses, applied whether the leg was routed on the
    /// network, supplied or left at great-circle distance.
    /// </summary>
    private bool IsNorthAmericanRail(ResolvedLocation from, ResolvedLocation to, MovementRequest request)
    {
        var graph = RailGraph;
        return Haversine.DistanceKm(from.Coordinate, graph.GetCoordinate(graph.FindNearestNode(from.Coordinate))) <= request.RailNetworkSnapKm
            && Haversine.DistanceKm(to.Coordinate, graph.GetCoordinate(graph.FindNearestNode(to.Coordinate))) <= request.RailNetworkSnapKm;
    }

    private static GeoJsonFeature CreateRailNetworkFeature(
        MaritimeGraph graph,
        ResolvedLocation from,
        ResolvedLocation to,
        DistanceUnit units,
        IReadOnlyDictionary<TransportMode, double> speedsKmh,
        double distanceKm,
        List<Coordinate> path)
    {
        if (!speedsKmh.TryGetValue(TransportMode.Rail, out double speedKmh) || speedKmh <= 0)
            throw new ArgumentException("No positive speed configured for mode Rail. Set MovementRequest.SpeedsKmh[TransportMode.Rail].");

        var railroads = new List<string>();
        var segments = new List<(string? Owner, double Km)>(path.Count);
        for (int i = 1; i < path.Count; i++)
        {
            var owner = graph.GetPassage(path[i - 1], path[i]);
            segments.Add((owner, Haversine.DistanceKm(path[i - 1], path[i])));
            if (owner is not null && !railroads.Contains(owner))
                railroads.Add(owner);
        }

        var coordinates = new List<Coordinate>(path.Count + 2);
        AddIfDifferent(coordinates, from.Coordinate);
        foreach (var coordinate in path)
            AddIfDifferent(coordinates, coordinate);
        AddIfDifferent(coordinates, to.Coordinate);
        if (coordinates.Count == 1)
            coordinates.Add(to.Coordinate);

        double metresToUnits = units.GetConversionFactorFromMeters();
        return new GeoJsonFeature
        {
            Geometry = GeoJsonGeometry.FromCoordinates(RouteNormalizer.NormalizeRoute(coordinates)),
            Properties = new TradeRouterProperties
            {
                Length = distanceKm * 1000.0 * metresToUnits,
                Units = units.ToUnitString(),
                DurationHours = distanceKm / speedKmh,
                DistanceBasis = "rail_network",
                StraightLineLength = Haversine.DistanceKm(from.Coordinate, to.Coordinate) * 1000.0 * metresToUnits,
                DistanceSource = "narn",
                DurationBasis = "assumed_speed",
                GeometryBasis = "rail_network",
                Railroads = railroads,
                RailInterchanges = RailServiceAllowance.CountClassIInterchanges(segments),
                PortOrigin = from.Port,
                PortDest = to.Port
            }
        };
    }

    private static GeoJsonFeature CreateSuppliedRailLeg(
        ResolvedLocation from,
        ResolvedLocation to,
        DistanceUnit units,
        IReadOnlyDictionary<TransportMode, double> speedsKmh,
        SuppliedRoute route)
    {
        double durationHours;
        if (route.DurationHours is { } suppliedHours)
        {
            durationHours = suppliedHours;
        }
        else
        {
            if (!speedsKmh.TryGetValue(TransportMode.Rail, out double speedKmh) || speedKmh <= 0.0)
                throw new ArgumentException("No positive speed configured for mode Rail. Set MovementRequest.SpeedsKmh[TransportMode.Rail].");
            durationHours = route.DistanceKm / speedKmh;
        }

        double metresToUnits = units.GetConversionFactorFromMeters();
        var coordinates = BuildContinuousGeometry(from.Coordinate, to.Coordinate, route.Geometry);

        return new GeoJsonFeature
        {
            Geometry = GeoJsonGeometry.FromCoordinates(RouteNormalizer.NormalizeRoute(coordinates)),
            Properties = new TradeRouterProperties
            {
                Length = route.DistanceKm * 1000.0 * metresToUnits,
                Units = units.ToUnitString(),
                DurationHours = durationHours,
                DistanceBasis = "supplied",
                StraightLineLength = Haversine.DistanceKm(from.Coordinate, to.Coordinate) * 1000.0 * metresToUnits,
                DistanceSource = route.Source,
                DurationBasis = route.DurationHours.HasValue ? "supplied" : "assumed_speed",
                GeometryBasis = route.Geometry is { Count: >= 2 } ? "supplied" : "great_circle",
                PortOrigin = from.Port,
                PortDest = to.Port
            }
        };
    }

    private static async ValueTask<GeoJsonFeature> CalculateRoadLegAsync(
        int sequence,
        ResolvedLocation from,
        ResolvedLocation to,
        DistanceUnit units,
        MovementRequest request,
        bool allowProvider,
        CancellationToken cancellationToken)
    {
        double straightLineKm = Haversine.DistanceKm(from.Coordinate, to.Coordinate);

        if (request.RoadRouteOverrides.TryGetValue(sequence, out var supplied))
        {
            return CreateRoadLegFeature(
                from,
                to,
                units,
                request.SpeedsKmh,
                request.RoadDurationMode,
                supplied.DistanceKm,
                supplied.DurationHours,
                supplied.Geometry,
                distanceBasis: "supplied",
                distanceSource: supplied.Source,
                profile: null,
                dataVersion: null,
                warning: null,
                straightLineKm);
        }

        // Start and end are the same place, so the distance is exactly zero: nothing to route or estimate.
        if (straightLineKm <= SamePlaceKm)
        {
            return CreateRoadLegFeature(
                from,
                to,
                units,
                request.SpeedsKmh,
                request.RoadDurationMode,
                distanceKm: 0.0,
                durationHours: null,
                geometry: null,
                distanceBasis: "great_circle",
                distanceSource: "built_in",
                profile: null,
                dataVersion: null,
                warning: null,
                straightLineKm: 0.0);
        }

        if (request.RoadRoutingMode == RoadRoutingMode.RequireNetwork && request.RoadRouteProvider is null)
        {
            throw new InvalidOperationException(
                $"Road leg {sequence} ({from.Label} to {to.Label}) requires a road-network provider, but none is configured.");
        }

        if (allowProvider && request.RoadRouteProvider != null && request.RoadRoutingMode != RoadRoutingMode.EstimateOnly)
        {
            RoadRouteResult result = await request.RoadRouteProvider
                .RouteAsync(new RoadRouteRequest(sequence, from, to), cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Road-route provider returned null for leg {sequence}.");
            ValidateProviderSource(sequence, result);

            switch (result.Status)
            {
                case RoadRouteStatus.Success:
                    ValidateProviderSuccess(sequence, result);
                    return CreateRoadLegFeature(
                        from,
                        to,
                        units,
                        request.SpeedsKmh,
                        request.RoadDurationMode,
                        result.DistanceKm!.Value,
                        result.DurationHours,
                        result.Geometry,
                        distanceBasis: "road_network",
                        distanceSource: result.Source,
                        profile: result.Profile,
                        dataVersion: result.DataVersion,
                        warning: null,
                        straightLineKm);

                case RoadRouteStatus.NoRoute:
                    throw new InvalidOperationException(
                        $"Road leg {sequence} ({from.Label} to {to.Label}) has no route according to {result.Source}: {result.Message ?? "no reason supplied"}");

                case RoadRouteStatus.OutsideCoverage:
                case RoadRouteStatus.Unavailable:
                    if (request.RoadRoutingMode == RoadRoutingMode.RequireNetwork)
                    {
                        throw new InvalidOperationException(
                            $"Road leg {sequence} ({from.Label} to {to.Label}) could not be routed by {result.Source}: {result.Message ?? result.Status.ToString()}");
                    }
                    return EstimateRoadLeg(
                        sequence,
                        from,
                        to,
                        units,
                        request,
                        straightLineKm,
                        $"{result.Source} returned {result.Status}: {FormatProviderReason(result.Message)}");

                default:
                    throw new InvalidOperationException($"Road-route provider returned unknown status '{result.Status}'.");
            }
        }

        return EstimateRoadLeg(sequence, from, to, units, request, straightLineKm, providerWarning: null);
    }

    // The provider's reason as one sentence: "no reason supplied" when the message is blank, trimmed, and with a
    // full stop added unless it already ends with ".", "!" or "?".
    private static string FormatProviderReason(string? message)
    {
        string reason = string.IsNullOrWhiteSpace(message) ? "no reason supplied" : message.Trim();
        return reason[^1] is '.' or '!' or '?' ? reason : reason + ".";
    }

    private static GeoJsonFeature EstimateRoadLeg(
        int sequence,
        ResolvedLocation from,
        ResolvedLocation to,
        DistanceUnit units,
        MovementRequest request,
        double straightLineKm,
        string? providerWarning)
    {
        var estimate = request.RoadDistanceEstimator.Estimate(
            new RoadDistanceEstimateRequest(sequence, from, to, straightLineKm))
            ?? throw new InvalidOperationException($"Road-distance estimator returned null for leg {sequence}.");
        if (string.IsNullOrWhiteSpace(estimate.Model))
            throw new InvalidOperationException($"Road-distance estimator returned a blank model for leg {sequence}.");
        if (string.IsNullOrWhiteSpace(estimate.Warning))
            throw new InvalidOperationException($"Road-distance estimator returned a blank warning for leg {sequence}.");
        if (!double.IsFinite(estimate.DistanceKm) || estimate.DistanceKm < straightLineKm)
        {
            throw new InvalidOperationException(
                $"Road-distance estimator '{estimate.Model}' returned {estimate.DistanceKm} km for a {straightLineKm} km great-circle lower bound.");
        }

        bool providerFellBack = !string.IsNullOrWhiteSpace(providerWarning);
        string warning = providerFellBack
            ? $"{providerWarning} {estimate.Warning}"
            : estimate.Warning;
        var feature = CreateRoadLegFeature(
            from,
            to,
            units,
            request.SpeedsKmh,
            request.RoadDurationMode,
            estimate.DistanceKm,
            durationHours: null,
            geometry: null,
            distanceBasis: "circuity_estimate",
            distanceSource: estimate.Model,
            profile: null,
            dataVersion: null,
            warning,
            straightLineKm);
        feature.Properties.DistanceFallback = providerFellBack;
        return feature;
    }

    private static GeoJsonFeature CreateRoadLegFeature(
        ResolvedLocation from,
        ResolvedLocation to,
        DistanceUnit units,
        IReadOnlyDictionary<TransportMode, double> speedsKmh,
        RoadDurationMode roadDurationMode,
        double distanceKm,
        double? durationHours,
        IReadOnlyList<Coordinate>? geometry,
        string distanceBasis,
        string distanceSource,
        string? profile,
        string? dataVersion,
        string? warning,
        double straightLineKm)
    {
        if (!double.IsFinite(distanceKm) || distanceKm < 0.0)
            throw new ArgumentOutOfRangeException(nameof(distanceKm), distanceKm, "Road distance must be finite and non-negative.");
        if (durationHours.HasValue && (!double.IsFinite(durationHours.Value) || durationHours.Value < 0.0))
            throw new ArgumentOutOfRangeException(nameof(durationHours), durationHours, "Road duration must be finite and non-negative.");
        if (string.IsNullOrWhiteSpace(distanceSource))
            throw new ArgumentException("Road distance source cannot be blank.", nameof(distanceSource));
        var coordinates = BuildContinuousGeometry(from.Coordinate, to.Coordinate, geometry);
        double length = distanceKm * 1000.0 * units.GetConversionFactorFromMeters();
        double straightLineLength = straightLineKm * 1000.0 * units.GetConversionFactorFromMeters();
        bool useRouteDuration = roadDurationMode == RoadDurationMode.RouteDurationWhenAvailable && durationHours.HasValue;
        double resolvedDuration;
        if (useRouteDuration)
        {
            resolvedDuration = durationHours!.Value;
        }
        else if (distanceKm == 0.0)
        {
            // No distance takes no time at any speed, so a same-place leg needs no configured road speed.
            resolvedDuration = 0.0;
        }
        else
        {
            if (!speedsKmh.TryGetValue(TransportMode.Road, out double speedKmh) || speedKmh <= 0.0)
                throw new ArgumentException("No positive speed configured for mode Road. Set MovementRequest.SpeedsKmh[TransportMode.Road].");
            resolvedDuration = distanceKm / speedKmh;
        }

        return new GeoJsonFeature
        {
            Geometry = GeoJsonGeometry.FromCoordinates(RouteNormalizer.NormalizeRoute(coordinates)),
            Properties = new TradeRouterProperties
            {
                Length = length,
                Units = units.ToUnitString(),
                DurationHours = resolvedDuration,
                DistanceBasis = distanceBasis,
                StraightLineLength = straightLineLength,
                DistanceSource = distanceSource,
                RoutingProfile = profile,
                RoutingDataVersion = dataVersion,
                DurationBasis = useRouteDuration
                    ? distanceBasis == "supplied" ? "supplied" : "provider"
                    : "assumed_speed",
                GeometryBasis = geometry is { Count: >= 2 }
                    ? distanceBasis == "supplied" ? "supplied" : "road_network"
                    : "great_circle",
                DistanceWarning = warning,
                PortOrigin = from.Port,
                PortDest = to.Port
            }
        };
    }

    private static IReadOnlyList<Coordinate> BuildContinuousGeometry(
        Coordinate from,
        Coordinate to,
        IReadOnlyList<Coordinate>? routedGeometry)
    {
        var coordinates = new List<Coordinate>((routedGeometry?.Count ?? 0) + 2);
        AddIfDifferent(coordinates, from);
        if (routedGeometry is { Count: >= 2 })
        {
            foreach (var coordinate in routedGeometry)
                AddIfDifferent(coordinates, coordinate);
        }
        AddIfDifferent(coordinates, to);

        // GeoJSON LineString requires two positions, including for a zero-length road leg.
        if (coordinates.Count == 1)
            coordinates.Add(to);

        return coordinates;
    }

    private static void AddIfDifferent(List<Coordinate> coordinates, Coordinate coordinate)
    {
        coordinate.Validate();
        if (coordinates.Count == 0 || coordinates[^1] != coordinate)
            coordinates.Add(coordinate);
    }

    private static void ValidateProviderSource(int sequence, RoadRouteResult result)
    {
        if (string.IsNullOrWhiteSpace(result.Source))
            throw new InvalidOperationException($"Road-route provider returned a blank source for leg {sequence}.");
    }

    private static void ValidateProviderSuccess(int sequence, RoadRouteResult result)
    {
        if (!result.DistanceKm.HasValue || !double.IsFinite(result.DistanceKm.Value) || result.DistanceKm.Value < 0.0)
            throw new InvalidOperationException($"Road-route provider returned an invalid distance for leg {sequence}.");
        if (result.DurationHours.HasValue && (!double.IsFinite(result.DurationHours.Value) || result.DurationHours.Value < 0.0))
            throw new InvalidOperationException($"Road-route provider returned an invalid duration for leg {sequence}.");
        if (result.DistanceKm.Value > 0.0 && result.DurationHours is <= 0.0)
            throw new InvalidOperationException($"Road-route provider returned a non-positive duration for non-zero leg {sequence}.");
        if (result.Geometry is { Count: > 0 and < 2 })
            throw new InvalidOperationException($"Road-route provider returned fewer than two geometry positions for leg {sequence}.");
    }

    /// <summary>
    /// Codes the request uses as the end of a sea leg or as a declared port, and never as the end of an air leg or
    /// a declared airport. UN/LOCODE files some city codes as the airport (CNSHA is Shanghai Hongqiao) while the port
    /// list holds the city's port under the same code; for these codes the movement means the port. A code used
    /// both ways keeps the default resolution, because every leg that touches it must start or end at one position.
    /// </summary>
    private static HashSet<string> CodesUsedOnlyAsSeaPorts(MovementRequest request)
    {
        var sea = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var air = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var leg in request.Legs)
        {
            Add(leg.From, leg.FromKind, leg.Mode);
            Add(leg.To, leg.ToKind, leg.Mode);
        }
        sea.ExceptWith(air);
        return sea;

        void Add(Location location, WaypointKind kind, TransportMode mode)
        {
            if (location.Code is not { } code)
                return;
            if (mode == TransportMode.Sea || kind == WaypointKind.Port)
                sea.Add(code);
            if (mode == TransportMode.Air || kind == WaypointKind.Airport)
                air.Add(code);
        }
    }

    private (ResolvedLocation Resolved, string? Warning) ResolveLocation(
        Location location,
        MovementRequest request,
        Dictionary<(string Code, Coordinate? Coordinate, string? Name), (ResolvedLocation, string?)> resolvedByCode,
        HashSet<string> seaPortCodes)
    {
        // A location with a code is cached for the movement, keyed on everything that shapes how it resolves, so a
        // stop shared by two legs is looked up and checked once. A coordinate-only location needs no lookup.
        if (location.Code is null)
        {
            var uncached = ResolveUncached(location, request, seaPortCodes);
            uncached.Resolved.Coordinate.Validate();
            return uncached;
        }

        var key = (location.Code, location.Coordinate, location.Name);
        if (resolvedByCode.TryGetValue(key, out var cached))
            return cached;

        var result = ResolveUncached(location, request, seaPortCodes);
        result.Resolved.Coordinate.Validate();
        resolvedByCode[key] = result;
        return result;
    }

    /// <summary>
    /// Exactly (0, 0) is the value systems store when a position was never captured. It lies in the open Atlantic
    /// off West Africa, where no shipment is picked up or delivered, so it is treated as missing.
    /// </summary>
    private static bool IsPlaceholder(Coordinate coordinate) => coordinate.Longitude == 0.0 && coordinate.Latitude == 0.0;

    /// <summary>The caller's <see cref="MovementRequest.Coordinates"/> entry for a code, unless it is a (0, 0) placeholder.</summary>
    private static bool TryGetOverride(string code, MovementRequest request, out Coordinate coordinate) =>
        request.Coordinates.TryGetValue(code, out coordinate) && !IsPlaceholder(coordinate);

    /// <summary>
    /// Resolution order: an explicit coordinate on the location; <see cref="MovementRequest.Coordinates"/>;
    /// the embedded port list when UN/LOCODE agrees it is the same place; the UN/LOCODE list when it carries
    /// coordinates; the port list otherwise, unless UN/LOCODE names a different place; then <see cref="MovementRequest.Resolver"/>.
    /// A (0, 0) coordinate is a placeholder: it gives way to the code's position when there is one.
    /// </summary>
    private (ResolvedLocation Resolved, string? Warning) ResolveUncached(Location location, MovementRequest request, HashSet<string> seaPortCodes)
    {
        if (location.Coordinate is not { } given)
            return ResolveCodeWithOverride(location.Code!, request, seaPortCodes);

        if (IsPlaceholder(given))
            return ResolvePlaceholder(location, given, request, seaPortCodes);

        var resolved = AtGivenCoordinate(location.Code, location.Name, given);
        return (resolved, location.Code is null ? null : DescribeCoordinateMismatch(location.Code, given, request, seaPortCodes));
    }

    /// <summary>
    /// A location at a caller-supplied coordinate. Its functions and name come from the code's records, but no port
    /// record is attached, because the stored position may differ from the one supplied.
    /// </summary>
    private ResolvedLocation AtGivenCoordinate(string? code, string? name, Coordinate coordinate)
    {
        Port? knownPort = code != null ? Ports.GetByCode(code, coordinate) : null;
        UnLocode? knownLocation = code != null ? UnLocodes.GetByCode(code) : null;
        var functions = knownLocation?.Functions ?? (knownPort is null ? null : LocationFunctions.SeaPort);
        return new ResolvedLocation(code, name ?? knownLocation?.Name ?? knownPort?.Name, coordinate, null, "coordinates", functions);
    }

    /// <summary>
    /// (0, 0) given on a location gives way to the code's position, from <see cref="MovementRequest.Coordinates"/> or the
    /// embedded lists, when there is one. Without a code, or with one nothing can place, it is used as given. Either way
    /// the leg says so.
    /// </summary>
    private (ResolvedLocation Resolved, string? Warning) ResolvePlaceholder(Location location, Coordinate given, MovementRequest request, HashSet<string> seaPortCodes)
    {
        if (location.Code is not { } code)
        {
            string subject = location.Name is null ? "Coordinates (0, 0)" : $"Coordinates (0, 0) given for {location.Name}";
            return (AtGivenCoordinate(null, location.Name, given),
                $"{subject} are usually a placeholder for a missing position; they were used as given.");
        }

        string usedAsGiven =
            $"Coordinates (0, 0) given for {code} are usually a placeholder, but {code} has no listed position to use instead, so they were used as given.";
        ResolvedLocation byCode;
        string? overrideWarning;
        try
        {
            (byCode, overrideWarning) = ResolveCodeWithOverride(code, request, seaPortCodes);
        }
        catch (ArgumentException)
        {
            return (AtGivenCoordinate(code, location.Name, given), usedAsGiven);
        }

        byCode = byCode with { Name = location.Name ?? byCode.Name };
        if (IsPlaceholder(byCode.Coordinate))
            return (byCode, Join(usedAsGiven, overrideWarning));

        string source = TryGetOverride(code, request, out _)
            ? "its position in MovementRequest.Coordinates was used"
            : "the code's own position was used";
        return (byCode, Join($"Coordinates (0, 0) given for {code} are a placeholder and were ignored; {source}.", overrideWarning));
    }

    /// <summary>
    /// Resolves a code: the caller's <see cref="MovementRequest.Coordinates"/> entry wins outright, then the embedded
    /// lists and the resolver. A (0, 0) entry is a placeholder and is skipped, unless nothing else can place the code.
    /// </summary>
    private (ResolvedLocation Resolved, string? Warning) ResolveCodeWithOverride(string code, MovementRequest request, HashSet<string> seaPortCodes)
    {
        if (!request.Coordinates.TryGetValue(code, out var entry))
            return (ResolveCode(code, request.Resolver, IsDeclaredSeaPort(code, request), seaPortCodes.Contains(code)), null);

        if (!IsPlaceholder(entry))
            return (AtGivenCoordinate(code, null, entry), null);

        try
        {
            return (ResolveCode(code, request.Resolver, IsDeclaredSeaPort(code, request), seaPortCodes.Contains(code)),
                $"MovementRequest.Coordinates gives (0, 0) for {code}, a placeholder, so it was ignored and the code's own position was used.");
        }
        catch (ArgumentException)
        {
            return (AtGivenCoordinate(code, null, entry),
                $"MovementRequest.Coordinates gives (0, 0) for {code}, usually a placeholder, but {code} has no listed position to use instead, so it was used as given.");
        }
    }

    /// <summary>
    /// Describes coordinates given with a code that lie further than the request's tolerance from the code's position:
    /// the caller's <see cref="MovementRequest.Coordinates"/> entry when there is one, otherwise the position in the
    /// embedded lists. Codes the lists do not know, such as a caller's own site codes, are not checked, and the
    /// resolver is not called for them.
    /// </summary>
    private string? DescribeCoordinateMismatch(string code, Coordinate given, MovementRequest request, HashSet<string> seaPortCodes)
    {
        if (double.IsPositiveInfinity(request.CoordinateCodeToleranceKm))
            return null;

        Coordinate reference;
        string described;
        if (TryGetOverride(code, request, out var overridden))
        {
            reference = overridden;
            described = "its position in MovementRequest.Coordinates";
        }
        else
        {
            ResolvedLocation listed;
            try
            {
                listed = ResolveCode(code, resolver: null, IsDeclaredSeaPort(code, request), seaPortCodes.Contains(code));
            }
            catch (ArgumentException)
            {
                return null;
            }

            reference = listed.Coordinate;
            described = listed.Name is null ? "its listed position" : $"its listed position ({listed.Name})";
        }

        double gapKm = Haversine.DistanceKm(given, reference);
        if (gapKm <= request.CoordinateCodeToleranceKm)
            return null;

        return $"Coordinates given for {code} lie {gapKm:N0} km from {described}, beyond the " +
            $"{request.CoordinateCodeToleranceKm:N0} km tolerance; the coordinates were used. Check that the code and coordinates name the same place.";
    }

    /// <summary>A caller who declares the sea-port function for a code means the port, so the port list stands.</summary>
    private static bool IsDeclaredSeaPort(string code, MovementRequest request) =>
        request.AdditionalLocationFunctions.TryGetValue(code, out var declared)
        && (declared & LocationFunctions.SeaPort) != 0;

    private static string? Join(string? first, string? second) =>
        first is null ? second : second is null ? first : $"{first} {second}";

    /// <inheritdoc />
    public ResolvedLocation Locate(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return ResolveCode(code.Trim().ToUpperInvariant(), null, declaredSeaPort: false, usedAsSeaPort: false);
    }

    private ResolvedLocation ResolveCode(string code, ILocationResolver? resolver, bool declaredSeaPort, bool usedAsSeaPort)
    {
        UnLocode? unLocode = UnLocodes.GetByCode(code);
        Port? port = SelectPortRecord(code, unLocode);

        // The port list has positions tuned to the lane network, so it wins when UN/LOCODE agrees on the name.
        // When the names disagree (the port list's CNSHG is Sanshan, UN/LOCODE's is Shanghai Pt) UN/LOCODE wins.
        // It also wins when the port list puts a same-named place far from the UN/LOCODE position: that is a
        // namesake filed under the code, such as the port list's USPIT, Pilottown in Louisiana, not Pittsburgh.
        // And it wins when it records the code as a named airport with a position, because the port-list record is
        // then the city's port filed under the airport's IATA code: UN/LOCODE's CNNGB is Ningbo Lishe International
        // Apt, 11 km from the port list's Ningbo, whose own code is CNNBO. A caller who declares the sea-port function
        // for the code in MovementRequest.AdditionalLocationFunctions means the port, so the port list stands. So does
        // a movement that uses the code only at the end of sea legs, when the port-list record lies within
        // PortListSeaAccessKm of the maritime network; further away it is inland, such as the port list's CNCGO,
        // Zhengzhou, or USTUS, Tucson, and the code stays the airport. The port-list record used for a port
        // carries the sea-port function.
        bool namedAirport = unLocode is { Coordinate: not null } && IsNamedAirport(unLocode);
        bool meansSeaPort = declaredSeaPort || (usedAsSeaPort && port != null && ReachesSeaNetwork(port));
        bool portIsOtherFacility = !meansSeaPort && namedAirport;
        if (port != null && !portIsOtherFacility && (unLocode == null || NamesAgree(port.Name, unLocode.Name))
            && (unLocode?.Coordinate is not { } listed || Haversine.DistanceKm(port.Coordinate, listed) <= PortListNamesakeKm))
        {
            var functions = (unLocode?.Functions ?? LocationFunctions.SeaPort) | (namedAirport ? LocationFunctions.SeaPort : LocationFunctions.None);
            return new ResolvedLocation(code, port.Name, port.Coordinate, port, "ports", functions);
        }

        if (unLocode?.Coordinate is { } position)
            return new ResolvedLocation(code, unLocode.Name, position, null, "unlocode", unLocode.Functions);

        // With no UN/LOCODE position to measure against, the name is the only evidence that the port list's record is
        // the place UN/LOCODE files under the code: the port list's USLBE is Laguna Beach, UN/LOCODE's is Latrobe.
        bool portIsNamesake = port != null && unLocode != null && !NamesProbablyAgree(port.Name, unLocode.Name);
        if (port != null && !portIsNamesake)
            return new ResolvedLocation(code, port.Name, port.Coordinate, port, "ports", unLocode?.Functions ?? LocationFunctions.SeaPort);

        if (resolver != null && resolver.TryResolve(code, out var fromResolver, out var name))
            return new ResolvedLocation(code, name, fromResolver, null, "resolver");

        string known = unLocode != null
            ? $"UN/LOCODE knows '{code}' as {unLocode.Name} ({DescribeFunctions(unLocode.Functions)}) but publishes no coordinates for it."
            : $"Location '{code}' is in neither the embedded port list nor the UN/LOCODE list.";
        if (portIsNamesake)
            known += $" The port list's {code}, {port!.Name}, is a different place.";
        throw new ArgumentException($"{known} Add its coordinate to MovementRequest.Coordinates or supply an ILocationResolver.");
    }

    /// <summary>
    /// How far a same-named port-list position may lie from the code's UN/LOCODE position and still be taken as
    /// the same place. A harbour can sit some way from the town UN/LOCODE places, as Cabo Negro (CLCNX) does at
    /// 49 km, but a port-list entry further away than this is a namesake filed under the code.
    /// </summary>
    private const double PortListNamesakeKm = 50.0;

    /// <summary>
    /// How far a port-list record may lie from the nearest maritime network node and still be taken as a sea port
    /// for a code UN/LOCODE files as an airport. The coastal ports filed under airport codes, such as Shanghai and
    /// Guangzhou, lie within 50 km; the others, inland cities such as Zhengzhou and Tucson and river ports the network
    /// does not reach, such as Nanjing, lie 78 to 1,282 km away. TradeRouterOptions.DefaultNetworkAccessWarningKm is
    /// documented as matching this value; review it when this changes.
    /// </summary>
    private const double PortListSeaAccessKm = 50.0;

    private bool ReachesSeaNetwork(Port port) =>
        Haversine.DistanceKm(port.Coordinate, Graph.GetCoordinate(Graph.FindNearestNode(port.Coordinate))) <= PortListSeaAccessKm;

    /// <summary>
    /// Whether UN/LOCODE files the code as an airport and nothing on the water: the airport function without the
    /// sea-port function (after the sea-port supplement), and a name containing the word "Apt" or "Airport".
    /// </summary>
    private static bool IsNamedAirport(UnLocode unLocode) =>
        (unLocode.Functions & LocationFunctions.Airport) != 0
        && (unLocode.Functions & LocationFunctions.SeaPort) == 0
        && AirportNameWord.IsMatch(unLocode.Name);

    private static readonly System.Text.RegularExpressions.Regex AirportNameWord = new(
        @"\b(?:apt|airport)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static bool NamesAgree(string portName, string unLocodeName)
    {
        string a = NormaliseName(portName);
        string b = NormaliseName(unLocodeName);
        if (a.Length < 4 || b.Length < 4)
            return a == b;
        return a == b || a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal);
    }

    private static string NormaliseName(string name)
    {
        var chars = new char[name.Length];
        int n = 0;
        foreach (char c in name.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.IsLetter(c))
                chars[n++] = char.ToLowerInvariant(c);
        }
        return new string(chars, 0, n);
    }

    /// <summary>
    /// A looser test than <see cref="NamesAgree"/>, for when no position can confirm the match. Ignoring words such
    /// as Port, Terminal and Saint, the names agree when one contains the other or they differ by a spelling variant,
    /// as Haerbin and Harbin or Nikolaevsk and Nikolayevsk do. Laguna Beach and Latrobe do not.
    /// </summary>
    private static bool NamesProbablyAgree(string portName, string unLocodeName)
    {
        if (NamesAgree(portName, unLocodeName))
            return true;
        var a = NameWords(portName);
        var b = NameWords(unLocodeName);
        string joinedA = string.Concat(a);
        string joinedB = string.Concat(b);
        if (Math.Min(joinedA.Length, joinedB.Length) >= 4
            && (joinedA.Contains(joinedB, StringComparison.Ordinal) || joinedB.Contains(joinedA, StringComparison.Ordinal)
                || SpellingVariants(joinedA, joinedB)))
            return true;
        return a.Any(x => b.Any(y => SpellingVariants(x, y)));
    }

    private static readonly HashSet<string> GenericNameWords = new(StringComparer.Ordinal)
    {
        "terminal", "marine", "port", "pt", "puerto", "harbour", "harbor", "havn", "oil", "apt", "airport",
        "international", "intl", "island", "pulau", "refinery", "east", "west", "north", "south", "new",
        "saint", "st", "de", "la", "the", "on", "na"
    };

    private static List<string> NameWords(string name)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        foreach (char c in name.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.IsLetter(c))
                word.Append(char.ToLowerInvariant(c));
            else if (c is '\'' or '’'
                || System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
                continue;
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }
        if (word.Length > 0)
            words.Add(word.ToString());
        words.RemoveAll(GenericNameWords.Contains);
        return words;
    }

    /// <summary>Words of at least four letters within one edit per four letters of the shorter.</summary>
    private static bool SpellingVariants(string a, string b)
    {
        int shorter = Math.Min(a.Length, b.Length);
        int allowed = Math.Max(1, shorter / 4);
        return shorter >= 4 && EditDistance(a, b) <= allowed;
    }

    private static int EditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }

    private static string DescribeFunctions(LocationFunctions functions)
    {
        if (functions == LocationFunctions.None)
            return "no recorded function";
        var parts = new List<string>(4);
        if ((functions & LocationFunctions.SeaPort) != 0) parts.Add("sea port");
        if ((functions & LocationFunctions.Airport) != 0) parts.Add("airport");
        if ((functions & LocationFunctions.RailTerminal) != 0) parts.Add("rail terminal");
        if ((functions & LocationFunctions.RoadTerminal) != 0) parts.Add("road terminal");
        if ((functions & LocationFunctions.Multimodal) != 0) parts.Add("multimodal");
        if (parts.Count == 0) parts.Add(functions.ToString().ToLowerInvariant());
        return string.Join(", ", parts);
    }

    private static MaritimeGraph ValidateGraph(MaritimeGraph? graph)
    {
        if (graph is null)
            throw new InvalidOperationException("The graph factory returned null.");
        if (!graph.IsReadOnly)
            throw new InvalidOperationException("The graph factory must return a graph finalized with BuildIndex().");
        return graph;
    }

    private static void ValidateMovement(MovementRequest request)
    {
        if (request.Legs is null || request.Legs.Count == 0)
            throw new ArgumentException("A movement needs at least one leg.", nameof(request));
        if (request.Emissions is null)
            throw new ArgumentException("Movement emissions cannot be null.", nameof(request));
        if (request.RoadDistanceEstimator is null)
            throw new ArgumentException("Movement road-distance estimator cannot be null.", nameof(request));
        if (!Enum.IsDefined(request.RoadRoutingMode))
            throw new ArgumentException("Movement road-routing mode is unknown.", nameof(request));
        if (!Enum.IsDefined(request.RoadDurationMode))
            throw new ArgumentException("Movement road-duration mode is unknown.", nameof(request));
        if (!Enum.IsDefined(request.RailRoutingMode))
            throw new ArgumentException("Movement rail-routing mode is unknown.", nameof(request));
        if (!double.IsFinite(request.RailNetworkSnapKm) || request.RailNetworkSnapKm < 0)
            throw new ArgumentOutOfRangeException(nameof(request.RailNetworkSnapKm), request.RailNetworkSnapKm, "Rail network snap distance must be finite and non-negative.");
        if (!(request.CoordinateCodeToleranceKm >= 0.0))
            throw new ArgumentOutOfRangeException(nameof(request.CoordinateCodeToleranceKm), request.CoordinateCodeToleranceKm, "Coordinate and code tolerance must be non-negative.");
        request.Emissions.Validate();
        ValidatePositiveOptional(request.CargoTonnes, nameof(request.CargoTonnes));
        ValidatePositiveOptional(request.CargoTeu, nameof(request.CargoTeu));
        if (!double.IsFinite(request.PortDwellHours) || request.PortDwellHours < 0)
            throw new ArgumentOutOfRangeException(nameof(request.PortDwellHours), request.PortDwellHours, "Port dwell must be finite and non-negative.");
        if (request.SeaOperationalAllowance is { } allowance && (!double.IsFinite(allowance) || allowance < 0))
            throw new ArgumentOutOfRangeException(nameof(request.SeaOperationalAllowance), allowance, "Sea operational allowance must be finite and non-negative.");
        if (!double.IsFinite(request.TransshipmentConnectionHours) || request.TransshipmentConnectionHours < 0)
            throw new ArgumentOutOfRangeException(nameof(request.TransshipmentConnectionHours), request.TransshipmentConnectionHours, "Transshipment connection time must be finite and non-negative.");
        ValidateHours(request.RailOriginTerminalHours, nameof(request.RailOriginTerminalHours), "Rail origin terminal time");
        ValidateHours(request.RailDestinationTerminalHours, nameof(request.RailDestinationTerminalHours), "Rail destination terminal time");
        ValidateHours(request.RailInterchangeHours, nameof(request.RailInterchangeHours), "Rail interchange time");
        ValidateHours(request.RailBorderCrossingHours, nameof(request.RailBorderCrossingHours), "Rail border-crossing time");
        if (request.SpeedsKmh.ContainsKey(TransportMode.Sea))
            throw new ArgumentException("Sea speed is taken from SeaOptions.SpeedKnots; remove the Sea entry from SpeedsKmh.", nameof(request));

        foreach (var (mode, speed) in request.SpeedsKmh)
        {
            if (!Enum.IsDefined(mode) || mode == TransportMode.Sea)
                throw new ArgumentException($"SpeedsKmh contains unsupported mode '{mode}'.", nameof(request));
            if (!double.IsFinite(speed) || speed <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), speed, $"Speed for {mode} must be finite and positive.");
        }

        (request.SeaOptions ?? new TradeRouterOptions()).Validate();
        for (int i = 0; i < request.Legs.Count; i++)
        {
            var leg = request.Legs[i] ?? throw new ArgumentException($"Movement leg {i + 1} is null.", nameof(request));
            if (!Enum.IsDefined(leg.Mode))
                throw new ArgumentException($"Movement leg {i + 1} has an unknown transport mode.", nameof(request));
            if (!Enum.IsDefined(leg.Kind) || !Enum.IsDefined(leg.FromKind) || !Enum.IsDefined(leg.ToKind))
                throw new ArgumentException($"Movement leg {i + 1} has an unknown leg or waypoint kind.", nameof(request));
        }

        // Pickup legs come first and delivery legs last, each run's legs together. Throws when they do not.
        MovementTopology.Build(request.Legs, nameof(request));

        foreach (var (code, coordinate) in request.Coordinates)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("Movement coordinate keys cannot be blank.", nameof(request));
            coordinate.Validate();
        }

        foreach (var (code, functions) in request.AdditionalLocationFunctions)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("Additional location function keys cannot be blank.", nameof(request));
            if ((functions & ~AllLocationFunctions) != 0)
                throw new ArgumentException($"Additional location functions for {code} contain unknown flags.", nameof(request));
        }

        ValidateRouteOverrides(request, request.RoadRouteOverrides, TransportMode.Road);
        ValidateRouteOverrides(request, request.RailRouteOverrides, TransportMode.Rail);
        foreach (var (sequence, count) in request.RailInterchangeCounts)
        {
            if (sequence < 1 || sequence > request.Legs.Count || request.Legs[sequence - 1].Mode != TransportMode.Rail)
                throw new ArgumentException($"Rail interchange count sequence {sequence} does not refer to a rail leg.", nameof(request));
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(request), count, $"Rail interchange count for leg {sequence} must be non-negative.");
        }
    }

    private static void ValidateRouteOverrides(
        MovementRequest request,
        IReadOnlyDictionary<int, SuppliedRoute> overrides,
        TransportMode mode)
    {
        string prefix = $"{mode} route override sequence";
        foreach (var (sequence, route) in overrides)
        {
            if (sequence < 1 || sequence > request.Legs.Count)
                throw new ArgumentException($"{prefix} {sequence} is outside the movement's leg range.", nameof(request));
            if (request.Legs[sequence - 1].Mode != mode)
                throw new ArgumentException($"{prefix} {sequence} does not refer to a {mode.ToWireString()} leg.", nameof(request));
            if (route is null)
                throw new ArgumentException($"{prefix} {sequence} is null.", nameof(request));
            if (!double.IsFinite(route.DistanceKm) || route.DistanceKm < 0.0)
                throw new ArgumentOutOfRangeException(nameof(request), route.DistanceKm, $"{prefix} {sequence} has an invalid distance.");
            if (route.DurationHours.HasValue && (!double.IsFinite(route.DurationHours.Value) || route.DurationHours.Value < 0.0))
                throw new ArgumentOutOfRangeException(nameof(request), route.DurationHours, $"{prefix} {sequence} has an invalid duration.");
            if (route.DistanceKm > 0.0 && route.DurationHours is <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(request), route.DurationHours, $"{prefix} {sequence} has a non-positive duration for a non-zero distance.");
            if (string.IsNullOrWhiteSpace(route.Source))
                throw new ArgumentException($"{prefix} {sequence} has a blank source.", nameof(request));
            if (route.Geometry is { Count: > 0 and < 2 })
                throw new ArgumentException($"{prefix} {sequence} geometry needs at least two positions.", nameof(request));
            if (route.Geometry != null)
            {
                foreach (var coordinate in route.Geometry)
                    coordinate.Validate();
            }
        }
    }

    private static void ValidatePositiveOptional(double? value, string name)
    {
        if (value.HasValue && (!double.IsFinite(value.Value) || value.Value <= 0))
            throw new ArgumentOutOfRangeException(name, value, "Cargo amount must be finite and positive when supplied.");
    }

    private static void ValidateHours(double value, string name, string description)
    {
        if (!double.IsFinite(value) || value < 0)
            throw new ArgumentOutOfRangeException(name, value, $"{description} must be finite and non-negative.");
    }

    private static void ValidateWaypoint(
        int sequence,
        string endpoint,
        WaypointKind waypointKind,
        TransportMode mode,
        ResolvedLocation location,
        IReadOnlyDictionary<string, LocationFunctions> additionalFunctions)
    {
        if (!location.Functions.HasValue)
            return;

        LocationFunctions functions = location.Functions.Value;
        if (location.Code != null && additionalFunctions.TryGetValue(location.Code, out var declared))
            functions |= declared;
        LocationFunctions requiredByKind = waypointKind switch
        {
            WaypointKind.Unspecified or WaypointKind.Place => LocationFunctions.None,
            WaypointKind.Port => LocationFunctions.SeaPort,
            WaypointKind.Airport => LocationFunctions.Airport,
            WaypointKind.Station => LocationFunctions.RailTerminal,
            WaypointKind.Terminal => LocationFunctions.SeaPort | LocationFunctions.RailTerminal | LocationFunctions.RoadTerminal | LocationFunctions.Multimodal,
            WaypointKind.Depot => LocationFunctions.RoadTerminal | LocationFunctions.RailTerminal | LocationFunctions.Multimodal,
            _ => throw new ArgumentOutOfRangeException(nameof(waypointKind), waypointKind, "Unknown waypoint kind.")
        };

        if (requiredByKind != LocationFunctions.None && (functions & requiredByKind) == 0)
        {
            throw new ArgumentException(
                $"Leg {sequence} {endpoint} location {location.Label} is declared as {waypointKind}, " +
                $"but UN/LOCODE records {DescribeFunctions(functions)}. {AdditionalFunctionsHint}");
        }

        LocationFunctions requiredByMode = mode switch
        {
            TransportMode.Sea => LocationFunctions.SeaPort,
            TransportMode.Air => LocationFunctions.Airport,
            // Multimodal facilities and inland container depots are commonly rail-served.
            TransportMode.Rail => LocationFunctions.RailTerminal | LocationFunctions.Multimodal,
            TransportMode.Road => LocationFunctions.None,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown transport mode.")
        };
        if (requiredByMode != LocationFunctions.None && (functions & requiredByMode) == 0)
        {
            throw new ArgumentException(
                $"Leg {sequence} uses {mode}, but its {endpoint} location {location.Label} is recorded as " +
                $"{DescribeFunctions(functions)} rather than a compatible {mode.ToString().ToLowerInvariant()} terminal. " +
                AdditionalFunctionsHint);
        }
    }

    private const string AdditionalFunctionsHint =
        "If the UN/LOCODE record is incomplete, declare the function in MovementRequest.AdditionalLocationFunctions.";

    private static readonly LocationFunctions AllLocationFunctions =
        Enum.GetValues<LocationFunctions>().Aggregate(LocationFunctions.None, (all, flag) => all | flag);
}
