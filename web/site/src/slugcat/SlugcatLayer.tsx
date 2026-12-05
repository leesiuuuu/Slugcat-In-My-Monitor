"use client";

import { useEffect, useRef, useState } from "react";
import { AtlasImages } from "./atlas";
import { loadAbilityRestConfig } from "./config";
import { renderFrame } from "./renderer";
import { loadSlugcatRuntime, type SlugcatApi } from "./runtime";

export type SlugcatId =
  | "white" | "yellow" | "red" | "gourmand"
  | "artificer" | "spearmaster" | "rivulet" | "saint";
export type SlugcatSize = "Small" | "Normal" | "Large";

/** Elements with this attribute are terrain: their top is a ledge, their sides are walls. */
export const TERRAIN_ATTRIBUTE = "data-slugcat-terrain";

/** One Slugcat on the page. `key` identifies it across renders (like a React key). */
export interface PetConfig {
  key: string;
  slugcat: SlugcatId;
  size: SlugcatSize;
  /** Slugpup look (needs the More Slugcats atlas; see onReady). */
  pup: boolean;
}

interface Props {
  pets: PetConfig[];
  /** Slugcats bump into each other instead of passing through (default false). */
  collide?: boolean;
  /** Called once the simulation is running, with what the loaded atlases allow. */
  onReady?: (info: { pupAvailable: boolean }) => void;
}

interface LivePet {
  id: number; // id in the C# simulation
  slugcat: SlugcatId;
  size: SlugcatSize;
  pup: boolean;
}

// Atlases are registered with the (page-wide) runtime once, even if this
// component mounts twice (React Strict Mode does that in development).
let atlasesLoading: Promise<AtlasImages> | null = null;

/**
 * A full-viewport canvas overlay with Slugcats living on the page, one per
 * entry in `pets` (up to MAX_PETS). Adding, removing or editing entries
 * spawns, removes or changes the matching Slugcat. Clicks pass through the
 * canvas; pressing on a Slugcat picks it up.
 */
