using System;
using System.Collections.Generic;
using RainWorldDesktopPet.AI;
using RainWorldDesktopPet.Creature;
using RainWorldDesktopPet.Desktop;
using RainWorldDesktopPet.Graphics;
using RainWorldDesktopPet.Physics;
using RainWorldDesktopPet.RainWorld;

namespace RainWorldDesktopPet.Core
{
    /// <summary>
    /// Optional per-tick extension points for host features that are not part
    /// of the shared simulation (desktop food and Push To Meow). Each method is
    /// called at the exact point in the fixed tick where the feature used to run.
    /// </summary>
    public interface IPetTickHooks
    {
        /// <summary>Start of a fixed tick, before attention and AI.</summary>
        void BeforeTick(PetSimulation simulation);

        /// <summary>May replace the AI's input; only called while the pet is free and commanded to Move.</summary>
        VirtualInput AdjustMoveInput(PetSimulation simulation, VirtualInput input);

        /// <summary>Right after Slugcat.Step.</summary>
        void AfterSlugcatStep(PetSimulation simulation);

        /// <summary>Right before Graphics.Step.</summary>
        void BeforeGraphicsStep(PetSimulation simulation);

        /// <summary>End of a fixed tick.</summary>
        void AfterTick(PetSimulation simulation);
    }

    /// <summary>
    /// One Slugcat's complete simulation: AI, movement, physics, offscreen
    /// recovery and pose. Platform-neutral; the host supplies elapsed time,
    /// pointer samples (via Mouse) and the collision world. Shared by the
    /// Windows GameLoop and the browser host so both run identical ticks.
    /// </summary>
    public sealed class PetSimulation
    {
        private readonly FixedTimeStep fixedTimeStep = new FixedTimeStep(SimulationConstants.LogicStepSeconds);
        private readonly MouseTracker mouse = new MouseTracker();
        private readonly MouseAttentionState mouseAttention = new MouseAttentionState();
        private readonly ParityDiagnostics parityDiagnostics = new ParityDiagnostics();
        private ISpriteCatalog atlas;
        private long simulationTick;
        private int simulationStepsLastFrame;
        private int offscreenTicks;
        private Vec2 lastVisibleCenter;
        private bool hasVisibleCenter;
        private SlugcatSize size = SlugcatSize.Large;

        /// <param name="spawn">Hips position in simulation units.</param>
        /// <param name="aiSeed">Seed for personality and decisions; vary per pet.</param>
        /// <param name="atlas">Sprite metadata, or null for procedural rendering.</param>
        public PetSimulation(DesktopCollisionWorld world, Vec2 spawn, SlugcatId selectedSlugcat,
            int aiSeed, int spawnIndex, ISpriteCatalog atlas)
        {
            if (world == null) throw new ArgumentNullException("world");
            World = world;
            this.atlas = atlas;
            Slugcat = new Slugcat(spawn, selectedSlugcat);
            lastVisibleCenter = Slugcat.Center;
            hasVisibleCenter = true;
            AI = new DesktopPetAI(aiSeed, spawnIndex);
            AI.Attention.SetTarget(AttentionKind.RandomPoint,
                spawn + new Vec2(Slugcat.State.Facing * 60.0, -20.0));
            Graphics = new SlugcatGraphics(Slugcat, Slugcat.SelectedSlugcat.Graphics, atlas);
        }

        public readonly DesktopCollisionWorld World;
        public readonly Slugcat Slugcat;
        public readonly DesktopPetAI AI;
        public readonly SlugcatGraphics Graphics;
        public IPetTickHooks Hooks { get; set; }

        /// <summary>Set by PetCollisionGroup.Add; null means this pet touches no other pets.</summary>
        public PetCollisionGroup CollisionGroup { get; internal set; }

        /// <summary>Feed pointer samples here (MouseTracker.ApplySample) before Advance.</summary>
        public MouseTracker Mouse { get { return mouse; } }
        public MouseAttentionState MouseAttention { get { return mouseAttention; } }
        public ISpriteCatalog Atlas { get { return atlas; } }
        public bool DebugEnabled { get; set; }
        public bool Paused { get; set; }
        public bool CommandSelectionPending { get; set; }
        public double Interpolation { get { return fixedTimeStep.Alpha; } }
        public long SimulationTick { get { return simulationTick; } }
        public int SimulationStepsLastFrame { get { return simulationStepsLastFrame; } }
        public int OffscreenRecoveryCount { get; private set; }
        public SlugcatSize Size { get { return size; } }
        public double VisualSizeMultiplier { get { return SlugcatSizeSettings.Multiplier(size); } }

