import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { IS_WINDOWS } from "../../lib/host";
import {
  clamp01,
  formatKeyBadge,
  joystickOffset,
  mouseCode,
  nextFreeSlot,
  toDisplayPx,
  type GameDisplayInfo,
  type GameProfile,
  type KeymapNode,
} from "./model";

interface Props {
  open: boolean;
  onClose: () => void;
  onNotify?: (msg: string, tone?: "info" | "ok" | "warn" | "bad") => void;
}

/**
 * Interactive BlueStacks-style Gaming Keymapper for Dex-X.
 *
 * Dispatches real 10-finger multi-touch events directly through `openandroiddex-wmd`
 * (`GTOUCH` / `GRELEASE` — PC_ONLY) onto the active virtual display.
 */
export function KeymapPanel({ open, onClose, onNotify }: Props) {
  const [profiles, setProfiles] = useState<GameProfile[]>([]);
  const [activeId, setActiveId] = useState<string>("");
  const [selectedNodeId, setSelectedNodeId] = useState<string | null>(null);
  const [rebinding, setRebinding] = useState(false);
  const [playMode, setPlayMode] = useState(false);
  const [displayInfo, setDisplayInfo] = useState<GameDisplayInfo | null>(null);
  const [dirty, setDirty] = useState(false);

  const canvasRef = useRef<HTMLDivElement | null>(null);
  const dragRef = useRef<{ id: string; startX: number; startY: number } | null>(null);
  const heldKeysRef = useRef<Set<string>>(new Set());
  const joystickDownRef = useRef(false);

  const activeProfile = profiles.find((p) => p.id === activeId) ?? profiles[0] ?? null;
  const selectedNode = activeProfile?.nodes.find((n) => n.id === selectedNodeId) ?? null;

  // Through a ref: the caller passes a new function on every render, and an effect that
  // depended on it loaded the saved profiles again over edits not saved yet.
  const onNotifyRef = useRef(onNotify);
  onNotifyRef.current = onNotify;
  const notify = useCallback((msg: string, tone: "info" | "ok" | "warn" | "bad" = "info") => {
    onNotifyRef.current?.(msg, tone);
  }, []);

  // Load saved profiles & starter presets when opened.
  useEffect(() => {
    if (!open) return;
    invoke<GameProfile[]>("keymap_list_profiles")
      .then((list) => {
        setProfiles(list);
        setActiveId((id) => (list.length > 0 && !list.some((p) => p.id === id) ? list[0].id : id));
        setDirty(false);
      })
      .catch((e) => notify(`Failed to load keymap profiles: ${String(e)}`, "bad"));

    const poll = () => {
      invoke<GameDisplayInfo | null>("keymap_display_info")
        .then((info) =>
          setDisplayInfo((was) => (JSON.stringify(was) === JSON.stringify(info) ? was : info)),
        )
        .catch(() => setDisplayInfo(null));
    };
    poll();
    const timer = window.setInterval(poll, 2500);
    return () => window.clearInterval(timer);
  }, [open, notify]);

  // The numbers and not the object: the app in front is in it too, and a change of that
  // must not let go of the keys being held.
  const displayId = displayInfo?.displayId ?? null;
  const displayW = displayInfo?.width ?? 0;
  const displayH = displayInfo?.height ?? 0;

  const releaseAll = useCallback(() => {
    heldKeysRef.current.clear();
    joystickDownRef.current = false;
    if (displayId !== null) {
      invoke("keymap_release_all", { displayId }).catch(() => {});
    }
  }, [displayId]);

  // Ensure no stuck touch/key remains if panel closes or loses focus in PLAY mode.
  useEffect(() => {
    if (!open && playMode) {
      setPlayMode(false);
      releaseAll();
    }
  }, [open, playMode, releaseAll]);

  // Live multi-touch keyboard bridge in PLAY mode.
  useEffect(() => {
    if (!open || !playMode || !activeProfile || displayId === null) return;

    const sendTouch = (slot: number, action: "down" | "move" | "up", nx: number, ny: number) => {
      const px = toDisplayPx(nx, ny, displayW, displayH);
      invoke("keymap_touch", {
        displayId,
        slot,
        action,
        x: px.x,
        y: px.y,
      }).catch(() => {});
    };

    const updateJoystick = () => {
      const joy = activeProfile.nodes.find((n) => n.kind === "joystick");
      if (!joy) return;
      const radiusPx = joy.radius * Math.min(displayW, displayH);
      const { dx, dy, active } = joystickOffset(heldKeysRef.current, radiusPx);
      const center = toDisplayPx(joy.x, joy.y, displayW, displayH);
      if (active) {
        const action = joystickDownRef.current ? "move" : "down";
        joystickDownRef.current = true;
        invoke("keymap_touch", {
          displayId,
          slot: joy.slot,
          action,
          x: Math.round(center.x + dx),
          y: Math.round(center.y + dy),
        }).catch(() => {});
      } else if (joystickDownRef.current) {
        joystickDownRef.current = false;
        invoke("keymap_touch", {
          displayId,
          slot: joy.slot,
          action: "up",
          x: center.x,
          y: center.y,
        }).catch(() => {});
      }
    };

    const tapFor = (code: string) => activeProfile.nodes.find((n) => n.kind === "tap" && n.key === code);

    // Only with a pad on the profile, and not a key given to a button of its own.
    const hasPad = activeProfile.nodes.some((n) => n.kind === "joystick");
    const steers = (code: string) =>
      hasPad &&
      !tapFor(code) &&
      ["KeyW", "KeyA", "KeyS", "KeyD", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight"].includes(code);

    // Mouse buttons play from the layout only: anywhere else they are this panel's own.
    const onMouseDown = (e: MouseEvent) => {
      const code = mouseCode(e.button);
      const match = code && tapFor(code);
      if (!code || !match || !canvasRef.current?.contains(e.target as Node)) return;
      e.preventDefault();
      heldKeysRef.current.add(code);
      sendTouch(match.slot, "down", match.x, match.y);
    };
    const onMouseUp = (e: MouseEvent) => {
      const code = mouseCode(e.button);
      if (!code || !heldKeysRef.current.delete(code)) return;
      const match = tapFor(code);
      if (match) sendTouch(match.slot, "up", match.x, match.y);
    };

    const onKeyDown = (e: KeyboardEvent) => {
      // Panic release: Ctrl+Alt+R always drops every held finger immediately.
      if (e.ctrlKey && e.altKey && e.code === "KeyR") {
        e.preventDefault();
        releaseAll();
        notify("Released all active gaming touches", "info");
        return;
      }
      if (e.code === "F1") {
        e.preventDefault();
        releaseAll();
        setPlayMode(false);
        return;
      }
      if (e.repeat) return;

      heldKeysRef.current.add(e.code);
      if (steers(e.code)) {
        e.preventDefault();
        updateJoystick();
        return;
      }
      const match = activeProfile.nodes.find((n) => n.kind === "tap" && n.key === e.code);
      if (match) {
        e.preventDefault();
        sendTouch(match.slot, "down", match.x, match.y);
      }
    };

    const onKeyUp = (e: KeyboardEvent) => {
      heldKeysRef.current.delete(e.code);
      if (steers(e.code)) {
        updateJoystick();
        return;
      }
      const match = activeProfile.nodes.find((n) => n.kind === "tap" && n.key === e.code);
      if (match) {
        sendTouch(match.slot, "up", match.x, match.y);
      }
    };

    const onBlur = () => releaseAll();

    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    window.addEventListener("mousedown", onMouseDown);
    window.addEventListener("mouseup", onMouseUp);
    window.addEventListener("blur", onBlur);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("mousedown", onMouseDown);
      window.removeEventListener("mouseup", onMouseUp);
      window.removeEventListener("blur", onBlur);
      releaseAll();
    };
  }, [open, playMode, activeProfile, displayId, displayW, displayH, releaseAll, notify]);

  // The same layout over the game's own window, whose keys this one never hears.
  useEffect(() => {
    const playing = open && playMode && activeProfile && displayId !== null;
    const layout = playing
      ? { displayId, width: displayW, height: displayH, nodes: activeProfile.nodes }
      : null;
    invoke<boolean>("keymap_play", { layout })
      .then((overGame) => {
        if (!playing) return;
        if (overGame) {
          notify("PLAY mode active — click the game to play. F1 there pauses and resumes; F1 here stops", "ok");
        } else {
          notify("PLAY mode active — on this computer the keys play only while this window is in front. F1 stops", "warn");
        }
      })
      .catch((e) => notify(`PLAY mode could not start: ${String(e)}`, "bad"));
  }, [open, playMode, activeProfile, displayId, displayW, displayH, notify]);

  // Key capture for rebinding selected node.
  useEffect(() => {
    if (!open || !rebinding || !selectedNodeId || !activeProfile) return;
    const onKey = (e: KeyboardEvent) => {
      e.preventDefault();
      e.stopPropagation();
      if (e.code === "Escape") {
        setRebinding(false);
        return;
      }
      updateNode(selectedNodeId, { key: e.code });
      setRebinding(false);
      notify(`Bound to ${formatKeyBadge(e.code)}`, "ok");
    };
    const onButton = (e: MouseEvent) => {
      const code = mouseCode(e.button);
      if (!code || !canvasRef.current?.contains(e.target as Node)) return;
      e.preventDefault();
      e.stopPropagation();
      updateNode(selectedNodeId, { key: code });
      setRebinding(false);
      notify(`Bound to ${formatKeyBadge(code)}`, "ok");
    };
    window.addEventListener("keydown", onKey, true);
    window.addEventListener("mousedown", onButton, true);
    return () => {
      window.removeEventListener("keydown", onKey, true);
      window.removeEventListener("mousedown", onButton, true);
    };
  });

  const mutateProfile = (fn: (p: GameProfile) => GameProfile) => {
    if (!activeProfile) return;
    setProfiles((prev) => prev.map((p) => (p.id === activeProfile.id ? fn(p) : p)));
    setDirty(true);
  };

  const updateNode = (id: string, patch: Partial<KeymapNode>) => {
    mutateProfile((p) => ({
      ...p,
      nodes: p.nodes.map((n) => (n.id === id ? { ...n, ...patch } : n)),
    }));
  };

  const addNode = (kind: "tap" | "joystick" | "aim") => {
    if (!activeProfile) return;
    if (kind === "aim" && activeProfile.nodes.some((n) => n.kind === "aim")) {
      notify("This layout has its mouse aim already", "info");
      return;
    }
    const slot = nextFreeSlot(activeProfile.nodes);
    if (slot === null) {
      notify("A layout holds 10 controls, one for each finger. Delete one to add another.", "warn");
      return;
    }
    const id = `${kind}-${Date.now().toString(36)}`;
    const node: KeymapNode =
      kind === "joystick"
        ? { id, kind, label: "Move", key: "WASD", x: 0.16, y: 0.76, radius: 0.1, slot }
        : kind === "aim"
          ? { id, kind, label: "Aim", key: "Mouse", x: 0.55, y: 0.42, radius: 0.2, slot }
          : { id, kind, label: `Key ${slot + 1}`, key: `KeyE`, x: 0.5, y: 0.5, radius: 0.05, slot };
    mutateProfile((p) => ({ ...p, nodes: [...p.nodes, node] }));
    setSelectedNodeId(id);
  };

  const deleteSelected = () => {
    if (!selectedNodeId) return;
    mutateProfile((p) => ({ ...p, nodes: p.nodes.filter((n) => n.id !== selectedNodeId) }));
    setSelectedNodeId(null);
  };

  const createProfile = async () => {
    const id = `custom-${Date.now().toString(36)}`;
    const windows = await invoke<{ pkg: string }[]>("apps_windows").catch(() => []);
    const p: GameProfile = {
      id,
      name: `Custom Game ${profiles.length + 1}`,
      packageName: windows[windows.length - 1]?.pkg ?? displayInfo?.foregroundPackage ?? "",
      nodes: [
        { id: "move", kind: "joystick", label: "Move", key: "WASD", x: 0.16, y: 0.76, radius: 0.1, slot: 0 },
      ],
    };
    setProfiles((prev) => [...prev, p]);
    setActiveId(id);
    setDirty(true);
  };

  const saveAll = async () => {
    try {
      await invoke("keymap_save_profiles", { profiles });
      setDirty(false);
      notify("Keymap profiles saved", "ok");
    } catch (e) {
      notify(`Failed to save profiles: ${String(e)}`, "bad");
    }
  };

  const onCanvasPointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (!dragRef.current || !canvasRef.current || playMode) return;
    const rect = canvasRef.current.getBoundingClientRect();
    const nx = clamp01((e.clientX - rect.left) / rect.width);
    const ny = clamp01((e.clientY - rect.top) / rect.height);
    updateNode(dragRef.current.id, { x: Number(nx.toFixed(4)), y: Number(ny.toFixed(4)) });
  };

  const onCanvasPointerUp = () => {
    dragRef.current = null;
  };

  if (!open) return null;

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 p-4 backdrop-blur-sm">
      <div className="flex max-h-[92vh] w-full max-w-5xl flex-col overflow-hidden rounded-xl border border-white/15 bg-[#11151d] text-white shadow-2xl">
        {/* Header */}
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-white/10 px-4 py-3">
          <div className="flex flex-wrap items-center gap-2">
            <h2 className="text-sm font-semibold tracking-wide text-white">Gaming Keymapper</h2>
            <span className="rounded bg-white/10 px-2 py-0.5 text-[11px] text-sky-300">
              {displayInfo
                ? `VD #${displayInfo.displayId} · ${displayInfo.width}×${displayInfo.height}${displayInfo.foregroundPackage ? ` · ${displayInfo.foregroundPackage}` : ""}`
                : "Offline edit mode (connect desktop to play)"}
            </span>
          </div>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => {
                if (playMode) {
                  releaseAll();
                  setPlayMode(false);
                } else if (!displayInfo) {
                  notify("Launch the Android desktop first to activate live PLAY mode", "warn");
                } else {
                  setPlayMode(true);
                }
              }}
              className={`rounded-md px-3 py-1 text-xs font-semibold transition ${
                playMode
                  ? "bg-emerald-500 text-black hover:bg-emerald-400"
                  : "bg-sky-500 text-black hover:bg-sky-400"
              }`}
            >
              {playMode ? "PLAYING (F1 Stop)" : "Start PLAY Mode"}
            </button>
            <button
              type="button"
              onClick={releaseAll}
              className="rounded-md border border-white/15 px-2.5 py-1 text-xs text-white/80 hover:bg-white/10"
              title="Panic release all held touches (Ctrl+Alt+R)"
            >
              Release All
            </button>
            <button
              type="button"
              onClick={() => {
                releaseAll();
                setPlayMode(false);
                onClose();
              }}
              className="rounded-md border border-white/15 px-2.5 py-1 text-xs text-white/80 hover:bg-white/10"
            >
              Close
            </button>
          </div>
        </div>

        {/* Toolbar */}
        <div className="flex flex-wrap items-center gap-2 border-b border-white/10 bg-white/[0.03] px-4 py-2 text-xs">
          <select
            value={activeProfile?.id ?? ""}
            onChange={(e) => {
              setActiveId(e.target.value);
              setSelectedNodeId(null);
            }}
            className="rounded border border-white/15 bg-[#0b0e14] px-2 py-1 text-xs text-white"
          >
            {profiles.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
          <button
            type="button"
            onClick={createProfile}
            className="rounded border border-white/15 px-2 py-1 hover:bg-white/10"
          >
            + Profile
          </button>
          <button
            type="button"
            onClick={() => addNode("tap")}
            disabled={playMode}
            className="rounded border border-white/15 px-2 py-1 hover:bg-white/10 disabled:opacity-40"
          >
            + Tap Key
          </button>
          <button
            type="button"
            onClick={() => addNode("joystick")}
            disabled={playMode}
            className="rounded border border-white/15 px-2 py-1 hover:bg-white/10 disabled:opacity-40"
          >
            + WASD Pad
          </button>
          <button
            type="button"
            onClick={() => addNode("aim")}
            disabled={playMode}
            className="rounded border border-white/15 px-2 py-1 hover:bg-white/10 disabled:opacity-40"
          >
            + Mouse Aim
          </button>
          <input
            value={activeProfile?.packageName ?? ""}
            onChange={(e) => {
              const packageName = e.target.value.trim();
              mutateProfile((p) => ({ ...p, packageName }));
            }}
            disabled={playMode || !activeProfile}
            aria-label="Game package this layout is for"
            placeholder="com.example.game"
            spellCheck={false}
            className="w-52 rounded border border-white/15 bg-[#0b0e14] px-2 py-1 text-xs text-white disabled:opacity-40"
          />
          {selectedNode && !playMode && (
            <>
              {selectedNode.kind === "tap" && <button
                type="button"
                onClick={() => setRebinding(true)}
                className="rounded border border-sky-400/50 bg-sky-500/20 px-2 py-1 text-sky-200 hover:bg-sky-500/30"
              >
                {rebinding ? "Press a key, or click the layout (Esc cancels)…" : `Rebind (${formatKeyBadge(selectedNode.key)})`}
              </button>}
              <button
                type="button"
                onClick={deleteSelected}
                className="rounded border border-rose-500/40 bg-rose-500/20 px-2 py-1 text-rose-200 hover:bg-rose-500/30"
              >
                Delete
              </button>
            </>
          )}
          <div className="ml-auto flex items-center gap-2">
            <button
              type="button"
              onClick={saveAll}
              className={`rounded px-3 py-1 text-xs font-semibold ${
                dirty ? "bg-amber-400 text-black hover:bg-amber-300" : "border border-white/15 text-white/80 hover:bg-white/10"
              }`}
            >
              {dirty ? "Save Changes*" : "Saved"}
            </button>
          </div>
        </div>

        {/* Interactive 16:9 Canvas */}
        <div className="flex flex-1 flex-col gap-3 overflow-auto p-4">
          <div
            ref={canvasRef}
            onPointerMove={onCanvasPointerMove}
            onPointerUp={onCanvasPointerUp}
            onPointerLeave={onCanvasPointerUp}
            onContextMenu={(e) => e.preventDefault()}
            className="relative mx-auto aspect-video w-full max-w-4xl select-none overflow-hidden rounded-lg border border-white/15 bg-[radial-gradient(circle_at_center,#1b2434_0%,#0c1017_100%)]"
          >
            {/* Subtle guide grid */}
            <div className="pointer-events-none absolute inset-0 bg-[linear-gradient(to_right,rgba(255,255,255,0.04)_1px,transparent_1px),linear-gradient(to_bottom,rgba(255,255,255,0.04)_1px,transparent_1px)] bg-[size:10%_10%]" />

            {activeProfile?.nodes.map((node) => {
              const isSelected = node.id === selectedNodeId;
              const isJoy = node.kind === "joystick" || node.kind === "aim";
              const sizePx = isJoy ? Math.round(node.radius * 520) : 44;
              return (
                <button
                  key={node.id}
                  type="button"
                  onPointerDown={(e) => {
                    e.stopPropagation();
                    if (rebinding) return;
                    setSelectedNodeId(node.id);
                    if (!playMode) {
                      dragRef.current = { id: node.id, startX: e.clientX, startY: e.clientY };
                    }
                  }}
                  style={{
                    left: `${node.x * 100}%`,
                    top: `${node.y * 100}%`,
                    width: sizePx,
                    height: sizePx,
                  }}
                  title={`${node.label} [${node.key}] · slot #${node.slot}`}
                  className={`absolute flex -translate-x-1/2 -translate-y-1/2 flex-col items-center justify-center rounded-full border-2 text-center font-semibold shadow-lg transition ${
                    isJoy
                      ? "border-emerald-400/80 bg-emerald-500/15 text-emerald-200"
                      : "border-sky-400/80 bg-sky-500/25 text-sky-100"
                  } ${isSelected ? "ring-2 ring-amber-300" : ""} ${playMode ? "cursor-default" : "cursor-grab active:cursor-grabbing"}`}
                >
                  <span className="text-[11px] leading-none">{formatKeyBadge(node.key)}</span>
                  <span className="mt-0.5 text-[9px] font-normal text-white/70">{node.label}</span>
                </button>
              );
            })}
          </div>

          <p className="text-center text-[11px] text-white/60">
            Drag buttons to match your in-game HUD · Click a button + <strong>Rebind</strong> to assign any key ·
            <strong> Start PLAY Mode</strong> sends true 10-finger multi-touch over <code>wmd</code> (PC_ONLY, no anti-cheat hook) ·
            {IS_WINDOWS && (
              <>
                In the game's own window, <strong>F1</strong> starts and stops the saved layout made for its package ·
              </>
            )}
            <strong> Ctrl+Alt+R</strong> releases all fingers immediately.
          </p>
        </div>
      </div>
    </div>
  );
}
