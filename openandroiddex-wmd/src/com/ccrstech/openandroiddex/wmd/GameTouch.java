package com.ccrstech.openandroiddex.wmd;

import android.os.IBinder;
import android.os.SystemClock;
import android.view.InputDevice;
import android.view.InputEvent;
import android.view.KeyCharacterMap;
import android.view.KeyEvent;
import android.view.MotionEvent;

import java.net.Socket;
import java.util.HashMap;
import java.util.Map;

/**
 * Low-latency 10-finger multi-touch and holdable key injector for PC gaming
 * keymapping on a virtual display.
 *
 * <p>Unlike {@link AppInput} (which models a single mouse pointer), this tracks
 * up to {@value #MAX_SLOTS} independent touch pointers per display so WASD,
 * aim swipe, fire, scope, jump, and crouch can all be held simultaneously.
 *
 * <p>All events carry {@code setDisplayId(displayId)} so gaming touches land
 * strictly inside the PC desktop's virtual display — never on the phone's own
 * physical screen. Touches are owned by the PC socket that pressed them and
 * automatically released if that socket disconnects.
 */
final class GameTouch {

    static final int MAX_SLOTS = 10;
    private static final int INJECT_ASYNC = 0;

    private static Object inputManager;
    private static final Map<Integer, DisplayState> DISPLAYS = new HashMap<>();

    private GameTouch() {
    }

    private static synchronized Object manager() {
        if (inputManager == null) {
            IBinder b = (IBinder) Refl.callStatic(
                    Refl.cls("android.os.ServiceManager"),
                    "getService", new Class<?>[]{String.class}, "input");
            if (b == null) throw new Refl.WmError("no input service");
            inputManager = Refl.callStatic(
                    Refl.cls("android.hardware.input.IInputManager$Stub"),
                    "asInterface", new Class<?>[]{IBinder.class}, b);
        }
        return inputManager;
    }

    private static DisplayState stateFor(int displayId) {
        DisplayState st = DISPLAYS.get(displayId);
        if (st == null) {
            st = new DisplayState(displayId);
            DISPLAYS.put(displayId, st);
        }
        return st;
    }

    static synchronized void touch(Socket owner, int displayId, int slot, String action, float x, float y) {
        if (slot < 0 || slot >= MAX_SLOTS) {
            throw new IllegalArgumentException("slot must be 0.." + (MAX_SLOTS - 1));
        }
        DisplayState st = stateFor(displayId);
        String act = action.toLowerCase();
        if ("down".equals(act)) {
            st.pointerDown(owner, slot, x, y);
        } else if ("move".equals(act)) {
            st.pointerMove(owner, slot, x, y);
        } else if ("up".equals(act)) {
            st.pointerUp(slot, x, y);
        } else {
            throw new IllegalArgumentException("unknown action: " + action);
        }
    }

    static synchronized void key(Socket owner, int displayId, int keyCode, boolean down) {
        stateFor(displayId).key(owner, keyCode, down);
    }

    static synchronized void releaseAll(int displayId) {
        DisplayState st = DISPLAYS.remove(displayId);
        if (st != null) st.releaseAll();
    }

    static synchronized void dropOwnedBy(Socket owner) {
        if (owner == null) return;
        for (DisplayState st : DISPLAYS.values()) {
            st.releaseOwnedBy(owner);
        }
    }

    /** Returns {@code [width, height]} for {@code displayId}, or null if unavailable. */
    static int[] displaySize(int displayId) {
        try {
            Object dm = Refl.callStatic(
                    Refl.cls("android.hardware.display.DisplayManagerGlobal"),
                    "getInstance", new Class<?>[0]);
            if (dm == null) return null;
            Object info = Refl.callSig(dm, "getDisplayInfo", new Class<?>[]{int.class}, displayId);
            if (info == null) return null;
            int w = info.getClass().getField("logicalWidth").getInt(info);
            int h = info.getClass().getField("logicalHeight").getInt(info);
            if (w > 0 && h > 0) return new int[]{w, h};
        } catch (Throwable ignored) {
        }
        return null;
    }

    private static final class Slot {
        boolean active;
        float x;
        float y;
        Socket owner;
    }

    private static final class HeldKey {
        final long downTime;
        final Socket owner;

        HeldKey(long downTime, Socket owner) {
            this.downTime = downTime;
            this.owner = owner;
        }
    }

    private static final class DisplayState {
        final int displayId;
        final Slot[] slots = new Slot[MAX_SLOTS];
        final Map<Integer, HeldKey> heldKeys = new HashMap<>();
        long downTime;

        DisplayState(int displayId) {
            this.displayId = displayId;
            for (int i = 0; i < MAX_SLOTS; i++) {
                slots[i] = new Slot();
            }
        }

        int activeCount() {
            int n = 0;
            for (Slot s : slots) {
                if (s.active) n++;
            }
            return n;
        }

