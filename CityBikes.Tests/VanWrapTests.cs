using System;
using System.Linq;
using System.Numerics;
using Bikeshareprototype;
using Face = Bikeshareprototype.VanWrapLayout.Face;

internal static class VanWrapTests
{
    // Synthetic rectangular panels in local metres. No stock geometry or
    // native textures are required to check clipping or reading direction.
    private static void CheckTruck(Action<bool,string> check)
    {
        var layout = new TruckWrapLayout();
        check(TruckWrapLayout.Fits(new(-1.274f,0,-6.2034f),new(1.274f,2.6004f,6.2034f)) &&
              !TruckWrapLayout.Fits(Vector3.Zero, Vector3.One), "Unknown containers use the original logo panels");
        var directions = new[] { -Vector3.UnitX, -Vector3.UnitX, Vector3.UnitX, Vector3.UnitX,
            Vector3.UnitY, Vector3.UnitY, -Vector3.UnitZ };
        check(layout.Indices.Count == 42 && layout.Positions.Count == 28 && layout.TexCoords.Count == 28,
            "Four sides, two roofs and a rear print");
        for (int i = 0; i < directions.Length; ++i)
        {
            var corners = layout.Positions.Skip(4*i).Take(4).ToArray();
            check(corners.All(v => v.Z > 0.15f) || corners.All(v => v.Z < -0.15f), "Keep the centre gap clear");
            check(Vector3.Dot(Vector3.Cross(corners[1]-corners[0], corners[3]-corners[0]), directions[i]) > 0,
                "Truck print faces outward");
        }
        check(layout.TexCoords[1].X == layout.TexCoords[4].X && layout.TexCoords[9].X == layout.TexCoords[12].X,
            "The path continues across the split on both sides");
        check(layout.Positions[17].Z > layout.Positions[16].Z && layout.Positions[19].X > layout.Positions[16].X,
            "Front roof reads upright with the cab on the right");
        var rows = TruckWrapLayout.LetterRows().ToArray();
        check(rows[0].destination % TruckWrapLayout.Size + rows[0].count == 24 + 353 - 24 &&
              rows[200].destination % TruckWrapLayout.Size == 24 + 1127 + 24,
            "Keep both truck captions 24 pixels from the sun");
        check(rows.Length == 600 && rows.All(r => r.source >= 0 &&
            r.source % VanWrapLayout.TypeWidth + r.count <= VanWrapLayout.TypeWidth &&
            r.source + r.count <= VanWrapLayout.TypeWidth * VanWrapLayout.TypeHeight &&
            r.destination >= 0 && r.destination + r.count <= TruckWrapLayout.Size * TruckWrapLayout.Size),
            "Side and rear lettering stay within the truck print and language sheet");
    }

    private static void Quad(VanWrapLayout fit, Vector3 p, Vector3 u, Vector3 v)
    {
        fit.AddTriangle(p, p + u, p + u + v);
        fit.AddTriangle(p, p + u + v, p + v);
    }

    private static Vector2 Map(Face face, float x, float y, float z) =>
        VanWrapLayout.Map(face, new Vector3(x, y, z), true);

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    private static bool Printed(VanWrapLayout fit, Vector2 p)
    {
        var indices = fit.Indices;
        var uv = fit.TexCoords;
        for (int i = 0; i < indices.Count; i += 3)
        {
            var a = uv[indices[i]];
            var b = uv[indices[i + 1]];
            var c = uv[indices[i + 2]];
            float x = Cross(b - a, p - a), y = Cross(c - b, p - b), z = Cross(a - c, p - c);
            if ((x >= 0 && y >= 0 && z >= 0) || (x <= 0 && y <= 0 && z <= 0)) return true;
        }
        return false;
    }

