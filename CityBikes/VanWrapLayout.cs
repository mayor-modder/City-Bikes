using System;
using System.Collections.Generic;
using System.Numerics;

namespace Bikeshareprototype;

// The NA step van uses a few very large faces. Most windows, lamps and handles
// are part of the paint maps, so the printable surface needs real openings.
internal sealed class VanWrapLayout
{
    internal enum Face { Driver, Passenger, Rear, Roof, Hood }

    internal const int AtlasSize = 2048;
    internal const int TypeWidth = 526, TypeHeight = 200;
    internal const int SideWidth = 336, SideHeight = 200;

    // Each language supplies just one small sheet of white type. Both side
    // panels read in the same direction and share the first rectangle.
    private static readonly (int x, int y, int w, int h, int left, int top)[] Lettering =
    {
        (0, 0, SideWidth, SideHeight, 615, 91),
        (0, 0, SideWidth, SideHeight, 565, 760),
        // Original 0.70 m logo at (-0.57, 1.25) on the left door, at 272 px/m.
        (SideWidth, 0, 190, 134, 106, 1709)
    };

    // The artboards have a top-left origin, Unity pixel arrays start at the bottom.
    internal static IEnumerable<(int source, int destination, int count)> LetterRows()
    {
        foreach (var p in Lettering)
        {
            for (int y = 0; y < p.h; y++)
                yield return ((TypeHeight - 1 - p.y - y) * TypeWidth + p.x,
                    (AtlasSize - 1 - p.top - y) * AtlasSize + p.left, p.w);
        }
    }
    internal readonly List<Vector3> Positions = new();
    internal readonly List<Vector2> TexCoords = new();
    internal readonly List<int> Indices = new();
    private readonly float[] _area = new float[5];
    private readonly bool _roofIcon;
    private const float Lift = 0.004f;

    internal VanWrapLayout(bool roofIcon) => _roofIcon = roofIcon;

    // Areas in square metres after cutting. Reject incomplete or different
    // bodies rather than sticking a partial print on a future replacement.
    internal bool Complete => Fits(Face.Driver, 10, 12) && Fits(Face.Passenger, 10, 12)
        && Fits(Face.Rear, 4.25f, 5.35f) && Fits(Face.Roof, 11, 14) && Fits(Face.Hood, 1, 2.4f);

    private bool Fits(Face face, float min, float max) => _area[(int)face] >= min && _area[(int)face] <= max;

    // Coordinates in local metres, front = +Z. Match the actual outer metal
    // rather than a particular triangle order. The wheel faces reach X=1.210.
    private static Face? Classify(Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 lo = Vector3.Min(a, Vector3.Min(b, c)), hi = Vector3.Max(a, Vector3.Max(b, c));
        if (lo.X < -1.23f || hi.X > 1.23f || lo.Y < 0.23f || hi.Y > 2.76f || lo.Z < -3.56f || hi.Z > 2.82f)
            return null;
        var n = Vector3.Cross(b - a, c - a);
        float length = n.Length();
        if (!(length > 0.000001f)) return null;
        n /= length;
        if (hi.Y <= 2.69f && hi.Z < 2.16f)
        {
            if (hi.X < -1.20f && lo.X < -1.221f && n.X < -0.9f) return Face.Driver;
            if (lo.X > 1.20f && hi.X > 1.221f && n.X > 0.9f) return Face.Passenger;
        }
        if (hi.Z < -3.54f && lo.Y > 0.39f && n.Z < -0.96f) return Face.Rear;
        if (lo.Y > 2.63f && hi.Z < 1.595f && n.Y > 0.2f) return Face.Roof;
        // The fenders taper inward. Continue the side stripe here rather
        // than projecting the top of the hood down over the turn signals.
        if (lo.Z > 2.13f && hi.Z < 2.59f && lo.Y > 0.67f && hi.Y < 1.44f)
        {
            if (hi.X < -1.08f && n.X < -0.8f) return Face.Driver;
            if (lo.X > 1.08f && n.X > 0.8f) return Face.Passenger;
        }
        if (lo.Z >= 2.12f && lo.Y > 0.67f && hi.Y < 1.51f && hi.Y > 1.10f &&
            n.Y + Math.Max(n.Z, (a.X + b.X + c.X) * n.X / 3) > 0.25f) return Face.Hood;
        return null;
    }

