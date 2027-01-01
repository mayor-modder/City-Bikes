using System;
using System.Numerics;

namespace Bikeshareprototype;

// All points are relative to the attachment, so even near the map boundary
// fitting a short piece of a long street keeps centimetre precision.
internal readonly struct SidewalkProfile
{
    internal readonly Vector3 A, B, C, D;

    internal SidewalkProfile(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        A=a; B=b; C=c; D=d;
    }

    internal Vector3 At(float t)
    {
        float u=1-t;
        return u*u*u*A + 3*t*u*u*B + 3*t*t*u*C + t*t*t*D;
    }

    private Vector3 Tangent(float t)
    {
        float u=1-t;
        return 3*(u*u*(B-A) + 2*u*t*(C-B) + t*t*(D-C));
    }

    internal SidewalkProfile Reverse() => new(D,C,B,A);
    internal SidewalkProfile Offset(Vector3 v) => new(A+v,B+v,C+v,D+v);

    private static SidewalkProfile Blend(SidewalkProfile left, SidewalkProfile right, float fraction) =>
        new(Vector3.Lerp(left.A,right.A,fraction),Vector3.Lerp(left.B,right.B,fraction),
            Vector3.Lerp(left.C,right.C,fraction),Vector3.Lerp(left.D,right.D,fraction));

    private static float Cross(Vector3 a, Vector3 b) => a.X*b.Z - a.Z*b.X;
    private static float Dot(Vector3 a, Vector3 b) => a.X*b.X + a.Z*b.Z;

    // Invert the road ribbon at the dock lane in plan view. The anchor's
    // elevation already includes the sidewalk step above the road surface.
    private static float Locate(SidewalkProfile left, SidewalkProfile right, out float t, out float side)
    {
        var anchor = new Vector3(0,0,SidewalkLayout.LaneZ);
        t=0; side=0;
        float best=float.MaxValue;
        for(int i=0;i<=8;i++)
        {
            float u=i/8f;
            var a=left.At(u);
            var across=right.At(u)-a;
            var f=Clamp(Dot(anchor-a,across)/Math.Max(.001f,Dot(across,across)));
            var delta=a+f*across-anchor;
            if (Dot(delta,delta)>=best) continue;
            best=Dot(delta,delta); t=u; side=f;
        }
        for(int i=0;i<6;i++)
        {
            var a=left.At(t);
            var across=right.At(t)-a;
            var along=Vector3.Lerp(left.Tangent(t),right.Tangent(t),side);
            var d=anchor-a-side*across;
            float det=Cross(along,across);
            if(Math.Abs(det)<.0001f) return float.MaxValue;
            t=Clamp(t+Cross(d,across)/det);
            side=Clamp(side+Cross(along,d)/det);
            if(Dot(d,d)<1e-9f) break;
        }
        var error=Vector3.Lerp(left.At(t),right.At(t),side)-anchor;
        return Dot(error,error);
    }

    private static float Clamp(float v) => Math.Max(0,Math.Min(1,v));

    // Integrate speed with five-point Gaussian quadrature. A Bezier's t is
    // generally not proportional to distance, even on a straight street.
    private float Length(float t)
    {
        var h=t*.5f;
        return h*(.56888889f*Tangent(h).Length()
            +.47862867f*(Tangent(h*.46153069f).Length()+Tangent(h*1.53846931f).Length())
            +.23692689f*(Tangent(h*.09382015f).Length()+Tangent(h*1.90617985f).Length()));
    }

    // Curve.Deserialize derives parking capacity from the length of 16
    // chords. Fit that measurement too, or a tight bend can lose its last
    // slot on reload even when the continuous curve is long enough.
    private float ParkingLength()
    {
        var previous=A;
        float length=0;
        for(int i=1;i<=16;i++)
        {
            var p=At(i/16f);
            length+=Vector3.Distance(previous,p);
            previous=p;
        }
        return length;
    }

    private Vector3 AtDistance(float s, float length)
    {
        if(s<0) return A+s*Unit(Tangent(0));
        if(s>length) return D+(s-length)*Unit(Tangent(1));
        float t=s/length;
        for(int i=0;i<7;i++)
        {
            float error=Length(t)-s;
            if(Math.Abs(error)<.0001f) break;
            t=Clamp(t-error/Math.Max(.001f,Tangent(t).Length()));
        }
        return At(t);
    }

    private static Vector3 Unit(Vector3 v) => v/Math.Max(.0001f,v.Length());

    internal static bool TryFit(SidewalkLayout layout, SidewalkProfile startLeft, SidewalkProfile startRight,
        SidewalkProfile endLeft, SidewalkProfile endRight, out SidewalkProfile lane, out bool contained)
    {
        lane=default;
        contained=false;
        float first=Locate(startLeft,startRight,out var t1,out var side1);
        float second=Locate(endLeft,endRight,out var t2,out var side2);
        if(!(Math.Min(first,second)<.25f)) return false;
        float side=first<=second ? side1 : side2;
        var start=Blend(startLeft,startRight,side);
        var end=Blend(endLeft,endRight,side);
        float aLength=start.Length(1), bLength=end.Length(1);
        if(!(aLength+bLength>.1f) || Vector3.DistanceSquared(start.D,end.A)>.25f) return false;
        var axis = first<=second ? start.Tangent(t1) : end.Tangent(t2);
        if(!(Math.Abs(Unit(axis).X)>.7f)) return false;
        float direction=axis.X<0 ? -1 : 1;
        float origin=first<=second ? start.Length(t1) : aLength+end.Length(t2);
        // The end kiosk and last bicycle must fit before the junction.
        // Continue to fit existing rows when a road edit shortens the edge.
        contained=Math.Min(origin,aLength+bLength-origin)+.005f>=layout.Length*.5f;
        var offset=new Vector3(0,0,SidewalkLayout.LaneZ)-(first<=second ? start.At(t1) : end.At(t2));

        Vector3 Sample(float x)
        {
            var s=origin+direction*x;
            return offset + ((s<=aLength && aLength>.001f) || bLength<=.001f
                ? start.AtDistance(s,aLength) : end.AtDistance(s-aLength,bLength));
        }

        // Preserve the existing lane direction and exact slot count. Fit a
        // single cubic to equal distances along the two pieces of sidewalk.
        float span=layout.LaneLength;
        for(int pass=0;pass<3;pass++)
        {
            var a=Sample(SidewalkLayout.CenterX+span*.5f);
            var p=Sample(SidewalkLayout.CenterX+span/6);
            var q=Sample(SidewalkLayout.CenterX-span/6);
            var d=Sample(SidewalkLayout.CenterX-span*.5f);
            lane=new SidewalkProfile(a,(18*p-9*q-5*a+2*d)/6,(18*q-9*p-5*d+2*a)/6,d);
            float length=lane.ParkingLength();
            if(!(length>.9f*layout.LaneLength && length<1.1f*layout.LaneLength)) return false;
            if(Math.Abs(length-layout.LaneLength)<.001f) break;
            span*=layout.LaneLength/length;
        }
        return true;
    }
}
