/**
 * Types, math, and starter gaming presets for Dex-X's multi-touch keymapper.
 * Coordinates are normalized (0..1) so profiles work identically across
 * 1280×720, 1600×900, 1920×1080, and 2560×1440 virtual displays.
 */

export type KeymapNodeKind = "tap" | "joystick" | "aim" | "swipe";

export interface KeymapNode {
  id: string;
  kind: KeymapNodeKind;
  label: string;
  /** Keyboard event.code ("Space", "KeyF", "KeyC"), "MouseLeft", "MouseRight", or "WASD". */
  key: string;
  x: number;
  y: number;
  /** Normalized radius for joystick nodes (0.03..0.25). */
  radius: number;
  endX?: number;
  endY?: number;
  /** Fixed multi-touch pointer slot (0..9). */
  slot: number;
}

export interface GameProfile {
  id: string;
  name: string;
  packageName: string;
  nodes: KeymapNode[];
}

export interface GameDisplayInfo {
  displayId: number;
  width: number;
  height: number;
  foregroundPackage?: string | null;
}

export function clamp01(v: number): number {
  if (!Number.isFinite(v)) return 0.5;
  return Math.max(0, Math.min(1, v));
}

export function toDisplayPx(nx: number, ny: number, width: number, height: number): { x: number; y: number } {
  return {
    x: Math.round(clamp01(nx) * Math.max(1, width)),
    y: Math.round(clamp01(ny) * Math.max(1, height)),
  };
}

/**
 * Computes the normalized joystick vector for 8-way WASD movement.
 * Diagonal input is divided by sqrt(2) so movement speed stays consistent.
 */
export function joystickOffset(
  held: Set<string>,
  radiusPx: number,
): { dx: number; dy: number; active: boolean } {
  let vx = 0;
  let vy = 0;
  if (held.has("KeyW") || held.has("ArrowUp")) vy -= 1;
  if (held.has("KeyS") || held.has("ArrowDown")) vy += 1;
  if (held.has("KeyA") || held.has("ArrowLeft")) vx -= 1;
  if (held.has("KeyD") || held.has("ArrowRight")) vx += 1;
  if (vx === 0 && vy === 0) return { dx: 0, dy: 0, active: false };
  const len = Math.hypot(vx, vy);
  return {
    dx: (vx / len) * radiusPx,
    dy: (vy / len) * radiusPx,
    active: true,
  };
}

/** The key name of a mouse button, as profiles store it; null for one they do not have. */
export function mouseCode(button: number): string | null {
  return button === 0 ? "MouseLeft" : button === 2 ? "MouseRight" : null;
}

/** A finger nobody has, or null: two controls on one finger let go of each other. */
export function nextFreeSlot(nodes: KeymapNode[]): number | null {
  const used = new Set(nodes.map((n) => n.slot));
  for (let i = 0; i < 10; i++) {
    if (!used.has(i)) return i;
  }
  return null;
}

export function formatKeyBadge(code: string): string {
  if (code === "WASD") return "WASD";
  if (code === "MouseLeft") return "LMB";
  if (code === "MouseRight") return "RMB";
  if (code === "Mouse") return "MOUSE";
  if (code === "Space") return "SPACE";
  if (code.startsWith("Key")) return code.slice(3);
  if (code.startsWith("Digit")) return code.slice(5);
  return code.toUpperCase().slice(0, 6);
}