        /// <summary>
        /// Advances by real elapsed seconds: runs up to three 0.025 s fixed ticks
        /// (MainLoopProcess.RawUpdate policy). <paramref name="now"/> is a
        /// monotonic clock in seconds, used for mouse-attention timestamps.
        /// </summary>
        public void Advance(double elapsed, double now)
        {
            if (Paused)
            {
                mouse.ConsumeClick();
                fixedTimeStep.Reset();
                return;
            }

            Vec2 worldPointer;
            Vec2 visualPointer;
            ResolvePointerSpaces(mouse.Position, Slugcat.Center,
                VisualSizeMultiplier, out worldPointer, out visualPointer);
            Vec2 visualPointerVelocity = mouse.Velocity / VisualSizeMultiplier;
            IPetTickHooks hooks = Hooks;

            fixedTimeStep.AddElapsed(elapsed);
            int steps = 0;
            while (steps < 3 && fixedTimeStep.ConsumeStep())
            {
                if (hooks != null) hooks.BeforeTick(this);
                if (!Slugcat.State.Conscious || Slugcat.State.Dead ||
                    Slugcat.State.StunCounter > 0)
                {
                    mouse.ConsumeClick();
                    mouseAttention.Suppress(now, visualPointer, Graphics.Head.Position);
                }
                else
                {
                    mouseAttention.Update(now, visualPointer, mouse.ConsumeClick(), Graphics.Head.Position);
                }
                VirtualInput input = Slugcat.IsGrabbed
                    ? VirtualInput.Neutral
                    : AI.Step(Slugcat, World, mouse, mouseAttention);
                if (hooks != null && !Slugcat.IsGrabbed && AI.Command == DesktopPetCommand.Move)
                    input = hooks.AdjustMoveInput(this, input);
                input = ApplyCommandSelectionGate(input, CommandSelectionPending);
                Slugcat.Step(input, World, visualPointer, visualPointerVelocity);
                PetCollisionGroup collisions = CollisionGroup;
                if (collisions != null) collisions.ResolveFor(this);
                if (hooks != null) hooks.AfterSlugcatStep(this);
                RecoverFromDesktopEscape();
                if (!Slugcat.State.Conscious || Slugcat.State.Dead ||
                    Slugcat.State.StunCounter > 0)
                    mouseAttention.Suppress(now, visualPointer, Graphics.Head.Position);
                if (DebugEnabled)
                    parityDiagnostics.ObserveSurfaceState(Slugcat, World, input, simulationTick);
                if (hooks != null) hooks.BeforeGraphicsStep(this);
                Graphics.Step(AI.Attention, AI.OriginalAttentionTarget,
                    AI.MouseAttentionActive && Slugcat.State.Conscious &&
                        !Slugcat.State.Dead && Slugcat.State.StunCounter < 1,
                    World);
                if (hooks != null) hooks.AfterTick(this);
                simulationTick++;
                steps++;
            }
            // MainLoopProcess.RawUpdate zeroes myTimeStacker after the third
            // catch-up Update, preventing a stalled desktop from spiralling.
            if (steps == 3) fixedTimeStep.Reset();
            simulationStepsLastFrame = steps;
        }

        /// <summary>Discards accumulated time, e.g. after the host was suspended.</summary>
        public void ResetFrameTiming()
        {
            fixedTimeStep.Reset();
            simulationStepsLastFrame = 0;
        }