    // Atlas rectangles use a top-left origin. Both side wordmarks read left
    // to right when seen from outside. Only the backdrop changes direction.
    internal static Vector2 Map(Face face, Vector3 p, bool roofIcon)
    {
        Vector2 pixel = face switch
        {
            Face.Driver => new(16 + (2.84f - p.Z) * 250, 16 + (2.76f - p.Y) * 250),
            Face.Passenger => new(16 + (p.Z + 3.56f) * 250, 688 + (2.76f - p.Y) * 250),
            Face.Rear => new(16 + (p.X + 1.25f) * 272, 1360 + (2.78f - p.Y) * (653 / 2.4f)),
            // The bicycle reads upright from the passenger side (cab facing right).
            Face.Roof when roofIcon => new(2024 - (1.60f - p.Z) * (1296 / 5.18f), 1996 - (1.25f - p.X) * (636 / 2.5f)),
            Face.Roof => new(1840 - p.Z * 50, 744 - p.X * 80),
            // Diagonal projection follows the bonnet down to the grille.
            Face.Hood => new(1648 + (1.25f - p.X) * (384 / 2.5f), 16 + (p.Z - 2.1f + 1.52f - p.Y) * (230 / 1.5f)),
            _ => throw new ArgumentOutOfRangeException(nameof(face))
        };
        return new Vector2(pixel.X / AtlasSize, 1 - pixel.Y / AtlasSize);
    }

    // Convex boundaries, counterclockwise in panel coordinates. The small
    // clearance around each aperture leaves the native rubber trim visible.
    private static Vector2[] Box(float l, float b, float r, float t, float bevel = 0)
    {
        if (bevel == 0) return new Vector2[] { new(l,b), new(r,b), new(r,t), new(l,t) };
        return new Vector2[] { new(l+bevel,b), new(r-bevel,b), new(r,b+bevel), new(r,t-bevel),
            new(r-bevel,t), new(l+bevel,t), new(l,t-bevel), new(l,b+bevel) };
    }

    private static readonly Vector2[][] Sides =
    {
        Box(-2.55f, 1.80f, -1.985f, 2.365f, 0.06f), // cargo window
        Box(0.695f, 1.38f, 1.49f, 2.135f, 0.034f),
        new Vector2[] { new(1.48f,1.38f), new(1.99f,1.38f), new(2.01f,1.70f),
            new(1.76f,2.215f), new(1.48f,2.215f) },
        Box(1.29f, 1.135f, 1.46f, 1.405f, 0.02f),
        Box(1.925f, 0.97f, 2.095f, 1.252f, 0.012f), // front door hardware
        Box(2.002f, 0.895f, 2.26f, 0.975f, 0.013f), Box(2.121f, 0.778f, 2.19f, 0.93f), // fender marker
        Box(-3.48f, 2.55f, -3.30f, 2.68f), Box(1.32f, 2.55f, 1.45f, 2.64f)
    };

    private static readonly Vector2[][] Rear =
    {
        Box(-0.747f, 1.69f, -0.22f, 2.36f, 0.065f), Box(0.22f, 1.69f, 0.747f, 2.36f, 0.065f),
        Box(-0.17f, 1.39f, -0.022f, 1.65f, 0.025f), Box(0.022f, 1.39f, 0.17f, 1.65f, 0.025f),
        // Wrap the lower sill around the four lamps and the licence plate.
        Box(-1.065f, 0.4f, -0.895f, 0.568f, 0.045f), Box(-0.865f, 0.4f, -0.695f, 0.568f, 0.045f),
        Box(0.695f, 0.4f, 0.865f, 0.568f, 0.045f), Box(0.895f, 0.4f, 1.065f, 0.568f, 0.045f),
        Box(-0.235f, 0, 0.235f, 0.577f), Box(-1.142f, 0.58f, 1.142f, 0.6f),
        Box(-1.095f, 2.632f, -0.885f, 2.732f), Box(0.885f, 2.632f, 1.095f, 2.732f),
        Box(-0.009f, 0.58f, 0.009f, 2.665f), // doors and outer frame
        Box(-1.142f, 0.58f, -1.122f, 2.665f), Box(1.122f, 0.58f, 1.142f, 2.665f),
        Box(-1.142f, 2.65f, 1.142f, 2.67f)
    };

