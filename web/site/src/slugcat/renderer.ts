import type { AtlasImages } from "./atlas";

// Opcodes from web/SlugcatWasm/DrawCommandBuffer.cs (keep in sync).
const SPRITE = 1;
const TRIANGLES = 2;
const POLYGON = 3;
const POLYLINE = 4;
const CIRCLE = 5;

const DEG = Math.PI / 180;

/** CSS color from a signed 32-bit ARGB integer. */
function css(argb: number): string {
  const v = argb >>> 0;
  return `rgba(${(v >>> 16) & 255},${(v >>> 8) & 255},${v & 255},${((v >>> 24) & 255) / 255})`;
}

/**
 * Replays one frame of draw commands from SlugcatWeb.Frame:
 *   petCount, then per pet: scale, offsetX, offsetY, commandLength, commands...
 * Character-space p maps to CSS pixels as p * scale + offset; the canvas is
 * sized in device pixels, so everything is additionally scaled by `dpr`.
 */
export function renderFrame(
  ctx: CanvasRenderingContext2D,
  data: ArrayLike<number>,
  atlases: AtlasImages,
  dpr: number,
): void {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.clearRect(0, 0, ctx.canvas.width, ctx.canvas.height);
  ctx.imageSmoothingEnabled = false; // pixel art, as in Rain World

  let i = 0;
  const petCount = data[i++];
  for (let pet = 0; pet < petCount; pet++) {
    const scale = data[i++] * dpr;
    const offsetX = data[i++] * dpr;
    const offsetY = data[i++] * dpr;
    const end = i + 1 + data[i];
    i++;
    while (i < end) {
      ctx.setTransform(scale, 0, 0, scale, offsetX, offsetY);
      const op = data[i++];
      switch (op) {
        case SPRITE: {
          const atlas = data[i++];
          const fx = data[i++], fy = data[i++], fw = data[i++], fh = data[i++];
          const x = data[i++], y = data[i++], rotation = data[i++];
          const sx = data[i++], sy = data[i++], lx = data[i++], ly = data[i++];
          const argb = data[i++];
          const image = atlases.get(atlas, argb);
          if (!image) break;
          ctx.translate(x, y);
          ctx.rotate(rotation * DEG);
          ctx.scale(sx, sy);
          ctx.globalAlpha = ((argb >>> 24) & 255) / 255;
          ctx.drawImage(image, fx, fy, fw, fh, lx, ly, fw, fh);
          ctx.globalAlpha = 1;
          break;
        }
        case TRIANGLES: {
          ctx.fillStyle = css(data[i++]);
          const count = data[i++];
          ctx.beginPath();
          for (let t = 0; t < count; t++) {
            ctx.moveTo(data[i++], data[i++]);
            ctx.lineTo(data[i++], data[i++]);
            ctx.lineTo(data[i++], data[i++]);
            ctx.closePath();
          }
          ctx.fill("nonzero");
          break;
        }
        case POLYGON: {
          ctx.fillStyle = css(data[i++]);
          const n = data[i++];
          ctx.beginPath();
          for (let p = 0; p < n; p++) ctx[p === 0 ? "moveTo" : "lineTo"](data[i++], data[i++]);
          ctx.closePath();
          ctx.fill();
          break;
        }
        case POLYLINE: {
          ctx.strokeStyle = css(data[i++]);
          ctx.lineWidth = data[i++];
          ctx.lineCap = "round";
          ctx.lineJoin = "round";
          const n = data[i++];
          ctx.beginPath();
          for (let p = 0; p < n; p++) ctx[p === 0 ? "moveTo" : "lineTo"](data[i++], data[i++]);
          ctx.stroke();
          break;
        }
        case CIRCLE: {
          ctx.fillStyle = css(data[i++]);
          const x = data[i++], y = data[i++], r = data[i++];
          ctx.beginPath();
          ctx.arc(x, y, r, 0, Math.PI * 2);
          ctx.fill();
          break;
        }
        default:
          throw new Error(`Unknown Slugcat draw opcode ${op} at ${i - 1}`);
      }
    }
  }
}
