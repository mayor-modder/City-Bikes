using System;
using System.Numerics;
using Bikeshareprototype;

internal static class SidewalkProfileTests
{
    private static Vector3 P(float x, float y = 0, float z = 0) => new(x,y,z);

    private static SidewalkProfile Line(Vector3 a, Vector3 b) =>
        new(a, Vector3.Lerp(a,b,1f/3), Vector3.Lerp(a,b,2f/3), b);

    // Offset the entire road. The station snaps to a sidewalk near one edge.
    private static bool Fit(SidewalkLayout layout, SidewalkProfile a, SidewalkProfile b, out SidewalkProfile lane) =>
        SidewalkProfile.TryFit(layout, a.Offset(P(0,-.15f,-2)), a.Offset(P(0,-.15f,14)),
            b.Offset(P(0,-.15f,-2)), b.Offset(P(0,-.15f,14)), out lane, out var contained) && contained;

    internal static void Run(Action<bool,string> check)
    {
        foreach (var layout in SidewalkLayout.All)
        {
            foreach (float grade in new[]{0f,.05f,-.11f,.24f})
            {
                var dir = Vector3.Normalize(P(1,grade));
                var first = Line(-dir*74,-dir*3);
                var second = Line(-dir*3,dir*83);
                check(Fit(layout,first,second,out var lane), "Snap to both halves of a sloping street");
                check(Fit(layout,second.Reverse(),first.Reverse(),out var reversed), "Snap on the opposite side");
                for (int i = 0; i < layout.Count; i++)
                {
                    var t = layout.CurvePosition(i);
                    var expected = dir*layout.SlotX(i) + P(0,0,SidewalkLayout.LaneZ);
                    check(Vector3.Distance(lane.At(t),expected)<.002f,"Each slot follows grade at its distance along the sidewalk");
                    check(Vector3.Distance(reversed.At(t),expected)<.002f,"Road direction keeps kiosk and station order");
                }
            }

            // A rising circular street. Both edges have different radii and meet at the station.
            foreach (float radius in new[]{24f,42f,90f})
            foreach (float sign in new[]{-1f,1f})
            {
                SidewalkProfile Arc(float offset)
                {
                    float r = radius-sign*offset;
                    float k = .55228475f*r;
                    return new SidewalkProfile(P(0,0,offset),P(k,1.5f,offset),P(r,3,sign*(radius-k)),P(r,4.5f,sign*radius));
                }
                SidewalkProfile Left(float offset)
                {
                    var right=Arc(offset);
                    var scale=P(-1,-1,1);
                    return new(right.D*scale,right.C*scale,right.B*scale,right.A*scale);
                }
                check(SidewalkProfile.TryFit(layout,Left(-3),Left(13),Arc(-3),Arc(13),out var row,out bool contained)
                    && contained,"Follow inside and outside of bend");
                // The game serializes only the control points, then measures
                // sixteen line segments when the save is loaded.
                float length=0;
                for(int j=1;j<=16;j++) length+=Vector3.Distance(row.At((j-1)/16f),row.At(j/16f));
                check(Math.Floor((length+.01f)/SidewalkLayout.Pitch)==layout.Count,
                    "Keep the native parking slot count after reloading a bend");
                for(int i=0;i<layout.Count;i++)
                {
                    var p = row.At(layout.CurvePosition(i));
                    float radial = new Vector2(p.X,p.Z-sign*radius).Length();
                    check(Math.Abs(radial-(radius-sign*SidewalkLayout.LaneZ))<(radius<30 ? .08f : .04f),
                        "Stay at the curb through a bend");
                    if (i>0)
                    {
                        var prev=row.At(layout.CurvePosition(i-1));
                        check(Math.Abs(Vector3.Distance(prev,p)-SidewalkLayout.Pitch)<.025f && p.Y>prev.Y,
                            "Keep docks evenly spaced on a climbing turn");
                    }
                }
            }

            foreach (float direction in new[]{1f,-1f})
            {
                float half = layout.Length / 2 * direction;
                var approach = Line(P(-half),P(0));
                var exit = Line(P(0),P(half));
                check(Fit(layout,approach,exit,out _),"A complete station fits exactly along the sidewalk");
                check(!Fit(layout,Line(P(-half*.95f),P(0)),exit,out _),"The kiosk cannot overhang a junction");
                check(!Fit(layout,approach,Line(P(0),P(half*.95f)),out _),"Protect the last dock at the other end");
                var shortEdge = Line(P(0),P(half*.8f));
                check(SidewalkProfile.TryFit(layout,approach.Offset(P(0,0,-2)),approach.Offset(P(0,0,14)),
                    shortEdge.Offset(P(0,0,-2)),shortEdge.Offset(P(0,0,14)),out var existing,out var fits) &&
                    !fits && Math.Abs(Vector3.Distance(existing.A,existing.D)-layout.LaneLength)<.002f,
                    "A shortened road can still display a previously saved row without losing spaces");
            }
            var crown = new SidewalkProfile(P(-30,-2),P(-20,-.66f),P(-10),P(0));
            var fall = new SidewalkProfile(P(0),P(10),P(20,-.66f),P(30,-2));
            check(Fit(layout,crown,fall,out var crest) && crest.At(.5f).Y>crest.At(0).Y &&
                crest.At(.5f).Y>crest.At(1).Y, "A crest has two downhill ends");
            check(!SidewalkProfile.TryFit(layout,default,default,default,default,out _,out _),"Skip missing road geometry");
            check(!Fit(layout,Line(P(0,0,-70),P(0)),Line(P(0),P(0,0,70)),out _),"Ignore a perpendicular road");
            check(!Fit(layout,Line(P(30),P(40)),Line(P(40),P(60)),out _),"Do not match a distant road");
        }
    }
}
