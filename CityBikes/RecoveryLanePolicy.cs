namespace Bikeshareprototype;
internal static class RecoveryLanePolicy
{
    public const float PinDistanceSquared = 9f;
    public const float MaxCarry = 32f;
    public static bool CanWalk(float witnessGapSquared, float walk, float rise) =>
        CanPin(true, witnessGapSquared) && walk >= 0 && walk <= MaxCarry &&
        walk * walk + .001f >= witnessGapSquared && rise >= -3f && rise <= 3f;
    // Bind access to an observed position, never relocate stranded cargo to a nearby road.
    public static bool CanPin(bool localLane,float squaredDistance)=>
        localLane&&!float.IsNaN(squaredDistance)&&!float.IsInfinity(squaredDistance)&&squaredDistance>=0&&squaredDistance<=PinDistanceSquared;
}
