using System;
using System.Collections.Generic;
using System.Drawing;
using RainWorldDesktopPet.AI;
using RainWorldDesktopPet.Core;
using RainWorldDesktopPet.Creature;
using RainWorldDesktopPet.Physics;
using RainWorldDesktopPet.RainWorld;

namespace RainWorldDesktopPet.Graphics
{
    public sealed class SlugcatGraphics
    {
        internal const double WallClimbReleasePerTick = 0.2;

        private readonly Slugcat slugcat;
        private readonly Limb[] arms;
        private readonly BodyPart head;
        private readonly BodyPart legs;
        private ProceduralTail tail;
        private SlugcatGraphicsProfile graphicsProfile;
        private ISlugcatGraphicsExtension[] extensions;
        private ISpriteCatalog atlas;
        private readonly SlugcatPose renderPose;
        private readonly Random graphicsRandom = new Random();
        private readonly Vec2[,] drawPositions = new Vec2[2, 2];
        private readonly Vec2[] crawlEdibleStart = new Vec2[2];
        private readonly bool[] hasCrawlEdibleStart = new bool[2];
        private Vec2 lookDirection;
        private Vec2 lastLookDirection;
        private Vec2 originalLookDirection;
        private Vec2 lastOriginalLookDirection;
        private bool mouseAttentionActive;
        private Vec2 legsDirection = Vec2.Down;
        private Vec2 lastLegsDirection = Vec2.Down;
        private Vec2 legsTargetPosition;
        private Vec2 headTargetPosition;
        private double breath;
        private double lastBreath;
        private int blink;
        private int pendingMeowAnimationTicks;
        private int pendingMeowBlinkTicks;
        private int pendingMeowLookTicks;
        private int meowBlinkTicks;
        private int meowLookTicks;
        private bool pendingSpearmasterMeowWiggle;
        private int spearmasterMeowSecondPhaseTicks;
        private double spearmasterMeowHorizontal;
        private double airborneCounter;
        private double spearDirection;
        private double wallClimbBlend;
        private double lastWallClimbBlend;
        private bool leftFoot;
        private int previousAnimationFrame;
        private readonly Dictionary<string, Color> partColors =
            new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);

        public SlugcatGraphics(Slugcat slugcat)
            : this(slugcat, slugcat.SelectedSlugcat.Graphics, null)
        {
        }

        public SlugcatGraphics(Slugcat slugcat, SlugcatGraphicsProfile profile,
            ISpriteCatalog atlas)
        {
            this.slugcat = slugcat;
            Vec2 chest = slugcat.BodyChunks[0].Position;
            Vec2 hips = slugcat.BodyChunks[1].Position;
            drawPositions[0, 0] = drawPositions[0, 1] = chest;
            drawPositions[1, 0] = drawPositions[1, 1] = hips;
            head = new BodyPart(chest + new Vec2(0.0, -7.0), 4.0, 0.8, 0.99);
            legs = new BodyPart(hips + new Vec2(0.0, 5.0), 1.0, 0.8, 0.99);
            legsTargetPosition = hips;
            arms = new Limb[2];
            arms[0] = new Limb(LimbKind.Arm, -1, chest + new Vec2(-4.0, 8.0), 20.0);
            arms[1] = new Limb(LimbKind.Arm, 1, chest + new Vec2(4.0, 8.0), 20.0);
            renderPose = new SlugcatPose();
            SetGraphicsProfile(profile ?? SlugcatGraphicsProfiles.White, atlas);
        }

        public ProceduralTail Tail { get { return tail; } }
        public Limb[] Arms { get { return arms; } }
        public BodyPart Legs { get { return legs; } }
        public BodyPart Head { get { return head; } }
        public SlugcatGraphicsProfile GraphicsProfile { get { return graphicsProfile; } }
        public SlugcatVisualProfile VisualProfile
        {
            get { return SlugcatVisualProfiles.FromGraphics(graphicsProfile); }
        }
        public ISlugcatGraphicsExtension[] Extensions { get { return extensions; } }

        public void TriggerMeowAnimation(bool shortMeow)
        {
            bool spearmaster = slugcat.SelectedSlugcat.Id == SlugcatId.SpearMaster;
            // Push To Meow schedules DoMeowAnim 33 ms after the sound starts.
            // Trigger runs immediately before this tick's Graphics.Step, so two
            // step visits produce the nearest 40 Hz activation point: 25 ms.
            pendingMeowAnimationTicks = 2;
            pendingMeowBlinkTicks = Math.Max(
                pendingMeowBlinkTicks, shortMeow ? 9 : 11);
            if (!spearmaster)
                pendingMeowLookTicks = Math.Max(
                    pendingMeowLookTicks, shortMeow ? 7 : 11);
            else
            {
                // The DLL starts Spearmaster's two-phase tail impulse before
                // the delayed blink and deliberately skips LookAtPoint.
                pendingSpearmasterMeowWiggle = true;
            }
        }

        public Color GetPartColor(string part)
        {
            Color color;
            if (partColors.TryGetValue(part, out color)) return color;
            SlugcatVisualProfile compatibility =
                SlugcatVisualProfiles.FromGraphics(graphicsProfile);
            Color body = compatibility != null
                ? compatibility.ResolveBodyColor(slugcat.Appearance)
                : graphicsProfile.BodyColor;
            return string.Equals(part, "Face", StringComparison.OrdinalIgnoreCase)
                ? graphicsProfile.EyeColor : body;
        }

        public bool HasCustomPartColor(string part)
        {
            return !string.IsNullOrWhiteSpace(part) && partColors.ContainsKey(part);
        }

        public void SetPartColor(string part, Color color)
        {
            if (string.IsNullOrWhiteSpace(part)) return;
            partColors[part] = Color.FromArgb(255, color.R, color.G, color.B);
        }

        public void ClearPartColors()
        {
            partColors.Clear();
        }

