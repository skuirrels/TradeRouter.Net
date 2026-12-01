using System.Text.Json;
using AwesomeAssertions;
using TradeRouter.Movements;
using Xunit;

namespace TradeRouter.Tests;

public class MultiStopMovementTests
{
    private const double Precision = 1e-6;

    // Two pickup runs into Felixstowe, sea to Shanghai, two delivery runs out of Shanghai.
    private static MovementPlan ConsolidationPlan(double? kgA = 450, double? kgB = 1200, double? kgC = 830) => MovementPlan
        .FromPickups(
            // Run 1: single collection, GBMNC straight to the hub
            PickupRun.CollectFrom(Waypoint.Place("GBMNC"), kg: kgA)
                .To(Waypoint.Port("GBFXT"), TransportMode.Road),

            // Run 2: milk run, collects at GBBHM, then GBCVT, then to the hub
            PickupRun.CollectFrom(Waypoint.Place("GBBHM"), kg: kgB)                 // first collection
                .CollectFrom(Waypoint.Place("GBCVT"), TransportMode.Road, kg: kgC)  // second collection
                .To(Waypoint.Port("GBFXT"), TransportMode.Road))                    // into the hub

        // Main carriage from the hub
        .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)

        .DeliverToEach(
            // Run 1: single drop, CNSHA straight to CNSZX
            DeliveryRun.DropAt(Waypoint.Place("CNSZX"), TransportMode.Road),

            // Run 2: multi-drop, CNSHA to CNHGH, then on to CNNGB
            DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road)     // first drop
                       .DropAt(Waypoint.Place("CNNGB"), TransportMode.Road));   // second drop

    private static MovementResult Calculate(MovementPlan plan, double? cargoTonnes = null, double? cargoTeu = null) =>
        TradeRouterEngine.Default.CalculateMovement(new MovementRequest
        {
            Legs = [.. plan.Legs],
            CargoTonnes = cargoTonnes,
            CargoTeu = cargoTeu
        });

    [Fact]
    public void FromPickupsAndDeliverToEach_BuildOneLegPerStopWithRunsAndStopCargo()
    {
        var legs = ConsolidationPlan().Legs;

        legs.Select(leg => $"{leg.Kind} {leg.Run} {leg.From.Code}-{leg.To.Code} {leg.Mode} {leg.StopKg}").Should().Equal(
            "Pickup 1 GBMNC-GBFXT Road 450",
            "Pickup 2 GBBHM-GBCVT Road 1200",
            "Pickup 2 GBCVT-GBFXT Road 830",
            "Main  GBFXT-CNSHA Sea ",
            "Delivery 1 CNSHA-CNSZX Road ",
            "Delivery 2 CNSHA-CNHGH Road ",
            "Delivery 2 CNHGH-CNNGB Road ");
        legs[0].FromKind.Should().Be(WaypointKind.Place);
        legs[0].ToKind.Should().Be(WaypointKind.Port);
        legs[4].FromKind.Should().Be(WaypointKind.Port);
    }

    [Fact]
    public void CalculateMovement_LoadGrowsAlongMilkRunAndMainCarriesEverythingCollected()
    {
        var result = Calculate(ConsolidationPlan());

        result.Legs.Select(leg => leg.CargoKg).Take(4).Should().Equal(450.0, 1200.0, 2030.0, 2480.0);
        result.Legs[3].Co2eBasis.Should().Be("tonnes");
        result.Legs[0].Co2eKg.Should().BeApproximately(result.Legs[0].Co2eKgPerTonne * 0.45, Precision);
    }

    [Fact]
    public void CalculateMovement_DeliveryStopsWithoutWeightShareMainCarriageEqually()
    {
        var result = Calculate(ConsolidationPlan());

        double share = 2480.0 / 3;
        result.Legs[4].CargoKg.Should().BeApproximately(share, Precision);
        result.Legs[5].CargoKg.Should().BeApproximately(2 * share, Precision, "the multi-drop leaves the hub with both drops");
        result.Legs[6].CargoKg.Should().BeApproximately(share, Precision);
        result.Legs.Skip(4).Should().AllSatisfy(leg => leg.Co2eBasis.Should().Be("even_split"));
        result.Legs.Take(4).Should().AllSatisfy(leg => leg.Co2eBasis.Should().NotBe("even_split"));
    }

    [Fact]
    public void CalculateMovement_SeparatePickupsWithOnlyATotalWeightShareItEqually()
    {
        var plan = MovementPlan
            .FromPickups(
                PickupRun.CollectFrom(Waypoint.Place("GBMNC")).To(Waypoint.Port("GBFXT"), TransportMode.Road),
                PickupRun.CollectFrom(Waypoint.Place("GBBHM")).To(Waypoint.Port("GBFXT"), TransportMode.Road),
                PickupRun.CollectFrom(Waypoint.Place("GBCVT")).To(Waypoint.Port("GBFXT"), TransportMode.Road))
            .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
            .DeliverTo(Waypoint.Place("CNSZX"), TransportMode.Road);

        var result = Calculate(plan, cargoTonnes: 2.48);

        result.Legs.Take(3).Should().AllSatisfy(leg =>
        {
            leg.CargoKg.Should().BeApproximately(2480.0 / 3, Precision);
            leg.Co2eBasis.Should().Be("even_split");
        });
        result.Legs[3].CargoKg.Should().BeApproximately(2480.0, Precision);
        result.Legs[3].Feature.Properties.CargoKg.Should().BeNull("main carriage uses the movement's cargo as before");
        result.Legs[4].Co2eBasis.Should().Be("tonnes", "a single delivery keeps the movement's cargo");
        result.Legs[4].Feature.Properties.CargoKg.Should().BeNull();
    }

    [Fact]
    public void CalculateMovement_MissingStopWeightsShareTheRemainder()
    {
        var result = Calculate(ConsolidationPlan(kgA: 450, kgB: null, kgC: 830), cargoTonnes: 2.48);

        result.Legs[1].CargoKg.Should().BeApproximately(1200.0, Precision);
        result.Legs[1].Co2eBasis.Should().Be("even_split");
        result.Legs[2].CargoKg.Should().BeApproximately(2030.0, Precision);
        result.Legs[0].Co2eBasis.Should().Be("tonnes");
    }

    [Fact]
    public void CalculateMovement_RejectsStopWeightsAboveTheMovementWeight()
    {
        var act = () => Calculate(ConsolidationPlan(), cargoTonnes: 2.0);

        act.Should().Throw<ArgumentException>().WithMessage("The pickup stops add up to 2,480 kg, more than the 2,000 kg the movement carries.*");
    }

    [Fact]
    public void CalculateMovement_RejectsMissingStopWeightsWithNoTotalToShare()
    {
        var act = () => Calculate(ConsolidationPlan(kgA: 450, kgB: null, kgC: 830));

        act.Should().Throw<ArgumentException>().WithMessage("1 pickup stop has no weight, and the movement has no total weight*");
    }

    [Fact]
    public void CalculateMovement_RejectsDeliveriesAboveWhatWasCollected()
    {
        var plan = MovementPlan
            .FromPickups(PickupRun.CollectFrom(Waypoint.Place("GBMNC"), kg: 500).To(Waypoint.Port("GBFXT"), TransportMode.Road))
            .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
            .DeliverToEach(
                DeliveryRun.DropAt(Waypoint.Place("CNSZX"), TransportMode.Road, kg: 400),
                DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road, kg: 300));

        var act = () => Calculate(plan);

        act.Should().Throw<ArgumentException>().WithMessage("The delivery stops add up to 700 kg, more than the 500 kg the movement carries.*");
    }

    [Fact]
    public void CalculateMovement_EstimatedPickupWeightDoesNotLimitDeliveries()
    {
        // Only a TEU count is known, so the pickups share an estimate of 10 t; the stated deliveries add up to more.
        var plan = MovementPlan
            .FromPickups(
                PickupRun.CollectFrom(Waypoint.Place("GBMNC")).To(Waypoint.Port("GBFXT"), TransportMode.Road),
                PickupRun.CollectFrom(Waypoint.Place("GBBHM")).To(Waypoint.Port("GBFXT"), TransportMode.Road))
            .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
            .DeliverToEach(
                DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road, kg: 7000),
                DeliveryRun.DropAt(Waypoint.Place("CNNKG"), TransportMode.Road, kg: 5000));

        var result = Calculate(plan, cargoTeu: 1);

        result.Legs[0].CargoKg.Should().BeApproximately(5000.0, Precision);
        result.Legs[3].CargoKg.Should().Be(7000.0);
        result.Legs[4].CargoKg.Should().Be(5000.0);
    }

    [Fact]
    public void CalculateMovement_RejectsStopsLeftWithNothingToCarry()
    {
        var act = () => Calculate(ConsolidationPlan(kgA: 450, kgB: null, kgC: 2030), cargoTonnes: 2.48);

        act.Should().Throw<ArgumentException>().WithMessage(
            "The pickup stops with a weight add up to 2,480 kg, leaving nothing of the 2,480 kg the movement carries for 1 stop without one.*");
    }

    [Fact]
    public async Task CalculateMovement_RejectsPickupRunsThatMissEachOtherBeforeCallingTheProvider()
    {
        var provider = new CountingProvider();
        var request = new MovementRequest
        {
            Legs =
            [
                new MovementLeg("GBMNC", "GBFXT", TransportMode.Road, LegKind.Pickup) { Run = "1" },
                new MovementLeg("GBBHM", "GBSOU", TransportMode.Road, LegKind.Pickup) { Run = "2" }
            ],
            RoadRouteProvider = provider
        };

        var act = async () => await TradeRouterEngine.Default.CalculateMovementAsync(request);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*Every pickup run must end at the same place.*");
        provider.Calls.Should().Be(0);
    }

    private sealed class CountingProvider : IRoadRouteProvider
    {
        public int Calls { get; private set; }

        public ValueTask<RoadRouteResult> RouteAsync(RoadRouteRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            return ValueTask.FromResult(new RoadRouteResult { Status = RoadRouteStatus.Unavailable, Source = "counting" });
        }
    }

    [Fact]
    public void CalculateMovement_TimeFollowsTheSlowestRunsAndDistanceCountsEveryLeg()
    {
        var result = Calculate(ConsolidationPlan());

        var slowestPickup = result.Runs.Where(run => run.Kind == LegKind.Pickup).MaxBy(run => run.TransitHours)!;
        var slowestDelivery = result.Runs.Where(run => run.Kind == LegKind.Delivery).MaxBy(run => run.TransitHours)!;
        var expected = slowestPickup.Legs.Append(result.Legs[3]).Concat(slowestDelivery.Legs).ToArray();

        result.CriticalPath.Should().Equal(expected.Select(leg => leg.Sequence));
        result.CriticalPath.Count.Should().BeLessThan(result.Legs.Count);
        result.TotalTransitHours.Should().BeApproximately(expected.Sum(leg => leg.TransitHours), Precision);
        result.TotalDurationHours.Should().BeApproximately(expected.Sum(leg => leg.DurationHours), Precision);
        result.TotalLength.Should().BeApproximately(result.Legs.Sum(leg => leg.Length), Precision);
        result.TotalCo2eKg.Should().BeApproximately(result.Legs.Sum(leg => leg.Co2eKg ?? 0.0), Precision);
    }

    [Fact]
    public void CalculateMovement_CO2ePerTonneFollowsTheHighestEmittingRunOnEachSide()
    {
        var result = Calculate(ConsolidationPlan());

        double pickup = result.Runs.Where(run => run.Kind == LegKind.Pickup).Max(run => run.Co2eKgPerTonne);
        double delivery = result.Runs.Where(run => run.Kind == LegKind.Delivery).Max(run => run.Co2eKgPerTonne);

        result.TotalCo2eKgPerTonne.Should().BeApproximately(pickup + result.Legs[3].Co2eKgPerTonne + delivery, Precision);
    }

    [Fact]
    public void CalculateMovement_ReportsEachRun()
    {
        var result = Calculate(ConsolidationPlan());

        result.Runs.Select(run => $"{run.Kind} {run.Name} {run.Legs.Count}").Should().Equal(
            "Pickup 1 1", "Pickup 2 2", "Delivery 1 1", "Delivery 2 2");
        result.Runs[1].Length.Should().BeApproximately(result.Legs[1].Length + result.Legs[2].Length, Precision);
        result.Runs[1].Co2eKg.Should().BeApproximately(result.Legs[1].Co2eKg!.Value + result.Legs[2].Co2eKg!.Value, Precision);
    }

    [Fact]
    public void CalculateMovement_WritesRunAndLoadOnlyForRunLegs()
    {
        var json = JsonDocument.Parse(Calculate(ConsolidationPlan()).ToJson());
        var features = json.RootElement.GetProperty("features").EnumerateArray()
            .Select(feature => feature.GetProperty("properties")).ToArray();

        features[2].GetProperty("run").GetString().Should().Be("2");
        features[2].GetProperty("cargo_kg").GetDouble().Should().BeApproximately(2030.0, Precision);
        features[3].TryGetProperty("run", out _).Should().BeFalse();
    }

    [Fact]
    public void CalculateMovement_SingleChainJsonHasNoRunOrLoad()
    {
        var plan = MovementPlan
            .From(Waypoint.Place("GBMNC"))
            .PickupTo(Waypoint.Port("GBFXT"), TransportMode.Road)
            .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
            .DeliverTo(Waypoint.Place("CNSZX"), TransportMode.Road);

        var result = Calculate(plan, cargoTonnes: 2.48);
        string json = result.ToJson();

        json.Should().NotContain("\"run\"").And.NotContain("cargo_kg").And.NotContain("even_split");
        result.CriticalPath.Should().Equal(1, 2, 3);
        result.TotalTransitHours.Should().Be(result.Legs.Sum(leg => leg.TransitHours));
        result.Legs.Should().AllSatisfy(leg => leg.CargoKg.Should().BeApproximately(2480.0, Precision));
    }

    [Fact]
    public void RepeatedPickupToAndDeliverTo_BuildAMilkRunAndAMultiDrop()
    {
        var plan = MovementPlan
            .From(Waypoint.Place("GBBHM"))
            .PickupTo(Waypoint.Place("GBCVT"), TransportMode.Road)
            .PickupTo(Waypoint.Port("GBFXT"), TransportMode.Road)
            .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
            .DeliverTo(Waypoint.Place("CNHGH"), TransportMode.Road)
            .DeliverTo(Waypoint.Place("CNNGB"), TransportMode.Road);

        var result = Calculate(plan, cargoTonnes: 2.0);

        result.Runs.Select(run => run.Legs.Count).Should().Equal(2, 2);
        result.CriticalPath.Should().Equal(1, 2, 3, 4, 5);
        result.Legs.Select(leg => leg.CargoKg).Should().Equal(1000.0, 2000.0, 2000.0, 2000.0, 1000.0);
    }

    [Fact]
    public void FluentPlan_RejectsOutOfOrderRuns()
    {
        var pickups = MovementPlan.FromPickups(
            PickupRun.CollectFrom(Waypoint.Place("GBMNC")).To(Waypoint.Port("GBFXT"), TransportMode.Road));
        var delivered = pickups.ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
            .DeliverToEach(DeliveryRun.DropAt(Waypoint.Place("CNSZX"), TransportMode.Road));

        var pickupAfterRuns = () => pickups.PickupTo(Waypoint.Port("GBLGP"), TransportMode.Road);
        var deliverAfterRuns = () => delivered.DeliverTo(Waypoint.Place("CNHGH"), TransportMode.Road);
        var mainAfterRuns = () => delivered.ThenTo(Waypoint.Port("SGSIN"), TransportMode.Sea);
        var differentHubs = () => MovementPlan.FromPickups(
            PickupRun.CollectFrom(Waypoint.Place("GBMNC")).To(Waypoint.Port("GBFXT"), TransportMode.Road),
            PickupRun.CollectFrom(Waypoint.Place("GBBHM")).To(Waypoint.Port("GBSOU"), TransportMode.Road));
        var noHub = () => MovementPlan.FromPickups(PickupRun.CollectFrom(Waypoint.Place("GBMNC")));

        pickupAfterRuns.Should().Throw<InvalidOperationException>();
        deliverAfterRuns.Should().Throw<InvalidOperationException>().WithMessage("*after the delivery leg*");
        mainAfterRuns.Should().Throw<InvalidOperationException>().WithMessage("*after the delivery leg*");
        differentHubs.Should().Throw<ArgumentException>().WithMessage("Pickup run 2 ends at GBSOU, but pickup run 1 ends at GBFXT.*");
        noHub.Should().Throw<ArgumentException>().WithMessage("Pickup run 1 has no hub.*");
    }

    [Fact]
    public void CalculateMovement_RejectsAPickupRunThatMissesTheHub()
    {
        var request = new MovementRequest
        {
            Legs =
            [
                new MovementLeg("GBMNC", "GBFXT", TransportMode.Road, LegKind.Pickup) { Run = "1" },
                new MovementLeg("GBBHM", "GBSOU", TransportMode.Road, LegKind.Pickup) { Run = "2" },
                new MovementLeg("GBFXT", "CNSHA", TransportMode.Sea)
            ]
        };

        var act = () => TradeRouterEngine.Default.CalculateMovement(request);

        act.Should().Throw<ArgumentException>().WithMessage("Leg 3 starts at GBFXT, but leg 2 ends at GBSOU. Every pickup run must end*");
    }

    [Fact]
    public void CalculateMovement_RejectsARunWhoseLegsAreSplit()
    {
        var request = new MovementRequest
        {
            Legs =
            [
                new MovementLeg("GBBHM", "GBCVT", TransportMode.Road, LegKind.Pickup) { Run = "A" },
                new MovementLeg("GBMNC", "GBFXT", TransportMode.Road, LegKind.Pickup) { Run = "B" },
                new MovementLeg("GBCVT", "GBFXT", TransportMode.Road, LegKind.Pickup) { Run = "A" }
            ]
        };

        var act = () => TradeRouterEngine.Default.CalculateMovement(request);

        act.Should().Throw<ArgumentException>().WithMessage("The legs of pickup run \"A\" must be consecutive*");
    }

    [Fact]
    public void CalculateMovement_PickupRunsWithoutMainCarriageMustMeet()
    {
        var request = new MovementRequest
        {
            Legs =
            [
                new MovementLeg("GBMNC", "GBFXT", TransportMode.Road, LegKind.Pickup) { Run = "1" },
                new MovementLeg("GBBHM", "GBSOU", TransportMode.Road, LegKind.Pickup) { Run = "2" }
            ]
        };

        var act = () => TradeRouterEngine.Default.CalculateMovement(request);

        act.Should().Throw<ArgumentException>().WithMessage("Leg 2 ends at GBSOU, but leg 1 ends at GBFXT. Every pickup run must end at the same place.*");
    }

    [Fact]
    public void CalculateMovement_CrossDockJoinsPickupRunsToDeliveryRuns()
    {
        var plan = MovementPlan
            .FromPickups(
                PickupRun.CollectFrom(Waypoint.Place("GBMNC"), kg: 300).To(Waypoint.Place("GBBHM"), TransportMode.Road),
                PickupRun.CollectFrom(Waypoint.Place("GBLBA"), kg: 200).To(Waypoint.Place("GBBHM"), TransportMode.Road))
            .DeliverToEach(
                DeliveryRun.DropAt(Waypoint.Place("GBCVT"), TransportMode.Road, kg: 500));

        var result = Calculate(plan);

        result.Legs.Select(leg => leg.CargoKg).Should().Equal(300.0, 200.0, 500.0);
        result.CriticalPath.Should().HaveCount(2);
    }

    [Fact]
    public void CalculateMovement_FullContainerDropIsChargedPerContainer()
    {
        var plan = MovementPlan
            .From(Waypoint.Port("GBFXT"))
            .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)
            .DeliverToEach(
                DeliveryRun.DropAt(Waypoint.Place("CNSZX"), TransportMode.Road, kg: 4000, teu: 1),
                DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road, kg: 500));

        var result = Calculate(plan, cargoTonnes: 4.5, cargoTeu: 1);

        result.Legs[1].CargoTeu.Should().Be(1.0);
        result.Legs[1].Co2eBasis.Should().Be("teu_average_weight", "a 4 t box still takes a whole truck slot");
        result.Legs[2].CargoTeu.Should().BeNull("loose cargo carries no container");
        result.Legs[2].Co2eBasis.Should().Be("tonnes");
    }

    [Fact]
    public void Parser_ReadsRunLabelsAndStopCargo()
    {
        var legs = MovementParser.Parse("""
            Pickup[A] Place GBMNC to Port GBFXT Road 450 kg
            Pickup[B] GBBHM to GBCVT Road 1,200 kg
            Pickup[B] GBCVT to Port GBFXT Road 830.5 kg
            Port GBFXT to Port CNSHA Sea
            Delivery[1] CNSHA to CNSZX Road 1 TEU
            Delivery CNSHA to CNHGH Road 2 kg 0.5 TEU
            """);

        legs.Select(leg => $"{leg.Kind} {leg.Run} {leg.StopKg} {leg.StopTeu}").Should().Equal(
            "Pickup A 450 ",
            "Pickup B 1200 ",
            "Pickup B 830.5 ",
            "Main   ",
            "Delivery 1  1",
            "Delivery  2 0.5");
        legs[0].ToString().Should().Be("Pickup[A] GBMNC to GBFXT Road");
    }

    [Fact]
    public void Parser_AcceptsTeuBeforeWeightAndRejectsBadAmounts()
    {
        var leg = MovementParser.Parse("Delivery[1] CNSHA to CNSZX Road 1 TEU 4,000 kg")[0];
        var misplacedComma = () => MovementParser.Parse("Pickup[A] GBMNC to GBFXT Road 12,00 kg");
        var twoWeights = () => MovementParser.Parse("Pickup[A] GBMNC to GBFXT Road 450 kg 1 TEU 200 kg");

        leg.StopTeu.Should().Be(1.0);
        leg.StopKg.Should().Be(4000.0);
        misplacedComma.Should().Throw<FormatException>().WithMessage("Line 1 is not a recognised leg*");
        twoWeights.Should().Throw<FormatException>().WithMessage("Line 1 gives a stop weight twice*");
    }

    [Fact]
    public void Parser_RejectsAWhitespacePaddedLineQuickly()
    {
        string padded = "Pickup GBMNC to GBFXT Road 450" + new string(' ', 40_000) + "kg" + new string(' ', 40_000) + "x";

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var leg = MovementParser.TryParseLine(padded);

        leg.Should().BeNull();
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(500), "the pattern must not backtrack over runs of spaces");
        MovementParser.TryParseLine("Pickup[A]   GBMNC \t to  GBFXT   Road  450   kg")!.StopKg.Should().Be(450.0);
    }

    [Fact]
    public void ToText_LabelsRunsAndNamesTheCriticalPath()
    {
        string text = Calculate(ConsolidationPlan()).ToText();

        text.Should().Contain("Pickup[2]").And.Contain("Delivery[1]").And.Contain("even_split");
        text.Should().Contain("Critical path  = legs ");
        text.Should().Contain("CO2e per tonne × the load each leg carries");
        text.Should().Contain("Delivery[1] Road", "a long run label widens the Kind column instead of running into Mode");
    }
}