        /// <summary>Interpolated pose for rendering, plus collision/debug context.</summary>
        public SlugcatPose BuildPose()
        {
            SlugcatPose pose = Graphics.BuildPose(Interpolation, AI.Attention,
                simulationTick, DebugEnabled);
            pose.CharacterRenderScale = SimulationConstants.CharacterRenderScale *
                VisualSizeMultiplier;
            pose.UpdateGraphicsBounds();
            pose.LogicTicksPerSecond = SimulationConstants.LogicTicksPerSecond;
            pose.LogicStepSeconds = fixedTimeStep.StepSeconds;
            pose.AccumulatorSeconds = fixedTimeStep.AccumulatorSeconds;
            pose.SimulationTimeSeconds = simulationTick * SimulationConstants.LogicStepSeconds;
            pose.SimulationStepsLastFrame = simulationStepsLastFrame;
            pose.MousePosition = mouseAttention.MousePosition;
            pose.MouseDistanceToHead = mouseAttention.DistanceToHead;
            pose.MouseAttentionRadius = mouseAttention.Radius;
            pose.LastRelevantMouseClickTime = mouseAttention.LastRelevantClickTime;
            pose.TimeSinceRelevantMouseClick = mouseAttention.TimeSinceRelevantClick;
            pose.MouseAttentionTimeout = mouseAttention.TimeoutSeconds;
            pose.MouseAttentionActive = mouseAttention.IsActive;
            MonitorInfo currentMonitor = World.FindMonitor(Slugcat.Center);
            pose.CurrentMonitorName = currentMonitor.Name;
            pose.CurrentMonitorId = currentMonitor.TerrainId;
            pose.CurrentMonitorBounds = currentMonitor.Bounds;
            pose.CurrentMonitorWorkArea = currentMonitor.WorkArea;
            pose.CurrentTaskbarBounds = currentMonitor.TaskbarBounds;
            pose.CurrentTaskbarEdge = currentMonitor.TaskbarEdge;
            pose.CurrentMonitorFloorY = DesktopWorldTransform.ToSimulationLength(
                currentMonitor.FloorY);

            BodyChunk surfaceChunk = Slugcat.BodyChunks[1].SupportingSurfaceId != 0
                ? Slugcat.BodyChunks[1]
                : Slugcat.BodyChunks[0];
            if (surfaceChunk.SupportingSurfaceId != 0)
            {
                pose.CurrentSurfaceId = surfaceChunk.SupportingSurfaceId;
                pose.CurrentSurfaceKind = surfaceChunk.SupportingSurfaceKind;
            }
            else
            {
                surfaceChunk = Slugcat.BodyChunks[0].WallSurfaceId != 0
                    ? Slugcat.BodyChunks[0]
                    : Slugcat.BodyChunks[1];
                pose.CurrentSurfaceId = surfaceChunk.WallSurfaceId;
                pose.CurrentSurfaceKind = surfaceChunk.WallSurfaceKind;
            }
            DesktopSurface currentSurface;
            if (pose.CurrentSurfaceId != 0 && World.TryGetSurface(
                pose.CurrentSurfaceId, pose.CurrentSurfaceKind, out currentSurface))
            {
                pose.CurrentSurfaceLeft = currentSurface.Left;
                pose.CurrentSurfaceRight = currentSurface.Right;
                pose.CurrentSurfaceTop = currentSurface.Top;
            }
            else
            {
                pose.CurrentSurfaceId = 0;
                pose.CurrentSurfaceKind = DesktopSurfaceKind.ScreenEdge;
                pose.CurrentSurfaceLeft = 0.0;
                pose.CurrentSurfaceRight = 0.0;
                pose.CurrentSurfaceTop = 0.0;
            }
            if (DebugEnabled) parityDiagnostics.Observe(pose);
            return pose;
        }

        /// <summary>True if a screen point (desktop pixels) touches the Slugcat.</summary>
        public bool HitTestSlugcat(Vec2 screenPoint)
        {
            Vec2 simulationPoint = ScreenToCharacter(screenPoint);
            return Slugcat.HitTest(simulationPoint) ||
                Vec2.Distance(simulationPoint, Graphics.Head.Position) < 17.0;
        }

        /// <summary>Starts dragging the Slugcat at a screen point (desktop pixels).</summary>
        public bool TryGrabSlugcat(Vec2 screenPoint)
        {
            Vec2 simulationPoint = ScreenToCharacter(screenPoint);
            if (Slugcat.Grab(simulationPoint)) return true;
            if (Vec2.Distance(simulationPoint, Graphics.Head.Position) < 17.0)
                return Slugcat.Grab(Slugcat.BodyChunks[0].Position);
            return false;
        }

        /// <summary>Drops the Slugcat with the pointer's current momentum.</summary>
        public void ReleaseSlugcat()
        {
            Slugcat.Release(mouse.Velocity / VisualSizeMultiplier);
        }

        public void SetSize(SlugcatSize value)
        {
            // Reject invalid values at the setting boundary so every renderer,
            // hit-test, and pointer conversion keeps a finite positive scale.
            SlugcatSizeSettings.Multiplier(value);
            size = value;
            Slugcat.SetSizeScale(VisualSizeMultiplier);
        }

        /// <summary>
        /// Slugpup look (More Slugcats head/face sprites, pup body and tail
        /// proportions); behavior is unchanged. Hosts should only enable it
        /// when the More Slugcats atlas is available.
        /// </summary>
        public void SetPupAppearance(bool enabled)
        {
            Slugcat.SetPupAppearance(enabled);
            SynchronizePupGraphics();
            // Re-apply the current size so collision radii match the new body.
            SetSize(size);
        }

