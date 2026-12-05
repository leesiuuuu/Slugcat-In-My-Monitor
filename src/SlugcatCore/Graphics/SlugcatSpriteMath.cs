using System;
using RainWorldDesktopPet.Core;
using RainWorldDesktopPet.Creature;

namespace RainWorldDesktopPet.Graphics
{
    public sealed class OriginalFaceState
    {
        public string HeadElement;
        public Vec2 HeadPosition;
        public double HeadRotation;
        public double HeadScaleX;
        public string FaceElement;
        public Vec2 FacePosition;
        public double FaceRotation;
        public double FaceScaleX;
        public string Reason;
    }

    /// <summary>
    /// Which head/face sprite to show and where the arms attach, derived purely
    /// from a SlugcatPose (PlayerGraphics.DrawSprites logic). Moved out of the
    /// GDI+ SpriteRenderer so every renderer (desktop, web) shares it.
    /// </summary>
    public static class SlugcatSpriteMath
    {
        public static int SelectFaceFrame(SlugcatPose pose)
        {
            if (pose.Animation == AnimationIndex.Sleep) return 1;
            if (pose.BodyMode == BodyModeIndex.Crawl ||
                (pose.BodyMode == BodyModeIndex.Stand && pose.InputX != 0)) return 4;

            Vec2 lookOffset = pose.LookDirection * 3.0;
            Vec2 faceAxis = pose.Head - pose.Hips;
            faceAxis.X *= 1.0 - MathUtil.Clamp(lookOffset.Length / 3.0, 0.0, 1.0);
            faceAxis = faceAxis.Normalized;
            return MathUtil.Clamp(
                (int)Math.Round(Math.Abs(AimScreen(Vec2.Zero, faceAxis) / 22.5)), 0, 8);
        }

        public static double SelectHeadAngle(SlugcatPose pose)
        {
            if (pose.Animation == AnimationIndex.Sleep) return 45.0 * pose.Facing;
            Vec2 bodyMiddle = (pose.Chest + pose.Hips) * 0.5;
            return AimScreen(bodyMiddle, pose.Head);
        }

        public static double SelectFaceScaleX(SlugcatPose pose)
        {
            double headAngle = SelectHeadAngle(pose);
            double headFacing = headAngle < 0.0 ? -1.0 : 1.0;
            if (pose.BodyMode == BodyModeIndex.Crawl)
            {
                double bodyDirectionX = pose.Chest.X - pose.Hips.X;
                return Math.Abs(bodyDirectionX) > 0.5
                    ? (bodyDirectionX < 0.0 ? -1.0 : 1.0)
                    : (pose.Facing < 0 ? -1.0 : 1.0);
            }
            if (pose.Animation == AnimationIndex.Sleep)
                return BodyAxisSign(pose);
            if (pose.BodyMode == BodyModeIndex.Stand && pose.InputX != 0)
                return headFacing;
            Vec2 look = pose.LookDirection * 3.0;
            return Math.Abs(look.X) < 0.1 ? headFacing : (look.X < 0.0 ? -1.0 : 1.0);
        }

