//! PLAY mode over the game itself.
//!
//! The keymapper's panel hears keys while its own window is in front, and a game is played
//! with the desktop's window in front: scrcpy's, another process's. So while PLAY mode is
//! on, a low-level keyboard and mouse hook takes the bound keys from that window and turns
//! them into touches. Everything else, and every key pressed anywhere else, is passed on.
//!
//! A game in a window of its own (apps/win) needs no hook: that window plays the layout
//! saved for its app itself, with the same [`Player`], and its mouse aims.
//!
//! The hooks are Windows'. On other hosts [`keymap_play`] answers false and the panel says
//! that it has to stay in front.

#[cfg(any(windows, test))]
use std::collections::HashSet;

use serde::Deserialize;

use crate::keymap::KeymapNode;

/// The layout being played and the display it is played on.
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
#[cfg_attr(not(windows), allow(dead_code))]
pub struct Layout {
    display_id: i32,
    width: i32,
    height: i32,
    nodes: Vec<KeymapNode>,
}

/// Play `layout` over the desktop's window, or stop with None. False when this host
/// cannot take keys from that window.
#[tauri::command]
pub fn keymap_play(layout: Option<Layout>) -> bool {
    #[cfg(windows)]
    {
        hook::play(layout);
        true
    }
    #[cfg(not(windows))]
    {
        let _ = layout;
        false
    }
}

#[cfg(any(windows, test))]
#[derive(Debug, Clone, PartialEq)]
pub(crate) struct Touch {
    pub slot: u8,
    pub action: &'static str,
    pub x: f32,
    pub y: f32,
}

/// What to do about one key or button.
#[cfg(any(windows, test))]
#[derive(Debug, PartialEq)]
pub(crate) enum Answer {
    /// Not ours: the window gets it.
    Pass,
    /// Ours, and these touches come of it.
    Take(Vec<Touch>),
    /// Ours, and every finger is lifted.
    ReleaseAll,
}

#[cfg(any(windows, test))]
#[derive(Clone, Copy, Default)]
pub(crate) struct Modifiers {
    pub ctrl: bool,
    pub alt: bool,
    pub win: bool,
}

#[cfg(any(windows, test))]
pub(crate) struct Player {
    layout: Layout,
    /// Keys whose press was taken, so that their repeats and release are too.
    taken: HashSet<String>,
    /// Of those, the ones holding a finger down.
    held: HashSet<String>,
    stick_down: bool,
    /// Where the aiming finger is, while it is down.
    aiming: Option<(f32, f32)>,
    paused: bool,
}

#[cfg(any(windows, test))]
impl Player {
    fn new(layout: Layout) -> Self {
        Player { layout, taken: HashSet::new(), held: HashSet::new(), stick_down: false, aiming: None, paused: false }
    }

    /// A game's window plays `nodes` on whatever its display is at each event ([`Player::sized`]).
    pub fn for_window(nodes: Vec<KeymapNode>) -> Self {
        Player::new(Layout { display_id: -1, width: 0, height: 0, nodes })
    }

    pub fn sized(&mut self, width: u32, height: u32) {
        (self.layout.width, self.layout.height) = (width as i32, height as i32);
    }

    /// `mods` without a key that is itself a button of the layout: Ctrl to crouch is no shortcut.
    pub fn without_bound(&self, mods: Modifiers) -> Modifiers {
        let bound = |a: &str, b: &str| self.tap(a).is_some() || self.tap(b).is_some();
        Modifiers {
            ctrl: mods.ctrl && !bound("ControlLeft", "ControlRight"),
            alt: mods.alt && !bound("AltLeft", "AltRight"),
            win: mods.win,
        }
    }

    fn aim_node(&self) -> Option<&KeymapNode> {
        self.layout.nodes.iter().find(|n| n.kind == "aim")
    }

    pub fn aims(&self) -> bool {
        self.aim_node().is_some()
    }

