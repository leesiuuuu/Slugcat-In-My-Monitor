using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using RainWorldDesktopPet.Audio;
using RainWorldDesktopPet.AI;
using RainWorldDesktopPet.Creature;
using RainWorldDesktopPet.Desktop;
using RainWorldDesktopPet.Graphics;
using RainWorldDesktopPet.Physics;
using RainWorldDesktopPet.RainWorld;
using RainWorldDesktopPet.Workshop;

namespace RainWorldDesktopPet.Core
{
    /// <summary>
    /// Desktop host for one Slugcat. The shared tick lives in PetSimulation
    /// (SlugcatCore); this adds Windows input, window refresh, food, Push To
    /// Meow, DMS skins and the GDI/DirectComposition renderer around it.
    /// </summary>
    public sealed class GameLoop : IDisposable, IPetTickHooks
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly PetSimulation simulation;
        private readonly bool managesWorldRefresh;
        private double lastTime;
        private double surfaceRefreshAccumulator;
        private readonly Stopwatch renderMetricClock = Stopwatch.StartNew();
        private int renderFramesInSample;
        private double renderFramesPerSecond;
        private double monitorRefreshRate;
        private readonly RainWorldAtlasSet atlas;
        private bool disposed;
        private readonly string baseAssetStatus;
        private readonly WorkshopLog workshopLog;
        private WorkshopCatalog workshopCatalog;
        private DmsSkinCatalog dmsSkins;
        private readonly Dictionary<string, string> dmsPartSelections =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly ISoundEventSink audioSink;
        private readonly string audioSourceId;
        private readonly PushToMeowController meowController;

        public GameLoop(IntPtr overlayHandle, RainWorldInstallation installation,
            SlugcatId selectedSlugcat)
            : this(overlayHandle, installation, selectedSlugcat, 0)
        {
        }

        public GameLoop(IntPtr overlayHandle, RainWorldInstallation installation,
            SlugcatId selectedSlugcat, int spawnIndex)
            : this(overlayHandle, installation, selectedSlugcat, spawnIndex, null)
        {
        }

        internal GameLoop(IntPtr overlayHandle, RainWorldInstallation installation,
            SlugcatId selectedSlugcat, int spawnIndex, DesktopCollisionWorld sharedWorld)
            : this(overlayHandle, installation, selectedSlugcat, spawnIndex,
                sharedWorld, null)
        {
        }

        internal GameLoop(IntPtr overlayHandle, RainWorldInstallation installation,
            SlugcatId selectedSlugcat, int spawnIndex, DesktopCollisionWorld sharedWorld,
            ISoundEventSink sharedAudioSink)
        {
            Installation = installation;
            audioSink = sharedAudioSink;
            audioSourceId = "slugcat:" + Guid.NewGuid().ToString("N");
            managesWorldRefresh = sharedWorld == null;
            World = sharedWorld ?? new DesktopCollisionWorld(new WindowEnumerator());
            if (managesWorldRefresh) World.Refresh(overlayHandle);
            Point cursor = System.Windows.Forms.Cursor.Position;
            MonitorInfo monitor = MonitorManager.FindNearest(cursor);
            double spawnMargin = DesktopWorldTransform.ToDesktopLength(70.0);
            double spawnX = MathUtil.Clamp(cursor.X, monitor.WorkArea.Left + spawnMargin,
                monitor.WorkArea.Right - spawnMargin);
            if (spawnIndex > 0)
            {
                int step = (spawnIndex + 1) / 2;
                int direction = spawnIndex % 2 == 1 ? 1 : -1;
                spawnX = MathUtil.Clamp(spawnX + direction * step *
                    DesktopWorldTransform.ToDesktopLength(48.0),
                    monitor.WorkArea.Left + spawnMargin,
                    monitor.WorkArea.Right - spawnMargin);
            }
            Vec2 spawn = DesktopWorldTransform.ToSimulation(new Vec2(spawnX,
                monitor.WorkArea.Bottom - DesktopWorldTransform.ToDesktopLength(
                    SimulationConstants.HipsChunkRadius + 2.0)));
            // SlugNPCAI owns an AbstractCreature personality per NPC.  A
            // process-wide timestamp alone gives simultaneous desktop pets
            // the same random stream, which makes them select the same
            // action on the same tick.  Keep spawnIndex in the seed so every
            // pet receives an independent personality and decision stream.
            int aiSeed = unchecked(Environment.TickCount * 397 ^
                (spawnIndex + 1) * 7919);
            RainWorldAssetLoader assetLoader = new RainWorldAssetLoader(installation);
            atlas = assetLoader.TryLoadPlayerAtlas();
            AssetStatus = assetLoader.Status;
            simulation = new PetSimulation(World, spawn, selectedSlugcat, aiSeed, spawnIndex, atlas);
            simulation.Hooks = this;
            Slugcat = simulation.Slugcat;
            AI = simulation.AI;
            Graphics = simulation.Graphics;
            Slugcat.SetAudioSink(audioSink, audioSourceId);
            Foods = new DesktopFoodManager(unchecked(aiSeed ^ 0x45A91));
            meowController = new PushToMeowController(
                sharedAudioSink as IPushToMeowSource,
                unchecked(aiSeed ^ 0x6D656F77));
            SlugcatGraphicsProfile requested = Slugcat.SelectedSlugcat.Graphics;
            string missing;
            if (!requested.IsAvailable(atlas, out missing))
            {
                AssetStatus += (" Selected Slugcat uses procedural fallback for missing " + missing + ".");
            }
            baseAssetStatus = AssetStatus;
            simulation.Mouse.Sample(SimulationConstants.LogicStepSeconds);
            Renderer = new SpriteRenderer(atlas);
#if DEBUG
            workshopLog = new WorkshopLog(true);
#else
            workshopLog = new WorkshopLog(false);
#endif
            workshopCatalog = new WorkshopCatalog(installation, workshopLog);
            ReloadWorkshopIntegrations(null);
        }