        public static OriginalFaceState ResolveOriginalFaceState(SlugcatPose pose)
        {
            if (pose == null) throw new ArgumentNullException("pose");
            OriginalFaceState result = new OriginalFaceState();
            double rawHeadAngle = AimScreen((pose.Chest + pose.Hips) * 0.5, pose.Head);
            int headFrame = MathUtil.Clamp(
                (int)Math.Round(Math.Abs(rawHeadAngle / 360.0 * 34.0)), 0, 17);
            double headScaleX = rawHeadAngle < 0.0 ? -1.0 : 1.0;
            Vec2 headPosition = pose.Head;
            Vec2 faceLook = pose.LookDirection * 3.0;
            int faceFrame;
            double faceRotation = 0.0;
            double faceScaleX;
            string faceElement;
            string reason;

            if (!pose.Conscious)
            {
                faceLook = Vec2.Zero;
                headFrame = 0;
                faceElement = pose.Dead ? "FaceDead" : "FaceStunned";
                faceRotation = rawHeadAngle;
                faceScaleX = headScaleX;
                reason = pose.Dead ? "Dead" : "Stunned";
            }
            else if (pose.Animation == AnimationIndex.Sleep)
            {
                double bodyAxis = BodyAxisSign(pose);
                headFrame = 4;
                rawHeadAngle = 45.0 * bodyAxis;
                headScaleX = rawHeadAngle < 0.0 ? -1.0 : 1.0;
                headPosition += new Vec2(bodyAxis * 2.0, -1.0);
                faceFrame = 1;
                faceElement = FaceFamily(pose) + faceFrame;
                faceScaleX = bodyAxis;
                faceLook = new Vec2(-4.0 * bodyAxis, 2.0);
                reason = "Sleep";
            }
            else if (pose.BodyMode == BodyModeIndex.ZeroG)
            {
                headFrame = 0;
                faceElement = FaceFamily(pose) + "0";
                faceScaleX = SelectDefaultFaceScaleX(pose, rawHeadAngle);
                faceRotation = rawHeadAngle;
                reason = "ZeroG";
            }
            else if (!IsVisualWallClimb(pose) &&
                    (pose.BodyMode == BodyModeIndex.Crawl ||
                     (pose.BodyMode == BodyModeIndex.Stand && pose.InputX != 0))
                    )
            {
                // PlayerGraphics.DrawSprites keeps moving faces on image 4;
                // DefaultFaceSprite still applies Blink, so a meow resolves to
                // FaceB4/PFaceB4 without losing the upward face offset.
                bool crawl = pose.BodyMode == BodyModeIndex.Crawl;
                headFrame = crawl ? 7 : 6;
                faceFrame = 4;
                faceElement = FaceFamily(pose) + faceFrame;
                faceLook.X = 0.0;
                faceScaleX = crawl ? BodyAxisSign(pose) : headScaleX;
                reason = crawl ? "Crawl" : "StandMovement";
            }
            else
            {
                faceFrame = SelectFaceFrame(pose);
                faceElement = FaceFamily(pose) + faceFrame;
                faceScaleX = SelectDefaultFaceScaleX(pose, rawHeadAngle);
                if (pose.IsAirborne)
                    reason = pose.IsRising ? "AirborneRising" : "AirborneFalling";
                else if (IsVisualWallClimb(pose))
                    reason = "WallClimb";
                else if (pose.BodyMode == BodyModeIndex.ClimbingOnBeam)
                    reason = "Beam";
                else if (pose.Animation == AnimationIndex.LedgeCrawl)
                    reason = "Ledge";
                else
                    reason = "Original";
            }

            if (pose.MouseAttentionActive) reason += "+MouseAttention";
            SlugcatGraphicsProfile profile = ResolvePoseProfile(pose);
            // PlayerGraphics.DrawSprites routes RenderAsPup through cachedHeads[2]
            // (HeadC0..17), instead of scaling an adult HeadA/B atlas element.
            result.HeadElement = (pose.RenderAsPup ? "HeadC" : profile.HeadFamily) + headFrame;
            result.HeadPosition = headPosition;
            result.HeadRotation = rawHeadAngle;
            result.HeadScaleX = headScaleX * pose.VisualHeadScale;
            result.FaceElement = faceElement;
            result.FacePosition = headPosition + faceLook + new Vec2(0.0, 2.0);
            result.FaceRotation = faceRotation;
            result.FaceScaleX = faceScaleX;
            result.Reason = reason;
            return result;
        }

        public static double SelectDefaultFaceScaleX(SlugcatPose pose, double headAngle)
        {
            Vec2 look = pose.LookDirection * 3.0;
            if (Math.Abs(look.X) < 0.1) return headAngle < 0.0 ? -1.0 : 1.0;
            return look.X < 0.0 ? -1.0 : 1.0;
        }

