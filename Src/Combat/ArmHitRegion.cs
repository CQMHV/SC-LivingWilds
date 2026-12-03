// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;

namespace LivingWilds;

internal static class ArmHitRegion
{
    // Standing proportions from the original male and female player models.
    private const float ShoulderOffset = 0.105f;
    private const float ArmOuterOffset = 0.175f;
    private const float ArmHalfDepth = 0.05f;
    private const float BodyHalfDepth = 0.09f;
    private const float ArmBottom = 0.415f;
    private const float ArmTop = 0.77f;

    internal static InjuryRegion GetArmHit(ComponentBody target, Vector3 hitPoint, Vector3 hitDirection)
    {
        float standingHeight = target.BoxSize.Y;
        float height = target.StanceBoxSize.Y;
        float yaw = target.Rotation.ToYawPitchRoll().X;
        if (!float.IsFinite(standingHeight) || standingHeight <= 0f || !float.IsFinite(yaw) ||
            !IsFinite(hitPoint) || !IsFinite(hitDirection))
            return InjuryRegion.None;

        Matrix worldToBody = Matrix.CreateRotationY(-yaw);
        Vector3 origin = Vector3.TransformNormal(hitPoint - target.Position, worldToBody);
        Vector3 direction = Vector3.TransformNormal(hitDirection, worldToBody);

        float shoulder = standingHeight * ShoulderOffset;
        float outerArm = standingHeight * ArmOuterOffset;
        float armDepth = standingHeight * ArmHalfDepth;
        float bodyDepth = standingHeight * BodyHalfDepth;
        float armBottom = height * ArmBottom;
        float armTop = height * ArmTop;
        var leftArm = new BoundingBox(new Vector3(-outerArm, armBottom, -armDepth),
            new Vector3(-shoulder, armTop, armDepth));
        var rightArm = new BoundingBox(new Vector3(shoulder, armBottom, -armDepth),
            new Vector3(outerArm, armTop, armDepth));

        // Both native attacks report entry into an expanded box. Continue along the hit ray to
        // distinguish the arms from the central body, even if the reported point is outside both.
        var ray = new Ray3(origin, direction);
        float leftDistance = ray.Intersection(leftArm) ?? float.PositiveInfinity;
        float rightDistance = ray.Intersection(rightArm) ?? float.PositiveInfinity;
        var body = new BoundingBox(new Vector3(-shoulder, 0f, -bodyDepth),
            new Vector3(shoulder, height, bodyDepth));
        if (Math.Min(leftDistance, rightDistance) >= (ray.Intersection(body) ?? float.PositiveInfinity))
            return InjuryRegion.None;
        return leftDistance < rightDistance ? InjuryRegion.LeftArm : InjuryRegion.RightArm;
    }

    internal static InjuryRegion GetLegHit(ComponentBody target, Vector3 hitPoint, Vector3 hitDirection)
    {
        float standingHeight = target.BoxSize.Y;
        float height = target.StanceBoxSize.Y;
        float yaw = target.Rotation.ToYawPitchRoll().X;
        if (!float.IsFinite(standingHeight) || standingHeight <= 0f || !float.IsFinite(height) || height <= 0f ||
            !float.IsFinite(yaw) || !IsFinite(hitPoint) || !IsFinite(hitDirection))
            return InjuryRegion.LeftLeg;

        Matrix worldToBody = Matrix.CreateRotationY(-yaw);
        Vector3 origin = Vector3.TransformNormal(hitPoint - target.Position, worldToBody);
        Vector3 direction = Vector3.TransformNormal(hitDirection, worldToBody);

        float legOuter = standingHeight * ShoulderOffset;
        float bodyDepth = standingHeight * BodyHalfDepth;
        float legTop = height * 0.50f;
        var leftLeg = new BoundingBox(new Vector3(-legOuter, 0f, -bodyDepth), new Vector3(0f, legTop, bodyDepth));
        var rightLeg = new BoundingBox(new Vector3(0f, 0f, -bodyDepth), new Vector3(legOuter, legTop, bodyDepth));

        var ray = new Ray3(origin, direction);
        float leftDistance = ray.Intersection(leftLeg) ?? float.PositiveInfinity;
        float rightDistance = ray.Intersection(rightLeg) ?? float.PositiveInfinity;
        if (leftDistance < rightDistance)
            return InjuryRegion.LeftLeg;
        if (rightDistance < leftDistance)
            return InjuryRegion.RightLeg;
        return origin.X < 0f ? InjuryRegion.LeftLeg : InjuryRegion.RightLeg;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