        public readonly DesktopCollisionWorld World;
        public readonly Slugcat Slugcat;
        public readonly DesktopPetAI AI;
        public readonly DesktopFoodManager Foods;
        public readonly SlugcatGraphics Graphics;
        public readonly SpriteRenderer Renderer;
        public readonly RainWorldInstallation Installation;
        public PetSimulation Simulation { get { return simulation; } }

        // Slugpup needs the More Slugcats atlas, either ingested into the exe or
        // available from the install. Installation may be null when running
        // from ingested atlases only.
        public bool HasMoreSlugcatsExpansion
        {
            get
            {
                return IngestedAtlasStore.HasMoreSlugcats ||
                    (Installation != null && Installation.HasMoreSlugcatsExpansion);
            }
        }
        public string AssetStatus { get; private set; }
        public bool DebugEnabled
        {
            get { return simulation.DebugEnabled; }
            set { simulation.DebugEnabled = value; }
        }
        public bool Paused
        {
            get { return simulation.Paused; }
            set { simulation.Paused = value; }
        }
        public SlugcatProfile SelectedSlugcat { get { return Slugcat.SelectedSlugcat; } }
        public double Interpolation { get { return simulation.Interpolation; } }
        public long SimulationTick { get { return simulation.SimulationTick; } }
        public double RenderFramesPerSecond { get { return renderFramesPerSecond; } }
        public double MonitorRefreshRate { get { return monitorRefreshRate; } }
        public MouseAttentionState MouseAttention { get { return simulation.MouseAttention; } }
        public DesktopPetCommand Command { get { return AI.Command; } }
        internal bool CommandSelectionPending { get { return simulation.CommandSelectionPending; } }
        public SlugcatAppearance Appearance { get { return Slugcat.Appearance; } }
        public SlugcatSkin Skin { get { return Graphics.VisualProfile.Skin; } }
        public int OffscreenRecoveryCount { get { return simulation.OffscreenRecoveryCount; } }
        public SlugcatSize Size { get { return simulation.Size; } }
        public double VisualSizeMultiplier { get { return simulation.VisualSizeMultiplier; } }
        public string AudioStatus
        {
            get { return audioSink == null ? "audio disabled" : audioSink.Status; }
        }

        public void SetCommand(DesktopPetCommand command)
        {
            AI.SetCommand(command);
        }

        internal void SetCommandSelectionPending(bool pending)
        {
            simulation.CommandSelectionPending = pending;
        }

        internal static VirtualInput ApplyCommandSelectionGate(
            VirtualInput input, bool selectionPending)
        {
            return PetSimulation.ApplyCommandSelectionGate(input, selectionPending);
        }
        public bool TryGetAtlasSprite(string name, bool original, out AtlasSprite sprite)
        {
            sprite = null;
            if (atlas == null) return false;
            return original ? atlas.TryGetBase(name, out sprite) : atlas.TryGet(name, out sprite);
        }