        public void SetGraphicsProfile(SlugcatGraphicsProfile profile, ISpriteCatalog sourceAtlas)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            ProceduralTail previous = tail;
            graphicsProfile = profile;
            atlas = sourceAtlas;
            pendingMeowAnimationTicks = 0;
            pendingMeowBlinkTicks = 0;
            pendingMeowLookTicks = 0;
            meowBlinkTicks = 0;
            meowLookTicks = 0;
            pendingSpearmasterMeowWiggle = false;
            spearmasterMeowSecondPhaseTicks = 0;
            tail = new ProceduralTail(slugcat.BodyChunks[1].Position, profile.Tail);
            if (previous != null && previous.Segments.Length == tail.Segments.Length)
            {
                for (int i = 0; i < tail.Segments.Length; i++)
                {
                    tail.Segments[i].Position = previous.Segments[i].Position;
                    tail.Segments[i].LastPosition = previous.Segments[i].LastPosition;
                    tail.Segments[i].Velocity = previous.Segments[i].Velocity;
                }
            }

            extensions = SlugcatGraphicsExtensionFactory.Create(profile, slugcat, atlas);
            int count = tail.Segments.Length;
            renderPose.Tail = new Vec2[count];
            renderPose.TailLast = new Vec2[count];
            renderPose.TailCurrent = new Vec2[count];
            renderPose.TailRadii = new double[count];
            int extraCount = 0;
            for (int i = 0; i < extensions.Length; i++) extraCount += extensions[i].SpriteCount;
            renderPose.ExtraParts = new ExtraGraphicsPartPose[extraCount];
            for (int i = 0; i < extraCount; i++) renderPose.ExtraParts[i] = new ExtraGraphicsPartPose();
        }

        public void SetVisualProfile(SlugcatVisualProfile profile, ISpriteCatalog sourceAtlas)
        {
            SetGraphicsProfile(profile, sourceAtlas);
        }

        private void UpdateSpearmasterMeowWiggle()
        {
            if (pendingSpearmasterMeowWiggle)
            {
                pendingSpearmasterMeowWiggle = false;
                spearmasterMeowHorizontal = -slugcat.State.Facing * 2.0;
                for (int i = 0; i < tail.Segments.Length; i++)
                {
                    // DLL: Random.Range(3, 6) / 2f * (i - 1) * 1.5f.
                    // Negate Y because desktop simulation points downward.
                    double originalY = graphicsRandom.Next(3, 6) / 2.0 *
                        (i - 1) * 1.5;
                    tail.Segments[i].Velocity = new Vec2(
                        spearmasterMeowHorizontal, -originalY);
                }
                // DLL delay is Random.Range(80, 140) milliseconds. The pet
                // simulation advances at 25 ms per fixed tick.
                spearmasterMeowSecondPhaseTicks = Math.Max(1,
                    (int)Math.Round(graphicsRandom.Next(80, 141) /
                        (SimulationConstants.LogicStepSeconds * 1000.0)));
                return;
            }

            if (spearmasterMeowSecondPhaseTicks <= 0) return;
            spearmasterMeowSecondPhaseTicks--;
            if (spearmasterMeowSecondPhaseTicks > 0) return;
            for (int i = 0; i < tail.Segments.Length; i++)
            {
                // DLL second phase: -Random.Range(4, 8) / 3f *
                // (i - 1) * 1.5f; negate for desktop Y.
                double originalY = -graphicsRandom.Next(4, 8) / 3.0 *
                    (i - 1) * 1.5;
                tail.Segments[i].Velocity = new Vec2(
                    spearmasterMeowHorizontal, -originalY);
            }
        }

        private void UpdateMeowFaceAnimation()
        {
            if (pendingMeowAnimationTicks <= 0) return;
            pendingMeowAnimationTicks--;
            if (pendingMeowAnimationTicks > 0) return;
            meowBlinkTicks = Math.Max(meowBlinkTicks, pendingMeowBlinkTicks);
            meowLookTicks = Math.Max(meowLookTicks, pendingMeowLookTicks);
            pendingMeowBlinkTicks = 0;
            pendingMeowLookTicks = 0;
        }

        // Called after Player/PhysicalObject update, matching GraphicsModule.Update.
        public void Step(AttentionSystem attention, DesktopCollisionWorld world)
        {
            Step(attention, attention.Target, false, world);
        }

        public void Step(AttentionSystem attention, Vec2 originalAttentionTarget,
            bool isMouseAttentionActive, DesktopCollisionWorld world)
        {
            lastBreath = breath;
            breath += slugcat.State.Animation == AnimationIndex.Sleep
                ? 0.0125
                : 1.0 / MathUtil.Lerp(60.0, 15.0, Math.Pow(slugcat.State.AerobicLevel, 1.5));
            lastLookDirection = lookDirection;
            lastOriginalLookDirection = originalLookDirection;
            originalLookDirection = (originalAttentionTarget - head.Position).Normalized;
            // PlayerGraphics.Update assigns Custom.DirVec(head.pos,
            // mostInterestingLookPoint) directly each logic tick. Keep the
            // original's smooth appearance in BuildPose via timeStacker, but
            // do not add multi-tick target smoothing before that interpolation.
            lookDirection = (attention.Target - head.Position).Normalized;
            UpdateMeowFaceAnimation();
            if (meowLookTicks > 0)
            {
                // Unity/Rain World uses positive Y for up; desktop simulation
                // uses negative Y, represented by Vec2.Up.
                originalLookDirection = Vec2.Up;
                lookDirection = Vec2.Up;
                meowLookTicks--;
            }
            mouseAttentionActive = isMouseAttentionActive && slugcat.State.Conscious &&
                !slugcat.State.Dead && slugcat.State.StunCounter < 1;
            if (!slugcat.State.Conscious)
            {
                // PlayerGraphics clears objectLooker and zeroes lookDirection
                // whenever Creature.Consious is false.
                originalLookDirection = Vec2.Zero;
                lookDirection = Vec2.Zero;
                blink = 10;
            }
            blink--;
            if (blink < -graphicsRandom.Next(2, 1800))
            {
                int blinkUpper = graphicsRandom.Next(3, 10);
                blink = blinkUpper <= 3 ? 3 : graphicsRandom.Next(3, blinkUpper);
            }
            if (slugcat.State.Animation == AnimationIndex.Sleep)
                blink = Math.Max(2, blink);
            blink = Math.Max(blink, meowBlinkTicks);
            blink = Math.Max(blink, slugcat.State.ImpactBlinkTicks);
            if (meowBlinkTicks > 0) meowBlinkTicks--;
            lastLegsDirection = legsDirection;

            if (slugcat.State.BodyMode == BodyModeIndex.Stand && slugcat.LastInput.X != 0)
                spearDirection = MathUtil.Clamp(
                    spearDirection + slugcat.LastInput.X * 0.1, -1.0, 1.0);
            else
                spearDirection = MathUtil.MoveTowards(spearDirection, 0.0, 0.05);
            if (slugcat.State.BodyMode == BodyModeIndex.Stand &&
                slugcat.LastInput.X != 0 && slugcat.State.AnimationFrame == 0 &&
                previousAnimationFrame > 0)
                leftFoot = !leftFoot;
            previousAnimationFrame = slugcat.State.AnimationFrame;

            for (int i = 0; i < 2; i++)
            {
                drawPositions[i, 1] = drawPositions[i, 0];
                drawPositions[i, 0] = slugcat.BodyChunks[i].Position;
            }
            lastWallClimbBlend = wallClimbBlend;
            wallClimbBlend = AdvanceWallClimbBlend(wallClimbBlend,
                slugcat.State.BodyMode == BodyModeIndex.WallClimb);
            ApplyOriginalBodyModeOffsets();

            bool noChunkContact = !slugcat.BodyChunks[0].ContactFloor &&
                !slugcat.BodyChunks[0].ContactLeft && !slugcat.BodyChunks[0].ContactRight &&
                !slugcat.BodyChunks[1].ContactFloor &&
                !slugcat.BodyChunks[1].ContactLeft && !slugcat.BodyChunks[1].ContactRight;
            if (slugcat.State.BodyMode == BodyModeIndex.Default &&
                slugcat.State.Animation == AnimationIndex.None && noChunkContact)
                airborneCounter += slugcat.BodyChunks[0].Velocity.Length;
            else
                airborneCounter = 0.0;

            Vec2 upper = drawPositions[0, 0];
            Vec2 lower = drawPositions[1, 0];
            // In Rain World, BodyChunk velocity and per-tick displacement use
            // the same horizontal scale. Size-compensated desktop locomotion
            // deliberately separates them, so procedural parts must inherit
            // the host chunk's actual X displacement or they visibly trail it.
            Vec2 chestGraphicsVelocity = new Vec2(
                slugcat.BodyChunks[0].Position.X -
                    slugcat.BodyChunks[0].LastPosition.X,
                slugcat.BodyChunks[0].Velocity.Y);
            Vec2 hipsGraphicsVelocity = new Vec2(
                slugcat.BodyChunks[1].Position.X -
                    slugcat.BodyChunks[1].LastPosition.X,
                slugcat.BodyChunks[1].Velocity.Y);
            if (wallClimbBlend > 0.0)
            {
                chestGraphicsVelocity = upper - drawPositions[0, 1];
                hipsGraphicsVelocity = lower - drawPositions[1, 1];
            }
            Vec2 bodyUp = (upper - lower).Normalized;
            if (bodyUp.LengthSquared < 0.1) bodyUp = Vec2.Up;

            if (slugcat.State.BodyMode == BodyModeIndex.Stand)
            {
                if (slugcat.LastInput.X == 0) head.Velocity -= lookDirection * 0.5;
            }
            else
            {
                head.Velocity += lookDirection;
            }

            // Keep the original PlayerGraphics time response. Rendering scales
            // the tail spatially, while its procedural direction-change cadence
            // continues to use the canonical BodyChunk velocity.
            tail.Step(upper, lower, slugcat.BodyChunks[1].Position,
                slugcat.BodyChunks[1].Velocity,
                slugcat.State.Facing, slugcat.State.BodyMode, world,
                slugcat.SizeMovementScale);
            UpdateSpearmasterMeowWiggle();

            SpearmasterAbilityController extraction =
                slugcat.AbilityController as SpearmasterAbilityController;
            if (extraction != null)
            {
                if (tail.Segments.Length > 2)
                {
                    extraction.SetTailNeedlePosition(tail.Segments[2].Position);
                    for (int i = 0; i < slugcat.Spears.Count; i++)
                    {
                        if (!slugcat.Spears[i].HasUmbilical) continue;
                        slugcat.Spears[i].SetConnectionAnchor(
                            tail.Segments[2].Position);
                        slugcat.Spears[i].SetConnectionScale(
                            slugcat.SizeMovementScale);
                    }
                }
                head.Velocity += extraction.ConsumeGraphicsHeadImpulse();
                if (extraction.SpearProgress > 0.1) blink = Math.Max(blink, 5);
            }
            head.Update();
            world.PushOutOfTerrain(head, slugcat.BodyChunks[0].Position);
            Vec2 neckDirection = bodyUp * 3.0;
            // PlayerGraphics skips the adult crawl neck widening for RenderAsPup.
            if (slugcat.State.BodyMode == BodyModeIndex.Crawl && !slugcat.PupAppearance)
                neckDirection.X *= 2.5;
            Vec2 headTarget = Vec2.Lerp(upper, lower, 0.2) + neckDirection;
            headTargetPosition = headTarget;
            head.ConnectToPoint(headTarget, 3.0, false, 0.2,
                chestGraphicsVelocity, 0.7, 0.1);

            legs.Update();
            world.PushOutOfTerrain(legs, slugcat.BodyChunks[1].Position);
            bool grounded = slugcat.BodyChunks[1].ContactFloor;
            Vec2 legsTarget = grounded
                ? slugcat.BodyChunks[1].Position + new Vec2(legsDirection.X * 8.0, -1.0)
                : slugcat.BodyChunks[1].Position + new Vec2(legsDirection.X * 8.0, 2.0);
            legsTargetPosition = legsTarget;
            legs.ConnectToPoint(legsTarget, grounded ? 5.0 : 4.0, false, 0.25,
                new Vec2(hipsGraphicsVelocity.X, 10.0), 0.5, 0.1);
            if (grounded)
            {
                if (slugcat.BodyChunks[1].ContactLeft) legsDirection.X += 1.0;
                if (slugcat.BodyChunks[1].ContactRight) legsDirection.X -= 1.0;
                legsDirection.Y += 1.0;
            }
            else
            {
                legsDirection += slugcat.BodyChunks[1].Velocity * 0.01;
                legsDirection.Y += 0.05;
            }
            legsDirection = legsDirection.Normalized;

            for (int i = 0; i < 2; i++)
            {
                Vec2 armConnection = wallClimbBlend > 0.0
                    ? upper : slugcat.BodyChunks[0].Position;
                Vec2 armRotationChunk = wallClimbBlend > 0.0
                    ? lower : slugcat.BodyChunks[1].Position;
                arms[i].Step(slugcat, armConnection, armRotationChunk, chestGraphicsVelocity,
                    world, i == 0 ? null : arms[0], airborneCounter);
            }
            SpearmasterAbilityController spearAbility = extraction;
            if (spearAbility != null && spearAbility.HeldSpear != null)
            {
                int hand = spearAbility.HeldHand;
                if (!arms[hand].MovementEngagedThisTick &&
                    slugcat.State.Animation != AnimationIndex.Sleep)
                {
                    Vec2 relative = OriginalHeldItemHandTarget(hand);
                    if (spearDirection != 0.0 &&
                        slugcat.State.BodyMode == BodyModeIndex.Stand)
                    {
                        Vec2 standingTarget = DegreesToScreenDirection(
                            180.0 + (hand == 0 ? -1.0 : 1.0) * 8.0 +
                            slugcat.LastInput.X * 4.0) * 12.0;
                        double frameCycle = slugcat.State.AnimationFrame / 6.0 *
                            Math.PI * 2.0;
                        standingTarget.Y -= Math.Sin(frameCycle) * 2.0;
                        standingTarget.X -= Math.Cos(
                            (slugcat.State.AnimationFrame + (!leftFoot ? 6 : 0)) /
                            12.0 * Math.PI * 2.0) * 4.0 * slugcat.LastInput.X;
                        standingTarget.X += slugcat.LastInput.X * 2.0;
                        relative = Vec2.Lerp(relative, standingTarget,
                            Math.Abs(spearDirection));
                    }
                    arms[hand].Mode = LimbMode.HuntRelativePosition;
                    arms[hand].RelativeHuntPosition = relative;
                    arms[hand].GripSurfaceId = 0;
                    arms[hand].RetractCounter = Math.Max(0,
                        arms[hand].RetractCounter - 10);
                }

                Vec2 heldDirection = GetHeldSpearDirection(
                    spearAbility.HeldSpear, hand);
                if (slugcat.State.BodyMode == BodyModeIndex.Stand)
                {
                    spearAbility.HeldSpear.SetOverlap(
                        (spearDirection > -0.4 && hand == 0) ||
                        (spearDirection < 0.4 && hand == 1));
                }
                spearAbility.HeldSpear.HoldAt(arms[hand].End.Position,
                    heldDirection, arms[hand].End.Velocity);
                spearAbility.HeldSpear.SetConnectionAnchor(
            tail.Segments.Length > 2 ? tail.Segments[2].Position :
            slugcat.BodyChunks[1].Position);
        spearAbility.HeldSpear.SetConnectionScale(
            slugcat.SizeMovementScale);
            }
            else if (spearAbility != null && spearAbility.ThrowFollowTicks > 0 &&
                spearAbility.ThrownSpear != null && slugcat.State.Conscious)
            {
                int hand = spearAbility.HeldHand;
                DesktopSpear thrown = spearAbility.ThrownSpear;
                arms[hand].Mode = LimbMode.HuntAbsolutePosition;
                arms[hand].AbsoluteHuntPosition = thrown.Chunk.Position;
                arms[hand].GripSurfaceId = 0;
                Vec2 direction = MathUtil.Direction(
                    arms[hand].End.Position, thrown.Chunk.Position);
                if (Vec2.Distance(arms[hand].End.Position,
                    thrown.Chunk.Position) < 40.0)
                    arms[hand].End.Position = thrown.Chunk.Position;
                else
                    arms[hand].End.Velocity += direction * 6.0;
                arms[1 - hand].End.Velocity -= direction * 3.0;
                spearAbility.AdvanceThrowFollowThrough();
            }
            if (slugcat.State.Animation == AnimationIndex.Sleep)
            {
                Vec2 center = (upper + lower) * 0.5;
                head.Position = Vec2.Lerp(head.Position,
                    center + new Vec2(slugcat.State.Facing * 5.0, 3.0), 0.35);
                tail.CurlAround(lower, slugcat.State.Facing, 1.0);
            }
            for (int i = 0; i < extensions.Length; i++)
                extensions[i].Step(slugcat, lookDirection);
        }

        // SlugcatHand.Update's normal one-hand grasp pose. While eatCounter falls
        // from 40 to 20, the original scales this target from the ordinary held
        // position toward the raised eating position; values clamp after 20.
        public void SetEdibleHandPose(int handIndex, int eatCounter)
        {
            if (handIndex < 0 || handIndex >= arms.Length)
                throw new ArgumentOutOfRangeException("handIndex");
            Limb hand = arms[handIndex];
            if (slugcat.State.BodyMode == BodyModeIndex.Crawl)
            {
                if (!hasCrawlEdibleStart[handIndex] || eatCounter >= 40)
                {
                    crawlEdibleStart[handIndex] = hand.End.Position;
                    hasCrawlEdibleStart[handIndex] = true;
                }
                double mouthProgress = MathUtil.InverseLerp(40.0, 20.0,
                    eatCounter);
                Vec2 mouthTarget = drawPositions[0, 0];
                hand.Mode = LimbMode.HuntAbsolutePosition;
                hand.AbsoluteHuntPosition = Vec2.Lerp(
                    crawlEdibleStart[handIndex], mouthTarget, mouthProgress);
                hand.TargetPosition = hand.AbsoluteHuntPosition;
                hand.GripSurfaceId = 0;
                hand.RetractCounter = Math.Max(0, hand.RetractCounter - 10);
                return;
            }
            hasCrawlEdibleStart[handIndex] = false;
            double scale = 1.0;
            double verticalRaise = 0.0;
            double horizontalSpread = 1.0;
            if (eatCounter < 40)
            {
                double progress = MathUtil.InverseLerp(40.0, 20.0, eatCounter);
                scale = MathUtil.Lerp(0.9, 0.7, progress);
                verticalRaise = MathUtil.Lerp(2.0, 4.0, progress);
                horizontalSpread = MathUtil.Lerp(1.0, 1.2, progress);
            }
            Vec2 relative = OriginalHeldItemHandTarget(handIndex);
            hand.Mode = LimbMode.HuntRelativePosition;
            hand.RelativeHuntPosition = new Vec2(
                relative.X * scale * horizontalSpread,
                relative.Y * scale - verticalRaise);
            hand.GripSurfaceId = 0;
            hand.RetractCounter = Math.Max(0, hand.RetractCounter - 10);
        }

        // SlugcatHand.Update uses the normal -20/+20 hand spread for an adult
        // grasp, but the MSC Slugpup branch instead keeps either grasp at
        // Player.ThrowDirection * 3.  This is a source pose rule, not a
        // size multiplier: it is what makes the pup hold an item close to its
        // compact body.
        private Vec2 OriginalHeldItemHandTarget(int handIndex)
        {
            double x = slugcat.PupAppearance
                ? OriginalThrowDirection() * 3.0
                : -20.0 + 40.0 * handIndex;
            // Rain World's y-up -12 becomes +12 in the desktop y-down space.
            return new Vec2(x, 12.0);
        }

        // Player.ThrowDirection: prefer the current horizontal input while
        // upright/compact, otherwise follow the horizontal chunk ordering.
        private int OriginalThrowDirection()
        {
            double chestMinusHips = slugcat.BodyChunks[0].Position.X -
                slugcat.BodyChunks[1].Position.X;
            if (slugcat.State.BodyMode == BodyModeIndex.Default ||
                Math.Abs(chestMinusHips) < 15.0)
            {
                return slugcat.LastInput.X != 0
                    ? slugcat.LastInput.X
                    : (slugcat.State.Facing == 0 ? 1 : slugcat.State.Facing);
            }
            return chestMinusHips < 0.0 ? -1 : 1;
        }

        // A held item must not replace a crawl hand's low planted pose with the
        // standing relative grasp target. Spearmaster keeps the item at the hand
        // until its delayed toss; standing characters still use SlugcatHand's
        // ordinary one-hand grasp.
        public void SetHeldFoodPose(int handIndex)
        {
            if (handIndex < 0 || handIndex >= arms.Length)
                throw new ArgumentOutOfRangeException("handIndex");
            if (slugcat.State.BodyMode == BodyModeIndex.Crawl) return;
            SetEdibleHandPose(handIndex, 40);
        }

        // PlayerGraphics.BiteFly runs before PlayerGraphics.Update in Rain World.
        // GameLoop updates graphics first, so apply the already-integrated head
        // impulse and the post-decrement blink value here to preserve the same
        // visible bite frame.
        public void ApplyEdibleBiteAfterGraphicsStep(int handIndex)
        {
            if (handIndex < 0 || handIndex >= arms.Length)
                throw new ArgumentOutOfRangeException("handIndex");
            Vec2 impulse = MathUtil.Direction(head.Position,
                arms[handIndex].End.Position) * 2.0;
            head.Position += impulse;
            head.Velocity += impulse * head.AirFriction;
            drawPositions[0, 0].Y -= 1.0;
            arms[handIndex].End.Position = drawPositions[0, 0];
            arms[handIndex].End.LastPosition = drawPositions[0, 0];
            blink = Math.Max(blink, 4);
        }

        private Vec2 GetHeldSpearDirection(DesktopSpear spear, int hand)
        {
            Vec2 direction = MathUtil.Direction(
                slugcat.BodyChunks[0].Position, spear.Chunk.Position) *
                (hand == 0 ? -1.0 : 1.0);
            if (slugcat.State.Animation != AnimationIndex.HangFromBeam)
                direction = -direction.Perpendicular;
            if (slugcat.State.BodyMode == BodyModeIndex.Crawl)
            {
                direction = MathUtil.Direction(slugcat.BodyChunks[1].Position,
                    Vec2.Lerp(spear.Chunk.Position,
                        slugcat.BodyChunks[0].Position, 0.8));
            }
            else if (slugcat.State.Animation == AnimationIndex.ClimbOnBeam)
            {
                direction.Y = -Math.Abs(direction.Y);
                direction = MathUtil.SlerpDirection(direction,
                    MathUtil.Direction(slugcat.BodyChunks[1].Position,
                        slugcat.BodyChunks[0].Position), 0.75);
            }
            else
            {
                double phase = (slugcat.State.AnimationFrame + (leftFoot ? 9 : 3)) /
                    12.0 * Math.PI * 2.0;
                double degrees = (80.0 + Math.Cos(phase) * 4.0 * spearDirection) *
                    spearDirection;
                direction = MathUtil.SlerpDirection(direction,
                    DegreesToScreenDirection(degrees), Math.Abs(spearDirection));
            }
            return direction.LengthSquared > 0.000001
                ? direction.Normalized : new Vec2(slugcat.State.Facing, 0.0);
        }

        private static Vec2 DegreesToScreenDirection(double degrees)
        {
            double radians = degrees * Math.PI / 180.0;
            return new Vec2(Math.Sin(radians), -Math.Cos(radians));
        }

        internal static double AdvanceWallClimbBlend(double current, bool wallClimb)
        {
            // Entry remains responsive. On release, retain only the authored
            // graphics pose for five 40 Hz ticks while movement/input state is
            // already free to select its next mode.
            return wallClimb
                ? 1.0
                : MathUtil.MoveTowards(current, 0.0, WallClimbReleasePerTick);
        }

        private void ApplyOriginalBodyModeOffsets()
        {
            int frame = slugcat.State.AnimationFrame;
            int facing = slugcat.State.Facing;
            Vec2 upper = drawPositions[0, 0];
            Vec2 lower = drawPositions[1, 0];
            bool renderAsPup = slugcat.PupAppearance;

            if (renderAsPup)
            {
                // PlayerGraphics.Update moves drawPositions[0, 0] toward the
                // hips before any body-mode offsets.  A normal Player has no
                // NPCStats here, so the DLL evaluates the source expression
                // 0.35 + (0.25 - 0.5 * 0.25) = 0.475.  This is a graphics
                // pose adjustment, not a whole-character scale change.
                upper = Vec2.Lerp(upper, lower, 0.475);
            }
            if (slugcat.State.BodyMode == BodyModeIndex.Stand)
            {
                double cycle = frame / 6.0 * Math.PI * 2.0;
                upper.X += facing * (renderAsPup ? 2.0 : 6.0) *
                    MathUtil.Clamp(Math.Abs(slugcat.BodyChunks[1].Velocity.X) - 0.2,
                        0.0, 1.0);
                upper.Y -= Math.Cos(cycle) * (renderAsPup ? 1.5 : 2.0);
                lower.X -= facing * (1.5 - frame / 6.0) *
                    (renderAsPup ? 0.25 : 1.0);
                lower.Y -= 2.0 + Math.Sin(cycle) * (renderAsPup ? 2.0 : 4.0);
            }
            else if (slugcat.State.BodyMode == BodyModeIndex.Crawl)
            {
                double sin = Math.Sin(frame / 21.0 * Math.PI * 2.0);
                double cos = Math.Cos(frame / 14.0 * Math.PI * 2.0);
                upper.X += cos * facing * 2.0;
                upper.Y += -sin * 1.5 - 3.0;
                double crawlWeight = 1.0 - wallClimbBlend;
                head.Velocity.Y -= (sin * 0.5 + 0.5) * crawlWeight;
                head.Velocity.X += (upper.X < lower.X ? -1.0 : 1.0) * crawlWeight;
                lower.X += -3.0 * sin * facing;
                lower.Y += cos * 1.5 - 7.0;
            }

            if (wallClimbBlend > 0.0)
            {
                // The desktop wall pose stabilizes PlayerGraphics' upright
                // reconstruction. Blend it back to the next authored pose so
                // leaving the wall cannot teleport the rendered torso.
                Vec2 wallLower = drawPositions[1, 0];
                Vec2 wallUpper = wallLower - new Vec2(0.0,
                    slugcat.EffectiveBodyConnectionDistance);
                if (renderAsPup)
                    wallUpper = Vec2.Lerp(wallUpper, wallLower, 0.475);
                wallUpper.Y -= 2.0;
                wallUpper.X -= facing *
                    (slugcat.BodyChunks[1].ContactFloor ? 3.0 : 5.0);
                upper = Vec2.Lerp(upper, wallUpper, wallClimbBlend);
                lower = Vec2.Lerp(lower, wallLower, wallClimbBlend);
                legsDirection.Y += wallClimbBlend;
                head.Velocity.Y += facing * 5.0 * wallClimbBlend;
            }
            if (slugcat.State.Animation == AnimationIndex.Sleep)
            {
                Vec2 middle = (upper + lower) * 0.5;
                upper = Vec2.Lerp(upper, middle, 0.35);
                lower = Vec2.Lerp(lower, middle, 0.35);
            }
            drawPositions[0, 0] = upper;
            drawPositions[1, 0] = lower;
        }

        public SlugcatPose BuildPose(double interpolation, AttentionSystem attention)
        {
            return BuildPose(interpolation, attention, 0);
        }

        public SlugcatPose BuildPose(double interpolation, AttentionSystem attention, long simulationTick)
        {
            return BuildPose(interpolation, attention, simulationTick, true);
        }

        public SlugcatPose BuildPose(double interpolation, AttentionSystem attention,
            long simulationTick, bool includeDebugText)
        {
            double timeStacker = MathUtil.Clamp01(interpolation);
            SlugcatPose pose = renderPose;
            pose.SimulationTick = simulationTick;
            pose.TimeStacker = timeStacker;
            pose.SelectedSlugcat = slugcat.SelectedSlugcat.Id;
            pose.RenderAsPup = slugcat.PupAppearance;
            SlugcatVisualProfile compatibilityProfile =
                SlugcatVisualProfiles.FromGraphics(graphicsProfile);
            pose.CurrentSkin = compatibilityProfile.Skin;
            pose.OriginalSlugcatId = compatibilityProfile.ResolveOriginalSlugcatId(
                slugcat.Appearance);
            pose.VisualProfileName = graphicsProfile.DisplayName;
            pose.BaseSpriteCount = graphicsProfile.BaseSpriteCount;
            pose.ExtraSpriteCount = graphicsProfile.ExtraSpriteCount;
            pose.GraphicsExtensions = includeDebugText
                ? (graphicsProfile.ExtensionNames.Length == 0
                    ? "none" : string.Join(", ", graphicsProfile.ExtensionNames))
                : string.Empty;
            pose.TailProfileName = graphicsProfile.Tail.Name;
            pose.TailRootRadius = graphicsProfile.Tail.RootRadius;
            pose.VisualBodyColor = GetPartColor("Body");
            pose.VisualEyeColor = GetPartColor("Face");
            pose.VisualHeadColor = GetPartColor("Head");
            pose.VisualArmColor = GetPartColor("Arms");
            pose.VisualHipsColor = GetPartColor("Hips");
            pose.VisualLegsColor = GetPartColor("Legs");
            pose.VisualTailColor = GetPartColor("Tail");
            pose.HasCustomBodyColor = HasCustomPartColor("Body");
            pose.HasCustomFaceColor = HasCustomPartColor("Face");
            pose.HasCustomHeadColor = HasCustomPartColor("Head");
            pose.HasCustomArmsColor = HasCustomPartColor("Arms");
            pose.HasCustomHipsColor = HasCustomPartColor("Hips");
            pose.HasCustomLegsColor = HasCustomPartColor("Legs");
            pose.HasCustomTailColor = HasCustomPartColor("Tail");
            pose.HasCustomFaceScarColor = HasCustomPartColor("FaceScar");
            pose.HasCustomGillsColor = HasCustomPartColor("Gills");
            pose.HasCustomTailSpecklesColor = HasCustomPartColor("TailSpeckles");
            pose.HasCustomAscensionColor = HasCustomPartColor("Ascension");
            pose.HasCustomPixelColor = HasCustomPartColor("Pixel");
            pose.BodyElement = graphicsProfile.BodyElement;
            pose.HipsElement = graphicsProfile.HipsElement;
            pose.VisualBodyScale = compatibilityProfile.ResolveBodyScale(slugcat.Appearance);
            pose.VisualBodyScaleY = slugcat.PupAppearance ? 0.5 : 1.0;
            pose.VisualHipsScale = compatibilityProfile.ResolveHipsScale(slugcat.Appearance);
            pose.VisualHeadScale = graphicsProfile.HeadScale;
            pose.ArmShoulderScale = graphicsProfile.ArmShoulderScale;
            if (includeDebugText)
            {
                pose.MovementProfileDebug = string.Format("run:{0:0.##} weight:{1:0.##} throw:{2:0.##} pole:{3:0.##} corridor:{4:0.##}",
                    slugcat.SelectedSlugcat.Movement.RunSpeedFactor,
                    slugcat.SelectedSlugcat.Movement.BodyWeightFactor,
                    slugcat.SelectedSlugcat.Movement.ThrowingSkill,
                    slugcat.SelectedSlugcat.Movement.PoleClimbSpeedFactor,
                    slugcat.SelectedSlugcat.Movement.CorridorClimbSpeedFactor);
                pose.AbilityDebug = slugcat.AbilityController.DebugState;
            }
            else
            {
                pose.MovementProfileDebug = pose.AbilityDebug = string.Empty;
            }
            for (int i = 0; i < 2; i++)
            {
                pose.ChunkLast[i] = slugcat.BodyChunks[i].LastPosition;
                pose.ChunkCurrent[i] = slugcat.BodyChunks[i].Position;
                pose.ChunkRender[i] = slugcat.BodyChunks[i].RenderPosition(timeStacker);
                pose.DrawLast[i] = drawPositions[i, 1];
                pose.DrawCurrent[i] = drawPositions[i, 0];
            }
            // Terrain resolution occurs after the physics tick has recorded the
            // previous position. Interpolating that pre-resolution Y would make
            // the hips hover for part of each desktop frame, especially after a
            // character-scale change. Player grounding belongs to either body
            // chunk, so transfer the resolved supporting surface to the hips
            // render anchor without changing the simulated chunks themselves.
            BodyChunk supportingChunk = slugcat.BodyChunks[1].ContactFloor
                ? slugcat.BodyChunks[1]
                : (slugcat.BodyChunks[0].ContactFloor ? slugcat.BodyChunks[0] : null);
            if (supportingChunk != null)
            {
                pose.ChunkRender[1].Y = supportingChunk.SupportingSurfaceTop -
                    slugcat.BodyChunks[1].Radius;
            }
            pose.Chest = Vec2.Lerp(drawPositions[0, 1], drawPositions[0, 0], timeStacker);
            pose.Hips = Vec2.Lerp(drawPositions[1, 1], drawPositions[1, 0], timeStacker);
            pose.BodyUp = (pose.Chest - pose.Hips).Normalized;
            if (pose.BodyUp.LengthSquared < 0.1) pose.BodyUp = Vec2.Up;
            pose.BodyRight = pose.BodyUp.Perpendicular;
            pose.HeadLast = head.LastPosition;
            pose.HeadCurrent = head.Position;
            pose.Head = head.RenderPosition(timeStacker);
            pose.HeadTarget = headTargetPosition;
            pose.HeadVelocity = head.Velocity;
            pose.LookDirection = Vec2.Lerp(lastLookDirection, lookDirection, timeStacker);
            pose.OriginalLookDirection = Vec2.Lerp(lastOriginalLookDirection,
                originalLookDirection, timeStacker);
            pose.MouseAttentionActive = mouseAttentionActive;
            pose.HeadDirection = (pose.Head - Vec2.Lerp(pose.Hips, pose.Chest, 0.5)).Normalized;
            pose.LegsLast = legs.LastPosition;
            pose.LegsCurrent = legs.Position;
            pose.Legs = legs.RenderPosition(timeStacker);
            pose.LegsDirection = Vec2.Lerp(lastLegsDirection, legsDirection, timeStacker).Normalized;
            pose.Facing = slugcat.State.Facing;
            pose.Animation = slugcat.State.Animation;
            pose.BodyMode = slugcat.State.BodyMode;
            pose.WallClimbBlend = MathUtil.Lerp(lastWallClimbBlend,
                wallClimbBlend, timeStacker);
            pose.AnimationFrame = slugcat.State.AnimationFrame;
            pose.InputX = slugcat.LastInput.X;
            VirtualInput[] inputHistory = slugcat.Movement.InputHistoryForRead;
            pose.PreviousInputX = inputHistory[1].X;
            pose.InputY = slugcat.LastInput.Y;
            pose.InputJump = slugcat.LastInput.Jump;
            pose.Conscious = slugcat.State.Conscious;
            pose.Dead = slugcat.State.Dead;
            pose.Blink = blink > 0;
            pose.IsAirborne = !slugcat.State.Grounded &&
                slugcat.State.BodyMode == BodyModeIndex.Default;
            double verticalVelocity = (slugcat.BodyChunks[0].Velocity.Y +
                slugcat.BodyChunks[1].Velocity.Y) * 0.5;
            pose.IsRising = pose.IsAirborne && verticalVelocity < 0.0;
            pose.IsFalling = pose.IsAirborne && verticalVelocity >= 0.0;
            pose.AirborneCounter = airborneCounter;
            pose.AirMovementContribution[0] = slugcat.Movement.LastAirMovementContribution[0];
            pose.AirMovementContribution[1] = slugcat.Movement.LastAirMovementContribution[1];
            pose.AirHorizontalVelocityBefore[0] = slugcat.Movement.LastAirHorizontalVelocityBefore[0];
            pose.AirHorizontalVelocityBefore[1] = slugcat.Movement.LastAirHorizontalVelocityBefore[1];
            pose.AirHorizontalVelocityAfter[0] = slugcat.Movement.LastAirHorizontalVelocityAfter[0];
            pose.AirHorizontalVelocityAfter[1] = slugcat.Movement.LastAirHorizontalVelocityAfter[1];
            pose.AirControlBranch = slugcat.Movement.LastAirControlBranch;
            pose.IsStunned = slugcat.State.IsStunned;
            pose.StunCounter = slugcat.State.StunCounter;
            pose.InitialStunValue = slugcat.State.InitialStunValue;
            pose.Standing = slugcat.State.Standing;
            TerrainImpactData impact = slugcat.LastTerrainImpact;
            pose.TerrainImpactSequence = slugcat.TerrainImpactSequence;
            pose.ImpactBodyChunk = impact.BodyChunkIndex;
            pose.PreImpactVelocity = impact.PreImpactVelocity;
            pose.PostImpactVelocity = impact.PostImpactVelocity;
            pose.ImpactDirection = impact.ImpactDirection;
            pose.ImpactCollisionNormal = impact.CollisionNormal;
            pose.ImpactSpeed = impact.ImpactSpeed;
            pose.ImpactSurfaceId = impact.SurfaceId;
            pose.ImpactSurfaceKind = impact.SurfaceKind;
            pose.ImpactFirstContact = impact.FirstContact;
            pose.TerrainImpactTriggered = impact.TerrainImpactTriggered;
            pose.CalculatedImpactStun = impact.CalculatedStun;
            pose.AppliedImpactStun = impact.AppliedStun;
            pose.ImpactWasOriginallyLethal = impact.WasOriginallyLethal;
            pose.ImpactSafetyOverrideApplied = impact.SafetyOverrideApplied;
            pose.DesktopImpactResult = impact.DesktopResult;
            pose.ImpactStunDeadlineTick = impact.ImpactStunDeadlineTick;
            pose.ImpactCausedDeath = impact.CausedDeath;
            pose.Breath = 0.5 + 0.5 * Math.Sin(MathUtil.Lerp(lastBreath, breath, timeStacker) * Math.PI * 2.0);
            pose.LandingCompression = slugcat.State.LandingCompression;
            for (int i = 0; i < 2; i++)
            {
                pose.HandLast[i] = arms[i].End.LastPosition;
                pose.HandCurrent[i] = arms[i].End.Position;
                pose.Hands[i] = arms[i].RenderPosition(timeStacker);
                pose.HandTargets[i] = arms[i].TargetPosition;
                pose.ArmConnectionLast[i] = arms[i].LastConnectionPosition;
                pose.ArmConnectionCurrent[i] = arms[i].ConnectionPosition;
                pose.ArmConnections[i] = Vec2.Lerp(arms[i].LastConnectionPosition,
                    arms[i].ConnectionPosition, timeStacker);
                pose.ArmMaxLengths[i] = arms[i].Length;
                pose.ArmRetractCounters[i] = arms[i].RetractCounter;
                pose.ArmModes[i] = arms[i].Mode;
                pose.ArmGripSurfaceIds[i] = arms[i].GripSurfaceId;
                pose.ArmVisible[i] = arms[i].Mode != LimbMode.Retracted;
                pose.Elbows[i] = arms[i].ComputeJoint(pose.Chest, pose.Hands[i], timeStacker);
                double side = i == 0 ? -2.0 : 2.0;
                Vec2 lastBodyUp = (drawPositions[0, 1] - drawPositions[1, 1]).Normalized;
                if (lastBodyUp.LengthSquared < 0.1) lastBodyUp = Vec2.Up;
                Vec2 currentBodyUp = (drawPositions[0, 0] - drawPositions[1, 0]).Normalized;
                if (currentBodyUp.LengthSquared < 0.1) currentBodyUp = Vec2.Up;
                pose.FootLast[i] = pose.LegsLast + lastBodyUp.Perpendicular * side;
                pose.FootCurrent[i] = pose.LegsCurrent + currentBodyUp.Perpendicular * side;
                pose.Feet[i] = Vec2.Lerp(pose.FootLast[i], pose.FootCurrent[i], timeStacker);
                pose.FootTargets[i] = legsTargetPosition;
                pose.Knees[i] = Vec2.Lerp(pose.Hips, pose.Feet[i], 0.5);
            }
            TailSegment[] segments = tail.Segments;
            for (int i = 0; i < segments.Length; i++)
            {
                pose.TailLast[i] = segments[i].LastPosition;
                pose.TailCurrent[i] = segments[i].Position;
                pose.Tail[i] = segments[i].RenderPosition(timeStacker);
                double stretched = MathUtil.Lerp(segments[i].LastStretched, segments[i].Stretched, timeStacker);
                pose.TailRadii[i] = segments[i].Radius * stretched;
            }
            // Size scaling must use the interpolated physical hips chunk.
            // Chest/Hips include authored walk-cycle offsets; using their
            // average as the scale origin turns those local offsets into a
            // second whole-character bob whenever the selected scale is not
            // the 2.2x reference size. Anchoring to the physical hips also
            // keeps its proportionally scaled collision bottom on the surface.
            pose.CharacterOrigin = pose.ChunkRender[1];
            pose.CharacterRenderScale = SimulationConstants.CharacterRenderScale;
            pose.TailRoot = (pose.Hips * 3.0 + pose.Chest) / 4.0;
            OriginalFaceState face = SlugcatSpriteMath.ResolveOriginalFaceState(pose);
            pose.SelectedFaceElement = face.FaceElement;
            pose.FacePosition = face.FacePosition;
            pose.FaceRotation = face.FaceRotation;
            pose.FaceScaleX = face.FaceScaleX;
            pose.FaceSelectionReason = face.Reason;
            pose.HeadElement = face.HeadElement;
            pose.HeadSpritePosition = face.HeadPosition;
            pose.HeadRotation = face.HeadRotation;
            pose.HeadScaleX = face.HeadScaleX;
            pose.TailRenderMode = "OriginalTriangleMesh";
            pose.TailMeshVertexCount = 15;
            for (int i = 0; i < 2; i++)
            {
                pose.ArmShoulders[i] = SlugcatSpriteMath.ComputeArmShoulder(pose, i);
                pose.ArmDirections[i] = (pose.ArmShoulders[i] - pose.Hands[i]).Normalized;
                pose.ArmRotations[i] = SlugcatSpriteMath.ComputeArmRotation(pose, i);
                pose.ArmScaleY[i] = SlugcatSpriteMath.ComputeArmScaleY(pose, i);
            }
            int extraIndex = 0;
            for (int i = 0; i < extensions.Length; i++)
                extraIndex = extensions[i].BuildPose(pose, extraIndex, timeStacker);
            if (extraIndex != pose.ExtraParts.Length)
                throw new InvalidOperationException("Graphics extension sprite allocation did not match its declared count.");
            pose.UpdateGraphicsBounds();
            return pose;
        }

        public void ApplyMovingSurfaceDelta(Vec2 delta)
        {
            if (delta.LengthSquared < 0.000001) return;
            head.Translate(delta);
            legs.Translate(delta);
            for (int i = 0; i < 2; i++) arms[i].Translate(delta);
            tail.Translate(delta);
            for (int i = 0; i < extensions.Length; i++) extensions[i].Translate(delta);
            for (int i = 0; i < 2; i++)
            {
                drawPositions[i, 0] += delta;
                drawPositions[i, 1] += delta;
            }
        }
    }
}
