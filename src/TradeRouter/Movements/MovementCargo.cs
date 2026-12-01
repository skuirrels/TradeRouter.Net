namespace TradeRouter.Movements;

/// <summary>
/// The cargo a leg is charged on. <see cref="FromMovement"/> legs use the movement's stated cargo exactly as every
/// earlier release did; the others carry a load worked out from the stops of their run.
/// </summary>
internal readonly record struct LegCargo(double? Kg, double? Teu, bool FromMovement, bool EvenSplit);

/// <summary>
/// Works out the load on every leg of a movement from the cargo handled at each pickup and delivery stop. A pickup
/// leg's stop is its start, where cargo is collected; a delivery leg's stop is its end, where cargo is dropped. So the
/// load grows along a pickup run and shrinks along a delivery run. Stops without a weight share equally whatever is
/// left of the movement's weight.
/// </summary>
internal static class MovementCargo
{
    // Stated weights may exceed the movement total by rounding without being an error.
    private const double ToleranceKg = 0.5;

    public static LegCargo[] Resolve(MovementRequest request, MovementTopology topology)
    {
        var legs = request.Legs;
        var cargo = new LegCargo[legs.Count];
        var movementCargo = new LegCargo(request.CargoTonnes * 1000.0, request.CargoTeu, FromMovement: true, EvenSplit: false);
        for (int i = 0; i < cargo.Length; i++)
            cargo[i] = movementCargo;

        double? movementKg = request.CargoTonnes * 1000.0;
        double? estimatedKg = movementKg ?? request.CargoTeu * request.Emissions.AverageTonnesPerTeu * 1000.0;

        var pickup = ResolveSide(legs, topology.PickupRuns, LegKind.Pickup, movementKg, estimatedKg,
            poolIsEstimate: movementKg is null, cargo);

        // Main carriage carries the movement's cargo. Without one, it carries everything collected.
        LegCargo? collected = request.CargoTonnes is null && request.CargoTeu is null && pickup is { } totals && (totals.Kg.HasValue || totals.Teu.HasValue)
            ? new LegCargo(totals.Kg, totals.Teu, FromMovement: false, totals.EvenSplit)
            : null;
        if (collected is { } carried)
        {
            foreach (int index in topology.MainLegs)
                cargo[index] = carried;
        }

        // Deliveries cannot drop more than main carriage brought: the movement's weight, else the weight collected.
        // A collected weight estimated from the TEU count is shared among delivery stops but never limits them.
        double? mainKg = movementKg ?? (pickup is { Estimated: false } collectedTotals ? collectedTotals.Kg : null);
        double? deliveryPool = mainKg ?? pickup?.Kg ?? estimatedKg;
        var delivery = ResolveSide(legs, topology.DeliveryRuns, LegKind.Delivery, mainKg, deliveryPool,
            poolIsEstimate: mainKg is null, cargo);

        if (topology.MainLegs.Count > 0 && collected is null && request.CargoTonnes is null
            && request.CargoTeu is null && delivery is { } dropped && (dropped.Kg.HasValue || dropped.Teu.HasValue))
        {
            // Nothing was collected or stated for the movement, so main carriage carries everything dropped.
            var main = new LegCargo(dropped.Kg, dropped.Teu, FromMovement: false, dropped.EvenSplit);
            foreach (int index in topology.MainLegs)
                cargo[index] = main;
        }

        return cargo;
    }

    private readonly record struct SideTotals(double? Kg, double? Teu, bool EvenSplit, bool Estimated);

    /// <summary>
    /// Fills in the load on every leg of one side and returns the side's total, or null when the side uses the
    /// movement's cargo unchanged. <paramref name="limitKg"/> is the stated weight the side's stops may not exceed;
    /// <paramref name="poolKg"/> is the weight shared among stops without one, and <paramref name="poolIsEstimate"/>
    /// says it was estimated from the TEU count rather than stated.
    /// </summary>
    private static SideTotals? ResolveSide(
        IReadOnlyList<MovementLeg> legs,
        IReadOnlyList<MovementTopology.Run> runs,
        LegKind side,
        double? limitKg,
        double? poolKg,
        bool poolIsEstimate,
        LegCargo[] cargo)
    {
        var stops = runs.SelectMany(run => run.Legs).ToArray();
        if (stops.Length == 0)
            return null;

        bool anyKg = stops.Any(i => legs[i].StopKg.HasValue);
        bool anyTeu = stops.Any(i => legs[i].StopTeu.HasValue);

        // A single pickup or delivery with no stop cargo is the shape every earlier release supported, and keeps the
        // movement's cargo exactly as before.
        if (!anyKg && !anyTeu && stops.Length == 1)
            return null;

        string name = side.ToWireString();
        double statedKg = stops.Sum(i => legs[i].StopKg ?? 0.0);
        int missing = stops.Count(i => !legs[i].StopKg.HasValue);

        if (limitKg is { } limit && statedKg > limit + ToleranceKg)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"The {name} stops add up to {statedKg:N0} kg, more than the {limit:N0} kg the movement carries."),
                "request");
        }

        double? shareKg = null;
        if (missing > 0)
        {
            if (anyKg && limitKg is null)
            {
                throw new ArgumentException(
                    $"{missing} {name} stop{(missing == 1 ? " has" : "s have")} no weight, and the movement has no total weight " +
                    "to share among them. Give every stop a weight, or set the movement's cargo weight.",
                    "request");
            }

            double? pool = anyKg ? limitKg : poolKg;
            if (pool is { } total)
            {
                // Stops left with nothing to carry are almost certainly a data mistake, not empty collections.
                if (anyKg && total - statedKg <= ToleranceKg)
                {
                    throw new ArgumentException(
                        FormattableString.Invariant(
                            $"The {name} stops with a weight add up to {statedKg:N0} kg, leaving nothing of the {total:N0} kg the movement carries for {missing} stop{(missing == 1 ? "" : "s")} without one."),
                        "request");
                }
                shareKg = (total - statedKg) / missing;
            }
        }

        // Only a weight shared among two or more stops is an even split; one stop given the whole remainder is not.
        bool splitShares = shareKg.HasValue && stops.Length > 1;

        double? sideKg = 0.0;
        double sideTeu = 0.0;
        bool sideSplit = false;
        foreach (var run in runs)
        {
            // A pickup leg leaves its stop with everything collected so far; a delivery leg arrives at its stop with
            // everything still to drop on the run.
            var order = side == LegKind.Pickup ? run.Legs : run.Legs.Reverse().ToArray();
            double? kg = 0.0;
            double? teu = null;
            bool split = false;
            foreach (int index in order)
            {
                var leg = legs[index];
                double? stopKg = leg.StopKg ?? shareKg;
                kg = kg is null || stopKg is null ? null : kg + stopKg;
                if (leg.StopTeu is { } stopTeu)
                    teu = (teu ?? 0.0) + stopTeu;
                split |= !leg.StopKg.HasValue && splitShares;
                cargo[index] = new LegCargo(kg, teu, FromMovement: false, split);
            }

            sideKg = sideKg is null || kg is null ? null : sideKg + kg;
            sideTeu += teu ?? 0.0;
            sideSplit |= split;
        }

        bool estimated = shareKg.HasValue && !anyKg && poolIsEstimate;
        return new SideTotals(sideKg, anyTeu ? sideTeu : null, sideSplit, estimated);
    }
}
