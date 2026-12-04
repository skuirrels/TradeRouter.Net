using System.IO.Compression;
using System.Text.Json;
using AwesomeAssertions;
using TradeRouter.Common;
using TradeRouter.Locations;
using TradeRouter.Movements;
using Xunit;

namespace TradeRouter.Tests;

public class AirportCoordinateCorrectionTests
{
    private const string Marker = "OurAirports ";

    private static List<(string Code, string Source)> LoadCorrectionRows()
    {
        using var raw = typeof(TradeRouterEngine).Assembly.GetManifestResourceStream("TradeRouter.Data.unlocode-supplement.json.gz")!;
        using var gzip = new GZipStream(raw, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(gzip);
        return doc.RootElement.EnumerateArray()
            .Select(item => (item.GetProperty("code").GetString()!, item.GetProperty("source").GetString()!))
            // Kocaeli (TRKCO) also cites OurAirports, but fills a code UNECE left without a position.
            .Where(row => row.Item2.StartsWith(Marker, StringComparison.Ordinal) && row.Item2.Contains("; UNECE records "))
            .ToList();
    }

    [Fact]
    public void Rows_CiteTheAirportAndThePositionTheyReplace()
    {
        var rows = LoadCorrectionRows();

        rows.Should().HaveCount(13);
        foreach (var (code, source) in rows)
        {
            source.Should().MatchRegex(@"^OurAirports \S+ .+, IATA [A-Z]{3}; UNECE records .+; ", $"{code} must cite its airport");
            source.Should().MatchRegex(@"replaces (UNECE|GeoNames \(geonameId \d+\) at) -?\d+\.\d{5},-?\d+\.\d{5}", $"{code} must name the position it replaces");
            var functions = TradeRouterEngine.Default.UnLocodes.GetByCode(code)!.Functions;
            (functions & LocationFunctions.Airport).Should().Be(LocationFunctions.Airport, $"{code} must be an airport");
        }
    }

    [Theory]
    [InlineData("CVBVC", -22.89, 16.14)]  // Boa Vista, Cape Verde; UNECE placed it at Boa Vista, Brazil.
    [InlineData("CNWAA", 106.80, 39.79)]  // Wuhai, IATA WUA; UNECE placed it 1,404 km south-east.
    [InlineData("CNTEN", 109.31, 27.88)]  // Tongren Fenghuang, Guizhou; UNECE placed it at Tongren, Qinghai.
    [InlineData("CNAKU", 80.29, 41.26)]   // Aksu Hongqipo.
    [InlineData("CNGOQ", 94.79, 36.40)]   // Golmud.
    [InlineData("BOVVI", -63.14, -17.64)] // Viru Viru, Santa Cruz.
    [InlineData("MXLTO", -111.35, 25.99)] // Loreto, Baja California Sur.
    [InlineData("COPPN", -76.61, 2.45)]   // Popayan.
    [InlineData("PHCYZ", 121.75, 16.93)]  // Cauayan, Isabela; GeoNames linked Cauayan, Negros Occidental.
    [InlineData("JPSHI", 125.14, 24.83)]  // Shimojishima.
    [InlineData("SAELQ", 43.77, 26.30)]   // Gassim, Prince Naif bin Abdulaziz.
    [InlineData("TZJRO", 37.07, -3.43)]   // Kilimanjaro International.
    [InlineData("KRICN", 126.45, 37.47)]  // Incheon, on Yeongjong Island; UNECE placed it 24 km east.
    public void Locate_PlacesCorrectedAirportCodesAtTheirAirports(string code, double lon, double lat)
    {
        var resolved = TradeRoutes.Locate(code);

        resolved.Source.Should().Be("unlocode");
        TradeRouterEngine.Default.UnLocodes.GetByCode(code)!.CoordinateSource.Should().StartWith(Marker);
        Haversine.DistanceKm(resolved.Coordinate, new Coordinate(lon, lat)).Should().BeLessThan(2.0);
    }

    [Fact]
    public void Movement_RoutesAnAirLegToBoaVistaCapeVerdeNotBrazil()
    {
        var plan = MovementPlan
            .From(Waypoint.Airport("PTLIS"))
            .ThenTo(Waypoint.Airport("CVBVC"), TransportMode.Air);

        var movement = TradeRoutes.CalculateMovement(plan);

        // Lisbon to Boa Vista, Cape Verde is about 2,850 km; the old position in Brazil gave about 6,550 km.
        movement.TotalLength.Should().BeInRange(2_500, 3_000);
    }
}