    internal static void Run(Action<bool, string> check)
    {
        var type = VanWrapLayout.LetterRows().ToArray();
        check(type.Length == 543 && type.All(r => r.destination % VanWrapLayout.AtlasSize < 728),
            "The roof icon and plain hood receive no localized text");
        const int sourceWidth = VanWrapLayout.TypeWidth, atlas = VanWrapLayout.AtlasSize;
        check(type.All(r => r.source >= 0 && r.source % sourceWidth + r.count <= sourceWidth &&
              r.source + r.count <= sourceWidth * VanWrapLayout.TypeHeight && r.destination >= 0 &&
              r.destination % atlas + r.count <= atlas && r.destination + r.count <= atlas * atlas),
            "All lettering stays inside the mask and wrap");
        check(type[0] == (199 * sourceWidth, (2047 - 83) * atlas + 648, 490) &&
              type[199] == (0, (2047 - 282) * atlas + 648, 490) &&
              type[200] == (199 * sourceWidth + 490, (2047 - 752) * atlas + 590, 448) &&
              type[399] == (490, (2047 - 951) * atlas + 590, 448),
            "Anchor the driver name to the window and the passenger name to the skyline");
        check(type[400] == (399 * sourceWidth + 336, (2047 - 1700) * atlas + 59, 260) &&
              type[^1] == (257 * sourceWidth + 336, (2047 - 1842) * atlas + 59, 260),
            "The wordmark stays below the left window and clear of the handles");
        var fit = new VanWrapLayout(true);
        Quad(fit, new(1.21f, 0.4f, 1.2f), -Vector3.UnitZ, Vector3.UnitY);
        Quad(fit, new(1.35f, 1.5f, 1.3f), -Vector3.UnitZ, Vector3.UnitY);
        Quad(fit, new(1.226f, 1.5f, -1), Vector3.UnitZ, Vector3.UnitY);
        check(fit.Indices.Count == 0, "Tires, mirrors and inward faces receive no vinyl");

        Quad(fit, new(-1.226f, 0.4f, -3.55f), 5.7f * Vector3.UnitZ, 2.28f * Vector3.UnitY);
        Quad(fit, new(1.226f, 0.4f, 2.15f), -5.7f * Vector3.UnitZ, 2.28f * Vector3.UnitY);
        foreach (var face in new[] { Face.Driver, Face.Passenger })
        {
            bool Side(float z, float y) => Printed(fit, Map(face, 0, y, z));
            check(Side(-0.9f, 1.9f) && Side(-2.29f, 2.49f), "Side print reaches the metal above the cargo glass");
            check(!Side(-2.29f, 2.1f) && !Side(1.1f, 1.7f) && !Side(1.74f, 1.81f), "All side windows stay clear");
            check(!Side(1.36f, 1.27f) && !Side(2.06f, 1.1f) && !Side(1.37f, 2.6f) &&
                  !Side(-3.41f, 2.6f), "Door handle and side marker lights stay clear");
        }
        Quad(fit, new(-1.225f, 0.4f, -3.55f), 2.34f * Vector3.UnitY, 2.45f * Vector3.UnitX);
        bool Rear(float x, float y) => Printed(fit, Map(Face.Rear, x, y, 0));
        check(Rear(0.91f, 2.17f) && Rear(0.57f, 2.51f) && Rear(1.17f, 2.12f), "Navy paint continues beside and above the rear window and onto the frame");
        check(!Rear(0.46f, 2) && !Rear(-0.46f, 2) && !Rear(0, 1) && !Rear(-0.11f, 1.54f) &&
              !Rear(0.98f, 2.68f) && !Rear(0.8f, 0.47f) && !Rear(-0.98f, 0.47f) && !Rear(0.12f, 0.48f),
            "Rear glass, seam, handles, lights and plate stay uncovered");
        check(Rear(0.52f, 0.51f), "The painted sill between the plate and taillights is wrapped");
        Quad(fit, new(-1.14f, 2.73f, -3.49f), 4.94f * Vector3.UnitZ, 2.28f * Vector3.UnitX);
        check(!fit.Complete, "Incomplete bodies use the original logos");
        Quad(fit, new(-1.02f, 1.43f, 2.13f), 0.64f * Vector3.UnitZ, 2.04f * Vector3.UnitX);
        check(fit.Complete, "All five fitted panels form a complete wrap");
        check(fit.Positions.Count == fit.TexCoords.Count && fit.Indices.Count % 3 == 0 &&
              fit.Indices.All(i => i >= 0 && i < fit.Positions.Count) &&
              fit.TexCoords.All(p => p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1), "Print triangles have valid atlas coordinates");
        check(Map(Face.Driver, 0, 1, 1).X < Map(Face.Driver, 0, 1, -1).X &&
              Map(Face.Passenger, 0, 1, -1).X < Map(Face.Passenger, 0, 1, 1).X &&
              Map(Face.Rear, -1, 1, 0).X < Map(Face.Rear, 1, 1, 0).X, "Neither side nor rear lettering is mirrored");
        check(Map(Face.Roof, 0, 2.73f, 1).X > Map(Face.Roof, 0, 2.73f, -1).X &&
              Map(Face.Roof, 1, 2.73f, 0).Y < Map(Face.Roof, -1, 2.73f, 0).Y,
            "Roof bicycle is upright when the cab faces right");
        CheckTruck(check);
        var plain = new VanWrapLayout(false);
        Quad(plain, new(-1.14f, 2.73f, -3.49f), 4.94f * Vector3.UnitZ, 2.28f * Vector3.UnitX);
        check(plain.Indices.Count == 6 && plain.TexCoords.All(p => p.X > 0.82f && p.Y > 0.55f && p.Y < 0.71f),
            "Plain roof stays in the unlettered navy area");
        var fender = new VanWrapLayout(true);
        Quad(fender, new(-1.225f, 0.7f, 2.14f), new(0.104f, 0, 0.39f), 0.58f * Vector3.UnitY);
        check(Printed(fender, Map(Face.Driver, 0, 0.83f, 2.4f)) &&
              !Printed(fender, Map(Face.Driver, 0, 0.93f, 2.21f)), "Stripe continues around the fender marker");
        var hood = new VanWrapLayout(true);
        Quad(hood, new(-1.12f, 1.04f, 2.75f), 2.24f * Vector3.UnitX, 0.45f * Vector3.UnitY);
        bool Front(float x, float y) => Printed(hood, Map(Face.Hood, x, y, 2.75f));
        check(Front(0, 1.42f) && Front(0.77f, 1.16f) && !Front(0, 1.22f) && !Front(-0.9f, 1.07f) &&
              !Front(1.07f, 1.48f), "Hood print clears the grille, headlights and windshield corners");
        Quad(fit, new(-1.14f, 2.73f, -3.49f), 4.94f * Vector3.UnitZ, 2.28f * Vector3.UnitX);
        check(!fit.Complete, "Duplicate panels cannot pass the area check");
    }
}