    /// The mouse moved this many display pixels: the aiming finger drags as far, put down
    /// again at its middle when it leaves the patch of screen the game turns the view by.
    pub fn aim(&mut self, dx: f32, dy: f32) -> Vec<Touch> {
        let Some(node) = self.aim_node() else { return Vec::new() };
        let (slot, (cx, cy)) = (node.slot, self.at(node));
        let reach = node.radius * self.layout.width.min(self.layout.height) as f32;
        let mut out = Vec::new();
        let touch = |action, x, y| Touch { slot, action, x, y };
        let (mut x, mut y) = match self.aiming {
            Some(at) => at,
            None => {
                out.push(touch("down", cx, cy));
                (cx, cy)
            }
        };
        if (x + dx - cx).hypot(y + dy - cy) > reach && (x, y) != (cx, cy) {
            out.push(touch("up", x, y));
            out.push(touch("down", cx, cy));
            (x, y) = (cx, cy);
        }
        (x, y) = (x + dx, y + dy);
        out.push(touch("move", x, y));
        self.aiming = Some((x, y));
        out
    }

    fn at(&self, node: &KeymapNode) -> (f32, f32) {
        (node.x * self.layout.width as f32, node.y * self.layout.height as f32)
    }

    fn tap(&self, code: &str) -> Option<&KeymapNode> {
        self.layout.nodes.iter().find(|n| n.kind == "tap" && n.key == code)
    }

    fn stick(&self) -> Option<&KeymapNode> {
        self.layout.nodes.iter().find(|n| n.kind == "joystick")
    }

    /// A key given to a button of its own is that button's, as in the panel.
    fn steers(&self, code: &str) -> bool {
        matches!(
            code,
            "KeyW" | "KeyA" | "KeyS" | "KeyD" | "ArrowUp" | "ArrowDown" | "ArrowLeft" | "ArrowRight"
        ) && self.stick().is_some()
            && self.tap(code).is_none()
    }

    /// One key or button going down (repeats included) or up. `ours` is whether it is
    /// pressed at the desktop's window, asked only when the answer matters.
    pub fn event(&mut self, code: &str, down: bool, mods: Modifiers, ours: impl FnOnce() -> bool) -> Answer {
        if !down {
            if !self.taken.remove(code) {
                return Answer::Pass;
            }
            if !self.held.remove(code) {
                return Answer::Take(Vec::new());
            }
            return Answer::Take(self.touches(code, "up"));
        }
        if self.taken.contains(code) {
            return Answer::Take(Vec::new());
        }
        let panic = code == "KeyR" && mods.ctrl && mods.alt;
        let pause = code == "F1" && !mods.ctrl && !mods.alt && !mods.win;
        if panic || pause {
            if !ours() {
                return Answer::Pass;
            }
            self.taken.insert(code.to_string());
            self.held.clear();
            self.stick_down = false;
            self.aiming = None;
            if pause {
                self.paused = !self.paused;
            }
            return Answer::ReleaseAll;
        }
        // With one of these held it is a shortcut: Alt+Tab, Ctrl+C, Win+D.
        if self.paused || mods.ctrl || mods.alt || mods.win {
            return Answer::Pass;
        }
        if !(self.steers(code) || self.tap(code).is_some()) || !ours() {
            return Answer::Pass;
        }
        self.taken.insert(code.to_string());
        self.held.insert(code.to_string());
        Answer::Take(self.touches(code, "down"))
    }

    fn touches(&mut self, code: &str, action: &'static str) -> Vec<Touch> {
        if self.steers(code) {
            return self.steer().into_iter().collect();
        }
        self.tap(code)
            .map(|n| {
                let (x, y) = self.at(n);
                Touch { slot: n.slot, action, x, y }
            })
            .into_iter()
            .collect()
    }

