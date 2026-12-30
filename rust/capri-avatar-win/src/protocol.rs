//! Versioned (`v: 1`) NDJSON IPC protocol parser for `capri-avatar-win`.
//!
//! Mirrors `capri/ui/avatar_ipc.py` and `capri/ui/client.py` so the Python
//! Cyberdeck / CLI / agent communicate with the native Rust Win32 avatar seamlessly.

use serde_json::{Map, Value};

pub const AVATAR_IPC_SCHEMA_VERSION: i64 = 1;
pub const AVATAR_IPC_MAX_LINE_BYTES: usize = 65_536;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AvatarLayer {
    Topmost,
    Normal,
    Desktop,
}

impl AvatarLayer {
    pub fn parse(raw: &str) -> Self {
        match raw.trim().to_ascii_lowercase().as_str() {
            "normal" | "behind" | "regular" => Self::Normal,
            "desktop" | "bottom" | "wallpaper" => Self::Desktop,
            _ => Self::Topmost,
        }
    }

    pub fn as_str(self) -> &'static str {
        match self {
            Self::Topmost => "topmost",
            Self::Normal => "normal",
            Self::Desktop => "desktop",
        }
    }
}

#[derive(Debug, Clone, PartialEq)]
pub enum IpcCommand {
    StateUpdate {
        state: Option<String>,
        text: Option<String>,
        pose: Option<String>,
        pose_auto: bool,
        mood: Option<String>,
        mouth_envelope: Option<Vec<u8>>,
    },
    AudioLevel {
        level: f32,
        source: String,
    },
    Locomotion {
        action: String,
        target_x: Option<f64>,
        target_y: Option<f64>,
        enabled: Option<bool>,
    },
    PowerSaver {
        active: Option<bool>,
        override_set: bool,
        override_val: Option<bool>,
        reason: String,
    },
    ConfigSync {
        reduced_motion: Option<bool>,
        physics_enabled: Option<bool>,
        game_mode_enabled: Option<bool>,
        auto_avatar_poses: Option<bool>,
        reactions_enabled: Option<bool>,
        autonomous_life_enabled: Option<bool>,
        avatar_layer: Option<AvatarLayer>,
        avatar_scale: Option<f32>,
        avatar_skin: Option<String>,
        ui_language: Option<String>,
    },
    FocusTimer {
        action: String,
        minutes: Option<f64>,
        seconds: Option<f64>,
    },
    Quit,
    ReloadSprites,
}

/// Validate and decode one NDJSON line into a typed `IpcCommand`.
/// Accepts schema `v == 1` and legacy unversioned JSON objects (no `"v"` key);
/// rejects oversized lines, invalid JSON, non-object payloads, and unsupported versions.
pub fn decode_ipc_line(raw_line: &[u8]) -> Option<IpcCommand> {
    if raw_line.is_empty() || raw_line.len() > AVATAR_IPC_MAX_LINE_BYTES {
        return None;
    }
    let text = String::from_utf8_lossy(raw_line);
    let trimmed = text.trim();
    if trimmed.is_empty() {
        return None;
    }
    let val: Value = serde_json::from_str(trimmed).ok()?;
    let obj = val.as_object()?;

    if let Some(v) = obj.get("v") {
        let ver = v.as_i64()?;
        if !(1..=AVATAR_IPC_SCHEMA_VERSION).contains(&ver) {
            return None;
        }
    }

    parse_command_object(obj)
}