        /// <summary>Brings tail and arm geometry in line with Slugcat.PupAppearance.</summary>
        public void SynchronizePupGraphics()
        {
            const double scale = 1.0;
            if (Slugcat.Appearance != null &&
                Math.Abs(Slugcat.Appearance.PupScale - scale) > 0.000001)
                Slugcat.Appearance.SetPupScale(scale);

            if (Graphics.Tail != null)
                Graphics.Tail.SetPupGeometry(Slugcat.PupAppearance,
                    Slugcat.BodyChunks[1].Position);

            for (int i = 0; i < Graphics.Arms.Length; i++)
                if (Math.Abs(Graphics.Arms[i].GeometryScale - scale) > 0.000001)
                    Graphics.Arms[i].SetGeometryScale(scale);
        }

        public void SetSelectedSlugcat(SlugcatId id)
        {
            SlugcatProfile next = SlugcatProfiles.Get(id);
            // No frame can observe mixed physics/graphics: switch the model,
            // clear incompatible ability state, then rebuild graphics before
            // the next fixed update or render.
            Slugcat.SetSelectedSlugcat(id);
            Graphics.SetGraphicsProfile(next.Graphics, atlas);
        }

        public Vec2 ToRenderedScreen(Vec2 simulationPoint)
        {
            return DesktopWorldTransform.ToDesktop(Slugcat.Center +
                (simulationPoint - Slugcat.Center) * VisualSizeMultiplier);
        }

        public double ToRenderedScreenLength(double simulationLength)
        {
            return DesktopWorldTransform.ToDesktopLength(simulationLength *
                VisualSizeMultiplier);
        }

        private Vec2 ScreenToCharacter(Vec2 screenPoint)
        {
            Vec2 worldPoint;
            Vec2 characterPoint;
            ResolvePointerSpaces(DesktopWorldTransform.ToSimulation(screenPoint),
                Slugcat.Center, VisualSizeMultiplier, out worldPoint, out characterPoint);
            return characterPoint;
        }

        public static VirtualInput ApplyCommandSelectionGate(
            VirtualInput input, bool selectionPending)
        {
            // Keep AI, attention, voice, graphics, and physics on their normal
            // fixed-step path. Only locomotion intent waits for the user choice.
            return selectionPending ? VirtualInput.Neutral : input;
        }

        /// <summary>
        /// Small/Normal sizes render the character scaled around its center, so
        /// the pointer is mapped into that scaled "character space" for grabbing
        /// and attention, while world objects use the unscaled pointer.
        /// </summary>
        public static void ResolvePointerSpaces(Vec2 normalSimulationPoint,
            Vec2 characterCenter, double visualSizeMultiplier,
            out Vec2 worldPointer, out Vec2 characterPointer)
        {
            if (visualSizeMultiplier <= 0.0 ||
                double.IsNaN(visualSizeMultiplier) ||
                double.IsInfinity(visualSizeMultiplier))
                throw new ArgumentOutOfRangeException("visualSizeMultiplier");
            worldPointer = normalSimulationPoint;
            characterPointer = characterCenter +
                (normalSimulationPoint - characterCenter) / visualSizeMultiplier;
        }

        private void RecoverFromDesktopEscape()
        {
            if (Slugcat.IsGrabbed)
            {
                offscreenTicks = 0;
                return;
            }

            IList<MonitorInfo> monitors = World.CurrentSnapshot.Monitors;
            if (DesktopRecovery.IsNearAnyMonitor(Slugcat.Center, monitors))
            {
                lastVisibleCenter = Slugcat.Center;
                hasVisibleCenter = true;
                offscreenTicks = 0;
                return;
            }
            if (DesktopRecovery.IsAboveMonitorCeiling(Slugcat.Center, monitors))
            {
                offscreenTicks = 0;
                return;
            }

            offscreenTicks++;
            bool hardEscape = DesktopRecovery.IsFarOutsideVirtualDesktop(
                Slugcat.Center, World.VirtualBounds);
            if (!hardEscape && offscreenTicks < DesktopRecovery.OffscreenGraceTicks) return;

            Vec2 preferred = hasVisibleCenter ? lastVisibleCenter : Slugcat.Center;
            Vec2 safeHips = DesktopRecovery.FindSafeHipsPosition(preferred, monitors,
                SimulationConstants.HipsChunkRadius);
            Vec2 delta = safeHips - Slugcat.BodyChunks[1].Position;
            Slugcat.Reposition(safeHips);
            Graphics.ApplyMovingSurfaceDelta(delta);
            AI.Attention.SetTarget(AttentionKind.RandomPoint,
                Slugcat.Center + new Vec2(Slugcat.State.Facing * 60.0, -20.0));
            lastVisibleCenter = Slugcat.Center;
            hasVisibleCenter = true;
            offscreenTicks = 0;
            OffscreenRecoveryCount++;
        }
    }
}
