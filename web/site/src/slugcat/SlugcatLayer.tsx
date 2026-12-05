"use client";

import { useEffect, useRef, useState } from "react";
import { AtlasImages } from "./atlas";
import { renderFrame } from "./renderer";
import { loadSlugcatRuntime, type SlugcatApi } from "./runtime";

export type SlugcatId =
  | "white" | "yellow" | "red" | "gourmand"
  | "artificer" | "spearmaster" | "rivulet" | "saint";
export type SlugcatSize = "Small" | "Normal" | "Large";

/** Elements with this attribute are terrain: their top is a ledge, their sides are walls. */
export const TERRAIN_ATTRIBUTE = "data-slugcat-terrain";

interface Props {
  slugcat?: SlugcatId;
  size?: SlugcatSize;
}

// Atlases are registered with the (page-wide) runtime once, even if this
// component mounts twice (React Strict Mode does that in development).
let atlasesLoading: Promise<AtlasImages> | null = null;

/**
 * A full-viewport canvas overlay with one Slugcat living on the page. Clicks
 * pass through the canvas; pressing on the Slugcat itself picks it up.
 */
export default function SlugcatLayer({ slugcat = "white", size = "Large" }: Props) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const petRef = useRef<{ api: SlugcatApi; pet: number } | null>(null);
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
      const canvas = canvasRef.current;
      if (cancelled || !canvas) return;
      const ctx = canvas.getContext("2d")!;

      api.Initialize(window.innerWidth, window.innerHeight);
      const pet = api.AddPet(slugcat, window.innerWidth / 2, 60, (Math.random() * 2 ** 31) | 0);
      api.SetSize(pet, size);
      petRef.current = { api, pet };
      // Debug handle for the browser console, e.g. slugcatDebug.state()
      // -> [centerX, centerY, standingOnElementId, isGrabbed]
      (window as unknown as { slugcatDebug: unknown }).slugcatDebug = {
        api,
        state: () => Array.from(api.GetPetState(pet)),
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
      petRef.current = null;
    };
    // The simulation is created once; prop changes are applied below.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    petRef.current?.api.SetSlugcat(petRef.current.pet, slugcat);
  }, [slugcat]);

  useEffect(() => {
    petRef.current?.api.SetSize(petRef.current.pet, size);
  }, [size]);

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
