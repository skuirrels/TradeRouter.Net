using AwesomeAssertions;
using TradeRouter.Common;
using TradeRouter.Locations;
using Xunit;

namespace TradeRouter.Tests;

public class UnLocodeAirportsTests
{
    [Fact]
    public void Airports_AreTheAirportsWithACoordinateInCodeOrder()
    {
        var database = new UnLocodeDatabase(
        [
            new UnLocode("GBMAN", "Manchester", new Coordinate(-2.27, 53.35), LocationFunctions.Airport | LocationFunctions.RailTerminal),
            new UnLocode("GBLHR", "Heathrow Apt/London", new Coordinate(-0.45, 51.47), LocationFunctions.Airport),
            new UnLocode("GBFXT", "Felixstowe", new Coordinate(1.35, 51.96), LocationFunctions.SeaPort),
            new UnLocode("GBXXX", "Unplaced Airport", null, LocationFunctions.Airport),
            new UnLocode("GBMAN", "Manchester Airport", new Coordinate(-2.27, 53.36), LocationFunctions.Airport),
        ]);

        database.Airports.Select(airport => airport.Code).Should().Equal("GBLHR", "GBMAN");
        database.Airports[1].Name.Should().Be("Manchester Airport", "a later duplicate replaces an earlier one");
        database.CountWithCoordinates.Should().Be(3, "the replaced Manchester entry is no longer held");
        database.Airports.Should().BeAssignableTo<System.Collections.ObjectModel.ReadOnlyCollection<UnLocode>>();
    }

    [Fact]
    public void Airports_OrderCodesWhateverTheirCase()
    {
        var database = new UnLocodeDatabase(
        [
            new UnLocode("ZWHRE", "Harare", new Coordinate(31.09, -17.93), LocationFunctions.Airport),
            new UnLocode("gbabc", "Lower-case", new Coordinate(-1, 52), LocationFunctions.Airport),
        ]);

        database.Airports.Select(airport => airport.Code).Should().Equal("gbabc", "ZWHRE");
    }

    [Fact]
    public void Airports_ListTheEmbeddedAirportsIncludingSupplementedOnes()
    {
        var airports = TradeRouterEngine.Default.UnLocodes.Airports;

        airports.Should().HaveCount(8_762, "TradeRouter.Java lists the same airports");
        airports.Should().OnlyContain(airport => airport.IsAirport && airport.Coordinate.HasValue);
        airports.Select(airport => airport.Code).Should().BeInAscendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems();
        airports.Select(airport => airport.Code).Should().Contain(["GBLHR", "USJFK", "CNSHA", "CNNBO"])
            .And.NotContain("GBFXT", "Felixstowe is a sea port without an airport");
    }
}
