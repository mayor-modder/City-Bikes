using System;
using Bikeshareprototype;

internal static class StationSignPlacementTests
{
    private static SignWalkingArea Walk(params (float X, float Z)[] points)
    {
        var area = new SignWalkingArea();
        area.Points.AddRange(points);
        return area;
    }

    public static void Run(Action<bool, string> check)
    {
        const float front = StationSignPlacement.DefaultFrontOffset;
        const float width = 0.602f, depth = 0.354f;
        var clear = Array.Empty<SignObstacle>();
        var noPaths = Array.Empty<SignWalkingArea>();
        var count = 0;
        foreach (var station in CityBikesStationCatalog.Stations)
        {
            var anchor = StationSignPlacement.Layout(station.PrefabName);
            check(anchor.HasValue, "Every station has its own sign location");
            var pose = anchor.GetValueOrDefault();
            if (station.SourceName.StartsWith("BicycleStorage", StringComparison.Ordinal))
            {
                var halfHeight = pose.PosterHeight / 2 + StationSignPlacement.Border;
                var bottom = station.SourceName == "BicycleStorage01" ? 0.75f : 1.2f;
                check(pose.WallMounted && pose.WallCenter - halfHeight > bottom && pose.WallCenter + halfHeight < 2.3f,
                    "Wall posters clear parked bikes and fit below the eaves");
                check(pose.X > 1.3f && pose.X < 3f && pose.Z < -1.8f, "Wall posters sit to the left of the door");
                check(!StationSignPlacement.TryStand(pose, 0, front, 4, 8, width, depth, clear, noPaths, out _),
                    "The shed poster never creates feet in the walking area");
                continue;
            }
            count++;
            check(!pose.WallMounted, "Hubs keep their freestanding signs");
        }
        check(count == 3 && !StationSignPlacement.Layout("UnrelatedStation").HasValue,
            "Only the three supported hubs use stands");

        var hub = StationSignPlacement.Layout("BikesharePrototype_BicycleParkingHall01")!.Value;
        var hedges = new[] { new SignObstacle(-18.2f, -2.1f, 6.5f, -0.6f),
            new SignObstacle(9.8f, -2.1f, 20.3f, -0.6f), new SignObstacle(10.3f, -2.45f, 10.9f, -1.9f) };
        var door = new[] { Walk((7.35f, 0), (9.05f, 0), (9.05f, -10), (7.35f, -10)) };
        check(StationSignPlacement.TryStand(hub, 0, front, 20, 16, width, depth, hedges, door, out var located)
            && located.Yaw < 0, "The angled stand clears the hedge ends, lamp and entrance");
        check(StationSignPlacement.TryStand(hub, -2, front, 20, 16, width, depth, hedges, door, out located)
            && located.X == hub.X, "A custom offset into the doorway falls back to the measured position");
        check(StationSignPlacement.TryStand(hub, 0.5f, front, 20, 16, width, depth, hedges, door, out located)
            && located.X == hub.X + 0.5f, "A safe custom adjustment still works");
        var blocked = new[] { new SignObstacle(9, -5, 12, -2) };
        check(!StationSignPlacement.TryStand(hub, 0, front, 20, 16, width, depth, blocked, door, out _),
            "A blocked sign cannot slide across the entrance to a gap");
        var large = StationSignPlacement.Layout("BikesharePrototype_BicycleParkingHall02")!.Value;
        check(StationSignPlacement.TryStand(large, 0, front, 20, 40, width, depth,
            new[] { new SignObstacle(-4.4f, -4.5f, 16.7f, -3), new SignObstacle(-3.4f, -1, -1.6f, -0.6f) },
            new[] { Walk((17, 0), (20, 0), (20, -5), (17, -5)) }, out _),
            "The lawn stand clears the large hub's hedge, native sign and side path");
        var underground = StationSignPlacement.Layout("BikesharePrototype_UndergroundStation")!.Value;
        var approach = Walk((-8, 0), (8, 0), (8, -2.02f), (0, -2.02f), (0, -9),
            (-2.3f, -9), (-2.3f, -2.02f), (-8, -2.02f));
        check(StationSignPlacement.TryStand(underground, 0, front, 8, 24, width, depth,
            new[] { new SignObstacle(2.45f, -3.1f, 3.1f, -2.4f) }, new[] { approach }, out _),
            "The recessed stand clears the underground entrance and bin");
        check(!StationSignPlacement.TryStand(new StationSignPose(7, -1.55f, -20), 0, front,
            8, 24, width, depth, clear, new[] { approach }, out _), "The rack-side pavement belongs to pedestrians");
        check(!StationSignPlacement.TryStand(new StationSignPose(3.2f, -0.6f, -45), 0, front,
            4, 8, width, depth, clear, noPaths, out _), "The rotated feet cannot overhang the sidewalk");
        check(!StationSignPlacement.TryStand(hub, float.NaN, front, 20, 16, width, depth, clear, noPaths, out _),
            "Non-finite adjustments cannot produce a placement");
        check(!StationSignPlacement.TryStand(hub, 0, front, 20, 16, width, depth,
            new[] { new SignObstacle(float.NaN, 1, 2, 3) }, noPaths, out _), "Unknown obstacle bounds are unsafe");
        check(approach.Overlaps(4, -1, 0.2f, 0.2f), "Inside a polygon without touching an edge is still occupied");
        check(approach.Overlaps(2, -2.5f, 1, 0.5f), "The feet can clip a walkway even when the centre is clear");
        check(!approach.Overlaps(1, -4, 0.5f, 0.5f), "Respect the recess in a concave walkway");
        check(!Walk((0, 0), (4, 0), (0, 4)).Overlaps(3, 3, 0.1f, 0.1f), "Keep clear space beside diagonal paths");
        check(Walk((0, 0), (0, 4), (4, 0)).Overlaps(2, 2, 0.1f, 0.1f), "Check reversed polygon winding");
        check(Walk((0, 0), (0, 1)).Overlaps(3, 4, 0.1f, 0.1f), "An incomplete area waits for the next refresh");
    }
}
