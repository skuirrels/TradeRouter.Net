using AwesomeAssertions;
using TradeRouter.Common;
using TradeRouter.Locations;
using Xunit;

namespace TradeRouter.Tests;

public class RailHubDatabaseTests
{
    private static RailHub Hub(string id, string? code, double lon, double lat, string name = "Terminal") =>
        new(id, name, "US", code, null, null, null, new Coordinate(lon, lat));

    [Fact]
    public void All_KeepsTheOrderGivenWithALaterDuplicateInItsPlace()
    {
        var database = new RailHubDatabase(
        [
            Hub("ntad-2", "USCHI", -87.70, 41.82, "Corwith"),
            Hub("ntad-10", "USLAX", -118.22, 33.80),
            Hub("NTAD-2", "USCHI", -87.71, 41.83, "Corwith, moved"),
        ]);

        database.All.Select(hub => hub.Id).Should().Equal("NTAD-2", "ntad-10");
        database.Count.Should().Be(2);
        database.GetById(" ntad-2 ")!.Name.Should().Be("Corwith, moved");
        database.GetById("ntad-3").Should().BeNull();
        database.All.Should().BeAssignableTo<System.Collections.ObjectModel.ReadOnlyCollection<RailHub>>();
    }

    [Fact]
    public void GetByCode_ListsEveryHubServingTheCity()
    {
        var database = new RailHubDatabase(
        [
            Hub("ntad-1", "USCHI", -87.70, 41.82),
            Hub("ntad-2", null, -90.0, 35.0),
            Hub("ntad-3", "uschi", -87.87, 41.75),
        ]);

        database.GetByCode(" USCHI ").Select(hub => hub.Id).Should().Equal("ntad-1", "ntad-3");
        database.GetByCode("USLAX").Should().BeEmpty();
    }

    [Fact]
    public void FindNearestRailHub_ReturnsTheClosestOrTheFirstAtASharedPosition()
    {
        var database = new RailHubDatabase(
        [
            Hub("ntad-5", "USCHI", -87.70, 41.82),
            Hub("ntad-6", "USCHI", -87.70, 41.82),
            Hub("ntad-7", "USLAX", -118.22, 33.80),
        ]);

        database.FindNearestRailHub(new Coordinate(-87.6, 41.9))!.Id.Should().Be("ntad-5");
        database.FindNearestRailHub(new Coordinate(-118.0, 34.0))!.Id.Should().Be("ntad-7");
        new RailHubDatabase([]).FindNearestRailHub(new Coordinate(0, 0)).Should().BeNull();
    }

    [Fact]
    public void Engine_ListsTheEmbeddedUsTerminals()
    {
        var hubs = TradeRouterEngine.Default.RailHubs;

        hubs.Count.Should().Be(241, "TradeRouter.Java lists the same rail hubs");
        hubs.All.Should().OnlyContain(hub => hub.Country == "US" && hub.Code != null && hub.Id.StartsWith("ntad-"));
        hubs.All.Select(hub => hub.Id).Should().OnlyHaveUniqueItems();
        hubs.GetByCode("USCHI").Select(hub => hub.Name).Should().Contain("Chicago, IL - Corwith");
        hubs.GetById("ntad-93")!.Railroads.Should().Be("BNSF");
        hubs.FindNearestRailHub(new Coordinate(-87.709, 41.820))!.Id.Should().Be("ntad-93");
    }

    [Fact]
    public void Engine_GivesEachHubTheCodeOfItsCityNotOfItsAirport()
    {
        var hubs = TradeRouterEngine.Default.RailHubs;
        var unLocodes = TradeRouterEngine.Default.UnLocodes;

        foreach (var hub in hubs.All)
            unLocodes.GetByCode(hub.Code!)!.Name.Should().NotMatchRegex("(?i)\\b(apt|airport)\\b", hub.Id);
        hubs.GetById("ntad-224")!.Code.Should().Be("USSTP", "NTAD's St. Paul is UNECE's Saint Paul, not South Saint Paul");
        hubs.GetById("ntad-127")!.Code.Should().Be("USEWR", "UNECE's Port Elizabeth, NJ is a town 168 km south of the Elizabeth Marine Terminal");
    }
}