export default function SlugcatLayer({ pets, collide = false, onReady }: Props) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const onReadyRef = useRef(onReady);
  useEffect(() => {
    onReadyRef.current = onReady;
  }, [onReady]);
  const apiRef = useRef<SlugcatApi | null>(null);
  const liveRef = useRef(new Map<string, LivePet>());
  const [ready, setReady] = useState(false);
  const [status, setStatus] = useState("Loading Slugcat…");

  useEffect(() => {
    let cancelled = false;
    let frame = 0;
    const removers: Array<() => void> = [];
    const on = <K extends keyof WindowEventMap>(
      type: K, listener: (e: WindowEventMap[K]) => void, options?: AddEventListenerOptions,
    ) => {
      window.addEventListener(type, listener, options);
      removers.push(() => window.removeEventListener(type, listener, options));
    };

    (async () => {
      const api = await loadSlugcatRuntime();
      atlasesLoading ??= AtlasImages.load(api);
      const atlases = await atlasesLoading;
      await loadAbilityRestConfig(api);
      const canvas = canvasRef.current;
      if (cancelled || !canvas) return;
      const ctx = canvas.getContext("2d")!;

      api.Initialize(window.innerWidth, window.innerHeight);
      liveRef.current.clear();
      apiRef.current = api;
      setReady(true); // the reconcile effect below spawns the pets
      onReadyRef.current?.({ pupAvailable: api.CanUsePup() });
      // Debug handle for the browser console, e.g. slugcatDebug.states()
      // -> { key: [centerX, centerY, standingOnElementId, isGrabbed], ... }
      (window as unknown as { slugcatDebug: unknown }).slugcatDebug = {
        api,
        states: () => Object.fromEntries(
          [...liveRef.current].map(([key, pet]) => [key, Array.from(api.GetPetState(pet.id))])),
      };
      setStatus(atlases.count > 0 ? "" : "No atlases found: drawing the procedural Slugcat.");

      // Canvas in device pixels so sprites stay crisp on high-DPI screens.
      let dpr = 1;
      const resize = () => {
        dpr = window.devicePixelRatio || 1;
        canvas.width = Math.round(window.innerWidth * dpr);
        canvas.height = Math.round(window.innerHeight * dpr);
        api.SetViewport(window.innerWidth, window.innerHeight);
      };
      resize();
      on("resize", resize);

      // Pointer: tracked for attention/Follow Me, and used for picking up.
      let pointerX = 0, pointerY = 0, buttons = 0, pressed = false, dragging = false;
      const track = (e: PointerEvent) => {
        pointerX = e.clientX;
        pointerY = e.clientY;
        buttons = e.buttons;
      };
      on("pointermove", track, { passive: true });
      on("pointerdown", (e) => {
        track(e);
        pressed = true;
        api.SetPointer(pointerX, pointerY, (buttons & 1) !== 0, (buttons & 2) !== 0, true);
        if (e.button === 0 && api.PointerDown(e.clientX, e.clientY)) {
          dragging = true;
          e.preventDefault(); // no text selection or focus change while carrying it
        }
      }, { capture: true });
      const release = (e: PointerEvent) => {
        track(e);
        if (dragging) api.PointerUp();
        dragging = false;
      };
      on("pointerup", release, { capture: true });
      on("pointercancel", release, { capture: true });
      on("selectstart", (e) => { if (dragging) e.preventDefault(); });

      // Stable numeric ids for terrain elements across frames.
      const ids = new WeakMap<Element, number>();
      let nextId = 1;
      const terrain: number[] = [];
      const collectTerrain = () => {
        terrain.length = 0;
        const nodes = document.querySelectorAll(`[${TERRAIN_ATTRIBUTE}]`);
        // Front to back: elements later in the document paint on top.
        for (let k = nodes.length - 1; k >= 0; k--) {
          const node = nodes[k];
          const r = node.getBoundingClientRect();
          if (r.width < 1 || r.height < 1) continue;
          let id = ids.get(node);
          if (id === undefined) ids.set(node, (id = nextId++));
          terrain.push(id, Math.round(r.left), Math.round(r.top), Math.round(r.width), Math.round(r.height));
        }
      };

      let last = performance.now();
      const tick = (time: number) => {
        const elapsed = (time - last) / 1000;
        last = time;
        collectTerrain();
        api.SetElements(terrain);
        api.SetPointer(pointerX, pointerY, (buttons & 1) !== 0, (buttons & 2) !== 0, pressed);
        pressed = false;
        renderFrame(ctx, api.Frame(elapsed, time / 1000), atlases, dpr);
        frame = requestAnimationFrame(tick);
      };
      frame = requestAnimationFrame(tick);
    })().catch((error: unknown) => {
      console.error(error);
      if (!cancelled) setStatus(`Slugcat failed to start: ${error instanceof Error ? error.message : error}`);
    });

    return () => {
      cancelled = true;
      cancelAnimationFrame(frame);
      removers.forEach((remove) => remove());
      apiRef.current = null;
      setReady(false);
    };
  }, []);

  useEffect(() => {
    if (ready) apiRef.current?.SetPetCollision(collide);
  }, [collide, ready]);

  // Make the simulation match `pets`: spawn new keys, remove missing ones,
  // and apply character/size changes to the rest.
  useEffect(() => {
    const api = apiRef.current;
    if (!ready || !api) return;
    const live = liveRef.current;
    const wanted = new Set(pets.map((pet) => pet.key));
    for (const [key, pet] of live) {
      if (!wanted.has(key)) {
        api.RemovePet(pet.id);
        live.delete(key);
      }
    }
    for (const config of pets) {
      const pet = live.get(config.key);
      if (!pet) {
        // Drop in from the top, somewhere in the middle half of the page.
        const x = window.innerWidth * (0.25 + Math.random() * 0.5);
        const id = api.AddPet(config.slugcat, x, 60, (Math.random() * 2 ** 31) | 0);
        if (id === 0) continue; // MAX_PETS reached
        api.SetSize(id, config.size);
        if (config.pup) api.SetPup(id, true);
        live.set(config.key, { id, slugcat: config.slugcat, size: config.size, pup: config.pup });
        continue;
      }
      if (pet.slugcat !== config.slugcat) api.SetSlugcat(pet.id, (pet.slugcat = config.slugcat));
      if (pet.size !== config.size) api.SetSize(pet.id, (pet.size = config.size));
      if (pet.pup !== config.pup) api.SetPup(pet.id, (pet.pup = config.pup));
    }
  }, [pets, ready]);

  return (
    <>
      <canvas
        ref={canvasRef}
        aria-hidden
        style={{ position: "fixed", inset: 0, width: "100vw", height: "100vh", pointerEvents: "none", zIndex: 1000 }}
      />
      {status && (
        <div role="status" style={{ position: "fixed", right: 12, bottom: 12, zIndex: 1001, font: "13px system-ui", opacity: 0.7 }}>
          {status}
        </div>
      )}
    </>
  );
}