        public static string FaceFamily(SlugcatPose pose)
        {
            // PlayerGraphics.DefaultFaceSprite selects cachedFaceSpriteNames[1]
            // for RenderAsPup: PFaceA while awake and PFaceB while blinking.
            // SaintFaceCondition shares that second (closed-eye) family, so it
            // must take precedence even when the character is rendered as a pup.
            if (pose.RenderAsPup)
                return pose.Blink || ResolvePoseProfile(pose).Id == SlugcatId.Saint
                    ? "PFaceB" : "PFaceA";
            return ResolvePoseProfile(pose).ResolveFaceFamily(
                pose.Blink, SelectFaceScaleX(pose));
        }

        public static SlugcatGraphicsProfile ResolvePoseProfile(SlugcatPose pose)
        {
            if (pose.CurrentSkin != SlugcatSkin.Default)
                return SlugcatVisualProfiles.Get(pose.CurrentSkin);
            return SlugcatGraphicsProfiles.Get(pose.SelectedSlugcat);
        }

        public static double BodyAxisSign(SlugcatPose pose)
        {
            double bodyDirectionX = pose.Chest.X - pose.Hips.X;
            if (Math.Abs(bodyDirectionX) > 0.5)
                return bodyDirectionX < 0.0 ? -1.0 : 1.0;
            return pose.Facing < 0 ? -1.0 : 1.0;
        }

        public static Vec2 ComputeArmShoulder(SlugcatPose pose, int index)
        {
            double bodyAngle = AimScreen(pose.Hips, pose.Chest);
            double shoulderSpread = 4.5 / (pose.ArmRetractCounters[index] + 1.0);
            shoulderSpread *= Math.Abs(Math.Cos(bodyAngle / 360.0 * Math.PI * 2.0));
            shoulderSpread *= pose.ArmShoulderScale;
            Vec2 shoulderOffset = new Vec2((-1.0 + 2.0 * index) * shoulderSpread, 3.5);
            return pose.Chest + RotateScreen(shoulderOffset, bodyAngle);
        }

        // PlayerGraphics.DrawSprites recomputes this directly from the
        // interpolated hand and shoulder every draw. There is intentionally no
        // retained angle, wrap interpolation, clamp or stabilizer.
        public static double ComputeArmRotation(SlugcatPose pose, int index)
        {
            return AimScreen(pose.Hands[index], ComputeArmShoulder(pose, index)) + 90.0;
        }

        public static double ComputeArmScaleY(SlugcatPose pose, int index)
        {
            if (IsVisualWallClimb(pose))
                return pose.Facing == -1 ? -1.0 : 1.0;
            if (pose.BodyMode == BodyModeIndex.Crawl)
                return pose.Chest.X < pose.Hips.X ? -1.0 : 1.0;
            // Custom.DistanceToLine is evaluated in Futile's y-up space.
            // Reflecting it into this renderer's y-down space reverses the
            // signed distance. The arm, hand target and spear keep one shared
            // coordinate conversion instead of independently flipping sprites.
            return SignedDistanceToLine(pose.Hands[index], pose.Chest, pose.Hips) < 0.0
                ? 1.0
                : -1.0;
        }

        public static bool IsVisualWallClimb(SlugcatPose pose)
        {
            return pose.BodyMode == BodyModeIndex.WallClimb ||
                pose.WallClimbBlend > 0.000001;
        }

        // Screen-space (y-down) helpers matching Rain World's Custom.AimFromOneVectorToAnother.
        public static double AimScreen(Vec2 from, Vec2 to)
        {
            double angle = Math.Atan2(to.Y - from.Y, to.X - from.X) * 180.0 / Math.PI + 90.0;
            while (angle > 180.0) angle -= 360.0;
            while (angle < -180.0) angle += 360.0;
            return angle;
        }

        public static Vec2 RotateScreen(Vec2 value, double degrees)
        {
            double radians = degrees * Math.PI / 180.0;
            double cosine = Math.Cos(radians);
            double sine = Math.Sin(radians);
            return new Vec2(value.X * cosine - value.Y * sine,
                value.X * sine + value.Y * cosine);
        }

        public static double SignedDistanceToLine(Vec2 point, Vec2 lineA, Vec2 lineB)
        {
            Vec2 axis = lineB - lineA;
            Vec2 relative = point - lineA;
            return axis.X * relative.Y - axis.Y * relative.X;
        }
    }
}
