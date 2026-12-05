"use client";

import { useState } from "react";
import SlugcatLayer, { type SlugcatId, type SlugcatSize } from "@/slugcat/SlugcatLayer";
import styles from "./page.module.css";

const CHARACTERS: Array<[SlugcatId, string]> = [
  ["white", "Survivor"],
  ["yellow", "Monk"],
  ["red", "Hunter"],
  ["gourmand", "Gourmand"],
  ["artificer", "Artificer"],
  ["spearmaster", "Spearmaster"],
  ["rivulet", "Rivulet"],
  ["saint", "Saint"],
];

const SIZES: SlugcatSize[] = ["Small", "Normal", "Large"];

/** Controls plus the Slugcat overlay; the terrain cards are in page.tsx. */
export default function Playground() {
  const [slugcat, setSlugcat] = useState<SlugcatId>("white");
  const [size, setSize] = useState<SlugcatSize>("Large");

  return (
    <div className={styles.controls} data-slugcat-terrain>
      <label>
        Character{" "}
        <select value={slugcat} onChange={(e) => setSlugcat(e.target.value as SlugcatId)}>
          {CHARACTERS.map(([id, name]) => (
            <option key={id} value={id}>{name}</option>
          ))}
        </select>
      </label>
      <label>
        Size{" "}
        <select value={size} onChange={(e) => setSize(e.target.value as SlugcatSize)}>
          {SIZES.map((s) => (
            <option key={s} value={s}>{s}</option>
          ))}
        </select>
      </label>
      <SlugcatLayer slugcat={slugcat} size={size} />
    </div>
  );
}
