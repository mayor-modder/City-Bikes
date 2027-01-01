using System;

namespace Bikeshareprototype;

// Each station has one native parking lane. Its length sets the number
// of spaces. Keep the same interval and orientation on every street.
internal sealed class SidewalkLayout
{
    internal const float Pitch = 1.28f;
    internal const float Angle = 35f;
    internal const float CenterX = .536f;
    internal const float LaneZ = -.135f;
    internal readonly string Name, Icon;
    internal readonly int Count;
    internal readonly float Length;
    // A positive number places the post after that many docks. Zero uses the kiosk.
    internal const int KioskMount = 0;
    internal readonly int[] PolesAfter;

    private SidewalkLayout(string suffix, string icon, int count, float length, params int[] polesAfter)
    {
        Name = "BikesharePrototype_Sidewalk" + suffix;
        Icon = "sidewalk-" + icon + ".svg";
        Count = count;
        Length = length;
        PolesAfter = polesAfter;
    }

    internal static readonly SidewalkLayout[] All = {
        new SidewalkLayout("05", "five", 5, 8, KioskMount),
        new SidewalkLayout("15", "fifteen", 15, 21, 8),
        new SidewalkLayout("30", "thirty", 30, 40, 8, 22)
    };

    internal static SidewalkLayout? Find(string name)
    {
        foreach (var layout in All)
            if (layout.Name == name) return layout;
        return null;
    }

    internal float KioskX => .487f - Length * .5f;
    internal float SlotX(int i) => CenterX + (i - (Count - 1) * .5f) * Pitch;
    internal float LaneLength => Pitch * Count;
    internal bool Accepts(int capacity, int lanes) => capacity == Count && lanes == 1;
    internal static bool Scooter(int slot) => slot % 5 == 1;


    // The parking lane's start is at the opposite end from the kiosk.
    internal int SlotAt(float t) =>
        Math.Max(0, Math.Min(Count - 1, (int)Math.Floor((1f - t) * Count)));

    internal float CurvePosition(int slot) => 1f - (slot + .5f) / Count;

    // LaneOverlap encodes both bounds as 0..255 in the lane's direction.
    internal int BlockedSlots(int start, int end)
    {
        int blocked = 0;
        for (int i = 0; i < Count; i++)
            if (start * Count < (i + 1) * 255 && end * Count > i * 255)
                blocked |= 1 << (Count - i - 1);
        return blocked;
    }

    internal int Vacancies(int stored, int occupied)
    {
        var free = 0;
        for (int i = 0; i < Count && stored > 0; i++)
        {
            if ((occupied & (1 << i)) != 0) continue;
            free |= 1 << i;
            stored--;
        }
        return free;
    }
}