    private static readonly Vector2[][] Hood =
    {
        Box(-1.25f, 1.475f, -1.06f, 1.51f), Box(1.06f, 1.475f, 1.25f, 1.51f), // windshield corners
        Box(-1.3f, 0, 1.3f, 1.11f), // headlights
        Box(-0.532f, 0, 0.532f, 1.283f, 0.036f) // grille
    };

    internal void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        if (Classify(a, b, c) is not Face face) return;
        var holes = face switch
        {
            Face.Driver or Face.Passenger => Sides,
            Face.Rear => Rear,
            Face.Hood => Hood,
            _ => Array.Empty<Vector2[]>()
        };
        Cut(face, new List<Vector3>(3) { a, b, c }, holes, 0);
    }

    private static Vector2 Plane(Face face, Vector3 p) =>
        new(face == Face.Driver || face == Face.Passenger ? p.Z : p.X, p.Y);

    // Subtract one convex opening at a time. Only the still-inside fragment
    // needs the next edge. Outside pieces can advance to the next opening.
    private void Cut(Face face, List<Vector3> polygon, Vector2[][] holes, int first)
    {
        var min = Plane(face, polygon[0]);
        var max = min;
        for (int j = 1; j < polygon.Count; j++)
        {
            var point = Plane(face, polygon[j]);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        for (int i = first; i < holes.Length; i++)
        {
            var opening = holes[i];
            var low = opening[0];
            var high = low;
            foreach (var corner in opening)
            {
                low = Vector2.Min(low, corner);
                high = Vector2.Max(high, corner);
            }
            if (max.X <= low.X || min.X >= high.X || max.Y <= low.Y || min.Y >= high.Y) continue;
            var start = opening[opening.Length - 1];
            foreach (var end in opening)
            {
                var normal = new Vector2(start.Y - end.Y, end.X - start.X);
                var outside = new List<Vector3>(polygon.Count + 1);
                var inside = new List<Vector3>(polygon.Count + 1);
                var last = polygon[polygon.Count - 1];
                float d = Vector2.Dot(Plane(face, last) - start, normal);
                foreach (var p in polygon)
                {
                    float next = Vector2.Dot(Plane(face, p) - start, normal);
                    if ((d < 0 && next > 0) || (d > 0 && next < 0))
                    {
                        var cut = Vector3.Lerp(last, p, d / (d - next));
                        inside.Add(cut);
                        outside.Add(cut);
                    }
                    if (next >= 0) inside.Add(p);
                    if (next <= 0) outside.Add(p);
                    last = p;
                    d = next;
                }
                if (outside.Count >= 3) Cut(face, outside, holes, i + 1);
                if (inside.Count < 3) return;
                polygon = inside;
                start = end;
            }
            return;
        }
        Emit(face, polygon);
    }

    private void Emit(Face face, List<Vector3> polygon)
    {
        int start = Positions.Count;
        if (start + polygon.Count > 16384) throw new InvalidOperationException("Unexpected van wrap complexity.");
        foreach (var point in polygon)
        {
            // The same point gets the same displacement across panel joins.
            var lift = new Vector3(Math.Abs(point.X) > 1.1f ? Math.Sign(point.X) : 0,
                point.Y > 2.62f || point.Z > 2.11f ? 1 : 0,
                point.Z < -3.48f ? -1 : point.Z > 2.11f ? 1 : 0);
            Positions.Add(point + lift * Lift);
            TexCoords.Add(Map(face, point, _roofIcon));
        }
        for (int i = 2; i < polygon.Count; i++)
        {
            float area = Vector3.Cross(polygon[i - 1] - polygon[0], polygon[i] - polygon[0]).Length() * 0.5f;
            if (!(area > 0.0000001f)) continue;
            _area[(int)face] += area;
            Indices.Add(start);
            Indices.Add(start + i - 1);
            Indices.Add(start + i);
        }
    }
}