    /// Where the stick's finger goes for the direction keys held now.
    fn steer(&mut self) -> Option<Touch> {
        let stick = self.stick()?;
        let (slot, (cx, cy)) = (stick.slot, self.at(stick));
        let radius = stick.radius * self.layout.width.min(self.layout.height) as f32;
        let on = |a: &str, b: &str| f32::from(self.held.contains(a) || self.held.contains(b));
        let vx = on("KeyD", "ArrowRight") - on("KeyA", "ArrowLeft");
        let vy = on("KeyS", "ArrowDown") - on("KeyW", "ArrowUp");
        let len = vx.hypot(vy);
        if len == 0.0 {
            return std::mem::take(&mut self.stick_down).then_some(Touch { slot, action: "up", x: cx, y: cy });
        }
        let action = if std::mem::replace(&mut self.stick_down, true) { "move" } else { "down" };
        Some(Touch { slot, action, x: cx + vx / len * radius, y: cy + vy / len * radius })
    }
}

/// The browser's `event.code` for a key, which is what a profile stores. Both name the
/// place on the keyboard and not the letter, so a layout plays the same on any language's.
#[cfg(any(windows, test))]
pub(crate) fn key_code(scan: u32, extended: bool) -> Option<&'static str> {
    if extended {
        return Some(match scan {
            0x1C => "NumpadEnter",
            0x1D => "ControlRight",
            0x35 => "NumpadDivide",
            0x36 => "ShiftRight",
            0x38 => "AltRight",
            0x45 => "NumLock",
            0x47 => "Home",
            0x48 => "ArrowUp",
            0x49 => "PageUp",
            0x4B => "ArrowLeft",
            0x4D => "ArrowRight",
            0x4F => "End",
            0x50 => "ArrowDown",
            0x51 => "PageDown",
            0x52 => "Insert",
            0x53 => "Delete",
            _ => return None,
        });
    }
    const PLAIN: [&str; 0x59] = [
        "", "Escape", "Digit1", "Digit2", "Digit3", "Digit4", "Digit5", "Digit6", "Digit7", "Digit8",
        "Digit9", "Digit0", "Minus", "Equal", "Backspace", "Tab", "KeyQ", "KeyW", "KeyE", "KeyR",
        "KeyT", "KeyY", "KeyU", "KeyI", "KeyO", "KeyP", "BracketLeft", "BracketRight", "Enter",
        "ControlLeft", "KeyA", "KeyS", "KeyD", "KeyF", "KeyG", "KeyH", "KeyJ", "KeyK", "KeyL",
        "Semicolon", "Quote", "Backquote", "ShiftLeft", "Backslash", "KeyZ", "KeyX", "KeyC", "KeyV",
        "KeyB", "KeyN", "KeyM", "Comma", "Period", "Slash", "ShiftRight", "NumpadMultiply",
        "AltLeft", "Space", "CapsLock", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10",
        "Pause", "ScrollLock", "Numpad7", "Numpad8", "Numpad9", "NumpadSubtract", "Numpad4",
        "Numpad5", "Numpad6", "NumpadAdd", "Numpad1", "Numpad2", "Numpad3", "Numpad0",
        "NumpadDecimal", "", "", "IntlBackslash", "F11", "F12",
    ];
    PLAIN.get(scan as usize).copied().filter(|c| !c.is_empty())
}

#[cfg(windows)]
mod hook {
    use std::sync::atomic::{AtomicU64, Ordering};
    use std::sync::{Mutex, MutexGuard};

    use windows_sys::Win32::Foundation::{LPARAM, LRESULT, POINT, RECT, WPARAM};
    use windows_sys::Win32::Graphics::Gdi::ScreenToClient;
    use windows_sys::Win32::UI::Input::KeyboardAndMouse::{
        GetAsyncKeyState, VK_CONTROL, VK_LWIN, VK_MENU, VK_RWIN,
    };
    use windows_sys::Win32::UI::WindowsAndMessaging::{
        CallNextHookEx, DispatchMessageW, GetAncestor, GetClientRect, GetForegroundWindow, GetMessageW,
        KillTimer, SetTimer, SetWindowsHookExW, UnhookWindowsHookEx, WindowFromPoint, GA_ROOT, HC_ACTION,
        KBDLLHOOKSTRUCT, LLKHF_EXTENDED, MSG, MSLLHOOKSTRUCT, WH_KEYBOARD_LL, WH_MOUSE_LL, WM_KEYDOWN,
        WM_KEYUP, WM_LBUTTONDOWN, WM_LBUTTONUP, WM_RBUTTONDOWN, WM_RBUTTONUP, WM_SYSKEYDOWN, WM_SYSKEYUP,
    };

