using AwesomeAssertions;
using TradeRouter.Common;
using TradeRouter.Locations;
using Xunit;

namespace TradeRouter.Tests;

public class AirportDatabaseTests
{
    private static UnLocode Entry(string code, string name, Coordinate? coordinate, LocationFunctions functions) =>
        new(code, name, coordinate, functions);

    [Fact]
    public void All_KeepsTheAirportsWithACoordinateInCodeOrder()
    {
        var database = new AirportDatabase(
        [
            Entry("GBMAN", "Manchester", new Coordinate(-2.27, 53.35), LocationFunctions.Airport | LocationFunctions.RailTerminal),
            Entry("GBLHR", "Heathrow Apt/London", new Coordinate(-0.45, 51.47), LocationFunctions.Airport),
            Entry("GBFXT", "Felixstowe", new Coordinate(1.35, 51.96), LocationFunctions.SeaPort),
            Entry("GBXXX", "Unplaced Airport", null, LocationFunctions.Airport),
            Entry("GBMAN", "Manchester Airport", new Coordinate(-2.27, 53.36), LocationFunctions.Airport),
            Entry("gbabc", "Lower-case", new Coordinate(-1, 52), LocationFunctions.Airport),
        ]);

        database.All.Select(airport => airport.Code).Should().Equal("gbabc", "GBLHR", "GBMAN");
        database.Count.Should().Be(3);
        database.GetByCode(" gbman ")!.Name.Should().Be("Manchester Airport", "a later duplicate replaces an earlier one");
        database.GetByCode("GBFXT").Should().BeNull("Felixstowe is not an airport");
        database.All.Should().BeAssignableTo<System.Collections.ObjectModel.ReadOnlyCollection<UnLocode>>();
    }

    [Fact]
    public void Constructor_DropsAnAirportThatALaterDuplicateIsNot()
    {
        var database = new AirportDatabase(
        [
            Entry("GBMAN", "Manchester Airport", new Coordinate(-2.27, 53.36), LocationFunctions.Airport),
            Entry("GBMAN", "Manchester", new Coordinate(-2.27, 53.35), LocationFunctions.RailTerminal),
        ]);

        database.Count.Should().Be(0);
        database.FindNearestAirport(new Coordinate(-2.27, 53.36)).Should().BeNull();
    }

    [Fact]
    public void FindNearestAirport_ReturnsTheClosest()
    {
        var database = new AirportDatabase(
        [
            Entry("GBMAN", "Manchester Airport", new Coordinate(-2.27, 53.36), LocationFunctions.Airport),
            Entry("GBLHR", "Heathrow Apt/London", new Coordinate(-0.45, 51.47), LocationFunctions.Airport),
        ]);

        database.FindNearestAirport(new Coordinate(-0.13, 51.51))!.Code.Should().Be("GBLHR");
        database.FindNearestAirport(new Coordinate(-2.24, 53.48))!.Code.Should().Be("GBMAN");
    }

    [Fact]
    public void FindNearestAirport_TakesTheLowestCodeAtASharedPosition()
    {
        var shared = new Coordinate(-88.45, 17.54);
        var database = new AirportDatabase(
        [
            Entry("BZTZA", "Belize City Municipal", shared, LocationFunctions.Airport),
            Entry("BZZZZ", "Further", new Coordinate(-88.0, 17.0), LocationFunctions.Airport),
            Entry("BZINB", "Independence", shared, LocationFunctions.Airport),
        ]);

        database.FindNearestAirport(shared)!.Code.Should().Be("BZINB");
        database.FindNearestAirport(new Coordinate(-88.46, 17.55))!.Code.Should().Be("BZINB");
    }

    [Fact]
    public void Engine_ListsTheEmbeddedAirportsIncludingSupplementedOnes()
    {
        var airports = TradeRouterEngine.Default.Airports;

        airports.Count.Should().Be(8_762, "TradeRouter.Java lists the same airports");
        airports.All.Should().OnlyContain(airport => airport.IsAirport && airport.Coordinate.HasValue);
        airports.All.Select(airport => airport.Code).Should().BeInAscendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems();
        airports.All.Select(airport => airport.Code).Should().Contain(["GBLHR", "USJFK", "CNSHA", "CNNBO"])
            .And.NotContain("GBFXT", "Felixstowe is a sea port without an airport");
        airports.FindNearestAirport(new Coordinate(-0.4543, 51.4700))!.Code.Should().Be("GBLHR");
    }

    [Fact]
    public void Engine_FindsEachAirportOrTheLowestCodeAtItsPosition()
    {
        var airports = TradeRouterEngine.Default.Airports;
        var lowestAtPosition = airports.All
            .GroupBy(airport => airport.Coordinate!.Value)
            .ToDictionary(position => position.Key, position => position.First().Code);

        foreach (var airport in airports.All)
            airports.FindNearestAirport(airport.Coordinate!.Value)!.Code.Should().Be(lowestAtPosition[airport.Coordinate!.Value], airport.Code);
        lowestAtPosition.Should().HaveCountLessThan(airports.Count, "some embedded airports share a position");
    }

    [Fact]
    public void UnLocodeDatabase_CountsOnlyTheEntriesItHolds()
    {
        var database = new UnLocodeDatabase(
        [
            Entry("GBMAN", "Manchester", new Coordinate(-2.27, 53.35), LocationFunctions.Airport),
            Entry("GBMAN", "Manchester Airport", new Coordinate(-2.27, 53.36), LocationFunctions.Airport),
        ]);

        database.CountWithCoordinates.Should().Be(1);
    }

    [Fact]
    public void UnLocodeDatabase_FindsACodeGivenWithSpaces()
    {
        var database = new UnLocodeDatabase([Entry(" GBLHR ", "Heathrow Apt/London", new Coordinate(-0.45, 51.47), LocationFunctions.Airport)]);

        database.GetByCode("GBLHR").Should().NotBeNull();
        AirportDatabase.FromUnLocodes(database).GetByCode("GBLHR").Should().NotBeNull();
    }

    [Fact]
    public void PortDatabase_AllListsEveryPortRecord()
    {
        var ports = TradeRouterEngine.Default.Ports;

        ports.All.Should().HaveCount(ports.Count);
        ports.All.Should().BeAssignableTo<System.Collections.ObjectModel.ReadOnlyCollection<TradeRouter.Ports.Port>>();
    }
}