fn parse_command_object(obj: &Map<String, Value>) -> Option<IpcCommand> {
    let msg_type = obj
        .get("type")
        .and_then(Value::as_str)
        .map(|s| s.trim().to_ascii_lowercase());
    let action_str = obj
        .get("action")
        .and_then(Value::as_str)
        .map(|s| s.trim().to_ascii_lowercase());

    if matches!(msg_type.as_deref(), Some("control")) {
        if let Some(cmd) = obj
            .get("command")
            .or_else(|| obj.get("cmd"))
            .and_then(Value::as_str)
        {
            match cmd.trim().to_ascii_lowercase().as_str() {
                "quit" | "exit" | "shutdown" => return Some(IpcCommand::Quit),
                "reload_sprites" => return Some(IpcCommand::ReloadSprites),
                _ => {}
            }
        }
    }
    if matches!(action_str.as_deref(), Some("quit" | "exit" | "shutdown")) {
        return Some(IpcCommand::Quit);
    }

    if msg_type.as_deref() == Some("locomotion")
        || matches!(
            action_str.as_deref(),
            Some("come" | "stay" | "follow" | "home" | "glide" | "teleport" | "nudge")
        )
    {
        return Some(IpcCommand::Locomotion {
            action: action_str.unwrap_or_else(|| "home".to_string()),
            target_x: obj.get("target_x").and_then(Value::as_f64),
            target_y: obj.get("target_y").and_then(Value::as_f64),
            enabled: obj.get("enabled").and_then(Value::as_bool),
        });
    }

    if msg_type.as_deref() == Some("audio_level") {
        let level = obj
            .get("level")
            .and_then(Value::as_f64)
            .unwrap_or(0.0)
            .clamp(0.0, 1.0) as f32;
        let source = obj
            .get("source")
            .and_then(Value::as_str)
            .unwrap_or("mic")
            .to_string();
        return Some(IpcCommand::AudioLevel { level, source });
    }

    if msg_type.as_deref() == Some("power_saver") {
        let override_set = obj.contains_key("override");
        let override_val = obj.get("override").and_then(Value::as_bool);
        let active = obj.get("active").and_then(Value::as_bool);
        let reason = obj
            .get("reason")
            .and_then(Value::as_str)
            .unwrap_or("ipc")
            .to_string();
        return Some(IpcCommand::PowerSaver {
            active,
            override_set,
            override_val,
            reason,
        });
    }

    if msg_type.as_deref() == Some("config_sync") {
        let avatar_layer = obj
            .get("avatar_layer")
            .and_then(Value::as_str)
            .map(AvatarLayer::parse);
        let avatar_scale = obj
            .get("avatar_scale")
            .and_then(Value::as_f64)
            .filter(|v| v.is_finite())
            .map(|v| (v as f32).clamp(0.65, 1.35))
            .or_else(|| {
                obj.get("avatar_size")
                    .and_then(Value::as_f64)
                    .filter(|v| v.is_finite() && *v >= 50.0)
                    .map(|v| {
                        // Support both percentage (75/100/125) and legacy pixel height (240 -> 1.0)
                        let s = if v <= 170.0 { v / 100.0 } else { v / 240.0 };
                        (s as f32).clamp(0.65, 1.35)
                    })
            });
        return Some(IpcCommand::ConfigSync {
            reduced_motion: obj.get("reduced_motion").and_then(Value::as_bool),
            physics_enabled: obj
                .get("physics_enabled")
                .or_else(|| obj.get("avatar_physics_enabled"))
                .and_then(Value::as_bool),
            game_mode_enabled: obj.get("game_mode_enabled").and_then(Value::as_bool),
            auto_avatar_poses: obj.get("auto_avatar_poses").and_then(Value::as_bool),
            reactions_enabled: obj
                .get("reactions_enabled")
                .or_else(|| obj.get("avatar_reactions_enabled"))
                .and_then(Value::as_bool),
            autonomous_life_enabled: obj
                .get("autonomous_life_enabled")
                .or_else(|| obj.get("avatar_autonomous_life"))
                .and_then(Value::as_bool),
            avatar_layer,
            avatar_scale,
            avatar_skin: obj
                .get("avatar_skin")
                .and_then(Value::as_str)
                .map(|s| s.trim().to_string()),
            ui_language: obj
                .get("ui_language")
                .or_else(|| obj.get("language"))
                .and_then(Value::as_str)
                .map(|s| s.trim().to_ascii_lowercase()),
        });
    }

    if msg_type.as_deref() == Some("focus_timer") {
        return Some(IpcCommand::FocusTimer {
            action: action_str.unwrap_or_else(|| "stop".to_string()),
            minutes: obj.get("minutes").and_then(Value::as_f64),
            seconds: obj.get("seconds").and_then(Value::as_f64),
        });
    }

    let state = obj
        .get("state")
        .and_then(Value::as_str)
        .map(|s| s.trim().to_ascii_lowercase());
    let text = obj
        .get("text")
        .and_then(Value::as_str)
        .map(ToString::to_string);
    let meta = obj.get("metadata").and_then(Value::as_object);
    let pose = obj
        .get("pose")
        .or_else(|| meta.and_then(|m| m.get("pose")))
        .and_then(Value::as_str)
        .map(|s| s.trim().to_ascii_lowercase());
    let pose_auto = obj
        .get("pose_auto")
        .or_else(|| meta.and_then(|m| m.get("pose_auto")))
        .and_then(Value::as_bool)
        .unwrap_or(false);
    let mood = obj
        .get("mood")
        .or_else(|| meta.and_then(|m| m.get("mood")))
        .and_then(Value::as_str)
        .map(|s| s.trim().to_ascii_lowercase());
    let mouth_envelope = obj
        .get("mouth_envelope")
        .or_else(|| meta.and_then(|m| m.get("mouth_envelope")))
        .and_then(Value::as_array)
        .map(|arr| {
            arr.iter()
                .filter_map(|v| v.as_u64().map(|n| n.min(4) as u8))
                .take(4096)
                .collect::<Vec<u8>>()
        });

    if state.is_some()
        || text.is_some()
        || pose.is_some()
        || mood.is_some()
        || mouth_envelope.is_some()
    {
        return Some(IpcCommand::StateUpdate {
            state,
            text,
            pose,
            pose_auto,
            mood,
            mouth_envelope,
        });
    }

    None
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn decodes_v1_state_and_mouth_envelope() {
        let line = br#"{"v":1,"state":"speaking","text":"Hi","metadata":{"mouth_envelope":[0,2,4,9]}}"#;
        let cmd = decode_ipc_line(line).expect("valid v1 state");
        match cmd {
            IpcCommand::StateUpdate {
                state,
                text,
                pose_auto,
                mouth_envelope,
                ..
            } => {
                assert_eq!(state.as_deref(), Some("speaking"));
                assert_eq!(text.as_deref(), Some("Hi"));
                assert!(!pose_auto);
                assert_eq!(mouth_envelope, Some(vec![0, 2, 4, 4]));
            }
            other => panic!("unexpected: {other:?}"),
        }

        let auto_line = br#"{"v":1,"metadata":{"pose":"perch_music","pose_auto":true}}"#;
        let auto_cmd = decode_ipc_line(auto_line).expect("valid pose_auto state");
        match auto_cmd {
            IpcCommand::StateUpdate {
                state,
                pose,
                pose_auto,
                ..
            } => {
                assert!(state.is_none());
                assert_eq!(pose.as_deref(), Some("perch_music"));
                assert!(pose_auto);
            }
            other => panic!("unexpected: {other:?}"),
        }
    }

    #[test]
    fn decodes_config_sync_with_avatar_layer() {
        let line = br#"{"v":1,"type":"config_sync","avatar_layer":"desktop","physics_enabled":false,"ui_language":"en"}"#;
        let cmd = decode_ipc_line(line).expect("valid config_sync");
        match cmd {
            IpcCommand::ConfigSync {
                avatar_layer,
                physics_enabled,
                ui_language,
                ..
            } => {
                assert_eq!(avatar_layer, Some(AvatarLayer::Desktop));
                assert_eq!(physics_enabled, Some(false));
                assert_eq!(ui_language.as_deref(), Some("en"));
            }
            other => panic!("unexpected: {other:?}"),
        }
    }

    #[test]
    fn rejects_invalid_version_and_oversized_line() {
        assert!(decode_ipc_line(br#"{"v":99,"state":"idle"}"#).is_none());
        let big = vec![b'a'; AVATAR_IPC_MAX_LINE_BYTES + 10];
        assert!(decode_ipc_line(&big).is_none());
        assert!(decode_ipc_line(br#"{"action":"quit"}"#) == Some(IpcCommand::Quit));
    }

    #[test]
    fn decodes_v1_teleport_window_and_peek_locomotion() {
        let tw = decode_ipc_line(br#"{"v":1,"type":"locomotion","action":"teleport_window"}"#)
            .expect("valid teleport_window");
        assert!(matches!(
            tw,
            IpcCommand::Locomotion { ref action, .. } if action == "teleport_window"
        ));

        let pk = decode_ipc_line(br#"{"v":1,"type":"locomotion","action":"peek","enabled":true}"#)
            .expect("valid peek");
        assert!(matches!(
            pk,
            IpcCommand::Locomotion { ref action, enabled: Some(true), .. } if action == "peek"
        ));

        let nd = decode_ipc_line(br#"{"v":1,"type":"locomotion","action":"nudge"}"#)
            .expect("valid nudge");
        assert!(matches!(
            nd,
            IpcCommand::Locomotion { ref action, .. } if action == "nudge"
        ));
    }
}