    use super::{key_code, Answer, Layout, Modifiers, Player};

    static PLAYER: Mutex<Option<Player>> = Mutex::new(None);
    /// Which call to [`play`] is the live one: a hook thread of an earlier one ends.
    static GENERATION: AtomicU64 = AtomicU64::new(0);

    fn player() -> MutexGuard<'static, Option<Player>> {
        PLAYER.lock().unwrap_or_else(|e| e.into_inner())
    }

    pub fn play(layout: Option<Layout>) {
        let mine = GENERATION.fetch_add(1, Ordering::SeqCst) + 1;
        let playing = layout.is_some();
        let before = std::mem::replace(&mut *player(), layout.map(Player::new));
        if let Some(before) = before.filter(|p| !p.held.is_empty()) {
            release_all(before.layout.display_id);
        }
        if playing {
            std::thread::spawn(move || run(mine));
        }
    }

    fn release_all(display: i32) {
        crate::keymap::send_input(move |wm| {
            wm.game_release_all(display);
        });
    }

    /// A low-level hook is called back on the thread that installed it, while that thread
    /// pumps messages. The timer is what makes it notice that its turn is over.
    fn run(mine: u64) {
        unsafe {
            let keys = SetWindowsHookExW(WH_KEYBOARD_LL, Some(on_key), std::ptr::null_mut(), 0);
            let mouse = SetWindowsHookExW(WH_MOUSE_LL, Some(on_mouse), std::ptr::null_mut(), 0);
            if keys.is_null() || mouse.is_null() {
                log::warn!("keymap: could not install a hook ({})", std::io::Error::last_os_error());
            }
            let timer = SetTimer(std::ptr::null_mut(), 0, 200, None);
            let mut msg: MSG = std::mem::zeroed();
            while GENERATION.load(Ordering::SeqCst) == mine && GetMessageW(&mut msg, std::ptr::null_mut(), 0, 0) > 0 {
                DispatchMessageW(&msg);
            }
            KillTimer(std::ptr::null_mut(), timer);
            for hook in [keys, mouse] {
                if !hook.is_null() {
                    UnhookWindowsHookEx(hook);
                }
            }
        }
    }

    /// Whether to keep the event from the window.
    fn take(code: &str, down: bool, ours: impl FnOnce() -> bool) -> bool {
        let mods = if down { modifiers() } else { Modifiers::default() };
        let mut guard = player();
        let Some(player) = guard.as_mut() else { return false };
        let display = player.layout.display_id;
        match player.event(code, down, mods, ours) {
            Answer::Pass => false,
            Answer::ReleaseAll => {
                release_all(display);
                true
            }
            Answer::Take(touches) => {
                for t in touches {
                    crate::keymap::send_input(move |wm| {
                        wm.game_touch(display, t.slot, t.action, t.x, t.y);
                    });
                }
                true
            }
        }
    }

    /// A modifier this layout took for a button is not among them: Windows never saw it.
    fn modifiers() -> Modifiers {
        let on = |vk: u16| unsafe { GetAsyncKeyState(vk as i32) as u16 & 0x8000 != 0 };
        Modifiers { ctrl: on(VK_CONTROL), alt: on(VK_MENU), win: on(VK_LWIN) || on(VK_RWIN) }
    }

    unsafe extern "system" fn on_key(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
        if code == HC_ACTION as i32 {
            let down = matches!(wparam as u32, WM_KEYDOWN | WM_SYSKEYDOWN);
            let up = matches!(wparam as u32, WM_KEYUP | WM_SYSKEYUP);
            let key = &*(lparam as *const KBDLLHOOKSTRUCT);
            if let Some(name) = key_code(key.scanCode, key.flags & LLKHF_EXTENDED != 0) {
                if (down || up) && take(name, down, crate::hotkeys::any_desktop_in_front) {
                    return 1;
                }
            }
        }
        CallNextHookEx(std::ptr::null_mut(), code, wparam, lparam)
    }

    unsafe extern "system" fn on_mouse(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
        if code == HC_ACTION as i32 {
            // First, as it answers for every move of the mouse.
            let button = match wparam as u32 {
                WM_LBUTTONDOWN => Some(("MouseLeft", true)),
                WM_LBUTTONUP => Some(("MouseLeft", false)),
                WM_RBUTTONDOWN => Some(("MouseRight", true)),
                WM_RBUTTONUP => Some(("MouseRight", false)),
                _ => None,
            };
            if let Some((name, down)) = button {
                let at = (*(lparam as *const MSLLHOOKSTRUCT)).pt;
                if take(name, down, || crate::hotkeys::any_desktop_in_front() && over_picture(at)) {
                    return 1;
                }
            }
        }
        CallNextHookEx(std::ptr::null_mut(), code, wparam, lparam)
    }

    /// Over the picture of the window in front, and not its frame or another window.
    unsafe fn over_picture(at: POINT) -> bool {
        let front = GetAncestor(GetForegroundWindow(), GA_ROOT);
        if front.is_null() || GetAncestor(WindowFromPoint(at), GA_ROOT) != front {
            return false;
        }
        let mut p = at;
        let mut r: RECT = std::mem::zeroed();
        ScreenToClient(front, &mut p) != 0
            && GetClientRect(front, &mut r) != 0
            && (0..r.right).contains(&p.x)
            && (0..r.bottom).contains(&p.y)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn node(kind: &str, key: &str, slot: u8) -> KeymapNode {
        serde_json::from_value(serde_json::json!({
            "id": key, "kind": kind, "label": key, "key": key, "x": 0.5, "y": 0.5, "radius": 0.1, "slot": slot,
        }))
        .unwrap()
    }

    fn player(nodes: Vec<KeymapNode>) -> Player {
        Player::new(Layout { display_id: 7, width: 2000, height: 1000, nodes })
    }

    fn game() -> Player {
        player(vec![node("joystick", "WASD", 0), node("tap", "MouseLeft", 1), node("tap", "KeyF", 2)])
    }

    const NONE: Modifiers = Modifiers { ctrl: false, alt: false, win: false };

    fn touch(slot: u8, action: &'static str, x: f32, y: f32) -> Answer {
        Answer::Take(vec![Touch { slot, action, x, y }])
    }

    #[test]
    fn a_bound_key_is_one_touch_however_long_it_is_held() {
        let mut p = game();
        assert_eq!(p.event("KeyF", true, NONE, || true), touch(2, "down", 1000.0, 500.0));
        assert_eq!(p.event("KeyF", true, NONE, || true), Answer::Take(vec![]));
        // The window may have changed since: the finger is lifted all the same.
        assert_eq!(p.event("KeyF", false, NONE, || false), touch(2, "up", 1000.0, 500.0));
        assert_eq!(p.event("MouseLeft", true, NONE, || true), touch(1, "down", 1000.0, 500.0));
    }

    #[test]
    fn what_is_not_the_games_is_passed_on() {
        let mut p = game();
        assert_eq!(p.event("KeyF", true, NONE, || false), Answer::Pass);
        assert_eq!(p.event("KeyF", false, NONE, || true), Answer::Pass);
        assert_eq!(p.event("KeyZ", true, NONE, || true), Answer::Pass);
        assert_eq!(p.event("KeyF", true, Modifiers { ctrl: true, ..NONE }, || true), Answer::Pass);
        assert_eq!(p.event("F1", true, NONE, || false), Answer::Pass);
    }

    #[test]
    fn the_stick_is_one_finger_for_all_its_keys() {
        let mut p = game();
        assert_eq!(p.event("KeyD", true, NONE, || true), touch(0, "down", 1100.0, 500.0));
        let Answer::Take(diagonal) = p.event("KeyW", true, NONE, || true) else { panic!() };
        assert_eq!(diagonal[0].action, "move");
        assert!((diagonal[0].x - 1070.7).abs() < 0.1 && (diagonal[0].y - 429.3).abs() < 0.1);
        assert_eq!(p.event("KeyD", false, NONE, || true), touch(0, "move", 1000.0, 400.0));
        assert_eq!(p.event("KeyW", false, NONE, || true), touch(0, "up", 1000.0, 500.0));
        // A key with a button of its own does not steer.
        let mut p = player(vec![node("joystick", "WASD", 0), node("tap", "ArrowUp", 3)]);
        assert_eq!(p.event("ArrowUp", true, NONE, || true), touch(3, "down", 1000.0, 500.0));
    }

    #[test]
    fn the_mouse_drags_one_finger_and_starts_again_at_the_edge() {
        let mut p = Player::for_window(vec![node("aim", "Mouse", 8)]);
        p.sized(2000, 1000);
        let t = |action, x, y| Touch { slot: 8, action, x, y };
        assert_eq!(p.aim(60.0, 0.0), vec![t("down", 1000.0, 500.0), t("move", 1060.0, 500.0)]);
        assert_eq!(p.aim(0.0, 30.0), vec![t("move", 1060.0, 530.0)]);
        assert_eq!(
            p.aim(60.0, 0.0),
            vec![t("up", 1060.0, 530.0), t("down", 1000.0, 500.0), t("move", 1060.0, 500.0)]
        );
        assert!(!game().aims() && game().aim(5.0, 5.0).is_empty());
    }

    #[test]
    fn a_modifier_with_a_button_of_its_own_is_no_shortcut() {
        let ctrl = Modifiers { ctrl: true, ..NONE };
        let mut p = player(vec![node("tap", "ControlLeft", 0), node("tap", "KeyF", 1)]);
        let m = p.without_bound(ctrl);
        assert_eq!(p.event("ControlLeft", true, m, || true), touch(0, "down", 1000.0, 500.0));
        assert_eq!(p.event("KeyF", true, m, || true), touch(1, "down", 1000.0, 500.0));
        assert!(game().without_bound(ctrl).ctrl);
    }

    #[test]
    fn f1_gives_the_keys_back_and_takes_them_again() {
        let mut p = game();
        p.event("KeyD", true, NONE, || true);
        assert_eq!(p.event("F1", true, NONE, || true), Answer::ReleaseAll);
        assert_eq!(p.event("F1", true, NONE, || true), Answer::Take(vec![]));
        p.event("F1", false, NONE, || true);
        // Its press never reached the window, so neither does its release.
        assert_eq!(p.event("KeyD", false, NONE, || true), Answer::Take(vec![]));
        assert_eq!(p.event("KeyF", true, NONE, || true), Answer::Pass);
        assert_eq!(p.event("F1", true, NONE, || true), Answer::ReleaseAll);
        assert_eq!(p.event("KeyD", true, NONE, || true), touch(0, "down", 1100.0, 500.0));
        let both = Modifiers { ctrl: true, alt: true, win: false };
        assert_eq!(p.event("KeyR", true, both, || true), Answer::ReleaseAll);
    }

    #[test]
    fn scan_codes_are_the_browsers_names() {
        for (scan, extended, name) in [
            (0x01, false, "Escape"), (0x0B, false, "Digit0"), (0x11, false, "KeyW"), (0x1E, false, "KeyA"),
            (0x2A, false, "ShiftLeft"), (0x2E, false, "KeyC"), (0x36, true, "ShiftRight"), (0x39, false, "Space"),
            (0x3B, false, "F1"), (0x48, true, "ArrowUp"), (0x48, false, "Numpad8"), (0x53, false, "NumpadDecimal"),
            (0x56, false, "IntlBackslash"), (0x58, false, "F12"), (0x1D, true, "ControlRight"),
        ] {
            assert_eq!(key_code(scan, extended), Some(name));
        }
        assert_eq!(key_code(0x54, false), None);
        assert_eq!(key_code(0x59, false), None);
    }
}
