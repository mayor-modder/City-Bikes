using System;
using System.Collections.Generic;

namespace Bikeshareprototype;

internal readonly struct StationSignPose
{
    // Metres from the centre of the street edge in the building's local frame.
    // Negative Z goes into the lot. Wall signs use the centre of the poster.
    internal readonly float X, Z, Yaw, WallCenter, PosterHeight;
    internal bool WallMounted => PosterHeight > 0;

    internal StationSignPose(float x, float z, float yaw = 0, float wallCenter = 0, float posterHeight = 0)
    {
        X = x;
        Z = z;
        Yaw = yaw;
        WallCenter = wallCenter;
        PosterHeight = posterHeight;
    }
}

internal readonly struct SignObstacle
{
    internal readonly float MinX, MinZ, MaxX, MaxZ;

    internal SignObstacle(float minX, float minZ, float maxX, float maxZ)
    {
        MinX = minX;
        MinZ = minZ;
        MaxX = maxX;
        MaxZ = maxZ;
    }
}

internal sealed class SignWalkingArea
{
    internal readonly List<(float X, float Z)> Points = new();

    internal bool Overlaps(float x, float z, float extentX, float extentZ)
    {
        if (Points.Count < 3) return true;
        // Compare the whole padded footprint to every edge. A concave area
        // can surround a stand without touching it, so also test its centre.
        var inside = false;
        var a = Points[Points.Count - 1];
        foreach (var b in Points)
        {
            if (!StationSignPlacement.Finite(b.X) || !StationSignPlacement.Finite(b.Z)) return true;
            var dx = (b.X - a.X) * 0.5f;
            var dz = (b.Z - a.Z) * 0.5f;
            var mx = a.X - x + dx;
            var mz = a.Z - z + dz;
            // Separating axes of a rectangle and a segment are X, Z and the
            // normal to the segment. Boundary contact counts as overlap.
            if (Math.Abs(mx) <= extentX + Math.Abs(dx) && Math.Abs(mz) <= extentZ + Math.Abs(dz) &&
                Math.Abs(mx * dz - mz * dx) <= extentX * Math.Abs(dz) + extentZ * Math.Abs(dx))
                return true;
            if ((a.Z > z) != (b.Z > z) && x < a.X + (b.X - a.X) * (z - a.Z) / (b.Z - a.Z))
                inside = !inside;
            a = b;
        }
        return inside;
    }
}

internal static class StationSignPlacement
{
    // Keep existing branding-control.json files centred on the new anchors.
    internal const float DefaultFrontOffset = -0.35f;
    internal const float Border = 0.02f;
    private const float Clearance = 0.15f;

    internal static StationSignPose? Layout(string prefab) => prefab switch
    {
        // Mount on the timber wall left of the door. Keep the ramp and the
        // full walkable forecourts of the two larger sheds clear for riders.
        // The small shed has no rack below the poster, so the artwork can extend lower.
        "BikesharePrototype_BicycleStorage01" => new StationSignPose(1.64f, -1.89f, wallCenter: 1.52f, posterHeight: 1.42f),
        "BikesharePrototype_BicycleStorage02" => new StationSignPose(2.48f, -5.39f, wallCenter: 1.75f, posterHeight: 1.05f),
        "BikesharePrototype_BicycleStorage03" => new StationSignPose(2.46f, -5.53f, wallCenter: 1.75f, posterHeight: 1.05f),
        // Inside the hedge opening, on the lawn beside the parking sign, and
        // beside the underground hub entrance in the recess by the glass.
        "BikesharePrototype_BicycleParkingHall01" => new StationSignPose(10.1f, -3.5f, -35f),
        "BikesharePrototype_BicycleParkingHall02" => new StationSignPose(-0.65f, -0.95f),
        "BikesharePrototype_UndergroundStation" => new StationSignPose(1.55f, -2.66f),
        _ => null
    };

    internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    internal static bool TryStand(StationSignPose layout, float sideOffset, float frontOffset,
        float lotHalfWidth, float lotDepth, float halfWidth, float halfDepth,
        IReadOnlyList<SignObstacle> obstacles, IReadOnlyList<SignWalkingArea> walkingAreas,
        out StationSignPose result)
    {
        result = layout;
        if (layout.WallMounted || !Finite(layout.X) || !Finite(layout.Z) || !Finite(layout.Yaw) ||
            !Finite(sideOffset) || !Finite(frontOffset) || !Finite(lotHalfWidth) || !Finite(lotDepth) ||
            !Finite(halfWidth) || !Finite(halfDepth) || halfWidth <= 0 || halfDepth <= 0) return false;

        // Include the full base of an angled stand, not just its printed face.
        var angle = layout.Yaw * Math.PI / 180;
        var cos = (float)Math.Abs(Math.Cos(angle));
        var sin = (float)Math.Abs(Math.Sin(angle));
        var xExtent = halfWidth * cos + halfDepth * sin + Clearance;
        var zExtent = halfDepth * cos + halfWidth * sin + Clearance;

        bool Clear(StationSignPose pose)
        {
            if (Math.Abs(pose.X) + xExtent > lotHalfWidth || pose.Z + zExtent > 0 ||
                pose.Z - zExtent < -lotDepth) return false;
            for (var i = 0; i < obstacles.Count; i++)
            {
                var box = obstacles[i];
                if (!Finite(box.MinX) || !Finite(box.MaxX) || !Finite(box.MinZ) || !Finite(box.MaxZ) ||
                    box.MinX > box.MaxX || box.MinZ > box.MaxZ) return false;
                if (pose.X + xExtent >= box.MinX && pose.X - xExtent <= box.MaxX &&
                    pose.Z + zExtent >= box.MinZ && pose.Z - zExtent <= box.MaxZ) return false;
            }
            for (var i = 0; i < walkingAreas.Count; i++)
                if (walkingAreas[i].Overlaps(pose.X, pose.Z, xExtent, zExtent)) return false;
            return true;
        }

        // A gap in a hedge can be the entrance itself. Never slide along the
        // frontage looking for an arbitrary gap when an anchor is blocked.
        if (sideOffset != 0 || frontOffset != DefaultFrontOffset)
        {
            var custom = new StationSignPose(layout.X + sideOffset,
                layout.Z + (frontOffset - DefaultFrontOffset), layout.Yaw);
            if (Clear(custom)) { result = custom; return true; }
        }
        return Clear(layout);
    }
}
