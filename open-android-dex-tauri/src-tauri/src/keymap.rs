//! Gaming keymapper backend for Dex-X.
//!
//! Stores portable normalized (0..1) game control profiles in JSON under the
//! app config directory and dispatches low-latency 10-finger multi-touch &
//! holdable key events straight through the privileged `openandroiddex-wmd`
//! daemon (`GameTouch`, PC_ONLY) onto the active virtual display.

use std::fs;
use std::path::PathBuf;
use std::sync::{mpsc, Mutex, OnceLock};

use serde::{Deserialize, Serialize};
use tauri::{AppHandle, Manager};

use crate::wm::WmClient;

static WM: Mutex<Option<WmClient>> = Mutex::new(None);

fn with_wm<T>(f: impl FnOnce(&WmClient) -> T) -> T {
    let mut guard = WM.lock().unwrap_or_else(|e| e.into_inner());
    let client = guard.get_or_insert_with(WmClient::new);
    f(client)
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct KeymapNode {
    pub id: String,
    /// "tap" | "joystick" | "aim" | "swipe"
    pub kind: String,
    pub label: String,
    /// Keyboard event.code (e.g. "KeyF", "Space", "MouseLeft", "WASD")
    pub key: String,
    /// Normalized position (0.0 .. 1.0) relative to virtual display size
    pub x: f32,
    pub y: f32,
    /// Joystick radius (normalized to min(width, height))
    #[serde(default = "default_radius")]
    pub radius: f32,
    /// Swipe end coordinate (normalized) when kind == "swipe"
    #[serde(default)]
    pub end_x: Option<f32>,
    #[serde(default)]
    pub end_y: Option<f32>,
    /// Fixed multi-touch finger slot (0..9)
    #[serde(default)]
    pub slot: u8,
}

fn default_radius() -> f32 {
    0.09
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct GameProfile {
    pub id: String,
    pub name: String,
    #[serde(default)]
    pub package_name: String,
    #[serde(default)]
    pub nodes: Vec<KeymapNode>,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct GameDisplayInfo {
    pub display_id: i32,
    pub width: i32,
    pub height: i32,
    pub foreground_package: Option<String>,
}

fn profiles_path(app: &AppHandle) -> Result<PathBuf, String> {
    let dir = app
        .path()
        .app_config_dir()
        .map_err(|e| format!("cannot resolve config dir: {e}"))?;
    fs::create_dir_all(&dir).map_err(|e| format!("cannot create config dir: {e}"))?;
    Ok(dir.join("keymap-profiles.json"))
}

pub fn clamp_norm(v: f32) -> f32 {
    if !v.is_finite() {
        0.5
    } else {
        v.clamp(0.0, 1.0)
    }
}

pub fn sanitize_profiles(profiles: &mut [GameProfile]) {
    for p in profiles.iter_mut() {
        let mut used = [false; 10];
        for n in p.nodes.iter_mut() {
            n.x = clamp_norm(n.x);
            n.y = clamp_norm(n.y);
            n.radius = n.radius.clamp(0.03, 0.25);
            if let Some(ex) = n.end_x {
                n.end_x = Some(clamp_norm(ex));
            }
            if let Some(ey) = n.end_y {
                n.end_y = Some(clamp_norm(ey));
            }
            // The finger it was given, unless another control has it already.
            let own = n.slot as usize;
            let slot = if own < 10 && !used[own] { own } else { used.iter().position(|u| !u).unwrap_or(9) };
            used[slot] = true;
            n.slot = slot as u8;
        }
    }
}

pub fn default_profiles() -> Vec<GameProfile> {
    vec![
        GameProfile {
            id: "pubg-bgmi".into(),
            name: "PUBG / BGMI".into(),
            package_name: "com.tencent.ig".into(),
            nodes: vec![
                KeymapNode { id: "move".into(), kind: "joystick".into(), label: "Move".into(), key: "WASD".into(), x: 0.16, y: 0.76, radius: 0.10, end_x: None, end_y: None, slot: 0 },
                KeymapNode { id: "fire".into(), kind: "tap".into(), label: "Fire".into(), key: "MouseLeft".into(), x: 0.85, y: 0.73, radius: 0.05, end_x: None, end_y: None, slot: 1 },
                KeymapNode { id: "scope".into(), kind: "tap".into(), label: "ADS / Scope".into(), key: "MouseRight".into(), x: 0.92, y: 0.56, radius: 0.05, end_x: None, end_y: None, slot: 2 },
                KeymapNode { id: "jump".into(), kind: "tap".into(), label: "Jump".into(), key: "Space".into(), x: 0.93, y: 0.79, radius: 0.05, end_x: None, end_y: None, slot: 3 },
                KeymapNode { id: "crouch".into(), kind: "tap".into(), label: "Crouch".into(), key: "KeyC".into(), x: 0.86, y: 0.89, radius: 0.05, end_x: None, end_y: None, slot: 4 },
                KeymapNode { id: "prone".into(), kind: "tap".into(), label: "Prone".into(), key: "KeyZ".into(), x: 0.78, y: 0.91, radius: 0.05, end_x: None, end_y: None, slot: 5 },
                KeymapNode { id: "reload".into(), kind: "tap".into(), label: "Reload".into(), key: "KeyR".into(), x: 0.72, y: 0.86, radius: 0.05, end_x: None, end_y: None, slot: 6 },
                KeymapNode { id: "pickup".into(), kind: "tap".into(), label: "Loot / Use".into(), key: "KeyF".into(), x: 0.70, y: 0.55, radius: 0.05, end_x: None, end_y: None, slot: 7 },
                KeymapNode { id: "aim".into(), kind: "aim".into(), label: "Aim".into(), key: "Mouse".into(), x: 0.55, y: 0.42, radius: 0.20, end_x: None, end_y: None, slot: 8 },
            ],
        },
        GameProfile {
            id: "free-fire".into(),
            name: "Free Fire".into(),
            package_name: "com.dts.freefireth".into(),
            nodes: vec![
                KeymapNode { id: "move".into(), kind: "joystick".into(), label: "Move".into(), key: "WASD".into(), x: 0.15, y: 0.76, radius: 0.10, end_x: None, end_y: None, slot: 0 },
                KeymapNode { id: "fire".into(), kind: "tap".into(), label: "Fire".into(), key: "MouseLeft".into(), x: 0.86, y: 0.72, radius: 0.05, end_x: None, end_y: None, slot: 1 },
                KeymapNode { id: "scope".into(), kind: "tap".into(), label: "Scope".into(), key: "MouseRight".into(), x: 0.92, y: 0.49, radius: 0.05, end_x: None, end_y: None, slot: 2 },
                KeymapNode { id: "jump".into(), kind: "tap".into(), label: "Jump".into(), key: "Space".into(), x: 0.94, y: 0.67, radius: 0.05, end_x: None, end_y: None, slot: 3 },
                KeymapNode { id: "crouch".into(), kind: "tap".into(), label: "Crouch".into(), key: "KeyC".into(), x: 0.90, y: 0.87, radius: 0.05, end_x: None, end_y: None, slot: 4 },
                KeymapNode { id: "gloo".into(), kind: "tap".into(), label: "Gloo Wall".into(), key: "KeyQ".into(), x: 0.12, y: 0.56, radius: 0.05, end_x: None, end_y: None, slot: 5 },
                KeymapNode { id: "reload".into(), kind: "tap".into(), label: "Reload".into(), key: "KeyR".into(), x: 0.83, y: 0.16, radius: 0.05, end_x: None, end_y: None, slot: 6 },
                KeymapNode { id: "aim".into(), kind: "aim".into(), label: "Aim".into(), key: "Mouse".into(), x: 0.55, y: 0.42, radius: 0.20, end_x: None, end_y: None, slot: 7 },
            ],
        },
        GameProfile {
            id: "codm".into(),
            name: "Call of Duty Mobile".into(),
            package_name: "com.activision.callofduty.shooter".into(),
            nodes: vec![
                KeymapNode { id: "move".into(), kind: "joystick".into(), label: "Move".into(), key: "WASD".into(), x: 0.16, y: 0.74, radius: 0.10, end_x: None, end_y: None, slot: 0 },
                KeymapNode { id: "fire".into(), kind: "tap".into(), label: "Fire".into(), key: "MouseLeft".into(), x: 0.85, y: 0.72, radius: 0.05, end_x: None, end_y: None, slot: 1 },
                KeymapNode { id: "ads".into(), kind: "tap".into(), label: "ADS".into(), key: "MouseRight".into(), x: 0.92, y: 0.55, radius: 0.05, end_x: None, end_y: None, slot: 2 },
                KeymapNode { id: "jump".into(), kind: "tap".into(), label: "Jump".into(), key: "Space".into(), x: 0.93, y: 0.78, radius: 0.05, end_x: None, end_y: None, slot: 3 },
                KeymapNode { id: "slide".into(), kind: "tap".into(), label: "Crouch / Slide".into(), key: "KeyC".into(), x: 0.86, y: 0.89, radius: 0.05, end_x: None, end_y: None, slot: 4 },
                KeymapNode { id: "reload".into(), kind: "tap".into(), label: "Reload".into(), key: "KeyR".into(), x: 0.76, y: 0.87, radius: 0.05, end_x: None, end_y: None, slot: 5 },
                KeymapNode { id: "aim".into(), kind: "aim".into(), label: "Aim".into(), key: "Mouse".into(), x: 0.55, y: 0.42, radius: 0.20, end_x: None, end_y: None, slot: 6 },
            ],
        },
        GameProfile {
            id: "moba".into(),
            name: "MOBA (MLBB / Wild Rift)".into(),
            package_name: "com.mobile.legends".into(),
            nodes: vec![
                KeymapNode { id: "move".into(), kind: "joystick".into(), label: "Move".into(), key: "WASD".into(), x: 0.16, y: 0.76, radius: 0.11, end_x: None, end_y: None, slot: 0 },
                KeymapNode { id: "atk".into(), kind: "tap".into(), label: "Basic Attack".into(), key: "Space".into(), x: 0.89, y: 0.82, radius: 0.05, end_x: None, end_y: None, slot: 1 },
                KeymapNode { id: "s1".into(), kind: "tap".into(), label: "Skill 1".into(), key: "KeyQ".into(), x: 0.75, y: 0.84, radius: 0.05, end_x: None, end_y: None, slot: 2 },
                KeymapNode { id: "s2".into(), kind: "tap".into(), label: "Skill 2".into(), key: "KeyE".into(), x: 0.80, y: 0.65, radius: 0.05, end_x: None, end_y: None, slot: 3 },
                KeymapNode { id: "ult".into(), kind: "tap".into(), label: "Ultimate".into(), key: "KeyR".into(), x: 0.90, y: 0.56, radius: 0.05, end_x: None, end_y: None, slot: 4 },
            ],
        },
    ]
}

#[tauri::command(async)]
pub fn keymap_list_profiles(app: AppHandle) -> Result<Vec<GameProfile>, String> {
    let path = profiles_path(&app)?;
    if !path.exists() {
        return Ok(default_profiles());
    }
    let raw = fs::read_to_string(&path).map_err(|e| format!("failed to read profiles: {e}"))?;
    let mut parsed: Vec<GameProfile> =
        serde_json::from_str(&raw).map_err(|e| format!("invalid keymap profile JSON: {e}"))?;
    if parsed.is_empty() {
        return Ok(default_profiles());
    }
    sanitize_profiles(&mut parsed);
    Ok(parsed)
}

/// Games one layout plays: the names its regions publish it by, or the pair a preset is for.
#[cfg_attr(not(any(windows, test)), allow(dead_code))]
const SAME_GAME: &[&[&str]] = &[
    &["com.tencent.ig", "com.pubg.imobile", "com.pubg.krmobile", "com.vng.pubgmobile", "com.rekoo.pubgm"],
    &["com.dts.freefireth", "com.dts.freefiremax"],
    &["com.activision.callofduty.shooter", "com.garena.game.codm"],
    &["com.mobile.legends", "com.riotgames.league.wildrift"],
];

/// The layout for `pkg`: one made for it, else one made for the same game.
#[cfg_attr(not(any(windows, test)), allow(dead_code))]
fn layout_for(profiles: Vec<GameProfile>, pkg: &str) -> Option<Vec<KeymapNode>> {
    let same = SAME_GAME.iter().find(|g| g.contains(&pkg)).copied().unwrap_or(&[]);
    let at = profiles
        .iter()
        .position(|p| p.package_name == pkg)
        .or_else(|| profiles.iter().position(|p| same.contains(&p.package_name.as_str())))?;
    profiles.into_iter().nth(at).map(|p| p.nodes).filter(|n| !n.is_empty())
}

/// The keys `pkg`'s own window plays it with, if a layout is saved for it.
#[cfg_attr(not(windows), allow(dead_code))]
pub(crate) fn keys_for(app: &AppHandle, pkg: &str) -> Option<Vec<KeymapNode>> {
    match keymap_list_profiles(app.clone()) {
        Ok(profiles) => layout_for(profiles, pkg),
        Err(e) => {
            log::warn!("keymap: {e}");
            None
        }
    }
}

#[tauri::command(async)]
pub fn keymap_save_profiles(app: AppHandle, mut profiles: Vec<GameProfile>) -> Result<(), String> {
    sanitize_profiles(&mut profiles);
    let path = profiles_path(&app)?;
    let json = serde_json::to_string_pretty(&profiles)
        .map_err(|e| format!("failed to serialize profiles: {e}"))?;
    let tmp = path.with_extension("json.tmp");
    fs::write(&tmp, json).map_err(|e| format!("failed to write profiles: {e}"))?;
    fs::rename(&tmp, &path).map_err(|e| format!("failed to commit profiles: {e}"))?;
    Ok(())
}

#[tauri::command(async)]
pub fn keymap_display_info() -> Option<GameDisplayInfo> {
    with_wm(|wm| {
        let display_id = wm.desktop_display()?;
        let (width, height) = wm.display_size(display_id).unwrap_or((1920, 1080));
        let foreground_package = wm.top_package(display_id);
        Some(GameDisplayInfo {
            display_id,
            width,
            height,
            foreground_package,
        })
    })
}

/// Send one input to the phone, after every one before it.
///
/// These commands run on the window's own thread, in the order the keys were pressed, and
/// each used to wait there for the phone: with the daemon gone that froze the whole app for
/// as long as the connection took to fail. Off that thread they still need their order, so
/// one worker sends them all. False when there is no worker to take it.
pub(crate) fn send_input(job: impl FnOnce(&WmClient) + Send + 'static) -> bool {
    type Job = Box<dyn FnOnce(&WmClient) + Send>;
    static QUEUE: OnceLock<Mutex<mpsc::Sender<Job>>> = OnceLock::new();
    QUEUE
        .get_or_init(|| {
            let (tx, rx) = mpsc::channel::<Job>();
            std::thread::spawn(move || {
                for job in rx {
                    with_wm(|wm| job(wm));
                }
            });
            Mutex::new(tx)
        })
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .send(Box::new(job))
        .is_ok()
}

#[tauri::command]
pub fn keymap_touch(display_id: i32, slot: u8, action: String, x: f32, y: f32) -> bool {
    send_input(move |wm| {
        wm.game_touch(display_id, slot, &action, x, y);
    })
}

#[tauri::command]
pub fn keymap_release_all(display_id: i32) -> bool {
    send_input(move |wm| {
        wm.game_release_all(display_id);
    })
}

#[tauri::command]
pub fn keymap_key(display_id: i32, keycode: i32, down: bool) -> bool {
    send_input(move |wm| {
        wm.game_key(display_id, keycode, down);
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn default_presets_roundtrip_json_and_fit_bounds() {
        let mut profiles = default_profiles();
        assert!(profiles.len() >= 4);
        sanitize_profiles(&mut profiles);
        let json = serde_json::to_string(&profiles).expect("serialize");
        let parsed: Vec<GameProfile> = serde_json::from_str(&json).expect("deserialize");
        assert_eq!(parsed.len(), profiles.len());
        for p in parsed {
            for n in p.nodes {
                assert!((0.0..=1.0).contains(&n.x));
                assert!((0.0..=1.0).contains(&n.y));
                assert!(n.slot < 10);
            }
        }
    }

    #[test]
    fn a_layout_is_found_by_its_app_first_and_its_game_second() {
        let mut profiles = default_profiles();
        assert_eq!(layout_for(profiles.clone(), "com.pubg.imobile").unwrap().len(), profiles[0].nodes.len());
        assert!(layout_for(profiles.clone(), "com.android.settings").is_none());
        let mut own = profiles[0].clone();
        own.package_name = "com.pubg.imobile".into();
        own.nodes.truncate(1);
        profiles.push(own);
        assert_eq!(layout_for(profiles, "com.pubg.imobile").unwrap().len(), 1);
    }

    #[test]
    fn every_control_keeps_a_finger_of_its_own() {
        let mut profiles = default_profiles();
        let before: Vec<u8> = profiles[0].nodes.iter().map(|n| n.slot).collect();
        // Deleting one moves the rest up the list, and must not renumber them.
        profiles[0].nodes.remove(1);
        profiles[0].nodes[2].slot = 0;
        sanitize_profiles(&mut profiles);
        let mut after: Vec<u8> = profiles[0].nodes.iter().map(|n| n.slot).collect();
        assert_eq!(after[1], before[2]);
        after.sort();
        after.dedup();
        assert_eq!(after.len(), profiles[0].nodes.len());
    }

    #[test]
    fn sanitize_clamps_invalid_coordinates() {
        let mut profiles = vec![GameProfile {
            id: "bad".into(),
            name: "Bad".into(),
            package_name: String::new(),
            nodes: vec![KeymapNode {
                id: "n".into(),
                kind: "tap".into(),
                label: "Tap".into(),
                key: "Space".into(),
                x: 2.5,
                y: f32::NAN,
                radius: 5.0,
                end_x: Some(-1.0),
                end_y: Some(3.0),
                slot: 99,
            }],
        }];
        sanitize_profiles(&mut profiles);
        let n = &profiles[0].nodes[0];
        assert_eq!(n.x, 1.0);
        assert_eq!(n.y, 0.5);
        assert_eq!(n.radius, 0.25);
        assert_eq!(n.end_x, Some(0.0));
        assert_eq!(n.end_y, Some(1.0));
        assert!(n.slot < 10);
    }
}
