using System.Text.Json.Serialization;

namespace TradeRouter.GeoJson;

/// <summary>
/// GeoJSON FeatureCollection, used for multi-leg movements.
/// </summary>
public sealed class GeoJsonFeatureCollection
{
    /// <summary>GeoJSON type: "FeatureCollection".</summary>
    [JsonPropertyName("type")]
    public string Type => "FeatureCollection";

    /// <summary>Member features, one per leg.</summary>
    [JsonPropertyName("features")]
    public List<GeoJsonFeature> Features { get; init; } = [];

    /// <summary>Movement totals, written as a foreign member permitted by RFC 7946 section 6.1.</summary>
    [JsonPropertyName("properties")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MovementProperties? Properties { get; init; }

    /// <summary>
    /// Serialises this collection to a GeoJSON string.
    /// </summary>
    public string ToJson(bool writeIndented = false) => GeoJsonSerializer.Serialize(this, writeIndented);

    /// <inheritdoc />
    public override string ToString() => ToJson(false);
}

/// <summary>
/// Totals for a multi-leg movement.
/// </summary>
public sealed class MovementProperties
{
    /// <summary>Sum of leg lengths in <see cref="Units"/>.</summary>
    [JsonPropertyName("total_length")]
    public double TotalLength { get; set; }

    /// <summary>Unit identifier.</summary>
    [JsonPropertyName("units")]
    public string Units { get; set; } = "km";

    /// <summary>Sum of leg durations in hours along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_duration_hours")]
    public double TotalDurationHours { get; set; }

    /// <summary>Sum of port hours across sea legs along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_port_hours")]
    public double TotalPortHours { get; set; }

    /// <summary>Sum of sea-service operational allowances along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_operational_allowance_hours")]
    public double TotalOperationalAllowanceHours { get; set; }

    /// <summary>Sum of transshipment connection hours along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_connection_hours")]
    public double TotalConnectionHours { get; set; }

    /// <summary>Sum of rail terminal hours along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_rail_terminal_hours")]
    public double TotalRailTerminalHours { get; set; }

    /// <summary>Sum of rail interchange hours along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_rail_interchange_hours")]
    public double TotalRailInterchangeHours { get; set; }

    /// <summary>Sum of rail border-crossing hours along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_border_hours")]
    public double TotalBorderHours { get; set; }

    /// <summary>Modelled minimum hours along the critical path: every leg of a single chain, otherwise the slowest pickup run, main carriage and the slowest delivery run.</summary>
    [JsonPropertyName("total_transit_hours")]
    public double TotalTransitHours { get; set; }

    /// <summary>Number of legs.</summary>
    [JsonPropertyName("legs")]
    public int LegCount { get; set; }

    /// <summary>CO2e per tonne of cargo in kilograms, summed over every leg of a single chain, otherwise along the highest-emitting pickup run, main carriage and the highest-emitting delivery run.</summary>
    [JsonPropertyName("total_co2e_kg_per_tonne")]
    public double TotalCo2eKgPerTonne { get; set; }

    /// <summary>Cargo weight in tonnes, when stated.</summary>
    [JsonPropertyName("cargo_tonnes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CargoTonnes { get; set; }

    /// <summary>Container count in TEU, when stated.</summary>
    [JsonPropertyName("cargo_teu")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CargoTeu { get; set; }

    /// <summary>Sum of CO2e in kilograms over every leg, when a cargo weight, TEU count or stop weight gives one.</summary>
    [JsonPropertyName("total_co2e_kg")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TotalCo2eKg { get; set; }
}