        void pointerDown(Socket owner, int slot, float x, float y) {
            Slot s = slots[slot];
            if (s.active) {
                pointerMove(owner, slot, x, y);
                return;
            }
            long now = SystemClock.uptimeMillis();
            boolean first = activeCount() == 0;
            if (first) downTime = now;
            s.active = true;
            s.x = x;
            s.y = y;
            s.owner = owner;
            int action = first
                    ? MotionEvent.ACTION_DOWN
                    : MotionEvent.ACTION_POINTER_DOWN | (activeIndexOf(slot) << MotionEvent.ACTION_POINTER_INDEX_SHIFT);
            emitMotion(action, now);
        }

        void pointerMove(Socket owner, int slot, float x, float y) {
            Slot s = slots[slot];
            if (!s.active) {
                pointerDown(owner, slot, x, y);
                return;
            }
            s.x = x;
            s.y = y;
            s.owner = owner;
            emitMotion(MotionEvent.ACTION_MOVE, SystemClock.uptimeMillis());
        }

        void pointerUp(int slot, float x, float y) {
            Slot s = slots[slot];
            if (!s.active) return;
            s.x = x;
            s.y = y;
            int count = activeCount();
            long now = SystemClock.uptimeMillis();
            int action = count == 1
                    ? MotionEvent.ACTION_UP
                    : MotionEvent.ACTION_POINTER_UP | (activeIndexOf(slot) << MotionEvent.ACTION_POINTER_INDEX_SHIFT);
            emitMotion(action, now);
            s.active = false;
            s.owner = null;
        }

        void key(Socket owner, int keyCode, boolean down) {
            long now = SystemClock.uptimeMillis();
            if (down) {
                HeldKey prev = heldKeys.get(keyCode);
                long dt = prev != null ? prev.downTime : now;
                int repeat = prev != null ? 1 : 0;
                heldKeys.put(keyCode, new HeldKey(dt, owner));
                emit(new KeyEvent(dt, now, KeyEvent.ACTION_DOWN, keyCode, repeat, 0,
                        KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD));
            } else {
                HeldKey prev = heldKeys.remove(keyCode);
                long dt = prev != null ? prev.downTime : now;
                emit(new KeyEvent(dt, now, KeyEvent.ACTION_UP, keyCode, 0, 0,
                        KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD));
            }
        }

        void releaseAll() {
            for (int i = MAX_SLOTS - 1; i >= 0; i--) {
                if (slots[i].active) {
                    pointerUp(i, slots[i].x, slots[i].y);
                }
            }
            long now = SystemClock.uptimeMillis();
            for (Map.Entry<Integer, HeldKey> e : heldKeys.entrySet()) {
                emit(new KeyEvent(e.getValue().downTime, now, KeyEvent.ACTION_UP, e.getKey(), 0, 0,
                        KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD));
            }
            heldKeys.clear();
        }

        void releaseOwnedBy(Socket owner) {
            for (int i = MAX_SLOTS - 1; i >= 0; i--) {
                if (slots[i].active && slots[i].owner == owner) {
                    pointerUp(i, slots[i].x, slots[i].y);
                }
            }
            long now = SystemClock.uptimeMillis();
            heldKeys.entrySet().removeIf(e -> {
                if (e.getValue().owner == owner) {
                    emit(new KeyEvent(e.getValue().downTime, now, KeyEvent.ACTION_UP, e.getKey(), 0, 0,
                            KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD));
                    return true;
                }
                return false;
            });
        }

        private int activeIndexOf(int slot) {
            int idx = 0;
            for (int i = 0; i < MAX_SLOTS; i++) {
                if (!slots[i].active) continue;
                if (i == slot) return idx;
                idx++;
            }
            return 0;
        }

        private void emitMotion(int action, long eventTime) {
            int n = activeCount();
            if (n <= 0) return;
            MotionEvent.PointerProperties[] props = new MotionEvent.PointerProperties[n];
            MotionEvent.PointerCoords[] coords = new MotionEvent.PointerCoords[n];
            int idx = 0;
            for (int i = 0; i < MAX_SLOTS; i++) {
                Slot s = slots[i];
                if (!s.active) continue;
                MotionEvent.PointerProperties p = new MotionEvent.PointerProperties();
                p.id = i;
                p.toolType = MotionEvent.TOOL_TYPE_FINGER;
                props[idx] = p;

                MotionEvent.PointerCoords c = new MotionEvent.PointerCoords();
                c.x = s.x;
                c.y = s.y;
                c.pressure = 1.0f;
                c.size = 1.0f;
                coords[idx] = c;
                idx++;
            }
            MotionEvent ev = MotionEvent.obtain(
                    downTime, eventTime, action, n, props, coords,
                    0, 0, 1.0f, 1.0f, 0, 0, InputDevice.SOURCE_TOUCHSCREEN, 0);
            try {
                emit(ev);
            } finally {
                ev.recycle();
            }
        }

        private void emit(InputEvent e) {
            try {
                Refl.callSig(e, "setDisplayId", new Class<?>[]{int.class}, displayId);
                Refl.callSig(manager(), "injectInputEvent", new Class<?>[]{InputEvent.class, int.class}, e, INJECT_ASYNC);
            } catch (Refl.WmError err) {
                System.out.println("gametouch refused on display " + displayId + " (" + err.getMessage() + ")");
                System.out.flush();
            }
        }
    }
}
