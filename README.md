# TradeRouter.Net

[![NuGet](https://img.shields.io/nuget/v/TradeRouter.Net?logo=nuget)](https://www.nuget.org/packages/TradeRouter.Net)
[![.NET 8 | 10 | 11](https://img.shields.io/badge/.NET-8.0%20%7C%2010.0%20%7C%2011.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache--2.0-blue.svg)](https://github.com/skuirrels/TradeRouter.Net/blob/main/LICENSE)
[![Dependencies: none](https://img.shields.io/badge/dependencies-none-brightgreen)](https://github.com/skuirrels/TradeRouter.Net/blob/main/src/TradeRouter/TradeRouter.csproj)

Shortest sea route between ports identified by UN/LOCODE, as a single self-contained .NET library.

Give it two UN/LOCODE port codes and it returns RFC 7946 GeoJSON with the distance, voyage duration, ports used and canals and straits passed through. On request it also lists the named seas, gulfs and oceans the route crosses, with where it enters and leaves each. Port codes are the native input; raw coordinates remain available as a fallback for custom or unresolved locations. Ordinary routes are `LineString`; antimeridian crossings are split into `MultiLineString`. The maritime network and world ports database are compressed and embedded in the assembly, so there is nothing to download, configure or host.

```csharp
using TradeRouter;

var route = TradeRoutes.Calculate(
    "FRMRS", // Marseille
    "ZACPT", // Cape Town
    new TradeRouterOptions { AppendOriginDestination = true });

Console.WriteLine($"{route.Properties.Length:N0} {route.Properties.Units}, {route.Properties.DurationHours:N0} h");
// 10,997 km, 371 h
```

### Complete multi-leg movement

Route pickup, two sea legs and final delivery using UN/LOCODEs throughout. The result contains every leg, totals, a modelled minimum time, emissions, choke points and a GeoJSON `FeatureCollection`. `ReturnSeaAreas` in `seaOptions` adds the sea areas each sea leg crosses to that leg's GeoJSON properties; `ToText()` does not list them.

```csharp
using TradeRouter;
using TradeRouter.Movements;

var plan = MovementPlan
    .From(Waypoint.Place("GBLGW"))
    .PickupTo(Waypoint.Port("GBFXT"), TransportMode.Road)
    .ThenTo(Waypoint.Port("SGSIN"), TransportMode.Sea)
    .ThenTo(Waypoint.Port("AUMEL"), TransportMode.Sea)
    .DeliverTo(Waypoint.Place("AUMRS"), TransportMode.Road);

var movement = TradeRoutes.CalculateMovement(
    plan,
    seaOptions: new TradeRouterOptions { ReturnPassages = true, ReturnSeaAreas = true },
    cargoTonnes: 12.0, // Optional: gross weight, used on inland legs when above 10 t per TEU
    cargoTeu: 2.0);    // Optional: one 40-foot container, charged per TEU at sea and at least 10 t per TEU inland

Console.WriteLine(movement.ToText());
var geoJson = movement.ToJson(writeIndented: true);
```

Both cargo measurements are shown together only to demonstrate the two emissions bases; real callers can provide either measurement, both when reliably known, or neither. When both are supplied, sea legs use TEU in preference to tonnes, road and rail legs use the greater of the stated tonnes and 10 t per TEU, and air legs use the stated tonnes. `ToText()` produces the full end-to-end report directly from the calculated movement; `ToJson()` returns the same movement as GeoJSON for mapping or downstream processing. The time is labelled **modelled minimum** because it is built from documented assumptions rather than a live carrier schedule.

```text
Leg Kind      Mode  From   To      Distance       Distance basis   Modelled transit time       CO2e rate  CO2e per tonne  CO2e total               Basis  Choke points
                                                                                   hours      g per t-km  kg per t cargo          kg
1   Pickup    Road  GBLGW  GBFXT        183 km   circuity_estimate                     3.0           125.0            22.9         457  teu_average_weight
2   Main      Sea   GBFXT  SGSIN     15,402 km    maritime_network                   895.2             7.3           113.0       2,261                 teu  Gibraltar, Suez, Bab-el-Mandeb, Malacca
3   Main      Sea   SGSIN  AUMEL      7,300 km    maritime_network                   391.6             7.3            53.6       1,072                 teu  Sunda
4   Delivery  Road  AUMEL  AUMRS      1,011 km   circuity_estimate                    16.8           125.0           126.4       2,527  teu_average_weight
Total                                23,896 km                                     1,306.7                           315.9       6,317                      for 12 t of cargo in 2 TEU
Modelled minimum = 786.0 h travel + 376.7 h sea operations + 96 h port handling + 48 h connections = 1,306.7 h (54.4 days)
Distance basis = maritime_network/road_network are network routes; circuity_estimate is a planning estimate; great_circle is straight-line
Timing         = planning lower bound from configured assumptions; excludes carrier schedules, customs and disruption
CO2e rate      = grams of CO2e emitted moving 1 tonne 1 km (configured factor for the mode)
CO2e per tonne = rate × leg distance: kg of CO2e for each tonne of cargo carried over the leg
CO2e total     = kg of CO2e for this shipment: 73.4 g per TEU-km on sea legs, the greater of cargo weight and 10 t per TEU on road and rail legs, cargo weight on air legs
```

### Separate pickups and deliveries

Three trucks collect from three shippers and bring the cargo to Felixstowe, where it is consolidated into one 20-foot container for Shanghai. Two trucks then deliver it to two consignees. Each `PickupRun` and each `DeliveryRun` is one truck. Each leg's CO2e is charged on the weight that truck carries, not on the whole shipment. [Several pickups and deliveries](#several-pickups-and-deliveries) covers the rules.

```csharp
var plan = MovementPlan
    .FromPickups(
        // Run 1: truck 1 collects 450 kg at GBMNC, straight to the hub
        PickupRun.CollectFrom(Waypoint.Place("GBMNC"), kg: 450)
            .To(Waypoint.Port("GBFXT"), TransportMode.Road),

        // Run 2: truck 2 collects 1,200 kg at GBBHM, straight to the hub
        PickupRun.CollectFrom(Waypoint.Place("GBBHM"), kg: 1200)
            .To(Waypoint.Port("GBFXT"), TransportMode.Road),

        // Run 3: truck 3 collects 830 kg at GBCVT, straight to the hub
        PickupRun.CollectFrom(Waypoint.Place("GBCVT"), kg: 830)
            .To(Waypoint.Port("GBFXT"), TransportMode.Road))

    // Main carriage: consolidated into one 20-foot container at the hub
    .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)

    .DeliverToEach(
        // Run 1: truck 1 drops 1,650 kg at CNHGH
        DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road, kg: 1650),

        // Run 2: truck 2 drops 830 kg at CNNKG
        DeliveryRun.DropAt(Waypoint.Place("CNNKG"), TransportMode.Road, kg: 830));

var movement = TradeRoutes.CalculateMovement(plan, cargoTeu: 1.0);

Console.WriteLine(movement.ToText());
```

The trucks on each side run at the same time, so the modelled minimum follows the critical path: the slowest pickup, the sea leg and the slowest delivery. Distance and CO2e count every leg.

```text
Leg Kind        Mode  From   To      Distance       Distance basis   Modelled transit time       CO2e rate  CO2e per tonne  CO2e total               Basis  Choke points
                                                                                     hours      g per t-km  kg per t cargo          kg
1   Pickup[1]   Road  GBMNC  GBFXT        378 km   circuity_estimate                     6.3           125.0            47.2          21              tonnes
2   Pickup[2]   Road  GBBHM  GBFXT        260 km   circuity_estimate                     4.3           125.0            32.5          39              tonnes
3   Pickup[3]   Road  GBCVT  GBFXT        241 km   circuity_estimate                     4.0           125.0            30.1          25              tonnes
4   Main        Sea   GBFXT  CNSHA     19,497 km    maritime_network                 1,120.5             7.3           143.1       1,431                 teu
5   Delivery[1] Road  CNSHA  CNHGH        215 km   circuity_estimate                     3.6           125.0            26.9          44              tonnes
6   Delivery[2] Road  CNSHA  CNNKG        323 km   circuity_estimate                     5.4           125.0            40.4          34              tonnes
Total                                  20,914 km                                     1,132.2                           230.7       1,594                      for 1 TEU
Modelled minimum = 669.6 h travel + 414.5 h sea operations + 48 h port handling + 0 h connections = 1,132.2 h (47.2 days)
Critical path  = legs 1, 4, 6: the slowest pickup run, main carriage and the slowest delivery run
Distance basis = maritime_network/road_network are network routes; circuity_estimate is a planning estimate; great_circle is straight-line
Timing         = planning lower bound from configured assumptions; excludes carrier schedules, customs and disruption
CO2e rate      = grams of CO2e emitted moving 1 tonne 1 km (configured factor for the mode)
CO2e per tonne = rate × leg distance: kg of CO2e for each tonne of cargo carried over the leg
CO2e total     = kg of CO2e for this shipment: 73.4 g per TEU-km on sea legs, the greater of cargo weight and 10 t per TEU on road and rail legs, cargo weight on air legs; pickup and delivery runs are charged on the load each leg carries
```

### Milk run and multi-drop

The same cargo, but one truck collects from all three shippers in turn and one truck makes both drops. Chaining `CollectFrom` or `DropAt` within one run means the same truck making another stop.

```csharp
var plan = MovementPlan
    .FromPickups(
        // Run 1: one truck collects at GBMNC, then GBBHM, then GBCVT, then to the hub
        PickupRun.CollectFrom(Waypoint.Place("GBMNC"), kg: 450)                    // first collection
            .CollectFrom(Waypoint.Place("GBBHM"), TransportMode.Road, kg: 1200)    // second collection
            .CollectFrom(Waypoint.Place("GBCVT"), TransportMode.Road, kg: 830)     // third collection
            .To(Waypoint.Port("GBFXT"), TransportMode.Road))                       // into the hub

    // Main carriage from the hub
    .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)

    .DeliverToEach(
        // Run 1: one truck drops 1,650 kg at CNHGH, then 830 kg at CNNGB
        DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road, kg: 1650)  // first drop
                   .DropAt(Waypoint.Place("CNNGB"), TransportMode.Road, kg: 830)); // second drop

var movement = TradeRoutes.CalculateMovement(plan, cargoTeu: 1.0);

Console.WriteLine(movement.ToText());
```

The load grows along the milk run, 450 kg, then 1,650 kg, then 2,480 kg into Felixstowe, and shrinks along the multi-drop, so each leg is charged on what is on the truck at the time. With one run on each side, every leg is on the critical path.

```text
Leg Kind        Mode  From   To      Distance       Distance basis   Modelled transit time       CO2e rate  CO2e per tonne  CO2e total               Basis  Choke points
                                                                                     hours      g per t-km  kg per t cargo          kg
1   Pickup[1]   Road  GBMNC  GBBHM        185 km   circuity_estimate                     3.1           125.0            23.2          10              tonnes
2   Pickup[1]   Road  GBBHM  GBCVT         22 km   circuity_estimate                     0.4           125.0             2.8           5              tonnes
3   Pickup[1]   Road  GBCVT  GBFXT        241 km   circuity_estimate                     4.0           125.0            30.1          75              tonnes
4   Main        Sea   GBFXT  CNSHA     19,497 km    maritime_network                 1,120.5             7.3           143.1       1,431                 teu
5   Delivery[1] Road  CNSHA  CNHGH        215 km   circuity_estimate                     3.6           125.0            26.9          67              tonnes
6   Delivery[1] Road  CNHGH  CNNGB        145 km   circuity_estimate                     2.4           125.0            18.2          15              tonnes
Total                                  20,305 km                                     1,134.0                           244.2       1,602                      for 1 TEU
Modelled minimum = 671.4 h travel + 414.5 h sea operations + 48 h port handling + 0 h connections = 1,134.0 h (47.2 days)
Distance basis = maritime_network/road_network are network routes; circuity_estimate is a planning estimate; great_circle is straight-line
Timing         = planning lower bound from configured assumptions; excludes carrier schedules, customs and disruption
CO2e rate      = grams of CO2e emitted moving 1 tonne 1 km (configured factor for the mode)
CO2e per tonne = rate × leg distance: kg of CO2e for each tonne of cargo carried over the leg
CO2e total     = kg of CO2e for this shipment: 73.4 g per TEU-km on sea legs, the greater of cargo weight and 10 t per TEU on road and rail legs, cargo weight on air legs; pickup and delivery runs are charged on the load each leg carries
```

### Sea and rail movement

Ship a heavy 40-foot container from Shanghai to Hamburg, forward it by rail to Prague and deliver it by road to Plzeň. A rail leg's endpoints must be UN/LOCODEs recorded as rail terminals or multimodal facilities; `Waypoint.Station` declares the rail role and the plan is rejected if the code list disagrees. [Rail routing](#rail-routing) covers under-recorded terminals and supplied track distances.

```csharp
var plan = MovementPlan
    .From(Waypoint.Port("CNSHG"))
    .ThenTo(Waypoint.Port("DEHAM"), TransportMode.Sea)
    .ThenTo(Waypoint.Station("CZPRG"), TransportMode.Rail)
    .DeliverTo(Waypoint.Place("CZPLZ"), TransportMode.Road);

var movement = TradeRoutes.CalculateMovement(
    plan,
    seaOptions: new TradeRouterOptions { ReturnPassages = true, ReturnSeaAreas = true },
    cargoTonnes: 24.0, // Heavier than 10 t per TEU, so road and rail legs are charged on the stated weight
    cargoTeu: 2.0);

Console.WriteLine(movement.ToText());
```

The container weighs more than the GLEC average of 10 t per TEU, so the rail and road legs report the `tonnes` basis while the sea leg stays per TEU. Hamburg and Prague lie outside the embedded North American rail network, so without a supplied rail route the rail leg keeps great-circle distance at the default 80 km/h and carries a `distance_warning`, which the report prints after the summary line; its 491 km is a lower bound on the track distance. No handling or connection time is added at the rail terminals; only sea legs carry port dwell and transshipment allowances.

```text
Leg Kind      Mode  From   To      Distance       Distance basis   Modelled transit time       CO2e rate  CO2e per tonne  CO2e total               Basis  Choke points
                                                                                   hours      g per t-km  kg per t cargo          kg
1   Main      Sea   CNSHG  DEHAM     19,991 km    maritime_network                 1,147.7             7.3           146.7       2,935                 teu  Malacca, Bab-el-Mandeb, Suez, Gibraltar
2   Main      Rail  DEHAM  CZPRG        491 km        great_circle                     6.1            30.7            15.1         362              tonnes
3   Delivery  Road  CZPRG  CZPLZ        112 km   circuity_estimate                     1.9           125.0            14.1         337              tonnes
Total                                20,595 km                                     1,155.7                           175.9       3,634                      for 24 t of cargo in 2 TEU
Modelled minimum = 682.7 h travel + 425.0 h sea operations + 48 h port handling + 0 h connections = 1,155.7 h (48.2 days)
Leg 2 warning  = CZPRG is 5,216 km from the nearest main line of the embedded North American rail network, beyond the 25 km limit; great-circle distance used.
Distance basis = maritime_network/road_network are network routes; circuity_estimate is a planning estimate; great_circle is straight-line
Timing         = planning lower bound from configured assumptions; excludes carrier schedules, customs and disruption
CO2e rate      = grams of CO2e emitted moving 1 tonne 1 km (configured factor for the mode)
CO2e per tonne = rate × leg distance: kg of CO2e for each tonne of cargo carried over the leg
CO2e total     = kg of CO2e for this shipment: 73.4 g per TEU-km on sea legs, the greater of cargo weight and 10 t per TEU on road and rail legs, cargo weight on air legs
```

---

## Contents

- [How it works](#how-it-works)
- [What you get back](#what-you-get-back)
- [Installation](#installation)
- [Usage](#usage)
- [Options reference](#options-reference)
- [Performance](#performance)
- [Repository layout](#repository-layout)
- [Building, testing and trying it out](#building-testing-and-trying-it-out)
- [Data](#data)
- [Licence](#licence)

---

## How it works

Every request goes through the same six steps, in order. The datasets are decompressed and indexed once on first use, then shared read-only by every thread.

<p align="center">
  <img src="https://raw.githubusercontent.com/skuirrels/TradeRouter.Net/main/docs/diagrams/routing-pipeline.svg" alt="TradeRouter.Net routing pipeline in six numbered steps: take the request, optionally resolve ports, snap each end to the nearest shipping-lane point, find the shortest path along the lanes avoiding closed passages, add the real endpoints and measure length and time, return a GeoJSON feature. A strip below follows Shanghai (CNSHG) to London (GBLON) through each step." width="100%">
</p>

Source: [docs/diagrams/routing-pipeline.svg](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/diagrams/routing-pipeline.svg) (vector) and [routing-pipeline.html](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/diagrams/routing-pipeline.html).

1. **Take the request.** Normally an origin and destination as UN/LOCODE port codes, plus options such as units, vessel speed and closed passages. Coordinates are accepted for custom or unresolved endpoints.
2. **Resolve ports.** The port-code overload resolves each code directly. Coordinate requests only resolve to nearby ports when `IncludePorts` is set; those ports can be limited by terminal or country.
3. **Snap to the lane network.** Each end is matched to the geographically nearest point on Marnet using a spherical KD-tree, including across the date line and near the poles. Shanghai's port position is 18 km from its lane point, London's 23 km. An end more than `NetworkAccessWarningKm` (50 km by default) from its lane point gets a `distance_warning`, because the straight line to the lane may cross land.
4. **Find the shortest path** along the lanes with bidirectional Dijkstra, or A* on request. Lane links through a closed canal or strait are skipped; the Northwest Passage is closed by default. Shanghai to London gives 154 lane points over 19,397 km, through Malacca, Bab-el-Mandeb, Suez and Gibraltar.
5. **Finish the route.** With `AppendOriginDestination` the real endpoints are added, and length and duration are measured: 156 points, 19,438 km, 656 hours at 16 knots.
6. **Return a GeoJSON Feature**: a LineString, an antimeridian-split MultiLineString, or null geometry when no path exists, plus distance, units, duration, ports and passages, and the sea areas crossed when `ReturnSeaAreas` is set.

### Terms

These apply to single routes and to multi-leg movements, which are described [below](#multi-leg-movements).

- **Waypoint**: a place you name in a leg by its UN/LOCODE. Pickup places, ports and delivery places are all waypoints. The first and last waypoints of a movement are the pickup and delivery places.
- **Leg**: the journey between two consecutive waypoints, by one transport mode.
- **Lane point**: a fixed dot on the sea map, one of 9,748, all on water. The router inserts them between the two waypoints of a sea leg; you never name one.
- **Lane**: a straight link between two neighbouring lane points. Sea legs travel only along lanes.
- **Snapping**: moving a waypoint's position to its nearest lane point so a sea leg can start or end on the map, then joining the two with a straight line so the leg still begins and ends at the waypoint.
- **Choke point**: a lane that runs through a canal or strait, tagged with its name. Fourteen exist. Closing one makes the router route round it.
- **Sea area**: a named sea, gulf, strait or ocean drawn as a polygon, one of 43 from Natural Earth. A route can report which ones it crosses and where it enters and leaves each. Sea areas never change the route; unlike choke points they cannot be closed.
- **Non-sea leg**: road legs use a configured road-network provider when available and otherwise a labelled circuity estimate. Rail legs in the United States, Canada and Mexico are routed on the embedded North American rail network; other rail legs and air legs use great-circle distance. None uses maritime lane points, choke points or sea areas.

Implementation notes:

- **Graph storage.** Nodes and edges are held in a compressed sparse row layout; edge weights are great-circle kilometres and edges through canals and straits carry a passage tag.
- **Search.** Bidirectional Dijkstra by default, A* on request. Both use per-thread, node-indexed scratch arrays with generation stamps, so a query allocates only its result.
- **No route.** A single route with no surviving path returns RFC 7946 `null` geometry and zero length. A movement leg with no path throws, so totals are never silently short.
- **Antimeridian.** Trans-Pacific routes are split at ±180° into a `MultiLineString`, keeping every emitted longitude in the RFC 7946 range.
- **Areas.** Polygons can name several preferred ports with share weights, in which case one route per port is returned.
- **Sea areas.** Found after the search, on the finished path: each lane is followed along its great circle in steps of at most 10 km and tested against the polygons through a 1° grid index. The polygons load on the first request that asks for sea areas.

## What you get back

`CalculateRoute` returns a `GeoJsonFeature`. `ToJson()` serialises it to standard GeoJSON that Leaflet, Mapbox GL, OpenLayers, deck.gl, QGIS and PostGIS all consume directly.

<p align="center">
  <img src="https://raw.githubusercontent.com/skuirrels/TradeRouter.Net/main/docs/diagrams/output-model.svg" alt="TradeRouter.Net output model: a GeoJsonFeature holds nullable GeoJsonGeometry represented by LineString or MultiLineString and TradeRouterProperties; a movement is a GeoJsonFeatureCollection of leg features with MovementProperties totals" width="100%">
</p>

Source: [docs/diagrams/output-model.svg](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/diagrams/output-model.svg) (vector) and [output-model.html](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/diagrams/output-model.html).

Example output for Jebel Ali (AEJEA) to St John's, Antigua (AGSJO) with Suez closed, trimmed for length:

```json
{
  "type": "Feature",
  "geometry": {
    "type": "LineString",
    "coordinates": [[55.05, 25.02], [56.4, 26.6], [57.2, 24.4], "...", [-61.85, 17.12]]
  },
  "properties": {
    "length": 19258.0,
    "units": "km",
    "duration_hours": 650.0,
    "traversed_passages": ["ormuz", "south_africa"]
  }
}
```

| Property | Meaning |
|---|---|
| `length` | Total route length in the requested unit. |
| `units` | Unit identifier, for example `km`, `naut`, `mi`. |
| `duration_hours` | Travelling duration. Road legs default to distance divided by the configured road speed; callers may explicitly opt into a provider or imported-route duration. |
| `distance_basis` | Provenance class for the distance: `maritime_network`, `road_network`, `rail_network`, `supplied`, `circuity_estimate` or `great_circle`. |
| `straight_line_length` | Great-circle lower bound for a road leg, or a rail leg supplied or routed on the rail network, in the requested unit. |
| `railroads` | Reporting marks of the railroads owning the track of a rail leg routed on the rail network, in route order. |
| `distance_source` | Provider, estimator or caller label that produced the distance. |
| `routing_profile`, `routing_data_version` | Road-provider profile and caller-configured dataset version when known. |
| `duration_basis`, `geometry_basis` | How travelling time and emitted geometry were obtained. |
| `distance_warning` | Present on a road leg estimated rather than routed, with the provider's reason first when a provider fell back; on a rail leg left at great-circle distance because the rail network could not route it; and on a sea route or leg whose origin or destination lies more than `NetworkAccessWarningKm` (50 km by default) from the nearest maritime network node. |
| `location_warning` | Present when coordinates given with a code lie more than `CoordinateCodeToleranceKm` from the code's listed position, or are a (0, 0) placeholder. |
| `port_origin`, `port_dest` | Present when routing by port code or with `IncludePorts`. |
| `traversed_passages` | Present when `ReturnPassages` is set. Lower-case identifiers listed below. |
| `traversed_sea_areas` | Present when `ReturnSeaAreas` is set. Named sea areas in the order the route enters them, each with `id`, `name`, `wikidata`, `enter_km` and `exit_km`. |

## Installation

Install from [nuget.org](https://www.nuget.org/packages/TradeRouter.Net):

```bash
dotnet add package TradeRouter.Net
```

Changes in each release are listed in the [changelog](https://github.com/skuirrels/TradeRouter.Net/blob/main/CHANGELOG.md).

Targets `net8.0`, `net10.0` and `net11.0`. The package has no dependencies beyond the base class library and `System.Text.Json`.

To cache road routes, also install the companion package, which depends on `Microsoft.Extensions.Caching.Abstractions` on .NET 8 and 10; .NET 11 includes it in the shared framework. Both packages share a version. See [Caching road routes](#caching-road-routes).

```bash
dotnet add package TradeRouter.Net.Caching
```

Breaking changes in 2.0.0: `GeoJsonFeature.Geometry` is now nullable `GeoJsonGeometry`; antimeridian routes use `GeoJsonMultiLineString`, and no-route features use null geometry. `Geometry.Coordinates` remains a flattened convenience view; use `Geometry.Positions` for explicit intent or cast a multi-line geometry to access its segments. Indexed custom graphs are immutable, and invalid algorithms, restrictions and physical values now throw instead of being ignored or producing invalid output.

## Usage

### Routing by UN/LOCODE

UN/LOCODE port codes are the primary input. The code must identify one record in the embedded port list; the selected port records are returned in `port_origin` and `port_dest`.

```csharp
var route = TradeRoutes.Calculate("FRLEH", "CNTSN"); // Le Havre to Tianjin

Console.WriteLine($"{route.Properties.PortOrigin!.Name} to {route.Properties.PortDest!.Name}");
Console.WriteLine($"{route.Properties.Length:N0} {route.Properties.Units}");
```

The port list holds some ports under a code UN/LOCODE does not use, such as `AGSJS` for St John's, Antigua, whose official code is `AGSJO`. A reviewed alias list, [port-code-aliases.json](https://github.com/skuirrels/TradeRouter.Net/blob/main/src/TradeRouter/Data/port-code-aliases.json), maps 83 official codes to the port list's record, which `port_dest` then reports under its own code. 22 of them are Chinese and Thai city or port codes whose port-list record is filed under the city's airport code, such as `CNNBO` for the port of Ningbo, held as `CNNGB`, so `TradeRoutes.Calculate("CNNBO", "NLRTM")` routes from it. Some upstream port codes occur more than once. A code-only route takes the record nearest the code's UN/LOCODE position; without one, records within 50 km of each other are one port listed twice, such as Nhava Sheva and Jawaharlal Nehru Port under `INNSA`, and the terminal record is taken. It throws only when the records lie further apart and UN/LOCODE has no position to choose between them. Use `TradeRouterEngine.Default.Ports.GetByCodeCandidates(code)` to inspect those records.

### Ports, airports and rail hubs

`TradeRouterEngine.Default.Ports` holds the sea port list, `TradeRouterEngine.Default.Airports` the airports (the UN/LOCODEs with the airport function and a coordinate) and `TradeRouterEngine.Default.RailHubs` the freight rail hubs. Each lists its records in `All`, looks them up by code and finds the one nearest a position.

```csharp
var engine = TradeRouterEngine.Default;
var nearestPort = engine.Ports.FindNearestPort(new Coordinate(4.48, 51.92));
var nearestAirport = engine.Airports.FindNearestAirport(new Coordinate(-0.45, 51.47)); // GBLHR
var chicagoRamps = engine.RailHubs.GetByCode("USCHI"); // Corwith, Logistics Park Chicago, ...
foreach (var airport in engine.Airports.All)
    Console.WriteLine($"{airport.Code} {airport.Name}");
```

UNECE gives the airport function to some city codes that share their IATA code with the airport, such as Rotterdam (`NLRTM`), so those cities are airports too, placed at the city. Of airports that share a position, `FindNearestAirport` returns the one with the lowest code.

The rail hubs are the 241 rail TOFC/COFC terminals in the US National Transportation Atlas Database, where trailers and containers move between rail and road or ship; they are in the United States only. Each `RailHub` carries NTAD's name, address city and state, the railroads serving it as NTAD writes them (`"BNSF, UP via OYLO"`), its position and `Code`, the UN/LOCODE of the city it serves, so `GetByCode` returns every hub a city has (Chicago's under `USCHI`). `GetById` looks one up by its NTAD identifier (`ntad-93`) and `FindNearestRailHub` finds the hub nearest a position.

### Engine or static facade

`TradeRouterEngine.Default` is a lazily initialised singleton that owns the graph and port index. Register it for dependency injection, or use it directly:

```csharp
builder.Services.AddSingleton<ITradeRouterEngine>(TradeRouterEngine.Default);
```

```csharp
public sealed class ShippingController(ITradeRouterEngine tradeRouter) : ControllerBase
{
    [HttpGet("route")]
    public IActionResult GetRoute(string from, string to)
    {
        var feature = tradeRouter.CalculateRoute(from, to);
        return Content(feature.ToJson(), "application/geo+json");
    }
}
```

The static `TradeRoutes` class wraps the same engine. Use the `TradeRouterOptions` overload when routing by port code, or the named-parameter overload for coordinate fallback routing.

### Avoiding canals and straits

```csharp
using TradeRouter.Passages;

var route = TradeRoutes.Calculate(
    "AEJEA", // Jebel Ali
    "AGSJO", // St John's, Antigua
    new TradeRouterOptions
    {
        Restrictions = [Passage.Suez],
        ReturnPassages = true
    });

// route.Properties.TraversedPassages == ["ormuz", "south_africa"]
```

The Northwest Passage stays closed whatever you put in `Restrictions`. Set `AllowNorthwest = true`, or pass `allowNorthwest: true`, to open the seasonal Arctic lanes. Listing `Passage.Northwest` in `Restrictions` keeps it closed even then.

```csharp
var arctic = TradeRoutes.Calculate("NLRTM", "JPYOK", new TradeRouterOptions
{
    AllowNorthwest = true,
    ReturnPassages = true
});

// arctic.Properties.TraversedPassages contains "northwest"
```

Recognised passages: `Babalmandab`, `Bering`, `Bosporus`, `Chili` (Magellan Strait), `Dardanelles`, `Gibraltar`, `Kiel` (Kiel Canal, between the Elbe and the Baltic), `Malacca`, `Northwest` (closed unless `AllowNorthwest` is true), `Ormuz`, `Panama`, `SouthAfrica` (Cape of Good Hope), `Suez`, `Sunda`, `VolgaDon` (Volga–Don Canal, the only way out of the Caspian Sea). Each one, and every kind of waypoint a route can contain, is described with measured detour distances in [docs/waypoints-and-choke-points.md](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/waypoints-and-choke-points.md).

### Sea areas along a route

Set `ReturnSeaAreas` to list the named seas, gulfs, straits and oceans a route passes through, with where it enters and leaves each. Distances are kilometres from the start of the route, whatever `Units` is set to, measured along the same great circles as the route's length.

```csharp
using TradeRouter.SeaAreas;

var route = TradeRoutes.Calculate("SAJED", "PKKHI", new TradeRouterOptions // Jeddah to Karachi
{
    AppendOriginDestination = true,
    ReturnSeaAreas = true
});

// route.Properties.TraversedSeaAreas:
//   red_sea        4 km to 1,160 km
//   gulf_of_aden   1,160 km to 2,097 km
//   arabian_sea    2,097 km to 4,116 km
```

```json
"traversed_sea_areas": [
  { "id": "red_sea", "name": "Red Sea", "wikidata": "Q23406", "enter_km": 4.2, "exit_km": 1160.1 },
  { "id": "gulf_of_aden", "name": "Gulf of Aden", "wikidata": "Q41837", "enter_km": 1160.1, "exit_km": 2097.0 },
  { "id": "arabian_sea", "name": "Arabian Sea", "wikidata": "Q58705", "enter_km": 2097.0, "exit_km": 4116.2 }
]
```

The rules:

- An area is listed once for each time the route enters it. A return with no other listed area in between is merged into one entry, so a route crossing the North Atlantic's unlisted Sargasso Sea hole shows the North Atlantic once.
- Where listed areas overlap, each of them is listed.
- Water outside every listed area is not reported. On the five acceptance routes in the tests this is 0.3% to 26% of the route, most on Istanbul to Port Said; the 1:50m data has no Gulf of Suez or Sea of Marmara, which the `suez`, `bosporus` and `dardanelles` passages cover.
- The Caspian Sea is reached only through the Volga–Don Canal, passage `volga_don`. The lanes up the Volga from Astrakhan and down the Don to the Sea of Azov cross no listed area, so Baku to Novorossiysk lists the Caspian Sea and then the Black Sea with about 1,300 km between them.
- Connector segments, such as port to lane, count. Areas are found on the continuous path before it is split at the antimeridian.
- Each sea leg of a movement carries the same property, counted from the start of that leg.

Recognised sea areas: `AegeanSea`, `AndamanSea`, `ArabianSea`, `ArcticOcean`, `BalticSea`, `BayOfBengal`, `BayOfBiscay`, `BlackSea`, `BoHai`, `CaribbeanSea`, `CaspianSea`, `CoralSea`, `EastChinaSea`, `EnglishChannel`, `GulfOfAden`, `GulfOfGuinea`, `GulfOfMexico`, `GulfOfOman`, `GulfOfThailand`, `IndianOcean`, `JavaSea`, `KoreaStrait`, `LaccadiveSea`, `MediterraneanSea`, `MozambiqueChannel`, `NorthAtlanticOcean`, `NorthPacificOcean`, `NorthSea`, `PersianGulf`, `PhilippineSea`, `RedSea`, `SeaOfJapan`, `SouthAtlanticOcean`, `SouthChinaSea`, `SouthPacificOcean`, `SouthernOcean`, `StraitOfGibraltar`, `StraitOfMalacca`, `StraitOfSingapore`, `StraitsOfFlorida`, `TaiwanStrait`, `TasmanSea`, `YellowSea`. Each is a `SeaArea` constant holding the lower snake_case identifier, such as `SeaArea.RedSea` for `red_sea`. `SeaArea.Catalogue` gives each one's `Id`, `Name`, `Wikidata` and Natural Earth `NeId`. The Wikidata item is a cross-reference only: the North and South halves of an ocean share one. Finding the areas adds about 0.45 ms to the Shanghai to Rotterdam benchmark route and nothing to a route that does not ask for them.

### Routing with coordinates

Coordinates are the fallback when an endpoint has no usable port code, when your authoritative position differs from the embedded data, or when routing to an offshore/custom point. Coordinate order is longitude, latitude.

```csharp
using TradeRouter.Common;

var route = TradeRoutes.Calculate(
    new Coordinate(5.333333, 43.333333),    // custom position near Marseille
    new Coordinate(18.366667, -33.916667),  // custom position near Cape Town
    appendOrigDest: true);
```

When a broader UN/LOCODE entry is known but is not a uniquely routable port record, `TradeRoutes.Locate(code)` can resolve its published position for use with this coordinate overload.

### Inland points resolved to the nearest terminal

```csharp
using TradeRouter.Ports;

var route = TradeRoutes.Calculate(
    TradeRoutes.Locate("FRPAR").Coordinate,    // Paris, inland
    TradeRoutes.Locate("JPTYO").Coordinate,    // Tokyo
    includePorts: true,
    appendOrigDest: true,
    portParams: new PortParameters { OnlyTerminals = true });

// route.Properties.PortOrigin.PortCode == "FRURO" (Rouen), PortDest == "JPTYO"
```

### Weighted preferred ports per area

```csharp
var belgium = new AreaFeature(
    coordinates: belgiumBoundary,
    name: "BE",
    preferredPorts: [new PortProps("BEANR", share: 250), new PortProps("FRLEH", share: 200)]);

var routes = TradeRouterEngine.Default.CalculateRoutes(TradeRoutes.Locate("BEBRU").Coordinate, TradeRoutes.Locate("JPTYO").Coordinate, new TradeRouterOptions
{
    IncludePorts = true,
    PortParameters = new PortParameters { PortsInAreasFrom = [belgium] }
});

// Two features: one via Antwerp (share 0.56), one via Le Havre (share 0.44)
```

### Multi-leg movements

A `MovementPlan` builds a continuous route from typed waypoints and transport modes. Each destination automatically becomes the next leg's origin, so intermediate UN/LOCODEs are stated once. Declared waypoint types and sea, rail and air modes are checked against known UN/LOCODE functions. Pickup and delivery ordering is enforced while the plan is built, and a movement can have [several pickups and deliveries](#several-pickups-and-deliveries). Sea legs are routed on the maritime lane network. Road legs use an optional road-network provider or a labelled built-in estimate. Rail legs use a supplied rail route when one is given, otherwise the embedded North American rail network when both ends are near it; other rail legs and air legs use great-circle distance. None of the non-sea modes touches maritime lane points, choke points or sea areas. Default assumed speeds are 60, 80 and 800 km/h for road, rail and air.

<p align="center">
  <img src="https://raw.githubusercontent.com/skuirrels/TradeRouter.Net/main/docs/diagrams/movement-flow.svg" alt="TradeRouter.Net movement flow: a typed MovementPlan builds continuous legs, resolves each leg's locations, routes sea legs on Marnet, resolves road distance from a road provider or fallback estimate, routes North American rail legs on the NARN rail network, and measures other rail legs and air legs by great-circle distance" width="70%">
</p>

Source: [docs/diagrams/movement-flow.svg](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/diagrams/movement-flow.svg) (vector) and [movement-flow.html](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/diagrams/movement-flow.html).

```csharp
using TradeRouter.Movements;

var plan = MovementPlan
    .From(Waypoint.Place("GBLGW"))
    .PickupTo(Waypoint.Port("GBFXT"), TransportMode.Road)
    .ThenTo(Waypoint.Port("SGSIN"), TransportMode.Sea)
    .ThenTo(Waypoint.Port("AUMEL"), TransportMode.Sea)
    .DeliverTo(Waypoint.Place("AUMRS"), TransportMode.Road);

// Every code resolves from the embedded port list or UN/LOCODE list. For a code neither list can place,
// pass a dictionary of coordinates as the second argument.
var movement = TradeRoutes.CalculateMovement(plan);

Console.WriteLine(movement.ToText());
string geoJson = movement.ToJson();   // FeatureCollection, one feature per leg
```

The string overload remains available as an import convenience when a source system already supplies human-written leg lines. Code-first callers should use `MovementPlan`; the strings above are only the UN/LOCODE identifiers themselves.

Each leg feature carries `leg`, `mode`, `kind`, `from` and `to` in its properties, plus distance provenance and the time components described below. Sea legs also carry `traversed_passages` and `traversed_sea_areas` when `ReturnPassages` and `ReturnSeaAreas` are set in `seaOptions`; sea-area distances count from the start of the leg. The collection carries the corresponding totals. Every leg starts and ends at its resolved locations, so consecutive legs join end to end; `AppendOriginDestination` is always on for movement legs. A sea or confirmed road-network leg with no route throws an `InvalidOperationException` naming the leg rather than contributing zero. Build a `MovementRequest` directly when you need road routing, supplied rail routes, declared location functions, custom speeds, timing assumptions or emission factors.

Codes resolve in this order:

1. A coordinate supplied by the caller in `MovementRequest.Coordinates`.
2. The embedded port list, when the UN/LOCODE list agrees on the place name and, where UN/LOCODE has a coordinate, the two lie within 50 km. Port list positions are tuned to the lane network. A same-named port-list entry further away is a namesake filed under the code, such as the port list's `USPIT`, Pilottown in Louisiana rather than Pittsburgh, so UN/LOCODE wins. UN/LOCODE also wins when it records the code as an airport, without the sea-port function, under a name containing "Apt" or "Airport", and has a position for it: the port list then holds the city's port under the airport's IATA code, as it holds the port of Ningbo under `CNNGB`, Ningbo Lishe International Apt, whose own code is `CNNBO`. In a movement that uses such a code only at the end of sea legs or as a `Waypoint.Port`, and never on an air leg or as a `Waypoint.Airport`, the code means the port, so the port list wins when its record lies within 50 km of the maritime network.
3. The embedded UN/LOCODE list, when UNECE or the coordinate supplement provides coordinates for the code. This covers airports, rail terminals and inland places, and it wins over the port list when the two disagree: the port list holds `CNSHG` as Sanshan, an inland Yangtze port, while UN/LOCODE holds it as Shanghai Pt.
4. The port list anyway, for codes UN/LOCODE lacks coordinates for, unless UN/LOCODE names a different place. With no position to compare, the names must agree allowing for spelling variants, such as Poronaysk and Poronaisk. The port list's `USAAB` is Bell Bay, but UN/LOCODE's is Anamosa, so the code throws naming both rather than resolving to the port.
5. An `ILocationResolver`, if one is set.

A `Location` built with both a code and coordinates is routed from the coordinates, so a delivery to a particular dock goes to that dock rather than to the code's town position. When the coordinates lie more than `MovementRequest.CoordinateCodeToleranceKm` (50 km by default) from the position the code resolves to, the leg still uses them but carries a `location_warning`, because a gap that large usually means the code or the coordinates are wrong. When `MovementRequest.Coordinates` has an entry for the code, the coordinates are compared with that entry instead. Codes neither embedded list knows, such as a caller's own site codes, are not checked. Set the tolerance to `double.PositiveInfinity` to turn the check off. `ToText()` prints each `location_warning` as a `Leg <n> location` line after the summary line.

Coordinates of exactly (0, 0) are what many systems store when no position was captured. With a code, they are ignored, the code resolves as usual and the leg carries a `location_warning`; the same applies to a (0, 0) entry in `MovementRequest.Coordinates`. When `MovementRequest.Coordinates` has a real entry for the code, that entry is used. Without a code, or with a code nothing can place, the (0, 0) is used as given, with a `location_warning`.

A road or rail leg whose two ends are the same place is exactly 0 km, with `distance_basis` `great_circle` and no `distance_warning`. Nothing is routed or estimated, so no road-network provider is called. A supplied route for the leg still takes precedence.

Each resolved location reports its `Source`. UNECE provides coordinates for 92,693 of the 116,022 embedded codes, 8,177 of them from codes added from the UNECE 2025-1 release. The single [coordinate supplement](https://github.com/skuirrels/TradeRouter.Net/blob/main/src/TradeRouter/Data/unlocode-supplement.json.gz) supplies 20,850 more: 43 hand-reviewed entries, 17,749 GeoNames entries selected through explicit UN/LOCODE links with matching country and place name or recorded alternate name, 414 sea ports placed from the World Port Index, Wikidata and GeoNames, 1,143 airports placed from OurAirports by their IATA code, country and name, 17 reviewed corrections of GeoNames links that named a namesake or another place, and 1,484 codes placed add-only from a November 2026 GeoNames snapshot and Wikidata, each confirmed in its UNECE subdivision where it has one. Every entry records its source, and GeoNames entries include their geonameId. The supplement fills codes UNECE publishes without coordinates, and 174 reviewed rows replace UNECE coordinates shown to be wrong: 147 that fall far outside their country, 19 that disagree with the port list by more than 50 km where the code's own World Port Index or GeoNames record sides with the port list, and eight airport codes placed 110 to 4,390 km from their airport, now at the OurAirports airport carrying their IATA code. The remaining 2,479 codes have no verified position in these sources; see the [review list](https://github.com/skuirrels/TradeRouter.Net/blob/main/docs/unlocode-unresolved.csv). Codes that neither list can place still need a caller coordinate or resolver, and the error for one names the place and its functions. An unknown code throws an `ArgumentException` naming the code rather than guessing. Some port codes occur more than once in the upstream list. Resolution chooses between them as a code-only route does; on `PortDatabase`, code-only `GetByCode` throws when ambiguous, `GetByCodeCandidates` returns every record, and `GetByCode(code, near)` disambiguates geographically.

#### Several pickups and deliveries

A movement can collect from several places and deliver to several places. Each truck, or other vehicle, is a run. `MovementPlan.FromPickups` takes one `PickupRun` per truck, and every run ends at the same hub, where main carriage starts. `DeliverToEach` takes one `DeliveryRun` per truck, and every run starts where main carriage ends. A run with one stop is a direct collection or delivery; a run with several stops is a milk run or a multi-drop, visiting them in the order given.

```csharp
var plan = MovementPlan
    .FromPickups(
        // Run 1: single collection of 450 kg, GBMNC straight to the hub
        PickupRun.CollectFrom(Waypoint.Place("GBMNC"), kg: 450)
            .To(Waypoint.Port("GBFXT"), TransportMode.Road),

        // Run 2: milk run, collects 1,200 kg at GBBHM, then 830 kg at GBCVT, then to the hub
        PickupRun.CollectFrom(Waypoint.Place("GBBHM"), kg: 1200)                  // first collection
            .CollectFrom(Waypoint.Place("GBCVT"), TransportMode.Road, kg: 830)    // second collection
            .To(Waypoint.Port("GBFXT"), TransportMode.Road))                      // into the hub

    // Main carriage from the hub
    .ThenTo(Waypoint.Port("CNSHA"), TransportMode.Sea)

    .DeliverToEach(
        // Run 1: single drop, CNSHA straight to CNSZX
        DeliveryRun.DropAt(Waypoint.Place("CNSZX"), TransportMode.Road),

        // Run 2: multi-drop, CNSHA to CNHGH, then on to CNNGB
        DeliveryRun.DropAt(Waypoint.Place("CNHGH"), TransportMode.Road)       // first drop
                   .DropAt(Waypoint.Place("CNNGB"), TransportMode.Road));     // second drop

var movement = TradeRoutes.CalculateMovement(plan);
```

The plan has one leg per stop. Runs are named `1`, `2` and so on in the order given:

| Leg | Kind | Run | From | To | Load |
|---|---|---|---|---|---|
| 1 | Pickup | 1 | GBMNC | GBFXT | 450 kg |
| 2 | Pickup | 2 | GBBHM | GBCVT | 1,200 kg |
| 3 | Pickup | 2 | GBCVT | GBFXT | 2,030 kg |
| 4 | Main | | GBFXT | CNSHA | 2,480 kg |
| 5 | Delivery | 1 | CNSHA | CNSZX | 827 kg, an equal share |
| 6 | Delivery | 2 | CNSHA | CNHGH | 1,653 kg, two equal shares |
| 7 | Delivery | 2 | CNHGH | CNNGB | 827 kg, an equal share |

Calling `PickupTo` more than once before any other leg, or `DeliverTo` more than once at the end, builds a single milk run or multi-drop without the run types. A plan built only with `From`, `PickupTo`, `ThenTo` and `DeliverTo` once each routes exactly as before.

**Cargo and CO2e.** `kg:` on a stop is the weight collected or dropped there, and `teu:` marks a full-container pickup or drop. The load on each leg follows from its run's stops, so it grows along a milk run and shrinks along a multi-drop, and each leg's CO2e is charged on its own load. Main carriage carries the movement's `CargoTonnes` and `CargoTeu`; without them, it carries everything collected. Stops without a weight share whatever is left of the movement's weight equally, and those legs report `co2e_basis` `even_split`. With only a total weight, three separate pickups each carry a third rather than the whole shipment, so the pickup weight is not counted three times. Stop weights that add up to more than the movement's weight, or that leave nothing for the stops without one, or deliveries that add up to more than main carriage brought, throw an `ArgumentException`, as does a side where some stops have a weight and others do not with no total to share. With no stop weights and no movement cargo at all, legs report CO2e per tonne only, as before. The movement's TEU count is never shared across stops, because collections and drops are usually loose cargo. A single pickup or delivery without stop cargo is charged on the movement's cargo, as before.

**Time.** Runs on one side happen at the same time, so `TotalTransitHours` and the time components are taken along `CriticalPath`: the slowest pickup run, main carriage, then the slowest delivery run. Distance, `LengthByMode` and `TotalCo2eKg` add up every leg. A tonne of cargo travels only one pickup and one delivery run, so `TotalCo2eKgPerTonne` follows the highest-emitting run on each side. `MovementResult.Runs` gives each run's length, time and CO2e. For a movement that is one chain of legs, every total is the same as before.

**Output.** Run legs carry `run`, and legs whose load came from their run carry `cargo_kg` and, for containers, `cargo_teu`. `LegResult.Run`, `CargoKg` and `CargoTeu` return the same. `ToText()` shows the run after the kind, such as `Pickup[2]`, and names the critical path. Code that builds `MovementLeg`s directly sets `Run`, `StopKg` and `StopTeu`; legs of a run must be consecutive, pickups first and deliveries last. The text form takes a run label and stop cargo, weight and TEU in either order:

```text
Pickup[1] Place GBMNC to Port GBFXT Road 450 kg
Pickup[2] Place GBBHM to Place GBCVT Road 1,200 kg
Pickup[2] Place GBCVT to Port GBFXT Road 830 kg
Port GBFXT to Port CNSHA Sea
Delivery[1] Port CNSHA to Place CNSZX Road
Delivery[2] Port CNSHA to Place CNHGH Road
Delivery[2] Place CNHGH to Place CNNGB Road
```

### Road routing

Application and sample road legs must use a configured `IRoadRouteProvider` or the built-in `IRoadDistanceEstimator`. The default estimator uses a calibrated distance-decay formula, `1.6173976 × straight-line-km^0.9579701`. This makes the road-to-straight-line ratio higher on short trips, where local access and network layout are proportionally more important, and lets that ratio decline gradually with distance. It is deterministic and more realistic than one multiplier for every journey, but it remains a coarse planning assumption: it does not know the actual road network, ferries, borders, mountains or local restrictions. Its result is therefore labelled `circuity_estimate`, includes the lower bound in `straight_line_length`, and carries a `distance_warning`. The research basis, calibration procedure and held-out results are recorded in [DATA_PROVENANCE.md](https://github.com/skuirrels/TradeRouter.Net/blob/main/DATA_PROVENANCE.md#road-distance-estimator-calibration).

`RoadRouteOverrides` is reserved for importing a complete route result from an authoritative upstream system. Do not put a literal distance in application or sample code to correct or force an output; use the estimator or a provider such as OSRM.

CI runs [check-no-hardcoded-sample-routes.sh](https://github.com/skuirrels/TradeRouter.Net/blob/main/scripts/check-no-hardcoded-sample-routes.sh) and fails if the sample introduces a fixed road distance or route override.

Use the built-in estimate explicitly when OSRM is not configured or should not be called:

```csharp
var estimatedPlan = MovementPlan
    .From(Waypoint.Place("GBLGW"))
    .PickupTo(Waypoint.Airport("GBLHR"), TransportMode.Road);
var request = new MovementRequest
{
    Legs = estimatedPlan.Legs.ToList(),
    RoadRoutingMode = RoadRoutingMode.EstimateOnly
};

var movement = TradeRouterEngine.Default.CalculateMovement(request);
// Road legs report distance_basis "circuity_estimate" and identify the distance-decay model.
```

The default model is configurable without supplying route-specific values:

```csharp
request.RoadDistanceEstimator = new DistanceDecayRoadDistanceEstimator(
    coefficient: configuration.RoadDistanceCoefficient,
    exponent: configuration.RoadDistanceExponent);
```

`CircuityRoadDistanceEstimator` remains available when a caller deliberately wants a single configured multiplier:

```csharp
request.RoadDistanceEstimator = new CircuityRoadDistanceEstimator(
    factor: configuration.RoadCircuityFactor);
```

#### Choosing a road provider

Each application chooses its own road-network provider by setting `MovementRequest.RoadRouteProvider`. The library includes two adapters, and any other service can be plugged in through `IRoadRouteProvider`:

| Provider | Road data | Runs where | Cost |
| --- | --- | --- | --- |
| `OsrmRoadRouteProvider` | OpenStreetMap extract you load | Your own OSRM service | Your hosting |
| `GoogleRoutesRoadRouteProvider` | Google's global road network | Google Maps Platform Routes API | Per request, after a monthly free allowance |
| Your own `IRoadRouteProvider` | Any | Any | Any |

Any provider can be wrapped in a cache; see [Caching road routes](#caching-road-routes).

#### OSRM

For network distance, run OSRM separately and configure the included HTTP adapter. The library does not start, stop or download data for the OSRM service:

```csharp
using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
var osrmPlan = MovementPlan
    .From(Waypoint.Place("GBLGW"))
    .PickupTo(Waypoint.Airport("GBLHR"), TransportMode.Road);
var request = new MovementRequest
{
    Legs = osrmPlan.Legs.ToList(),
    RoadRouteProvider = new OsrmRoadRouteProvider(
        httpClient,
        new Uri("http://127.0.0.1:5000"),
        profile: "driving"),
    RoadRoutingMode = RoadRoutingMode.PreferNetworkThenEstimate
};

var movement = await TradeRouterEngine.Default.CalculateMovementAsync(request);
```

OSRM supplies the road-network distance and geometry, but road time still defaults to that distance divided by
`MovementRequest.SpeedsKmh[TransportMode.Road]` (60 km/h by default). To use OSRM's modelled duration instead,
opt in explicitly:

```csharp
request.RoadDurationMode = RoadDurationMode.RouteDurationWhenAvailable;
```

No `dataVersion` value is required to make routing work. The optional constructor argument is only a caller-defined provenance label copied to `routing_data_version` in the result; it neither selects nor loads an OSRM dataset. The sample runner fills it from the resolved extract filenames—for example, `england-260914+south-africa-260914`. Omit it when you do not know that information.

The adapter is geography-neutral. Its coverage is exactly the OSM extract loaded into your OSRM service: that may be a region, a country, several merged extracts or the planet. OSRM otherwise permits unlimited coordinate snapping, so the adapter bounds each endpoint to a road within 10 km by default; set `maximumSnapDistanceMeters` in the constructor when your endpoint data needs a different tolerance. This prevents a coordinate outside a regional extract from silently snapping to a distant edge of that extract. See the official [OSRM HTTP API options](https://github.com/Project-OSRM/osrm-backend/blob/master/docs/http.md). The current verified multi-architecture image name used below is `ghcr.io/project-osrm/osrm-backend:26.8.0-debian`; use the [OSRM backend documentation](https://github.com/Project-OSRM/osrm-backend) to select and pin the version you deploy.

The sample includes a runner that reuses a reachable OSRM service or tries to prepare and start a local container before running both the estimated and OSRM examples.

By default, the runner downloads only the road-network extracts needed by the OSRM-backed sample routes: England for Gatwick, Heathrow and Guildford, plus South Africa for Cape Town to Johannesburg. The air and sea legs use TradeRouter.Net rather than OSRM, so they do not need road data. The two Geofabrik extracts total about 2 GB, compared with roughly 88 GB for the complete planet.

The runner resolves each `latest` URL to a dated snapshot, records the resolved URLs and resumes interrupted downloads. It then clips the regions required by the sample, merges those smaller extracts into one disconnected `traderouter-samples.osm.pbf`, and preprocesses that dataset with OSRM. The configurable regions are listed in [osrm-sample-regions.tsv](https://github.com/skuirrels/TradeRouter.Net/blob/main/src/TradeRouter.Sample/osrm-sample-regions.tsv). It reuses downloaded extracts, clipped regions, the merged PBF, generated OSRM files and the running container on later runs. Osmium performs the clipping and merge; when it is not installed locally, the sample builds the small helper image defined by `src/TradeRouter.Sample/osmium-tool.Dockerfile`.

The default command stores all downloaded and generated files under the ignored `osrm-data` directory:

```bash
./src/TradeRouter.Sample/run-with-osrm.sh
```

To deliberately use a different single extract, set both its URL and a distinct dataset name. For example, planet coverage remains available as an explicit opt-in:

```bash
TRADEROUTER_OSRM_DATA_DIR="$PWD/osrm-data/planet" \
TRADEROUTER_OSRM_DATASET=planet-latest \
TRADEROUTER_OSRM_PBF_URL=https://planet.openstreetmap.org/pbf/planet-latest.osm.pbf \
./src/TradeRouter.Sample/run-with-osrm.sh
```

See the Geofabrik pages for the [England](https://download.geofabrik.de/europe/united-kingdom/england.html) and [South Africa](https://download.geofabrik.de/africa/south-africa.html) extracts, and the OpenStreetMap [planet documentation](https://wiki.openstreetmap.org/wiki/Planet.osm). The runner never moves or deletes a downloaded PBF. `TRADEROUTER_OSRM_DATA_DIR`, `TRADEROUTER_OSRM_DATASET` and `TRADEROUTER_OSRM_PBF_URL` remain available when you deliberately want a different stored dataset.

The script accepts `--geojson` and passes it to the sample. `TRADEROUTER_OSRM_IMAGE` and `TRADEROUTER_OSRM_CONTAINER` override the OSRM container defaults. `TRADEROUTER_OSMIUM_IMAGE` can name an existing Osmium image instead of building the included helper. `TRADEROUTER_OSRM_DATA_VERSION` optionally records an immutable provenance label; it does not select the dataset. `TRADEROUTER_ROAD_CACHE_PARTITION` and `TRADEROUTER_ROAD_CACHE_DAYS` configure example 18's road-route cache, and default to `osrm-driving-` followed by the dataset name, and 30 days.

Set `TRADEROUTER_OSRM_SAMPLE_REGIONS_FILE` to another tab-separated region file when the sample routes change. Each non-comment row contains an extract name, its download URL, an Osmium bounding box and a readiness-probe coordinate. `TRADEROUTER_OSRM_PROBE_COORDINATE` can override the probe. This keeps dataset coverage in configuration instead of embedding it in the runner.

If the runner reports that the OSRM image cannot run, its local Docker layer may be corrupt. Follow the two exact `docker image rm` and `docker pull` commands printed by the runner, then rerun the script. The downloaded map files are not removed.

If a service is already running at another URL, bypass local container startup with:

```bash
TRADEROUTER_OSRM_URL=https://your-osrm-service.example \
dotnet run --project src/TradeRouter.Sample
```

Example 13 always shows the built-in `EstimateOnly` result. Examples 14 and 15 use `OsrmRoadRouteProvider` and `RequireNetwork`, so they must return OSRM routes rather than silently fall back. Example 15 covers two continents: Cape Town to Johannesburg by road, Johannesburg to London Heathrow by air, and Heathrow to Guildford by road. When `TRADEROUTER_OSRM_URL` is not set, both OSRM examples are clearly reported as skipped and the rest of the sample still runs. `TRADEROUTER_OSRM_DATA_VERSION` is optional output provenance and may be omitted.

Example 18 puts a [road-route cache](#caching-road-routes) in front of the same OSRM provider and calculates two movements that share the Gatwick-to-Heathrow pickup leg: Gatwick to Heathrow alone, then Gatwick to Heathrow by road, Heathrow to Johannesburg by air and Johannesburg to Cape Town by road. Three road legs take two OSRM calls, because the second movement's Gatwick-to-Heathrow leg is served from the cache. The store is the in-memory `IDistributedCache`, which lasts only for the run. The example needs `TRADEROUTER_ROAD_CACHE_PARTITION` and `TRADEROUTER_ROAD_CACHE_DAYS` as well as `TRADEROUTER_OSRM_URL`; `run-with-osrm.sh` sets them, and otherwise it reports that it was skipped.

#### Google Routes API

`GoogleRoutesRoadRouteProvider` calls the Google Maps Platform [Routes API](https://developers.google.com/maps/documentation/routes) `computeRoutes` method. It needs an API key for a Google Cloud project with the Routes API enabled; no service or road data runs locally:

```csharp
using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
var request = new MovementRequest
{
    Legs = plan.Legs.ToList(),
    RoadRouteProvider = new GoogleRoutesRoadRouteProvider(
        httpClient,
        configuration["GoogleMaps:ApiKey"]!),
    RoadRoutingMode = RoadRoutingMode.PreferNetworkThenEstimate
};

var movement = await TradeRouterEngine.Default.CalculateMovementAsync(request);
// Road legs report distance_basis "road_network" and distance_source "google-routes".
```

Read the key from configuration or a secret store; never commit it. The key is sent only in the `X-Goog-Api-Key` header and never appears in result messages. In Google Cloud, restrict the key to the Routes API and to your servers.

The adapter requests `DRIVE` routes without live traffic, asks only for distance, duration and geometry, and receives the geometry as a GeoJSON line. Those choices keep requests on Google's Compute Routes Essentials SKU. Other travel modes are accepted through the `travelMode` argument, but Google bills two-wheeler and large-vehicle routing at a higher SKU, and `TRUCK` needs vehicle attributes this adapter does not send. Google snaps endpoints to roads without a distance limit, so the adapter compares each endpoint with the start and end of the returned route and reports `OutsideCoverage` when either is more than `maximumSnapDistanceMeters` away, 10 km by default. Google does not version its road data, so `routing_data_version` is empty and the same request can return a different route later.

For prototyping, Google's [Maps Demo Key](https://developers.google.com/maps/demo-key) covers Compute Routes without a billing account. It is available only to personal Google accounts, has an unpublished daily limit and is not for production use. Production use needs a project with billing enabled.

Examples 16 and 17 in the sample repeat examples 14 and 15 with `GoogleRoutesRoadRouteProvider`. They run when `TRADEROUTER_GOOGLE_MAPS_API_KEY` is set and otherwise report that they were skipped:

```bash
TRADEROUTER_GOOGLE_MAPS_API_KEY="$(cat ~/.config/traderouter/google-maps-api-key)" \
dotnet run --project src/TradeRouter.Sample
```

#### Your own provider

Implement `IRoadRouteProvider` to use any other routing service, such as a commercial truck-routing API or an internal service. Return a status rather than throwing for service outcomes, because `RoadRoutingMode` decides what each status means for the movement:

```csharp
public sealed class MyRoadRouteProvider(HttpClient httpClient) : IRoadRouteProvider
{
    public async ValueTask<RoadRouteResult> RouteAsync(
        RoadRouteRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            MyRoute? route = await CallMyServiceAsync(httpClient, request.From.Coordinate, request.To.Coordinate, cancellationToken);
            if (route is null)
                return new RoadRouteResult { Status = RoadRouteStatus.NoRoute, Source = "my-router", Message = "No road connects the endpoints." };

            return new RoadRouteResult
            {
                Status = RoadRouteStatus.Success,
                DistanceKm = route.Metres / 1000.0,
                DurationHours = route.Seconds / 3600.0,
                Geometry = route.Points,
                Source = "my-router",
                Profile = "hgv"
            };
        }
        catch (HttpRequestException ex)
        {
            return new RoadRouteResult { Status = RoadRouteStatus.Unavailable, Source = "my-router", Message = ex.Message };
        }
    }
}
```

| Status | Return it when | `PreferNetworkThenEstimate` | `RequireNetwork` |
| --- | --- | --- | --- |
| `Success` | A route was found. `DistanceKm` is required; duration and geometry are optional. | Uses the route | Uses the route |
| `OutsideCoverage` | An endpoint cannot be matched to the provider's road network | Falls back to the estimate with a `distance_warning` | Throws |
| `NoRoute` | Both endpoints are covered but not connected by road | Throws | Throws |
| `Unavailable` | Timeouts, transport failures or unusable responses | Falls back to the estimate with a `distance_warning` | Throws |

`Source` is required and becomes `distance_source` in the output. `Geometry` is in traversal order with longitude first. Let the caller's cancellation propagate. One provider instance may be shared by concurrent movement calculations, so keep it thread-safe.

#### Caching road routes

The same pickup and delivery legs recur across many movements, so a cache can save most provider calls. The `TradeRouter.Net.Caching` package wraps any `IRoadRouteProvider` in `CachingRoadRouteProvider`, which looks each leg up in a store before calling the provider:

```csharp
var request = new MovementRequest
{
    Legs = plan.Legs.ToList(),
    RoadRouteProvider = new CachingRoadRouteProvider(
        new OsrmRoadRouteProvider(httpClient, osrmUri),
        new DistributedRoadRouteCache(distributedCache),
        new RoadRouteCacheOptions
        {
            Partition = configuration["RoadRouting:CachePartition"]!,
            TimeToLive = TimeSpan.FromDays(configuration.GetValue<int>("RoadRouting:CacheDays"))
        }),
    RoadRoutingMode = RoadRoutingMode.PreferNetworkThenEstimate
};
```

`DistributedRoadRouteCache` stores each result as one JSON entry in any `IDistributedCache`, with an absolute expiry, so the store deletes it when its time is up. The application registers the cache it already runs, and moving between stores changes only that registration:

| Store | `IDistributedCache` package |
| --- | --- |
| Redis | `Microsoft.Extensions.Caching.StackExchangeRedis` |
| SQL Server | `Microsoft.Extensions.Caching.SqlServer` |
| PostgreSQL | a community package such as `Community.Microsoft.Extensions.Caching.PostgreSql` |
| In memory, for tests | `MemoryDistributedCache` in `Microsoft.Extensions.Caching.Memory` |

Implement `IRoadRouteCache` instead to keep results somewhere else, such as a database table you want to query. Its two methods get and set a `RoadRouteResult` by `RoadRouteCacheKey`, which carries the partition and the rounded endpoints as well as a single string `Value`.

| Option | Meaning |
| --- | --- |
| `Partition` | Required. Names the provider, profile and road dataset, for example `osrm-driving-europe-261001`. Change it when any of them changes, so routes from the old setup are no longer served. |
| `TimeToLive` | Required. How long a successful route is kept from the time it was fetched, up to `RoadRouteCacheOptions.MaximumTimeToLive` (100 years). Set it from the provider's terms. |
| `NegativeTimeToLive` | How long `NoRoute` and `OutsideCoverage` results are kept. Null, the default, fetches them again every time. `Unavailable` results are never cached. |
| `CoordinateDecimals` | Decimal places the endpoints are rounded to in the key, 5 by default (about a metre). Longitude is first normalised to [-180, 180). The leg sequence and the endpoints' codes and names are not part of the key. |
| `CacheGeometry` | Whether route geometry is stored, true by default. Without it entries are much smaller, but legs served from the cache are drawn as straight lines. |
| `OnCacheError` | Called when the store throws or returns a result that fails the engine's checks. The leg is then routed by the wrapped provider, so a store outage costs provider calls rather than failing movements. Exceptions from the callback are ignored. |

##### Example: a cached OSRM provider in an ASP.NET Core app

Register the store and the cached provider once at startup. The provider is thread-safe, so one instance serves every request:

```csharp
using Microsoft.Extensions.Caching.Distributed;
using TradeRouter;
using TradeRouter.Caching;
using TradeRouter.Movements;

var builder = WebApplication.CreateBuilder(args);

// The store: Redis here, from Microsoft.Extensions.Caching.StackExchangeRedis.
builder.Services.AddStackExchangeRedisCache(options =>
    options.Configuration = builder.Configuration.GetConnectionString("Redis"));

builder.Services.AddHttpClient("osrm", client => client.Timeout = TimeSpan.FromSeconds(5));

builder.Services.AddSingleton<IRoadRouteProvider>(services =>
{
    var settings = builder.Configuration.GetSection("RoadRouting");
    var logger = services.GetRequiredService<ILogger<CachingRoadRouteProvider>>();

    return new CachingRoadRouteProvider(
        new OsrmRoadRouteProvider(
            services.GetRequiredService<IHttpClientFactory>().CreateClient("osrm"),
            new Uri(settings["OsrmUrl"]!)),
        new DistributedRoadRouteCache(services.GetRequiredService<IDistributedCache>()),
        new RoadRouteCacheOptions
        {
            Partition = settings["CachePartition"]!,
            TimeToLive = TimeSpan.FromDays(settings.GetValue<int>("CacheDays")),
            OnCacheError = ex => logger.LogWarning(ex, "Road-route cache unavailable; routing without it.")
        });
});
```

The settings come from configuration, so the routing data and the cache policy can change without a code change:

```json
{
  "ConnectionStrings": { "Redis": "localhost:6379" },
  "RoadRouting": {
    "OsrmUrl": "http://localhost:5000",
    "CachePartition": "osrm-driving-europe-261001",
    "CacheDays": 30
  }
}
```

Code that calculates movements takes the provider from dependency injection and sets it on each request:

```csharp
public sealed class MovementCalculator(ITradeRouterEngine engine, IRoadRouteProvider roadRoutes)
{
    public ValueTask<MovementResult> CalculateAsync(MovementPlan plan, CancellationToken cancellationToken) =>
        engine.CalculateMovementAsync(new MovementRequest
        {
            Legs = plan.Legs.ToList(),
            RoadRouteProvider = roadRoutes,
            RoadRoutingMode = RoadRoutingMode.PreferNetworkThenEstimate
        }, cancellationToken);
}
```

Register the engine with `builder.Services.AddSingleton<ITradeRouterEngine>(TradeRouterEngine.Default);`. The first movement through a pickup or delivery leg calls OSRM, and later movements through the same leg are answered from Redis until `CacheDays` have passed. When you load a new OSM extract into OSRM, change `CachePartition` so the old routes are no longer served.

To move to another store, replace only the `AddStackExchangeRedisCache` registration. For SQL Server, create the cache table once with `dotnet sql-cache create`, then:

```csharp
builder.Services.AddDistributedSqlServerCache(options =>
{
    options.ConnectionString = builder.Configuration.GetConnectionString("RouteCache");
    options.SchemaName = "dbo";
    options.TableName = "RoadRouteCache";
});
```

For PostgreSQL, with `Community.Microsoft.Extensions.Caching.PostgreSql`:

```csharp
using Community.Microsoft.Extensions.Caching.PostgreSql;

builder.Services.AddDistributedPostgreSqlCache(options =>
{
    options.ConnectionString = builder.Configuration.GetConnectionString("RouteCache");
    options.SchemaName = "public";
    options.TableName = "road_route_cache";
    options.CreateInfrastructure = true;
});
```

In tests, use the in-memory cache, so nothing outside the process is needed:

```csharp
var store = new DistributedRoadRouteCache(
    new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
```

`CachingRoadRouteProvider` caches whatever the wrapped provider returns. Concurrent requests for the same uncached leg each call the provider.

#### Fallback and errors

`PreferNetworkThenEstimate` falls back only when the provider is unavailable or an endpoint is outside its loaded coverage, and records the reason in `distance_warning`. `ToText()` prints the warning of each such leg on its own line after the summary line, for example `Leg 1 warning  = google-routes returned Unavailable: Google Routes returned HTTP 403 PERMISSION_DENIED: ...`, so a provider outage is not mistaken for an ordinary estimate. An ordinary estimate's caveat is left to the distance basis footnote. A provider-confirmed `NoRoute` is an error rather than silently inventing a distance. `RequireNetwork` also treats unavailable or out-of-coverage results as errors. `EstimateOnly` never calls the provider. Because provider calls are I/O, use `CalculateMovementAsync`; synchronous calculation is available for estimates.

### Rail routing

Rail legs in the United States, Canada and Mexico are routed on the embedded main line of the BTS [North American Rail Network](https://doi.org/10.21949/1528950), the federal network of every railroad line, with its owner and published track length. No service or container is needed. Each end snaps to the nearest point of the network, the gap is added as straight-line distance, and the leg reports `distance_basis: rail_network`, the track length, the line's shape and the owning railroads in `railroads`.

```csharp
var request = new MovementRequest
{
    Legs =
    [
        new MovementLeg(
            Location.FromCoordinate(new Coordinate(-118.2437, 34.0522), "Los Angeles"),
            Location.FromCoordinate(new Coordinate(-87.6298, 41.8781), "Chicago"),
            TransportMode.Rail,
            LegKind.Main)
    ]
};
var leg = TradeRouterEngine.Default.CalculateMovement(request).Legs[0];
// leg.Feature.Properties.DistanceBasis == "rail_network"; Railroads lists the owners, such as BNSF
```

A rail leg keeps great-circle distance, with the reason in `distance_warning`, when an end is more than `RailNetworkSnapKm` from the network (25 km by default, so every rail leg outside North America) or when no connected main line joins the two ends. When a listed end lies outside the United States, Canada and Mexico, the warning says so rather than measuring the gap to the nearest North American line. The warning also says the distance is a straight-line lower bound: ISO 14083 and the GLEC Framework call for the shortest feasible distance on rail, and the library has no sourced factor to convert great-circle distance to it, so supply the real distance with `RailRouteOverrides` where it is known. `ToText()` prints that reason as a `Leg <n> warning` line after the summary line. Set `RailRoutingMode` to `GreatCircleOnly` to skip the network. Duration is distance divided by the configured rail speed; the network carries no timetable, speed limits or train paths. Terminal, interchange and border allowances can be added on top; see [Rail allowances](#rail-allowances).

Where the network has no coverage, or an upstream rail planner or operator knows the actual route, import it with `RailRouteOverrides`, keyed by one-based leg sequence. An entry takes precedence over both the network and great-circle distance:

```csharp
request.RailRouteOverrides[1] = railPlannerResult; // a SuppliedRoute built from your upstream rail planner's response
```

The leg then reports `distance_basis: supplied`, the route's `Source` as `distance_source`, and the great-circle lower bound in `straight_line_length`. A supplied `DurationHours` is used as given and reported as `duration_basis: supplied`; without one, duration is the supplied distance divided by the rail speed. Supplied geometry is joined to the resolved endpoints and reported as `geometry_basis: supplied`. Like `RoadRouteOverrides`, this is for importing authoritative results, not for literal distances in application code.

Rail endpoints are checked against UN/LOCODE functions: a rail leg needs a rail terminal (function 2) or a multimodal facility (function 6) at each end. The UNECE list under-records rail, most of all in North America, where Los Angeles, Chicago, Houston, Vancouver and Toronto carry no rail function. The embedded [rail supplement](https://github.com/skuirrels/TradeRouter.Net/blob/main/src/TradeRouter/Data/unlocode-rail-supplement.json) adds the rail-terminal function to 98 such codes, each with a cited freight terminal, so `USLAX to USCHI Rail` routes on the rail network by code. 70 are in the United States, including Joliet, Elwood, Northlake, Charleston, Columbus, Salt Lake City, Phoenix and Pittsburgh, and 13 in Canada, including Brampton, Edmonton, Regina and Delta (Deltaport). For any other location you know is rail-served, declare it on the request:

```csharp
request.AdditionalLocationFunctions[code] = LocationFunctions.RailTerminal;
```

The declared functions are added to the recorded ones for waypoint and mode checks only; they do not change how the code resolves. Rejection messages name this option.

### Time

`duration_hours` on every route and leg is travelling time. Road legs use routed or estimated distance divided by the configured road speed by default, including routes whose distance and geometry came from OSRM. Set `RoadDurationMode` to `RouteDurationWhenAvailable` to prefer a provider or authoritative imported-route duration when one is present. Other non-sea legs use distance divided by their configured average speed.

| Mode | Default speed | Where to change it |
|---|---|---|
| Sea | 16 knots, about 30 km/h | `TradeRouterOptions.SpeedKnots` |
| Road | 60 km/h | `MovementRequest.SpeedsKmh[TransportMode.Road]`; set `RoadDurationMode.RouteDurationWhenAvailable` to prefer a provider/imported duration |
| Rail | 80 km/h | `MovementRequest.SpeedsKmh[TransportMode.Rail]` |
| Air | 800 km/h | `MovementRequest.SpeedsKmh[TransportMode.Air]` |

The sea default is a slow-steaming service speed rather than a design speed: Clarksons measured the container fleet averaging 13.7 knots in 2023 ([Splash247](https://splash247.com/containerships-moving-at-all-time-low-speeds/)), and Asia to Europe services run at 16 to 20 knots ([Wikipedia, slow steaming](https://en.wikipedia.org/wiki/Slow_steaming)). Earlier versions used 24 knots and under-estimated transit by about half.

For a movement, `transit_hours` is deliberately a **modelled minimum**, calculated as:

```text
travel time
+ a service allowance: a fraction of sea travel time, chosen by trade corridor
+ 24 hours of cargo handling at each end of every sea leg
+ 48 hours for each connection between consecutive sea legs
+ rail terminal, interchange and border allowances, zero unless the request sets them
```

The service allowance covers what a shortest-path line cannot show: the intermediate port calls a scheduled service makes on the way, restricted-water slowdowns, pilotage and berth approaches. One fraction cannot fit every trade, because an Asia–Europe loop calls at four to six ports before its first European discharge while a transpacific service sails almost direct. The library therefore reads the passages and end points of each sea leg and applies the fraction fitted for that corridor. Every leg reports the corridor it used as `operational_allowance_corridor` and the fraction as `operational_allowance_fraction`.

| Corridor | How it is recognised | Fraction of travel time added |
|---|---|---:|
| `asia-north-europe` | Malacca or Sunda, Suez and Gibraltar | 0.63 |
| `asia-mediterranean` | Malacca or Sunda and Suez, no Gibraltar | 1.33 |
| `gulf-europe` | Hormuz and Suez | 1.57 |
| `transpacific` | no passage, East Asia to the Americas | 0.12 |
| `panama` | Panama, with one end in the Americas | 0.24 |
| `transatlantic` | no passage, Europe or Africa to the Americas | 0.80 |
| `asia-north-europe-cape` | no Suez, East Asia to North Europe round the Cape or through Panama | 0.22 |
| `asia-mediterranean-cape` | no Suez, East Asia round the Cape and through Gibraltar | 0.37 |
| `gulf-europe-cape` | no Suez, Hormuz and the Cape to Europe | 0.46 |
| `default` | anything else | 0.20 |

The fitted fractions come from observed port-to-port sailings, berth departure to berth arrival, for legs departing in 2025 and 2026 in a proprietary dataset: eleven direct lanes and 8,600 sailings. Each fraction is the observed median divided by this library's travelling time at 16 knots, minus one. On those lanes the mean error fell from 11.5 days with the former flat 0.20 to 1.3 days. The three `-cape` corridors apply the same observations to this library's Cape route, for legs where Suez is closed; Panama is used only when a caller leaves it open, and takes the North Europe Cape fraction. Corridors without observations keep 0.20. The source and method are recorded in [DATA_PROVENANCE.md](https://github.com/skuirrels/TradeRouter.Net/blob/main/DATA_PROVENANCE.md). The connection allowance represents a normal transshipment hand-off; set it to zero for a through service.

The worked UK–Singapore–Melbourne movement is therefore 786.0 hours of physical travel + 376.7 hours of sea operations (0.63 on the Felixstowe–Singapore leg, 0.20 on the unfitted Singapore–Melbourne leg) + 96 hours of port handling + 48 hours for the Singapore connection = **54.4 days modelled minimum**, against the 43 to 63 days that carriers and forwarders publish for the lane below.

For the reverse Australia–UK direction, a fast indicative combination is Melbourne–Singapore at 13 days ([Maersk](https://www.maersk.com/news/articles/2026/07/06/melbourne-star-seasonal-inducement-of-southern-star-oceania-network)) plus Singapore–Felixstowe at 30 days ([Yang Ming](https://www.yangming.com/en/service/service_overview/route_map?service=FE3)): 43 days before connection waiting or road delivery. A freight-forwarder benchmark gives 42–52 days for Australia–UK and 50 days for Melbourne–Felixstowe FCL ([Shipa Freight](https://www.shipafreight.com/tradelane/australia-to-uk/)). Current complete services can be materially slower; CMA CGM's weekly NEWMO rotation places London Gateway to Melbourne at 62 days and Melbourne back to London at 63 days ([CMA CGM](https://www.cma-cgm.com/ebusiness/schedules/line-services/flyer/NEWMO?route=1)).

| `MovementRequest` timing option | Default | Meaning |
|---|---:|---|
| `SeaOperationalAllowance` | `null` | Fraction of sea travel time added for service operations. Null takes the corridor table above; a value applies that fraction to every sea leg, and legs then report `operational_allowance_corridor` as `override`. |
| `PortDwellHours` | `24` | Cargo-handling time at each end of each sea leg. |
| `TransshipmentConnectionHours` | `48` | Connection time before a sea leg that follows another sea leg. |

Set `SeaOperationalAllowance`, `PortDwellHours` and `TransshipmentConnectionHours` to zero for pure distance-divided-by-speed time. Even with the defaults, customs clearance, cargo cut-offs, booking availability, blank sailings, disruption and the wait for a particular departure are not modelled. Carrier-published schedules or recent AIS observations are required for a scheduled or actual transit estimate; Hapag-Lloyd explains the distinction between transit, dwell and connection effects in its [shipping timings guide](https://www.hapag-lloyd.com/en/online-business/digital-insights-dock/insights/2025/01/from-berth-to-delivery-important-timings-in-shipping-that-might-.html).

#### Rail allowances

By default a rail leg's `transit_hours` is its travelling time alone: distance divided by the rail speed, 80 km/h unless changed. Real rail moves take far longer. Shipments from Montreal (`CAMTR`) to Detroit (`USDET`) by CN took a median of 8.3 days from arrival at Montreal to arrival at Detroit, where the default models 11.3 hours. Most of the difference is time standing still, so four optional allowances add it:

| `MovementRequest` rail option | Default | Meaning |
|---|---:|---|
| `RailOriginTerminalHours` | `0` | Added to every rail leg for loading or ramp dwell before departure. |
| `RailDestinationTerminalHours` | `0` | Added to every rail leg for arrival, unloading or ramp dwell. |
| `RailInterchangeHours` | `0` | Added for each interchange between Class I railroads on the leg. |
| `RailBorderCrossingHours` | `0` | Added for each crossing of the US–Canada or US–Mexico border. |
| `RailInterchangeCounts` | empty | Interchange count for a leg, keyed by one-based sequence, used instead of the estimate. |

```csharp
var request = new MovementRequest
{
    Legs = MovementParser.Parse("Station CAMTR to Station USDET Rail"),
    RailOriginTerminalHours = 48.0,
    RailDestinationTerminalHours = 24.0,
    RailBorderCrossingHours = 12.0
};
var leg = TradeRouterEngine.Default.CalculateMovement(request).Legs[0];
// leg.TransitHours == leg.DurationHours + 72 + 12; leg.Feature.Properties.BorderCrossings == 1
```

Each rail leg reports `rail_terminal_hours`, `rail_interchanges`, `rail_interchange_hours`, `border_crossings` and `border_hours`, and the movement totals add `total_rail_terminal_hours`, `total_rail_interchange_hours` and `total_border_hours`. The counts are reported even when the hours are zero. Consecutive rail legs each receive both terminal allowances, as separate shipments would.

Interchanges are estimated from the routed track. The rail network names who owns the track, not who runs the train, and the shortest path switches between parallel lines and crosses short pieces of terminal and commuter track: Los Angeles to Chicago changes track owner five times between Class I railroads though BNSF or Union Pacific runs the whole way. `RailServiceAllowance.CountClassIInterchanges` therefore counts the Class I railroads (BNSF, CN, CPKC, CSXT, NS and UP) that own at least 1,000 km of the leg, less one. That gives none for Los Angeles to Chicago or Montreal to Detroit and one for Los Angeles to New York, but it misses hand-offs on shorter legs and counts one where a railroad runs a long way over another's line by trackage rights. Set `RailInterchangeCounts` when you know the railroads that carry a leg; it also applies to great-circle and supplied rail legs, which otherwise receive no interchange time.

Border crossings are counted from the UN/LOCODE country of each end: one between the United States and Canada or Mexico, two between Canada and Mexico. The route itself is not examined, so Detroit to Buffalo through southern Ontario counts none, and an end given only by coordinates counts none.

The defaults stay at zero because no published figure fits them directly. Railroads publish terminal dwell for cars passing through their yards and average train speed between terminals, not origin or destination ramp dwell, interchange or border time. The sources and how they relate to these options are in [DATA_PROVENANCE.md](https://github.com/skuirrels/TradeRouter.Net/blob/main/DATA_PROVENANCE.md#rail-time-allowances).

### Emissions

Every movement leg carries a well-to-wheel CO2e estimate, and the totals add them up. The figures are intensity-based: grams of CO2e per tonne of cargo per kilometre, from the GLEC Framework v3.3 defaults that ISO 14083 builds on. Pass `cargoTonnes` to get absolute kilograms as well.

```csharp
var movement = TradeRoutes.CalculateMovement(plan, cargoTonnes: 20.0);

foreach (var leg in movement.Legs)
    Console.WriteLine($"{leg.Leg.Mode}: {leg.Co2eGramsPerTonneKm} g/t-km, {leg.Co2eKgPerTonne:N1} kg/t, {leg.Co2eKg:N0} kg");

Console.WriteLine($"{movement.TotalCo2eKgPerTonne:N1} kg CO2e per tonne, {movement.TotalCo2eKg:N0} kg for {movement.CargoTonnes} t");
```

Each leg feature gains `co2e_g_per_tonne_km`, `co2e_kg_per_tonne` and, with a cargo weight or TEU count, `co2e_kg` and `co2e_basis`; with a TEU count, sea, road and rail legs also carry `co2e_g_per_teu_km`, the rate per container, and on those legs `co2e_kg` is that rate times the TEU count times the leg length in kilometres, divided by 1,000. The collection gains `total_co2e_kg_per_tonne`, `cargo_tonnes`, `cargo_teu` and `total_co2e_kg`.

Pass `cargoTeu` as well for containerised freight. Sea legs are then charged per container at 73.4 g CO2e per TEU-km, because a light box still occupies a whole slot; a 40-foot container counts as 2 TEU and a 40-foot high cube as 2.25. Road and rail legs are charged on the greater of the gross weight and the GLEC average of 10 t per TEU: a light container still needs a whole truck or wagon slot, and the per-tonne defaults assume an average load, so charging only the cargo inside a nearly empty box would understate the leg. A container heavier than the average is charged on its stated weight. A road or rail leg's `co2e_g_per_teu_km` is the per-tonne rate times the tonnes charged per TEU: with the default factors, 1,250 for one road container charged at 10 t, or 1,500 for one carrying 12 t. Air legs use the gross weight, and if only a TEU count is given every non-sea leg assumes 10 t per TEU. Weights are gross physical weight, not chargeable weight, as GLEC and ISO 14083 require.

| Mode | Default, g CO2e per tonne-km, well-to-wheel | GLEC source |
|---|---|---|
| Sea, per tonne | 7.34 | Table 18, industry-average dry container, 73.4 g per TEU-km at the GLEC average of 10 t per TEU |
| Sea, per container | 73.4 per TEU-km | Table 18, industry-average dry container, end-user intensity, used when a TEU count is given |
| Road | 125 | Europe and South America starting value for an HGV over 20 t gross vehicle weight, including GLEC's +5% distance adjustment |
| Rail, North America | 16.1 | Module 2 rail, North America: US average diesel from Class I railroad fuel reporting. Used when both ends of a rail leg lie within `RailNetworkSnapKm` of the embedded North American rail network |
| Rail, elsewhere | 30.7 | Table 4, European diesel traction, average/mixed load |
| Air freighter, under 1,500 km | 1,512 | Table 1 |
| Air freighter, 1,500 km and over | 638 | Table 1 |
| Air belly freight, under 1,500 km | 1,332 | Table 1, passenger aircraft |
| Air belly freight, 1,500 km and over | 930 | Table 1, passenger aircraft |
| Air, service unknown, under 1,500 km | 1,413 | Table 1, 55% belly freight and 45% freighter |
| Air, service unknown, 1,500 km and over | 799 | Table 1, as above |

Source: Smart Freight Centre, [GLEC Framework v3.3, October 2026](https://smartfreightcentre.org/news/13311209) (SFC-GUID-001 v3.3, ISBN 978-90-833629-0-8), Module 2: Table 1 for air, Table 4 and the North American rail text for rail, the Europe and South America road starting values and Table 18 for sea. Against v3.2, the sea container value rises from 71.7 to 73.4 g per TEU-km and the air values change; the road and rail values are the same. An air leg is charged for its `MovementLeg.AirService`, `Freighter`, `Belly` or `Unknown` (the default), on its great-circle distance: GLEC's air factors already include its +95 km distance adjustment, so none is added. The leg reports the service it was charged for in `air_service`. These are defaults for when carrier data is unavailable; the sea figure assumes an average dry container on an unknown trade lane, and reefer or trade-lane-specific values differ. The North American rail value is GLEC's US figure and also applies to Canadian and Mexican legs on the network, and the rail value elsewhere assumes diesel traction; GLEC's European average for unknown traction is 18.4 g. The road factor includes GLEC's +5% distance adjustment, so like the air factors it applies to the leg distance as it stands. Set `MovementRequest.Emissions` to `EmissionFactors.GlecV32Defaults` to keep figures comparable with a v3.2 baseline, or to your own `EmissionFactors` to override any of them; `RailNorthAmericaGramsPerTonneKm` and `RailGramsPerTonneKm` hold the two rail values.

## Known limitations and judgement calls

Everything here is deliberate and documented, but each is a simplification you should know about.

- **Port list versus UN/LOCODE tie-break.** When both lists know a code, the port list position is used only if the two names match or one is a prefix of the other after stripping accents and punctuation, and, where UN/LOCODE has a coordinate, the two positions lie within 50 km. Otherwise UN/LOCODE's position is used and no port record is attached. UN/LOCODE's position is also used for 33 codes it records as named airports, among them `CNNGB`, `CNSHA`, `CNTAO`, `CNTSN`, `USJFK` and `USLGA`, where the port list files the city or its port under the airport's IATA code 2.5 to 45 km away; each now resolves within 2 km of its airport. A movement that uses one of these codes only at the end of sea legs or as a port waypoint means the port: when the port-list record lies within 50 km of the maritime network it is used and carries the sea-port function, so `CNSHA to NLRTM Sea` starts at the port of Shanghai. Records further away are inland, such as Zhengzhou (`CNCGO`) and Tucson (`USTUS`), so a sea leg there is still rejected. A movement that also uses the code on an air leg keeps the airport, because every leg touching a code shares one position, so its sea leg is rejected unless `MovementRequest.AdditionalLocationFunctions` declares the sea-port function. `Locate`, which has no leg, returns the airport. The ports have their own codes, such as `CNNBO` for Ningbo and `CNTNG` for Tianjin Pt, and the port-code aliases let `TradeRoutes.Calculate` reach the port-list record from them. Port-to-port `TradeRoutes.Calculate` still looks codes up in the port list alone, so for a code the port list files under a namesake, such as `USPIT` (Pilottown, Louisiana), it routes from the namesake while `Locate` and movements use Pittsburgh. Check `Source` on the resolved location when it matters.
- **Supplemented coordinates.** 21,024 codes have coordinates from cited sources rather than UNECE: 20,850 that UNECE publishes without one (43 hand-reviewed, 17,749 through unambiguous GeoNames links, 414 sea ports, 1,143 airports, 17 corrected GeoNames links, 1,484 added-code fills) and 174 whose UNECE coordinate is wrong. Another 2,479 codes still have no verified coordinates, 1,550 of them sea ports; use caller coordinates or a resolver for those.
- **Sea-port function checks.** A port waypoint or sea leg is rejected when UN/LOCODE records no sea-port function, even if the port list holds the code, because that list also contains inland terminals such as Calgary. Fourteen codes UNECE under-records, such as Alumar (`BRALU`), Antwerp Churchill Terminal (`BEANT`), the Port of Palm Beach (`USPBC`) and harbour towns UNECE files only under their airport, such as Miquelon (`PMMQC`) and Narsaq (`GLJNS`), are confirmed as sea ports by [unlocode-seaport-supplement.json](https://github.com/skuirrels/TradeRouter.Net/blob/main/src/TradeRouter/Data/unlocode-seaport-supplement.json) with cited sources. Other affected ports need a `Waypoint.Place` or a new supplement entry.
- **Rail function checks.** A station waypoint or rail leg is rejected unless UN/LOCODE records a rail-terminal or multimodal function. UNECE under-records rail, especially for North American cities. The [rail supplement](https://github.com/skuirrels/TradeRouter.Net/blob/main/src/TradeRouter/Data/unlocode-rail-supplement.json) adds the function to 100 codes with cited freight terminals or, for Ningbo (`CNNBO`), the UNECE 2025-1 function list, several of which sit in a neighbouring municipality of the coded city, such as Vaughan for Toronto. Other rail-served places need `MovementRequest.AdditionalLocationFunctions` or a new supplement entry.
- **Sparse lane network.** Marnet does not follow most rivers or reach every coast. A route joins the network at the nearest lane point in a straight line, counted in the length when the real endpoints are added, as they always are for movement legs. Half of the port list's main terminal ports lie within 15 km of a lane point and nine in ten within about 80 km, but Manaus (`BRMAO`) is 1,084 km away and Moa (`CUMOA`) 73 km. When an end lies more than `TradeRouterOptions.NetworkAccessWarningKm` (50 km by default, the same distance the resolver uses to decide that a port-list record reaches the sea) from its lane point, the route's `distance_warning` names the end and the gap. The distance basis stays `maritime_network`, and `ToText()` does not print the warning. Set the option to `double.PositiveInfinity` to turn it off.
- **Port-code aliases.** 264 port-list codes are not UN/LOCODEs. 61 of them are mapped from an official code, where the names and positions within 25 km show the same port; the rest route only by their port-list code or by coordinates. 22 more aliases reach records that the port list files under a city's airport code, such as Ningbo under `CNNGB`. Nearest-port matching is not used, because it pairs different places such as Perth and Claremont.
- **Duplicate port codes.** The tagged upstream list contains 38 codes with multiple records. Code-only lookup never silently chooses one; provide a nearby coordinate or inspect the candidates.
- **UN/LOCODE edition.** The embedded import did not preserve its UNECE publication edition. Its hash and record counts are documented, but it is not claimed to be the latest release.
- **Single routes with several area matches** return the first feature from `CalculateRoute`; use `CalculateRoutes` to see them all.
- **Single routes with no path** return null geometry and zero length rather than throwing; movement legs throw.
- **Sea areas are drawn at 1:50m.** Natural Earth's polygons are cartographic, not legal or IHO limits, and are accurate to a few kilometres. They leave gaps: no Gulf of Suez or Sea of Marmara, and water between neighbouring areas that belongs to none. That water is not reported, so the listed areas need not cover a whole route.
- **Untagged lane links.** Three internal tags in the lane data, `segment`, `segment2` and `pacific_ocean`, stitch the antimeridian and are never reported or restrictable.
- **Road estimates and non-road geometry.** Without a supplied value or provider, road distance comes from the calibrated distance-decay circuity model, not a road-network route. It is an average planning relationship and cannot reproduce barriers or the exact route between a particular pair. When no road geometry is available, the GeoJSON still joins the resolved endpoints with a straight display line and reports `geometry_basis: great_circle`; this does not change the separately reported estimated or routed distance. Rail legs outside North America and air legs use great-circle distance.
- **Time and emissions are estimates.** Movement time is labelled modelled minimum and exposes every allowance, but it still has no carrier schedule, customs, cargo cut-off, booking availability or disruption data.
- **Rail routing is shortest track, not a carrier's route.** North American rail legs follow the shortest main-line track whoever owns it, so a route can switch railroads where a real train would stay with one carrier, and can use commuter-owned track near a city-centre end. The network has no timetable or speed limits, so duration is distance divided by the configured rail speed. Terminal, interchange and border allowances are opt-in and default to zero, so default rail transit times are far shorter than observed ones; the interchange count is a track-ownership estimate. Rail legs elsewhere use great-circle distance unless `RailRouteOverrides` supplies a route.
- **Containers on road and rail are charged per container.** With a TEU count, road and rail legs use at least the GLEC average of 10 t per TEU. This overstates a container of light cargo somewhat, because a truck's fuel does fall a little with its load, but it is far closer than charging only the cargo inside: 100 kg in a 20-foot box would otherwise carry 1% of the truck's emissions. Heavier containers use their stated weight.
- **Per-thread search buffers** hold about 350 KB for the lifetime of each thread that routes.

## Options reference

| `TradeRouterOptions` | Default | Description |
|---|---|---|
| `Units` | `Km` | `Km`, `Meters`, `Miles`, `Feet`, `Inches`, `Yards`, `NauticalMiles`, `Degrees`, `Radians`, `Centimeters`. |
| `SpeedKnots` | `16` | Vessel speed used for `duration_hours`. A typical slow-steaming service speed; the fleet averaged under 14 knots in 2023. |
| `AppendOriginDestination` | `false` | Prepend the exact origin and append the exact destination to the line. |
| `Restrictions` | `[]` | Passages whose edges are excluded from the search. |
| `AllowNorthwest` | `false` | Open the seasonal Arctic lanes tagged `Northwest`. `Restrictions` still wins when it lists `Northwest`. |
| `IncludePorts` | `false` | Route from and to the nearest ports instead of the raw points. |
| `PortParameters` | `null` | Terminal-only, country filters, area polygons. `Strict` is true by default: a filter that matches no port yields no port rather than silently widening. |
| `ReturnPassages` | `false` | Populate `traversed_passages`. |
| `ReturnSeaAreas` | `false` | Populate `traversed_sea_areas`. |
| `Algorithm` | `"dijkstra"` | `"dijkstra"` or `"astar"`. Both return an optimal cost; equal-cost route geometry can differ. |

## Performance

BenchmarkDotNet, Release, Apple M4 Pro, .NET 10, measured at 1.1.0. Results include port resolution, search, normalisation and GeoJSON object construction.

| Scenario | Mean | Allocated |
|---|---|---|
| Marseille to Cape Town, bidirectional Dijkstra | 86 µs | 7.7 KB |
| Marseille to Cape Town, A* | 67 µs | 7.7 KB |
| Shanghai to Rotterdam, bidirectional Dijkstra | 338 µs | 18.7 KB |
| Shanghai to Rotterdam, A* | 298 µs | 18.7 KB |
| Paris to Tokyo with port resolution | 441 µs | 17.0 KB |
| Nearest-port lookup | 31 ns | 0 B |

Cold start, including decompressing and indexing the embedded data, is about 75 ms and happens once per process.

At 2.1.0, `ReturnSeaAreas` raises Shanghai to Rotterdam with bidirectional Dijkstra from 330 µs and 28.1 KB to 775 µs and 43.0 KB. Routes that do not ask for sea areas are unchanged. The first request that asks for them loads the polygons, about 30 ms once per process.

Run the benchmarks yourself:

```bash
dotnet run -c Release --project benchmarks/TradeRouter.Benchmarks
```

## Repository layout

```
TradeRouter.Net.slnx
Directory.Build.props
src/Directory.Build.props   version and package metadata shared by both packages
LICENSE                     Apache-2.0
CLAUDE.md                   contributor rules for AI-assisted changes
AGENTS.md                   engineering principles for contributors
DATA_PROVENANCE.md          dataset sources, hashes, transformations and calibration
THIRD-PARTY-NOTICES.md      data licences and attribution
.github/workflows/ci.yml    build, test and pack on pushes to main and on pull requests
src/
  TradeRouter/              the library, packed as TradeRouter.Net
    Common/                 Coordinate, Haversine, DistanceUnit, antimeridian normaliser, point-in-polygon
    Data/                   marnet.json.gz, ports.json.gz, unlocode.json.gz, rail-narn.json.gz, sea-area selection and polygons, the UN/LOCODE coordinate, sea-port, rail and airport supplements, port-code aliases and their loader
    GeoJson/                Feature, FeatureCollection, LineString/MultiLineString and serializer
    Graph/                  MaritimeGraph, BidirectionalDijkstra, AStar, per-thread search buffers
    Locations/              UN/LOCODE entry, functions and lookup
    Movements/              multi-leg movements: plan, legs, parser, request, result, location resolution, road estimators, OSRM and Google Routes providers, emission factors, sea service allowance
    Passages/               passage identifiers
    Ports/                  Port, PortDatabase, PortParameters, AreaFeature, PortProps
    SeaAreas/               sea-area identifiers, catalogue and the index that finds them along a route
    Spatial/                spherical 3D KD-tree
    ITradeRouterEngine.cs   engine interface
    TradeRouterEngine.cs    ITradeRouterEngine implementation
    TradeRouterOptions.cs   request options
    TradeRoutes.cs          static facade
  TradeRouter.Caching/      road-route caching, packed as TradeRouter.Net.Caching
  TradeRouter.Sample/       console app exercising every entry point
tests/
  TradeRouter.Tests/        multi-target xunit suite: routing, passages, sea areas, ports, spatial, graph, movements and road-route caching
benchmarks/
  TradeRouter.Benchmarks/   BenchmarkDotNet routing benchmarks
docs/
  waypoints-and-choke-points.md   every waypoint type and all 14 passages with measured detours
  diagrams/                 editable HTML diagrams with SVG and selected PNG exports
  unlocode-unresolved.csv   UN/LOCODEs still without a verified coordinate, with the reason
scripts/
  check-no-hardcoded-sample-routes.sh   CI guard against hard-coded road routes in the sample
tools/                      Python generators for the embedded datasets
```

## Building, testing and trying it out

Building from source needs the .NET 11 SDK, which builds all three targets (`net8.0`, `net10.0` and `net11.0`); running the tests on each framework also needs the .NET 8 and .NET 10 runtimes.

```bash
dotnet build TradeRouter.Net.slnx -c Release -m:1 -nr:false
```

```bash
dotnet test tests/TradeRouter.Tests -c Release -m:1 -nr:false
```

```bash
dotnet run --project src/TradeRouter.Sample
```

To prepare or reuse the default local OSRM container and run the same sample:

```bash
./src/TradeRouter.Sample/run-with-osrm.sh
```

The sample contains eighteen numbered examples covering coordinates, port codes, restrictions, terminal resolution, area weighting, A*, blocked routes, GeoJSON output, the Shanghai to London walkthrough and multi-leg movements. Examples 13 and 14 compare the built-in road estimate with OSRM for the same Gatwick-to-Heathrow leg. Example 15 demonstrates OSRM-backed road legs in South Africa and the United Kingdom around a Johannesburg-to-Heathrow air leg. Examples 14 and 15 run when `TRADEROUTER_OSRM_URL` is set as shown in [Road routing](#road-routing); otherwise they report that they were skipped. Examples 16 and 17 repeat them with the Google Routes API when `TRADEROUTER_GOOGLE_MAPS_API_KEY` is set. Example 18 runs the OSRM provider through `CachingRoadRouteProvider` and shows a repeated road leg served from the cache. Add `--geojson` to print a full feature.

To produce the NuGet packages locally:

```bash
dotnet pack src/TradeRouter/TradeRouter.csproj -c Release -m:1 -nr:false -o ./artifacts
```

```bash
dotnet pack src/TradeRouter.Caching/TradeRouter.Caching.csproj -c Release -m:1 -nr:false -o ./artifacts
```

## Data

- **Marnet and antimeridian segments**, transformed from searoute-py 1.6.0, with the Kiel Canal and its approaches added from Eurostat SeaRoute: 9,748 nodes and 32,034 directed edges with distance and passage tags.
- **World ports**, transformed from searoute-py 1.6.0: 3,962 records with code, name, country, terminal flag and permitted destination countries.
- **UN/LOCODE**, the UNECE code list for trade and transport locations: 116,022 codes with name and function flags, of which 92,693 carry coordinates to one minute of arc. The original import, of unrecorded edition, is extended add-only with the codes it lacked from UNECE 2025-1. Used to resolve movement legs that name airports, terminals and inland places. Loaded only when a movement needs it.
- **UN/LOCODE coordinate supplement**: one JSON file of 19,496 rows, each recording its source. 19,330 fill codes UNECE publishes without a coordinate: seven hand-reviewed entries (Gatwick, Shanghai Railway Station, Shanghai Hongqiao, Melrose, Guildford, and the ports of Tanger Med and Montreal) and 17,753 positions from the 16 September 2026 GeoNames snapshot, each with an explicit `unlc` code, matching country and name or recorded alternate name, and one unambiguous coordinate. Lightwater (`GBLGE`) is included. 414 more place sea ports from the NGA World Port Index (public domain), Wikidata (CC0) and GeoNames, each confirmed by a code link, a second source, its subdivision or its distance from the coast. 1,143 more place airports from OurAirports (public domain), each the only open airport in the code's country carrying its IATA code, with a distinctive word of its UN/LOCODE name. 147 replace UNECE coordinates that fall far outside their country: 145 from GeoNames, the Akpo offshore field (`NGAKP`) from Wikipedia, and Amurang (`IDTZD`) with its longitude sign corrected. 31 more correct codes whose UNECE or GeoNames position lies over 50 km from a port-list entry that independent evidence supports: 21 from the World Port Index and ten from GeoNames. [DATA_PROVENANCE.md](https://github.com/skuirrels/TradeRouter.Net/blob/main/DATA_PROVENANCE.md) documents the selection.
- **North American rail network**, the main line of the BTS NTAD North American Rail Network Lines: 87,789 nodes and 91,000 track edges covering 272,068 km in the United States, Canada and Mexico, each edge with its published track length and owning railroad. Used to route rail legs. Loaded only when a movement has a rail leg.
- **Sea areas**, from Natural Earth 1:50m marine polygons, public domain: a JSON selection of 43 seas, gulfs, straits and oceans and their polygons, 21,399 vertices. Used to report `traversed_sea_areas`. Loaded only when a route asks for sea areas.
- **Port-code aliases**: a reviewed JSON file mapping 83 official UN/LOCODE sea-port codes to the port-list record held under another code. Used only when the port list lacks the requested code.
- **UN/LOCODE sea-port supplement**: a hand-maintained JSON file of codes that UNECE publishes without the sea-port function but that cited sources document as sea ports. Currently 14 entries, each naming its source. It only adds the sea-port function and never removes one.
- **UN/LOCODE rail supplement**: a hand-maintained JSON file of 100 codes that the embedded list carries without a rail or multimodal function but where a cited source documents a freight rail terminal: 72 in the United States, 13 in Canada, 13 in Mexico, Łódź in Poland and Ningbo in China, which UNECE 2025-1 lists as a rail terminal. It only adds the rail-terminal function and never removes one.
- **UN/LOCODE airport supplement**: a hand-maintained JSON file of codes that the embedded list carries without the airport function but that a cited source lists as airports. Currently four entries: Ningbo (`CNNBO`), Helsinki (`FIHEL`) and Kaohsiung (`TWKHH`) from UNECE 2025-1, and Milan (`ITMIL`), whose IATA code covers all Milan airports. It only adds the airport function and never removes one.

The datasets are embedded, with compressed JSON for the large resources, and loaded lazily on first use. Exact input and output hashes, transformations and the known UN/LOCODE edition gap are in [DATA_PROVENANCE.md](https://github.com/skuirrels/TradeRouter.Net/blob/main/DATA_PROVENANCE.md); licensing and attribution are in [THIRD-PARTY-NOTICES.md](https://github.com/skuirrels/TradeRouter.Net/blob/main/THIRD-PARTY-NOTICES.md).

## Licence

TradeRouter.Net code is licensed under the [Apache License, Version 2.0](https://github.com/skuirrels/TradeRouter.Net/blob/main/LICENSE). Embedded data retains its own terms; see [third-party notices](https://github.com/skuirrels/TradeRouter.Net/blob/main/THIRD-PARTY-NOTICES.md).