        public bool SetPartAtlas(string part, string imagePath, string metadataPath, out string reason)
        {
            reason = null;
            if (atlas == null)
            {
                reason = "The original Rain World atlas is unavailable.";
                return false;
            }
            try
            {
                RainWorldAtlas replacement = RainWorldAtlasLoader.Load(imagePath, metadataPath);
                atlas.SetPartOverride(part, replacement);
                Renderer.InvalidateAtlasAvailability();
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                return false;
            }
        }

        public void ClearPartAtlas(string part)
        {
            if (atlas != null)
            {
                atlas.ClearPartOverride(part);
                Renderer.InvalidateAtlasAvailability();
            }
        }

        public Color GetPartColor(string part) { return Graphics.GetPartColor(part); }
        public bool HasCustomPartColor(string part) { return Graphics.HasCustomPartColor(part); }
        public void SetPartColor(string part, Color color) { Graphics.SetPartColor(part, color); }
        public void ClearPartColors() { Graphics.ClearPartColors(); }
        public WorkshopCatalog WorkshopCatalog { get { return workshopCatalog; } }
        public IList<DmsSkinDefinition> DmsSkins
        {
            get { return dmsSkins == null ? new DmsSkinDefinition[0] : dmsSkins.Skins; }
        }

        public bool TryGetDmsPartPreview(string part, out AtlasSprite sprite)
        {
            sprite = null;
            string element = DmsSpriteGroups.PreviewElement(part);
            if (string.IsNullOrEmpty(element)) return false;
            DmsSkinDefinition skin = Renderer.GetDmsPart(part);
            if (skin != null && skin.TryGetSprite(element, CurrentSlugcatId(),
                DmsSpriteSide.None, out sprite)) return true;
            return atlas != null && atlas.TryGet(element, out sprite);
        }

        public Color GetDmsPartPreviewTint(string part)
        {
            Color fallback = GetPartColor(part);
            DmsSkinDefinition skin = Renderer.GetDmsPart(part);
            string element = DmsSpriteGroups.PreviewElement(part);
            AtlasSprite sprite;
            return skin == null || string.IsNullOrEmpty(element) ||
                !skin.TryGetSprite(element, CurrentSlugcatId(), DmsSpriteSide.None, out sprite)
                ? fallback
                : skin.ResolveTint(sprite, element, CurrentSlugcatId(), fallback,
                    Graphics.HasCustomPartColor(part));
        }
        public DmsSkinDefinition ActiveDmsSkin { get { return Renderer.ActiveDmsSkin; } }

        public void RecordRenderFrame(double displayRefreshRate)
        {
            monitorRefreshRate = displayRefreshRate;
            renderFramesInSample++;
            double seconds = renderMetricClock.Elapsed.TotalSeconds;
            if (seconds < 0.5) return;
            renderFramesPerSecond = renderFramesInSample / seconds;
            renderFramesInSample = 0;
            renderMetricClock.Restart();
        }

        public void ResetFrameTiming()
        {
            // Keep the clock monotonic for AI and mouse-attention timestamps,
            // but discard the long suspended interval before the next update.
            lastTime = clock.Elapsed.TotalSeconds;
            simulation.ResetFrameTiming();
            surfaceRefreshAccumulator = 0.0;
            renderFramesInSample = 0;
            renderFramesPerSecond = 0.0;
            renderMetricClock.Restart();
        }

        public void Advance(IntPtr overlayHandle)
        {
            double now = clock.Elapsed.TotalSeconds;
            double elapsed = lastTime <= 0.0 ? SimulationConstants.LogicStepSeconds : now - lastTime;
            lastTime = now;
            MouseTracker mouse = simulation.Mouse;
            mouse.Sample(elapsed);
            // Food is a desktop/world object while it is being positioned.
            // Never feed it the character-local pointer that is scaled around
            // Slugcat.Center for Small/Normal visual sizes.
            Foods.MoveDraggedFood(mouse.Position);

            if (!Paused && managesWorldRefresh)
            {
                World.TryApplyPendingRefresh();
                surfaceRefreshAccumulator += elapsed;
                if (surfaceRefreshAccumulator >= SimulationConstants.WindowRefreshSeconds)
                {
                    surfaceRefreshAccumulator %= SimulationConstants.WindowRefreshSeconds;
                    World.RequestRefresh(overlayHandle);
                }
            }

            simulation.Advance(elapsed, now);
        }

        // IPetTickHooks: desktop food and Push To Meow at their original points in the tick.
        void IPetTickHooks.BeforeTick(PetSimulation sim) { Foods.StepPhysics(World); }

