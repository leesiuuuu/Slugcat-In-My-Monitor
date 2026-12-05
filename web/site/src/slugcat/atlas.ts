import type { SlugcatApi } from "./runtime";

const ATLAS_BASE = "/slugcat/atlas/";

/**
 * Atlas images by atlas index (the index the C# side uses in SPRITE commands),
 * plus a cache of tinted copies: Rain World tints white sprites by multiplying
 * their color, which canvas 2D cannot do per draw call.
 */
export class AtlasImages {
  private readonly images: ImageBitmap[] = [];
  private readonly tinted = new Map<string, OffscreenCanvas>();

  get count(): number {
    return this.images.length;
  }

  /**
   * Fetches every atlas listed in atlas/index.json, registers its metadata with
   * the simulation and decodes its PNG. Missing atlases are not an error: the
   * simulation then draws the procedural fallback body.
   */
  static async load(api: SlugcatApi): Promise<AtlasImages> {
    const atlases = new AtlasImages();
    const index = await fetch(ATLAS_BASE + "index.json").catch(() => null);
    if (!index?.ok) return atlases;
    const files = (await index.json()) as string[];
    for (const file of files) {
      const response = await fetch(ATLAS_BASE + file);
      if (!response.ok) continue;
      const bytes = new Uint8Array(await response.arrayBuffer());
      const [atlasIndex, pngOffset, pngLength] = Array.from(api.RegisterAtlas(bytes, file));
      const png = new Blob([bytes.slice(pngOffset, pngOffset + pngLength)], { type: "image/png" });
      atlases.images[atlasIndex] = await createImageBitmap(png);
    }
    return atlases;
  }

  /** The atlas multiplied by an opaque RGB color (alpha is applied when drawing). */
  get(atlasIndex: number, argb: number): CanvasImageSource | undefined {
    const image = this.images[atlasIndex];
    if (!image) return undefined;
    const rgb = argb & 0xffffff;
    if (rgb === 0xffffff) return image;
    const key = `${atlasIndex}:${rgb}`;
    let canvas = this.tinted.get(key);
    if (!canvas) {
      canvas = new OffscreenCanvas(image.width, image.height);
      const ctx = canvas.getContext("2d")!;
      ctx.drawImage(image, 0, 0);
      ctx.globalCompositeOperation = "multiply"; // color *= tint
      ctx.fillStyle = `#${rgb.toString(16).padStart(6, "0")}`;
      ctx.fillRect(0, 0, image.width, image.height);
      ctx.globalCompositeOperation = "destination-in"; // restore the sprite alpha
      ctx.drawImage(image, 0, 0);
      this.tinted.set(key, canvas);
    }
    return canvas;
  }
}
