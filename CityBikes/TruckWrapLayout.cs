using System;
using System.Collections.Generic;
using System.Numerics;

namespace Bikeshareprototype;

// Local metres on TruckTrailer02_Container01. Two separate boxes leave the
// centre gap, corner castings and frame rails exposed.
internal sealed class TruckWrapLayout
{
    internal const int Size = 2048;
    internal readonly List<Vector3> Positions = new();
    internal readonly List<Vector2> TexCoords = new();
    internal readonly List<int> Indices = new();

    internal static bool Fits(Vector3 min, Vector3 max) =>
        Vector3.Distance(min, new(-1.274f, 0, -6.203f)) < 0.002f &&
        Vector3.Distance(max, new(1.274f, 2.60f, 6.203f)) < 0.002f;

    internal static IEnumerable<(int source, int destination, int count)> LetterRows()
    {
        // Both side captions end 24 pixels from the sun, on opposite edges.
        foreach (var (x, y, width, left, top) in new[] {
            (976, 0, 317, 36, 36), (938, 200, 317, 1175, 364), (596, 0, 380, 1090, 1540)
        })
            for (int row = 0; row < VanWrapLayout.SideHeight; ++row)
                yield return ((VanWrapLayout.TypeHeight - 1 - y - row) * VanWrapLayout.TypeWidth + x,
                    (Size - 1 - top - row) * Size + left, width);
    }

    internal TruckWrapLayout()
    {
        var down = -Vector3.UnitY * 2.356f;
        var along = Vector3.UnitZ * 5.822f;
        // Each side reads left to right. Only the background crosses the join.
        Panel(new(-1.219f, 2.477f, 6.012f), -along, down, 24, 16, 740, 296);
        Panel(new(-1.219f, 2.477f, -0.190f), -along, down, 764, 16, 740, 296);
        Panel(new(1.219f, 2.477f, -6.012f), along, down, 24, 344, 740, 296);
        Panel(new(1.219f, 2.477f, 0.190f), along, down, 764, 344, 740, 296);

        // Upright with cab facing right. The rear roof samples plain navy.
        var across = Vector3.UnitX * 2.28f;
        Panel(new(-1.14f, 2.572f, 0.17f), Vector3.UnitZ * 5.86f, across, 24, 704, 740, 292);
        Panel(new(-1.14f, 2.572f, -6.03f), Vector3.UnitZ * 5.86f, across, 24, 1060, 740, 292);
        Panel(new(-1.14f, 2.477f, -6.131f), across, down, 1056, 1000, 960, 1000);
    }

    private void Panel(Vector3 origin, Vector3 right, Vector3 down, int x, int y, int w, int h)
    {
        int i = Positions.Count;
        Positions.AddRange(new[] { origin, origin + right, origin + right + down, origin + down });
        Vector2 UV(float u, float v) => new(u / Size, 1 - v / Size);
        TexCoords.AddRange(new[] { UV(x,y), UV(x+w,y), UV(x+w,y+h), UV(x,y+h) });
        Indices.AddRange(new[] { i, i+1, i+2, i, i+2, i+3 });
    }
}