        VirtualInput IPetTickHooks.AdjustMoveInput(PetSimulation sim, VirtualInput input)
        {
            VirtualInput foodInput;
            return Foods.TryProduceInput(Slugcat, Graphics, AI.Attention, out foodInput)
                ? foodInput : input;
        }

        void IPetTickHooks.AfterSlugcatStep(PetSimulation sim)
        {
            meowController.Step(Slugcat, Graphics, Foods.FullnessRatio, sim.SimulationTick);
        }

        void IPetTickHooks.BeforeGraphicsStep(PetSimulation sim) { Foods.PrepareHeldHandPose(Slugcat, Graphics); }

        void IPetTickHooks.AfterTick(PetSimulation sim) { Foods.StepInteraction(Slugcat, Graphics); }

        public bool FeedDangleFruit()
        {
            return Foods.TrySpawnDangleFruit(Slugcat, World);
        }

        public bool FeedEggBugEgg()
        {
            return Foods.TrySpawnEggBugEgg(Slugcat, World);
        }

        public void ClearFoods()
        {
            Foods.Clear();
        }

        public SlugcatPose BuildPose()
        {
            SlugcatPose pose = simulation.BuildPose();
            pose.RenderFramesPerSecond = renderFramesPerSecond;
            pose.MonitorRefreshRate = monitorRefreshRate;
            return pose;
        }

        public bool HitTest(Vec2 screenPoint)
        {
            return Foods.HitTest(DesktopWorldTransform.ToSimulation(screenPoint)) ||
                simulation.HitTestSlugcat(screenPoint);
        }

        public bool BeginGrab(Vec2 screenPoint)
        {
            if (Foods.TryBeginDrag(DesktopWorldTransform.ToSimulation(screenPoint))) return true;
            return simulation.TryGrabSlugcat(screenPoint);
        }

        public void EndGrab()
        {
            // Food drag velocity is already in unscaled desktop-world simulation
            // units. Character dragging alone needs the inverse visual-size scale.
            if (Foods.IsDragging)
            {
                Foods.EndDrag(Vec2.ClampMagnitude(simulation.Mouse.Velocity /
                    SimulationConstants.LogicTicksPerSecond, 25.0));
                return;
            }
            simulation.ReleaseSlugcat();
        }

        public void SetSize(SlugcatSize value) { simulation.SetSize(value); }

        public Vec2 ToRenderedScreen(Vec2 simulationPoint) { return simulation.ToRenderedScreen(simulationPoint); }

        public double ToRenderedScreenLength(double simulationLength) { return simulation.ToRenderedScreenLength(simulationLength); }

        internal static void ResolvePointerSpaces(Vec2 normalSimulationPoint,
            Vec2 characterCenter, double visualSizeMultiplier,
            out Vec2 worldPointer, out Vec2 characterPointer)
        {
            PetSimulation.ResolvePointerSpaces(normalSimulationPoint, characterCenter,
                visualSizeMultiplier, out worldPointer, out characterPointer);
        }

        public void SetSelectedSlugcat(SlugcatId id) { simulation.SetSelectedSlugcat(id); }

        public void SetVariant(SlugcatVariant variant)
        {
            SetSelectedSlugcat(SlugcatProfiles.Get(variant).Id);
        }

        public bool CanUseSkin(SlugcatSkin skin, out string reason)
        {
            string missing;
            bool available = SlugcatVisualProfiles.Get(skin).IsAvailable(atlas, out missing);
            reason = available ? null : "Missing local Downpour asset: " + missing;
            return available;
        }

        public bool SetSkin(SlugcatSkin skin)
        {
            string reason;
            if (!CanUseSkin(skin, out reason)) return false;
            switch (skin)
            {
                case SlugcatSkin.Artificer: SetSelectedSlugcat(SlugcatId.Artificer); break;
                case SlugcatSkin.Spearmaster: SetSelectedSlugcat(SlugcatId.SpearMaster); break;
                case SlugcatSkin.Rivulet: SetSelectedSlugcat(SlugcatId.Rivulet); break;
                case SlugcatSkin.Saint: SetSelectedSlugcat(SlugcatId.Saint); break;
                default:
                    switch (Slugcat.Appearance.Variant)
                    {
                        case SlugcatVariant.Monk: SetSelectedSlugcat(SlugcatId.Yellow); break;
                        case SlugcatVariant.Hunter: SetSelectedSlugcat(SlugcatId.Red); break;
                        case SlugcatVariant.Gourmand: SetSelectedSlugcat(SlugcatId.Gourmand); break;
                        default: SetSelectedSlugcat(SlugcatId.White); break;
                    }
                    break;
            }
            return true;
        }

