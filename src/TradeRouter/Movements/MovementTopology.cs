namespace TradeRouter.Movements;

/// <summary>
/// The shape of a movement: its pickup runs, main-carriage legs and delivery runs, and which legs each leg follows.
/// A movement without named runs and with at most one pickup and one delivery leg is the single chain every earlier
/// release accepted, and each of its legs follows the one before it.
/// </summary>
internal sealed class MovementTopology
{
    /// <summary>One pickup or delivery run: the zero-based indices of its legs, in travel order.</summary>
    internal sealed record Run(LegKind Kind, string? Name, IReadOnlyList<int> Legs);

    public IReadOnlyList<Run> PickupRuns { get; }

    public IReadOnlyList<int> MainLegs { get; }

    public IReadOnlyList<Run> DeliveryRuns { get; }

    /// <summary>For each leg, the legs it continues from: the previous leg of its run, or the legs meeting at the hub.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Predecessors { get; }

    /// <summary>For each leg, the run it belongs to, or null for a main-carriage leg.</summary>
    public IReadOnlyList<Run?> RunOf { get; }

    private MovementTopology(
        IReadOnlyList<Run> pickupRuns,
        IReadOnlyList<int> mainLegs,
        IReadOnlyList<Run> deliveryRuns,
        int legCount)
    {
        PickupRuns = pickupRuns;
        MainLegs = mainLegs;
        DeliveryRuns = deliveryRuns;

        var predecessors = new IReadOnlyList<int>[legCount];
        var runOf = new Run?[legCount];
        for (int i = 0; i < legCount; i++)
            predecessors[i] = [];

        var pickupEnds = pickupRuns.Select(run => run.Legs[^1]).ToArray();
        foreach (var run in pickupRuns)
        {
            for (int j = 0; j < run.Legs.Count; j++)
            {
                runOf[run.Legs[j]] = run;
                if (j > 0)
                    predecessors[run.Legs[j]] = [run.Legs[j - 1]];
            }
        }

        for (int j = 0; j < mainLegs.Count; j++)
            predecessors[mainLegs[j]] = j == 0 ? pickupEnds : [mainLegs[j - 1]];

        IReadOnlyList<int> deliveryStart = mainLegs.Count > 0 ? [mainLegs[^1]] : pickupEnds;
        foreach (var run in deliveryRuns)
        {
            for (int j = 0; j < run.Legs.Count; j++)
            {
                runOf[run.Legs[j]] = run;
                predecessors[run.Legs[j]] = j == 0 ? deliveryStart : [run.Legs[j - 1]];
            }
        }

        Predecessors = predecessors;
        RunOf = runOf;
    }

    /// <summary>
    /// Reads the shape of a list of legs, throwing <see cref="ArgumentException"/> when pickup legs do not all come
    /// first, delivery legs do not all come last, a run's legs are not consecutive, or a main-carriage leg names a
    /// run or a stop cargo. Legs are not checked for null here; validation has done that.
    /// </summary>
    public static MovementTopology Build(IReadOnlyList<MovementLeg> legs, string paramName)
    {
        var pickupRuns = new List<Run>();
        var mainLegs = new List<int>();
        var deliveryRuns = new List<Run>();
        int phase = 0; // 0 pickups, 1 main carriage, 2 deliveries

        for (int i = 0; i < legs.Count; i++)
        {
            var leg = legs[i];
            int sequence = i + 1;
            if (leg.Run is { } name && string.IsNullOrWhiteSpace(name))
                throw new ArgumentException($"Movement leg {sequence} has a blank run name.", paramName);
            ValidateStopCargo(leg.StopKg, sequence, "weight", paramName);
            ValidateStopCargo(leg.StopTeu, sequence, "TEU count", paramName);

            switch (leg.Kind)
            {
                case LegKind.Pickup:
                    if (phase > 0)
                        throw new ArgumentException(
                            $"Pickup leg {sequence} must come before every main-carriage and delivery leg.", paramName);
                    AddToRun(pickupRuns, LegKind.Pickup, leg.Run, i, paramName);
                    break;
                case LegKind.Main:
                    if (phase > 1)
                        throw new ArgumentException(
                            $"Delivery leg {sequence - 1} must come after every pickup and main-carriage leg.", paramName);
                    if (leg.Run is not null)
                        throw new ArgumentException(
                            $"Main-carriage leg {sequence} cannot belong to a run; only pickup and delivery legs can.", paramName);
                    if (leg.StopKg.HasValue || leg.StopTeu.HasValue)
                        throw new ArgumentException(
                            $"Main-carriage leg {sequence} cannot carry stop cargo; it takes its cargo from the movement.", paramName);
                    phase = 1;
                    mainLegs.Add(i);
                    break;
                default:
                    phase = 2;
                    AddToRun(deliveryRuns, LegKind.Delivery, leg.Run, i, paramName);
                    break;
            }
        }

        return new MovementTopology(pickupRuns, mainLegs, deliveryRuns, legs.Count);
    }

    private static void AddToRun(List<Run> runs, LegKind kind, string? name, int index, string paramName)
    {
        if (runs.Count > 0 && string.Equals(runs[^1].Name, name, StringComparison.Ordinal))
        {
            ((List<int>)runs[^1].Legs).Add(index);
            return;
        }

        if (runs.Any(run => string.Equals(run.Name, name, StringComparison.Ordinal)))
        {
            string label = name is null ? "unnamed" : $"\"{name}\"";
            throw new ArgumentException(
                $"The legs of {kind.ToWireString()} run {label} must be consecutive; leg {index + 1} is separated from the rest of its run.",
                paramName);
        }

        runs.Add(new Run(kind, name, new List<int> { index }));
    }

    private static void ValidateStopCargo(double? value, int sequence, string what, string paramName)
    {
        if (value is { } amount && (!double.IsFinite(amount) || amount <= 0))
            throw new ArgumentOutOfRangeException(paramName, amount, $"Stop {what} on movement leg {sequence} must be finite and positive.");
    }
}