        public string GetDmsPartSelection(string part)
        {
            string id;
            return !string.IsNullOrWhiteSpace(part) &&
                dmsPartSelections.TryGetValue(part, out id) ? id : null;
        }

        public bool SetDmsPart(string part, string id, out string reason)
        {
            if (string.IsNullOrWhiteSpace(part) ||
                !DmsSpriteGroups.Required.ContainsKey(part))
            {
                reason = "Unknown DMS part: " +
                    (part ?? "<null>");
                return false;
            }
            if (string.IsNullOrWhiteSpace(id))
            {
                dmsPartSelections.Remove(part);
                Renderer.SetDmsPart(part, null);
                reason = null;
                return true;
            }
            DmsSkinDefinition skin = dmsSkins == null ? null : dmsSkins.Find(id);
            if (skin == null)
            {
                reason = "DMS spritesheet is no longer installed: " + id;
                return false;
            }
            if (!skin.IsModActive)
            {
                reason = "The source mod is installed but disabled in Rain World Remix: " + skin.ModName;
                return false;
            }
            if (!skin.HasPart(part))
            {
                reason = (skin.Name + " does not provide a complete " + part + " sprite group.");
                return false;
            }
            // Decode at the explicit selection boundary so the following render
            // frame never pays an atlas-load stall.
            skin.PrepareForRendering();
            dmsPartSelections[part] = skin.Id;
            Renderer.SetDmsPart(part, skin);
            reason = null;
            return true;
        }

        public void ClearDmsParts()
        {
            dmsPartSelections.Clear();
            Renderer.ClearDmsParts();
        }

        // Command-line compatibility: it atomically replaces every selection,
        // rather than layering a whole skin over retained editor overrides.
        public bool SetDmsSkin(string id, out string reason)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                ClearDmsParts();
                reason = null;
                return true;
            }
            DmsSkinDefinition skin = dmsSkins == null ? null : dmsSkins.Find(id);
            if (skin == null)
            {
                reason = "DMS spritesheet is no longer installed: " + id;
                return false;
            }
            if (!skin.IsModActive)
            {
                reason = "The source mod is installed but disabled in Rain World Remix: " + skin.ModName;
                return false;
            }
            skin.PrepareForRendering();
            ClearDmsParts();
            foreach (string part in skin.AvailableParts)
            {
                dmsPartSelections[part] = skin.Id;
                Renderer.SetDmsPart(part, skin);
            }
            reason = null;
            return true;
        }

        public void RefreshWorkshopIntegration()
        {
            workshopCatalog.Refresh();
            ReloadWorkshopIntegrations(null);
        }

        private void ReloadWorkshopIntegrations(string selectedDmsId)
        {
            Renderer.ClearDmsParts();
            if (dmsSkins != null) dmsSkins.Dispose();
            dmsSkins = new DmsSkinCatalog(workshopCatalog, workshopLog);
            // Re-resolve each explicit part against the new catalog. Missing,
            // disabled, or now-incomplete sheets become Vanilla; no stale atlas
            // reference survives disposal of the old catalog.
            string[] selectedParts = new string[dmsPartSelections.Count];
            dmsPartSelections.Keys.CopyTo(selectedParts, 0);
            for (int i = 0; i < selectedParts.Length; i++)
            {
                string selectedId = dmsPartSelections[selectedParts[i]];
                string ignored;
                if (!SetDmsPart(selectedParts[i], selectedId, out ignored))
                    dmsPartSelections.Remove(selectedParts[i]);
            }
            if (!string.IsNullOrWhiteSpace(selectedDmsId))
            {
                string ignored;
                SetDmsSkin(selectedDmsId, out ignored);
            }
            AssetStatus = baseAssetStatus + (" Workshop: " + workshopCatalog.Mods.Count + " mods, " +
                    DmsSkins.Count + " DMS sheets.");
        }

        private string CurrentSlugcatId()
        {
            return Graphics.VisualProfile.ResolveOriginalSlugcatId(Slugcat.Appearance);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (audioSink != null) audioSink.StopSource(audioSourceId);
            if (dmsSkins != null) dmsSkins.Dispose();
            if (workshopCatalog != null) workshopCatalog.Dispose();
            Renderer.Dispose();
        }
    }
}
