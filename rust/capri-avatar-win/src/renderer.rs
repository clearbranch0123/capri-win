//! 2D Canvas Renderer (`tiny-skia` + `fontdue`) and 60Hz Time-Driven Animation State Machine.
//!
//! Renders Capri's 300x420 logical avatar frame:
//! - Radial holographic ground aura, rising energy motes, Pomodoro progress ring & audio rings
//! - Landing shockwave ripple & tap bounce squash-and-stretch
//! - Sprite composite (`idle` + `blink`/`blink_glitch` + `mouth` lip-sync or active pose)
//! - Invisible `alpha = 1/255` catch hitbox during flight (`Falling`/`Grabbed`/`WallSplat`)
//! - Crimson Graphite rounded speech bubble with Cyrillic Windows font support (`segoeui.ttf`)
//! - Full transparency (`alpha = 0`) when Game Mode / Power Saver is active.

use std::f32::consts::{PI, TAU};
use std::path::Path;
use std::time::{Duration, Instant};

use fontdue::{Font, FontSettings};
use tiny_skia::{
    BlendMode, Color, FilterQuality, GradientStop, LineCap, Paint, PathBuilder, Pixmap,
    PixmapPaint, Point, PremultipliedColorU8, RadialGradient, Rect, SpreadMode, Stroke, Transform,
};

use crate::physics::{AvatarPhysics2D, LandingSurface, PhysicsState};
use crate::protocol::{AvatarLayer, IpcCommand};
use crate::sprites::{SpriteStore, DEFAULT_TARGET_H, DEFAULT_TARGET_W};

pub const CANVAS_W: u32 = 316;
pub const CANVAS_H: u32 = 450;
const IDLE_SLEEP_TICKS: u64 = 60 * 180;

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum LocomotionRequest {
    Come {
        target_x: Option<f64>,
        target_y: Option<f64>,
        respect_pin: bool,
    },
    Teleport {
        target_x: Option<f64>,
        target_y: Option<f64>,
    },
    TeleportWindow,
    PerchWindow {
        hwnd: isize,
        rel_x: Option<f64>,
        respect_pin: bool,
    },
    Unperch {
        hwnd: isize,
    },
    Peek {
        enabled: Option<bool>,
    },
    Home,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TeleportPhase {
    None,
    Dissolve,
    Materialize,
}

#[derive(Debug, Clone, Copy)]
struct HoloMote {
    angle: f32,
    radius_frac: f32,
    height_frac: f32,
    speed: f32,
    size: f32,
}

pub struct AvatarVisualState {
    pub state: String,
    pub pose: String,
    pub mood: String,
    pub caption_text: String,
    caption_ticks: u64,
    pub follow_cursor: bool,
    pub pending_locomotion: Option<LocomotionRequest>,

    pub teleport_phase: TeleportPhase,
    pub teleport_progress: f32,
    pub teleport_target: Option<(f64, f64, Option<LandingSurface>)>,
    pub teleport_just_landed: bool,
    pub peeking: bool,
    pub peek_side_right: bool,
    pub pre_peek_pos: Option<(f64, f64)>,

    pub tick_count: u64,
    tick_accum: f64,
    pub anim_time: f64,
    pub hover_phase: f32,
    pub idle_ticks: u64,

    pub blink_active: bool,
    pub blink_is_glitch: bool,
    pub blink_frame: usize,
    pub blink_timer: i64,

    pub glitch_active: bool,
    pub glitch_frame: usize,
    ambient_glitch_timer: i64,
    pub waking_active: bool,
    pub wake_frame: usize,
    dance_burst_ticks: u64,

    pub mouth_envelope: Vec<u8>,
    pub mouth_env_pos: usize,
    pub current_mouth_idx: usize,
    pub audio_level_target: f32,
    pub audio_energy: f32,
    audio_level_ts: Option<Instant>,
    pub visible_x_min: f32,
    pub visible_x_max: f32,

    pub reduced_motion: bool,
    pub power_saver_active: bool,
    pub game_mode_enabled: bool,
    pub game_mode_override: Option<bool>,
    pub auto_poses_enabled: bool,
    pub reactions_enabled: bool,
    pub autonomous_life_enabled: bool,
    auto_life_timer: i64,
    pub avatar_layer: AvatarLayer,
    pub ui_language: String,
    pub manual_pose_override: Option<String>,
    pub sleep_turn_shield: bool,
    sleep_shield_until: Option<Instant>,

    pub focus_active: bool,
    pub focus_progress: f32,
    focus_started_at: Option<Instant>,
    focus_duration_secs: f64,

    pub gaze_x: f32,
    pub gaze_y: f32,
    gaze_target_x: f32,
    gaze_target_y: f32,
    last_gaze_input_x: f32,
    last_gaze_input_y: f32,
    gaze_idle_secs: f32,
    auto_glance_x: f32,
    auto_glance_y: f32,
    auto_glance_timer: f32,

    motes: [HoloMote; 7],
    rng_state: u64,
}

impl Default for AvatarVisualState {
    fn default() -> Self {
        let motes = [
            HoloMote { angle: 0.4, radius_frac: 0.85, height_frac: 0.12, speed: 0.0085, size: 2.1 },
            HoloMote { angle: 1.3, radius_frac: 0.62, height_frac: 0.35, speed: 0.0110, size: 1.7 },
            HoloMote { angle: 2.2, radius_frac: 0.94, height_frac: 0.58, speed: 0.0072, size: 2.4 },
            HoloMote { angle: 3.1, radius_frac: 0.48, height_frac: 0.76, speed: 0.0125, size: 1.6 },
            HoloMote { angle: 4.1, radius_frac: 0.78, height_frac: 0.24, speed: 0.0095, size: 2.0 },
            HoloMote { angle: 5.0, radius_frac: 0.90, height_frac: 0.66, speed: 0.0080, size: 1.8 },
            HoloMote { angle: 5.8, radius_frac: 0.55, height_frac: 0.45, speed: 0.0102, size: 2.2 },
        ];
        Self {
            state: "idle".to_string(),
            pose: "normal".to_string(),
            mood: "neutral".to_string(),
            caption_text: String::new(),
            caption_ticks: 0,
            follow_cursor: false,
            pending_locomotion: None,
            teleport_phase: TeleportPhase::None,
            teleport_progress: 0.0,
            teleport_target: None,
            teleport_just_landed: false,
            peeking: false,
            peek_side_right: true,
            pre_peek_pos: None,
            tick_count: 0,
            tick_accum: 0.0,
            anim_time: 0.0,
            hover_phase: 0.0,
            idle_ticks: 0,
            blink_active: false,
            blink_is_glitch: false,
            blink_frame: 0,
            blink_timer: 140,
            glitch_active: false,
            glitch_frame: 0,
            ambient_glitch_timer: 60 * 18,
            waking_active: false,
            wake_frame: 0,
            dance_burst_ticks: 0,
            mouth_envelope: Vec::new(),
            mouth_env_pos: 0,
            current_mouth_idx: 0,
            audio_level_target: 0.0,
            audio_energy: 0.0,
            audio_level_ts: None,
            visible_x_min: 0.0,
            visible_x_max: CANVAS_W as f32,
            reduced_motion: false,
            power_saver_active: false,
            game_mode_enabled: true,
            game_mode_override: None,
            auto_poses_enabled: true,
            reactions_enabled: true,
            autonomous_life_enabled: true,
            auto_life_timer: 60 * 24,
            avatar_layer: AvatarLayer::Topmost,
            ui_language: "ru".to_string(),
            manual_pose_override: None,
            sleep_turn_shield: false,
            sleep_shield_until: None,
            focus_active: false,
            focus_progress: 0.0,
            focus_started_at: None,
            focus_duration_secs: 25.0 * 60.0,
            gaze_x: 0.0,
            gaze_y: 0.0,
            gaze_target_x: 0.0,
            gaze_target_y: 0.0,
            last_gaze_input_x: 0.0,
            last_gaze_input_y: 0.0,
            gaze_idle_secs: 0.0,
            auto_glance_x: 0.0,
            auto_glance_y: 0.0,
            auto_glance_timer: 2.8,
            motes,
            rng_state: 0x5EED_CAFE_1234_5678,
        }
    }
}

impl AvatarVisualState {
    pub fn next_rand_f32(&mut self) -> f32 {
        let mut x = self.rng_state;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.rng_state = x;
        let v = x.wrapping_mul(0x2545_F491_4F6C_DD1D) >> 40;
        (v as f32) / ((1u32 << 24) as f32)
    }

    fn next_blink_delay(&mut self) -> i64 {
        // 2.8s to 6.0s at 60Hz ticks
        170 + (self.next_rand_f32() * 190.0) as i64
    }

    pub fn is_teleporting(&self) -> bool {
        self.teleport_phase != TeleportPhase::None
    }

    pub fn set_gaze_target(&mut self, gx: f32, gy: f32) {
        if gx.is_finite() && gy.is_finite() {
            let cx = gx.clamp(-1.0, 1.0);
            let cy = gy.clamp(-1.0, 1.0);
            if (cx - self.last_gaze_input_x).abs() > 0.025
                || (cy - self.last_gaze_input_y).abs() > 0.025
            {
                self.last_gaze_input_x = cx;
                self.last_gaze_input_y = cy;
                self.gaze_idle_secs = 0.0;
            }
            self.gaze_target_x = cx;
            self.gaze_target_y = cy;
        }
    }

    pub fn start_spawn_materialize(&mut self, sprites: &mut SpriteStore) {
        if self.reduced_motion {
            return;
        }
        self.teleport_phase = TeleportPhase::Materialize;
        self.teleport_progress = 0.0;
        self.trigger_glitch(sprites);
    }

    pub fn start_teleport(
        &mut self,
        tx: f64,
        ty: f64,
        target_surface: Option<LandingSurface>,
        physics: &mut AvatarPhysics2D,
        sprites: &mut SpriteStore,
    ) {
        self.wake_up(sprites);
        self.peeking = false;
        self.pre_peek_pos = None;
        physics.peeking_edge_clamp = false;

        if self.reduced_motion {
            physics.teleport_land_at(tx, ty, target_surface);
            self.teleport_target = None;
            self.teleport_phase = TeleportPhase::None;
            self.teleport_progress = 0.0;
            self.teleport_just_landed = true;
            return;
        }

        self.trigger_glitch(sprites);
        self.teleport_target = Some((tx, ty, target_surface));
        self.teleport_phase = TeleportPhase::Dissolve;
        self.teleport_progress = 0.0;
        physics.vx = 0.0;
        physics.vy = 0.0;
    }

    pub fn wake_up(&mut self, sprites: &mut SpriteStore) {
        self.idle_ticks = 0;
        self.sleep_turn_shield = false;
        self.sleep_shield_until = None;
        if self.manual_pose_override.as_deref() == Some("sleep") {
            self.manual_pose_override = None;
        }
        if self.pose == "sleep" {
            self.pose = "normal".to_string();
            self.blink_active = false;
            self.blink_timer = self.next_blink_delay();
            if !sprites.get_slot("wake").is_empty() {
                self.waking_active = true;
                self.wake_frame = 0;
            }
        }
    }

    pub fn request_manual_pose(&mut self, p: &str, sprites: &mut SpriteStore) {
        if p == "sleep" {
            // Curl into sleep IMMEDIATELY when requested, and shield against the rest
            // of Capri's own in-flight reply/TTS (`thinking` / multi-chunk `speaking`) waking her back up.
            self.idle_ticks = 0;
            self.waking_active = false;
            self.wake_frame = 0;
            self.blink_active = false;
            self.pose = "sleep".to_string();
            self.manual_pose_override = Some("sleep".to_string());
            if self.state != "idle" {
                self.sleep_turn_shield = true;
                self.sleep_shield_until = Some(Instant::now() + Duration::from_secs(60));
            } else {
                self.sleep_turn_shield = false;
                self.sleep_shield_until = None;
            }
            return;
        }

        self.sleep_turn_shield = false;
        self.sleep_shield_until = None;
        if self.pose == "sleep" {
            if p == "normal" {
                self.wake_up(sprites);
                return;
            }
            self.idle_ticks = 0;
            self.blink_active = false;
            self.blink_timer = self.next_blink_delay();
        }
        self.pose = p.to_string();
        if p == "normal" {
            self.manual_pose_override = None;
        } else {
            self.manual_pose_override = Some(p.to_string());
        }
    }

    pub fn trigger_glitch(&mut self, sprites: &mut SpriteStore) {
        self.wake_up(sprites);
        if !sprites.get_slot("glitch").is_empty() {
            self.glitch_active = true;
            self.glitch_frame = 0;
        }
    }

    pub fn trigger_tap_reaction(&mut self, sprites: &mut SpriteStore, physics: &mut AvatarPhysics2D) {
        let was_sleeping = self.pose == "sleep";
        self.wake_up(sprites);
        if !self.reduced_motion {
            if was_sleeping {
                // Let the 13-frame `wake.png` animation play out cleanly without glitch overwriting it
                physics.scale_x = 1.06;
                physics.scale_y = 0.94;
                physics.impact_ripple = 0.65;
            } else {
                physics.scale_x = 1.11;
                physics.scale_y = 0.89;
                physics.impact_ripple = 0.9;
                if self.next_rand_f32() < 0.45 {
                    self.trigger_glitch(sprites);
                } else {
                    self.blink_active = true;
                    self.blink_frame = 0;
                    self.blink_is_glitch = true;
                }
            }
        }
    }

    pub fn show_ephemeral_caption(&mut self, text: impl Into<String>, ticks: u64) {
        let raw = text.into();
        let clean = raw
            .replace('\n', " ")
            .split_whitespace()
            .collect::<Vec<_>>()
            .join(" ");
        if clean.is_empty() {
            return;
        }
        let clipped = if clean.chars().count() > 86 {
            let mut s: String = clean.chars().take(83).collect();
            s.push('…');
            s
        } else {
            clean
        };
        self.caption_text = clipped;
        self.caption_ticks = ticks.max(90);
    }

    pub fn apply_game_mode_probe(&mut self, detected_game: bool) -> bool {
        let prev = self.power_saver_active;
        if let Some(ov) = self.game_mode_override {
            self.power_saver_active = ov;
        } else {
            self.power_saver_active = self.game_mode_enabled && detected_game;
        }
        self.power_saver_active != prev
    }

    pub fn apply_ipc(
        &mut self,
        cmd: IpcCommand,
        sprites: &mut SpriteStore,
        physics: &mut AvatarPhysics2D,
    ) -> (bool, bool) {
        let mut layer_changed = false;
        match cmd {
            IpcCommand::Quit => return (true, false),
            IpcCommand::ReloadSprites => {
                sprites.reload();
                return (false, false);
            }
            IpcCommand::AudioLevel { level, .. } => {
                self.audio_level_target = level.clamp(0.0, 1.0);
                self.audio_level_ts = Some(Instant::now());
            }
            IpcCommand::Locomotion {
                action,
                target_x,
                target_y,
                enabled,
                hwnd,
                rel_x,
            } => {
                if action != "nudge" && action != "unperch" {
                    self.wake_up(sprites);
                }
                match action.as_str() {
                    "home" => {
                        self.follow_cursor = false;
                        self.pending_locomotion = Some(LocomotionRequest::Home);
                    }
                    "come" | "glide" => {
                        self.pending_locomotion = Some(LocomotionRequest::Come {
                            target_x,
                            target_y,
                            respect_pin: enabled == Some(false),
                        });
                    }
                    "teleport" => {
                        self.follow_cursor = false;
                        self.pending_locomotion = Some(LocomotionRequest::Teleport {
                            target_x,
                            target_y,
                        });
                    }
                    "teleport_window" => {
                        self.follow_cursor = false;
                        self.pending_locomotion = Some(LocomotionRequest::TeleportWindow);
                    }
                    "perch_window" => {
                        if let Some(h) = hwnd.filter(|&v| v != 0) {
                            self.follow_cursor = false;
                            self.pending_locomotion = Some(LocomotionRequest::PerchWindow {
                                hwnd: h as isize,
                                rel_x,
                                respect_pin: enabled == Some(false),
                            });
                        }
                    }
                    "unperch" => {
                        self.pending_locomotion = Some(LocomotionRequest::Unperch {
                            hwnd: hwnd.unwrap_or(0) as isize,
                        });
                    }
                    "nudge" => {
                        if !self.reduced_motion && !self.power_saver_active {
                            physics.scale_x = 1.045;
                            physics.scale_y = 0.955;
                            physics.impact_ripple = physics.impact_ripple.max(0.35);
                        }
                    }
                    "peek" => {
                        self.follow_cursor = false;
                        self.pending_locomotion = Some(LocomotionRequest::Peek { enabled });
                    }
                    "follow" => {
                        self.follow_cursor = enabled.unwrap_or(!self.follow_cursor);
                        if self.follow_cursor {
                            self.peeking = false;
                            self.pre_peek_pos = None;
                            physics.peeking_edge_clamp = false;
                        }
                    }
                    "stay" => {
                        self.follow_cursor = false;
                        physics.pinned = enabled.unwrap_or(true);
                        if !physics.pinned && physics.physics_enabled {
                            physics.state = PhysicsState::Falling;
                        }
                    }
                    _ => {}
                }
            }
            IpcCommand::PowerSaver {
                active,
                override_set,
                override_val,
                ..
            } => {
                if override_set {
                    self.game_mode_override = override_val;
                    if let Some(v) = override_val {
                        self.power_saver_active = v;
                    } else if let Some(a) = active {
                        self.power_saver_active = a;
                    } else {
                        self.power_saver_active = false;
                    }
                } else if let Some(a) = active {
                    self.power_saver_active = a;
                }
                physics.game_mode = self.power_saver_active;
            }
            IpcCommand::ConfigSync {
                reduced_motion,
                physics_enabled,
                game_mode_enabled,
                auto_avatar_poses,
                reactions_enabled,
                autonomous_life_enabled,
                avatar_layer,
                ui_language,
            } => {
                if let Some(rm) = reduced_motion {
                    self.reduced_motion = rm;
                    physics.reduced_motion = rm;
                    if rm && self.is_teleporting() {
                        if let Some((tx, ty, surf)) = self.teleport_target.take() {
                            physics.teleport_land_at(tx, ty, surf);
                            self.teleport_just_landed = true;
                        }
                        self.teleport_phase = TeleportPhase::None;
                        self.teleport_progress = 0.0;
                    }
                }
                if let Some(pe) = physics_enabled {
                    physics.physics_enabled = pe;
                }
                if let Some(gm) = game_mode_enabled {
                    self.game_mode_enabled = gm;
                    if !gm && self.game_mode_override.is_none() {
                        self.power_saver_active = false;
                    }
                }
                if let Some(ap) = auto_avatar_poses {
                    self.auto_poses_enabled = ap;
                }
                if let Some(re) = reactions_enabled {
                    self.reactions_enabled = re;
                }
                if let Some(al) = autonomous_life_enabled {
                    self.autonomous_life_enabled = al;
                }
                if let Some(layer) = avatar_layer {
                    if layer != self.avatar_layer {
                        self.avatar_layer = layer;
                        layer_changed = true;
                    }
                }
                if let Some(lang) = ui_language {
                    if lang == "ru" || lang == "en" {
                        self.ui_language = lang;
                    }
                }
            }
            IpcCommand::FocusTimer {
                action,
                minutes,
                seconds,
            } => match action.as_str() {
                "start" | "resume" => {
                    let dur = seconds
                        .or_else(|| minutes.map(|m| m * 60.0))
                        .unwrap_or(25.0 * 60.0)
                        .clamp(10.0, 4.0 * 3600.0);
                    self.focus_duration_secs = dur;
                    self.focus_started_at = Some(Instant::now());
                    self.focus_active = true;
                    self.focus_progress = 0.0;
                }
                "stop" | "cancel" | "off" => {
                    self.focus_active = false;
                    self.focus_started_at = None;
                    self.focus_progress = 0.0;
                }
                _ => {}
            },
            IpcCommand::StateUpdate {
                state,
                text,
                pose,
                pose_auto,
                mood,
                mouth_envelope,
            } => {
                if let Some(s) = state {
                    if s != "speaking" {
                        self.mouth_envelope.clear();
                        self.mouth_env_pos = 0;
                        self.current_mouth_idx = 0;
                    }
                    if s == "idle" {
                        self.state = s;
                        if self.sleep_turn_shield {
                            self.sleep_turn_shield = false;
                            // Brief multi-chunk TTS grace so an intermediate `idle` -> `speaking`
                            // between streaming Fish/Silero sentences does not wake her up.
                            self.sleep_shield_until =
                                Some(Instant::now() + Duration::from_millis(800));
                        }
                    } else {
                        let now = Instant::now();
                        let shielded = s != "listening"
                            && self.pose == "sleep"
                            && (self.sleep_turn_shield
                                || self.sleep_shield_until.is_some_and(|u| now < u));
                        if shielded {
                            self.sleep_turn_shield = true;
                            if self
                                .sleep_shield_until
                                .is_none_or(|u| u <= now + Duration::from_secs(1))
                            {
                                self.sleep_shield_until = Some(now + Duration::from_secs(60));
                            }
                        } else {
                            self.wake_up(sprites);
                        }
                        self.state = s;
                    }
                }
                if let Some(p) = pose {
                    if pose_auto {
                        if self.manual_pose_override.is_none() && !self.sleep_turn_shield {
                            if self.pose == "sleep" && p != "sleep" {
                                self.wake_up(sprites);
                            }
                            self.pose = p;
                        }
                    } else {
                        self.request_manual_pose(&p, sprites);
                    }
                }
                if let Some(m) = mood {
                    self.mood = m;
                }
                if let Some(env) = mouth_envelope {
                    self.mouth_envelope = env;
                    self.mouth_env_pos = 0;
                }
                if let Some(t) = text {
                    if t.trim().is_empty() {
                        self.caption_text.clear();
                        self.caption_ticks = 0;
                    } else {
                        self.show_ephemeral_caption(t, 300);
                    }
                }
            }
        }
        (false, layer_changed)
    }

    pub fn needs_high_fps(&self, physics: &AvatarPhysics2D) -> bool {
        !self.power_saver_active
            && (physics.is_animating()
                || self.is_teleporting()
                || self.state == "speaking"
                || self.state == "thinking"
                || self.state == "listening"
                || self.blink_active
                || self.glitch_active
                || self.waking_active
                || self.dance_burst_ticks > 0
                || self.pose == "dance"
                || self.pose == "perch"
                || self.pose == "perch_music"
                || self.audio_energy > 0.03)
    }

    /// Time-driven animation update: continuous motion (`hover_phase`, `motes`, `audio_energy`)
    /// advances by exact `dt_secs` for zero judder, while sprite-sheet frame counters advance on
    /// an exact 60Hz accumulator.
    pub fn tick(&mut self, dt_secs: f64, sprites: &mut SpriteStore, physics: &mut AvatarPhysics2D) {
        if self.power_saver_active {
            return;
        }
        let dt_clamped = dt_secs.clamp(0.001, 0.08);
        let dt60 = (dt_clamped * 60.0) as f32;

        match self.teleport_phase {
            TeleportPhase::Dissolve => {
                self.teleport_progress = (self.teleport_progress + (dt_clamped as f32) / 0.14).min(1.0);
                if self.teleport_progress >= 1.0 {
                    if let Some((tx, ty, surf)) = self.teleport_target.take() {
                        physics.teleport_land_at(tx, ty, surf);
                    }
                    self.teleport_phase = TeleportPhase::Materialize;
                    self.teleport_progress = 0.0;
                    self.teleport_just_landed = true;
                    self.trigger_glitch(sprites);
                }
            }
            TeleportPhase::Materialize => {
                self.teleport_progress = (self.teleport_progress + (dt_clamped as f32) / 0.18).min(1.0);
                if self.teleport_progress >= 1.0 {
                    self.teleport_phase = TeleportPhase::None;
                    self.teleport_progress = 0.0;
                }
            }
            TeleportPhase::None => {}
        }

        if !self.reduced_motion {
            // Monotonic elapsed animation time (NEVER wrapped modulo TAU -> zero snap-back discontinuities!)
            self.anim_time += dt_clamped;
            let phase_step = if self.pose == "sleep" { 0.024 } else { 0.048 };
            self.hover_phase = (self.hover_phase + phase_step * dt60) % TAU;
            for mote in &mut self.motes {
                mote.height_frac += mote.speed * dt60;
                mote.angle = (mote.angle + 0.012 * dt60) % TAU;
                if mote.height_frac >= 1.0 {
                    mote.height_frac -= 1.0;
                }
            }
            // Smoothly ease visor eye gaze toward pointer (or natural micro-glances when pointer rests)
            let dt_f = dt_clamped as f32;
            self.gaze_idle_secs = (self.gaze_idle_secs + dt_f).min(60.0);
            let (tx, ty) = if self.state == "thinking" {
                (0.72f32, -0.52f32)
            } else if self.gaze_idle_secs > 3.2 && self.state == "idle" {
                self.auto_glance_timer -= dt_f;
                if self.auto_glance_timer <= 0.0 {
                    self.auto_glance_timer = 2.4 + self.next_rand_f32() * 2.8;
                    let r1 = self.next_rand_f32();
                    let r2 = self.next_rand_f32();
                    if r1 < 0.35 {
                        // Look back toward the user / center
                        self.auto_glance_x = 0.0;
                        self.auto_glance_y = 0.0;
                    } else {
                        self.auto_glance_x = (r1 * 2.0 - 1.0) * 0.72;
                        self.auto_glance_y = (r2 * 2.0 - 1.0) * 0.45;
                    }
                }
                (self.auto_glance_x, self.auto_glance_y)
            } else {
                (self.gaze_target_x, self.gaze_target_y)
            };
            let alpha = 1.0 - (-10.0 * dt_f).exp();
            self.gaze_x += (tx - self.gaze_x) * alpha;
            self.gaze_y += (ty - self.gaze_y) * alpha;
        } else {
            self.gaze_x = 0.0;
            self.gaze_y = 0.0;
        }

        self.tick_accum += dt_clamped * 60.0;
        let step_ticks = (self.tick_accum.floor() as u64).min(6);
        self.tick_accum -= step_ticks as f64;
        if self.tick_accum < 0.0 {
            self.tick_accum = 0.0;
        }

        let prev_tick = self.tick_count;
        self.tick_count = self.tick_count.wrapping_add(step_ticks);

        if self.caption_ticks > 0 {
            self.caption_ticks = self.caption_ticks.saturating_sub(step_ticks);
            if self.caption_ticks == 0 {
                self.caption_text.clear();
            }
        }

        if self.focus_active {
            if let Some(started) = self.focus_started_at {
                let elapsed = started.elapsed().as_secs_f64();
                let p = (elapsed / self.focus_duration_secs.max(1.0)).clamp(0.0, 1.0);
                self.focus_progress = p as f32;
                if p >= 1.0 {
                    self.focus_active = false;
                    self.focus_started_at = None;
                }
            }
        }

        // Audio energy envelope decay
        if let Some(ts) = self.audio_level_ts {
            if ts.elapsed() > Duration::from_millis(240) {
                self.audio_level_target = 0.0;
            }
        }
        let has_live_audio = self
            .audio_level_ts
            .map(|ts| ts.elapsed().as_secs_f32() < 0.6)
            .unwrap_or(false);
        let target_e = if self.state == "speaking" && !has_live_audio && self.audio_level_target < 0.05 {
            ((self.current_mouth_idx as f32) / 4.0).max(0.18)
        } else {
            self.audio_level_target
        };
        self.audio_energy += (target_e - self.audio_energy) * 0.35;
        if self.audio_energy < 0.004 {
            self.audio_energy = 0.0;
        }

        let step_3 = (self.tick_count / 3) - (prev_tick / 3);
        let step_4 = (self.tick_count / 4) - (prev_tick / 4);

        // Lip-sync mouth index (~15 FPS)
        if self.state == "speaking" {
            if step_4 > 0 {
                if has_live_audio {
                    if self.audio_energy <= 0.035 {
                        self.current_mouth_idx = 0;
                    } else {
                        self.current_mouth_idx = ((self.audio_energy * 4.6).round() as usize).clamp(1, 4);
                    }
                } else if !self.mouth_envelope.is_empty() {
                    if self.mouth_env_pos < self.mouth_envelope.len() {
                        self.current_mouth_idx = (self.mouth_envelope[self.mouth_env_pos] as usize).min(4);
                        self.mouth_env_pos += step_4 as usize;
                    } else {
                        self.current_mouth_idx = 0;
                    }
                } else {
                    let wave = ((self.anim_time * 9.5).sin() * 0.5 + 0.5)
                        * (self.anim_time * 3.7).cos().abs();
                    self.current_mouth_idx = ((wave * 4.4).round() as usize).clamp(0, 4);
                }
            }
        } else {
            self.current_mouth_idx = 0;
        }

        // Blink timer (~2.8-6.0s at 60Hz)
        if self.blink_active {
            if step_3 > 0 {
                self.blink_frame += step_3 as usize;
                let slot = if self.blink_is_glitch {
                    "blink_glitch"
                } else {
                    "blink"
                };
                if self.blink_frame >= sprites.get_slot(slot).len().max(1) {
                    self.blink_active = false;
                    self.blink_frame = 0;
                    self.blink_timer = self.next_blink_delay();
                }
            }
        } else if self.pose != "sleep" && !self.waking_active {
            self.blink_timer -= step_ticks as i64;
            if self.blink_timer <= 0 {
                self.blink_active = true;
                self.blink_frame = 0;
                self.blink_is_glitch = !self.reduced_motion && self.next_rand_f32() < 0.22;
            }
        }

        // Glitch & wake animations
        if self.glitch_active && step_3 > 0 {
            self.glitch_frame += step_3 as usize;
            if self.glitch_frame >= sprites.get_slot("glitch").len().max(1) {
                self.glitch_active = false;
                self.glitch_frame = 0;
            }
        }
        if self.waking_active && step_3 > 0 {
            self.wake_frame += step_3 as usize;
            if self.wake_frame >= sprites.get_slot("wake").len().max(1) {
                self.waking_active = false;
                self.wake_frame = 0;
            }
        }

        // Ambient cyberpunk micro-glitch every ~22-42s (never interrupts calm thinking state)
        if self.autonomous_life_enabled
            && !self.reduced_motion
            && self.pose == "normal"
            && self.state != "thinking"
            && !self.glitch_active
        {
            self.ambient_glitch_timer -= step_ticks as i64;
            if self.ambient_glitch_timer <= 0 {
                self.ambient_glitch_timer = 60 * (22 + (self.next_rand_f32() * 20.0) as i64);
                self.trigger_glitch(sprites);
            }
        }

        if self.dance_burst_ticks > 0 {
            self.dance_burst_ticks = self.dance_burst_ticks.saturating_sub(step_ticks);
        }

        if self.pose == "perch_music"
            && self.manual_pose_override.is_none()
            && (!physics.perched || !self.auto_poses_enabled)
        {
            self.pose = "normal".to_string();
        }

        // Calm in-place holographic presence: subtle ambient aura shimmer & blink-glitch
        // without ever moving, hopping, or teleporting across the user's screen uninvited.
        if self.autonomous_life_enabled
            && !self.reduced_motion
            && self.state == "idle"
            && physics.state == PhysicsState::Idle
            && !self.peeking
            && !self.is_teleporting()
            && self.pose == "normal"
            && self.manual_pose_override.is_none()
            && !self.focus_active
        {
            self.auto_life_timer -= step_ticks as i64;
            if self.auto_life_timer <= 0 {
                self.auto_life_timer = 60 * (28 + (self.next_rand_f32() * 22.0) as i64);
                let roll = self.next_rand_f32();
                if roll < 0.55 {
                    physics.impact_ripple = physics.impact_ripple.max(0.45);
                } else {
                    self.blink_active = true;
                    self.blink_frame = 0;
                    self.blink_is_glitch = true;
                    physics.impact_ripple = physics.impact_ripple.max(0.32);
                }
            }
        }

        // Auto sleep after extended idle
        if self.auto_poses_enabled
            && self.state == "idle"
            && physics.state == PhysicsState::Idle
            && self.manual_pose_override.is_none()
            && !self.peeking
            && !physics.perched
        {
            self.idle_ticks += step_ticks;
            if self.idle_ticks >= IDLE_SLEEP_TICKS && self.pose != "sleep" {
                self.pose = "sleep".to_string();
            }
        } else {
            self.idle_ticks = 0;
        }
    }
}

pub struct AvatarRenderer {
    font: Option<Font>,
}

impl AvatarRenderer {
    pub fn new() -> Self {
        let font = load_windows_ui_font();
        Self { font }
    }

    pub fn render(
        &self,
        pixmap: &mut Pixmap,
        visual: &AvatarVisualState,
        physics: &AvatarPhysics2D,
        sprites: &mut SpriteStore,
    ) {
        pixmap.fill(Color::TRANSPARENT);
        if visual.power_saver_active {
            return;
        }

        let w = pixmap.width() as f32;
        let h = pixmap.height() as f32;

        // 1. Mid-air catch hitbox (`alpha = 1/255`) while flying/grabbed/splat so Win32
        // WS_EX_LAYERED reliably intercepts clicks in mid-air without visible artifacts.
        if physics.state.is_airborne_catchable() {
            let mut catch_paint = Paint::default();
            catch_paint.set_color_rgba8(1, 1, 1, 1);
            catch_paint.blend_mode = BlendMode::Source;
            if let Some(rect) = Rect::from_xywh(42.0, 56.0, w - 84.0, h - 76.0) {
                pixmap.fill_rect(rect, &catch_paint, Transform::identity(), None);
            }
        }

        // Determine active sprite slot (cohesive anti-marionette model):
        // Keep the full solid silhouette during Grabbed/Falling (with smooth inertia tilt + live visor
        // expressions) instead of snapping to a frantic loop, and keep calm idle/perch while thinking.
        let phys_active = matches!(
            physics.state,
            PhysicsState::Grabbed
                | PhysicsState::Falling
                | PhysicsState::WallSplat
                | PhysicsState::Landing
        );
        let seated_perch = (visual.pose == "perch_music"
            && (physics.perched
                || visual.manual_pose_override.as_deref() == Some("perch_music")))
            || visual.pose == "perch"
            || (physics.perched && visual.manual_pose_override.is_none());

        let (active_slot, default_div, use_glitch_idx, use_wake_idx) = match physics.state {
            PhysicsState::WallSplat => ("glitch", 2u64, false, false),
            PhysicsState::Falling | PhysicsState::Grabbed => ("drag", 4u64, false, false),
            _ => {
                if visual.glitch_active && !seated_perch {
                    ("glitch", 3u64, true, false)
                } else if visual.waking_active {
                    ("wake", 3u64, false, true)
                } else if visual.pose == "dance" || visual.dance_burst_ticks > 0 {
                    ("dance", 3u64, false, false)
                } else if visual.pose == "sleep" {
                    ("sleep", 8u64, false, false)
                } else if visual.pose == "perch_music"
                    && (physics.perched
                        || visual.manual_pose_override.as_deref() == Some("perch_music"))
                {
                    ("perch_music", 4u64, false, false)
                } else if visual.pose == "perch"
                    || (physics.perched && visual.manual_pose_override.is_none())
                {
                    ("perch", 5u64, false, false)
                } else {
                    ("idle", 7u64, false, false)
                }
            }
        };

        let is_perched_pose = matches!(active_slot, "perch" | "perch_music") && !phys_active;

        // 2. Soft mood-driven holographic ground glow (hidden while perched on window titles)
        let cx = w * 0.5;
        let aura_cy = h - 24.0;
        let (ar, ag, ab, base_alpha) = if visual.pose == "sleep" {
            (109u8, 123u8, 146u8, 52u8)
        } else if visual.focus_active && visual.state == "idle" {
            (181u8, 155u8, 255u8, 96u8)
        } else {
            match visual.state.as_str() {
                "speaking" => (105u8, 213u8, 232u8, 108u8),
                "thinking" => (233u8, 183u8, 101u8, 92u8),
                "listening" => (242u8, 119u8, 154u8, 102u8),
                _ => match visual.mood.as_str() {
                    "warm" => (91u8, 205u8, 162u8, 86u8),
                    "playful" => (181u8, 155u8, 255u8, 88u8),
                    "sarcastic" => (242u8, 119u8, 154u8, 90u8),
                    "annoyed" => (233u8, 98u8, 118u8, 96u8),
                    _ => (105u8, 213u8, 232u8, 78u8), // obsidian cyan (default neutral)
                },
            }
        };
        let audio_e = if visual.reduced_motion {
            0.0
        } else {
            visual.audio_energy.clamp(0.0, 1.0)
        };
        let (tele_opacity, tele_jitter_x, tele_scale_y_mul) = match visual.teleport_phase {
            TeleportPhase::Dissolve => {
                let k = (1.0 - visual.teleport_progress).clamp(0.0, 1.0);
                (
                    k,
                    (visual.hover_phase * 22.0).sin() * (1.0 - k) * 9.0,
                    1.0 + (1.0 - k) * 0.12,
                )
            }
            TeleportPhase::Materialize => {
                let k = visual.teleport_progress.clamp(0.0, 1.0);
                (
                    k,
                    (visual.hover_phase * 18.0).sin() * (1.0 - k) * 7.0,
                    0.88 + 0.12 * k,
                )
            }
            TeleportPhase::None => (1.0, 0.0, 1.0),
        };

        let rx = 71.0 + audio_e * 23.0;
        let ry = 16.0 + audio_e * 5.2;
        let glow_alpha = ((base_alpha as f32 + audio_e * 72.0).min(195.0) * tele_opacity) as u8;

        if !is_perched_pose && glow_alpha > 2 {
            draw_radial_aura_glow(pixmap, cx, aura_cy, rx, ry, ar, ag, ab, glow_alpha);
            if !visual.reduced_motion && tele_opacity > 0.25 {
                draw_holo_motes(pixmap, cx, aura_cy, rx * 0.72, &visual.motes, ar, ag, ab);
            }
        }

        // 2a. Concentric holographic audio projection & echo ripple during speaking / listening
        if !visual.reduced_motion
            && !is_perched_pose
            && matches!(visual.state.as_str(), "speaking" | "listening")
            && audio_e > 0.02
        {
            let (rc, gc, bc) = if visual.state == "listening" {
                (242u8, 119u8, 154u8)
            } else {
                (105u8, 213u8, 232u8)
            };
            let inner_rx = 28.0 + audio_e * 18.0;
            let inner_ry = 6.0 + audio_e * 4.0;
            let inner_a = (45.0 + audio_e * 115.0).min(210.0) as u8;
            draw_ellipse_stroke(pixmap, cx, aura_cy, inner_rx, inner_ry, rc, gc, bc, inner_a, 1.4);

            let wave_p = (visual.hover_phase * 0.85) % 1.0;
            let outer_rx = inner_rx + wave_p * (20.0 + audio_e * 14.0);
            let outer_ry = (inner_ry + wave_p * (4.0 + audio_e * 3.0)).min(16.0);
            let outer_a = ((1.0 - wave_p) * (35.0 + audio_e * 95.0)) as u8;
            if outer_a > 4 {
                draw_ellipse_stroke(pixmap, cx, aura_cy, outer_rx, outer_ry, rc, gc, bc, outer_a, 1.0);
            }
        }

        // 2b. Double holographic shockwave ring + 6 expanding holo-sparks on landing / tap
        if !visual.reduced_motion && physics.impact_ripple > 0.01 {
            let progress = (1.0 - physics.impact_ripple as f32).clamp(0.0, 1.0);
            let rip = physics.impact_ripple as f32;
            let icx = w * 0.5;
            let icy = h - 18.0;
            let rx1 = 30.0 + progress * 66.0;
            let ry1 = 7.0 + progress * 13.0;
            let a1 = (205.0 * rip).min(255.0) as u8;
            draw_ellipse_stroke(pixmap, icx, icy, rx1, ry1, 105, 213, 232, a1, 2.0);
            let rx2 = 42.0 + progress * 82.0;
            let ry2 = 10.0 + progress * 17.0;
            let a2 = (125.0 * rip).min(255.0) as u8;
            draw_ellipse_stroke(pixmap, icx, icy, rx2, ry2, 242, 119, 154, a2, 1.3);

            let mut spark_paint = Paint {
                anti_alias: true,
                ..Paint::default()
            };
            for s_idx in 0..6 {
                let ang = (PI / 3.0) * (s_idx as f32) + 0.35;
                let sx = icx + ang.cos() * (24.0 + progress * 72.0);
                let sy = icy + ang.sin() * (5.0 + progress * 11.0) - progress * 8.0;
                if s_idx % 2 == 0 {
                    spark_paint.set_color_rgba8(105, 213, 232, a1);
                } else {
                    spark_paint.set_color_rgba8(242, 119, 154, a1);
                }
                if let Some(p) = PathBuilder::from_circle(sx, sy, 2.0) {
                    pixmap.fill_path(
                        &p,
                        &spark_paint,
                        tiny_skia::FillRule::Winding,
                        Transform::identity(),
                        None,
                    );
                }
            }
        }

        if visual.focus_active {
            draw_focus_arc(pixmap, cx, aura_cy, 34.0, 8.0, visual.focus_progress);
        }

        // 3. Sprite frame & transform (center pivot in flight/grab, bottom pivot on landing)
        let div = sprites.slot_tick_div(active_slot, default_div);
        let base_frame_idx = if use_glitch_idx {
            visual.glitch_frame
        } else if use_wake_idx {
            visual.wake_frame
        } else {
            (visual.tick_count / div) as usize
        };

        // Continuous monotonic animation time (f64 seconds, zero wrap discontinuities!)
        let t = visual.anim_time;
        let calm_breathing_slot = matches!(active_slot, "idle" | "perch" | "perch_music" | "sleep");

        let hover_y = if visual.reduced_motion || phys_active || !calm_breathing_slot {
            0.0
        } else if is_perched_pose {
            if active_slot == "perch_music" {
                // Smooth floating-point beat bob (zero discrete frame stepping)
                ((t * 5.2).sin().abs() as f32) * -3.0
            } else {
                0.0
            }
        } else if active_slot == "sleep" {
            (t * 1.35).sin() as f32 * 2.8
        } else {
            // Dual-harmonic organic breathing levitation (100% continuous, zero % TAU snap)
            (t * 2.4).sin() as f32 * 4.2 + (t * 1.05).sin() as f32 * 1.1
        };

        let (idle_sway_x, breath_sx, breath_sy, idle_sway_tilt) =
            if visual.reduced_motion || phys_active || visual.is_teleporting() || !calm_breathing_slot {
                (0.0f32, 1.0f32, 1.0f32, 0.0f32)
            } else if is_perched_pose {
                let b = (t * 1.9).sin() as f32;
                let tilt = if active_slot == "perch_music" {
                    (t * 2.6).sin() as f32 * 1.55
                } else {
                    (t * 0.95).sin() as f32 * 0.70
                };
                (0.0, 1.0 - b * 0.007, 1.0 + b * 0.010, tilt)
            } else if active_slot == "sleep" {
                let b = (t * 1.35).sin() as f32;
                (0.0, 1.0 - b * 0.008, 1.0 + b * 0.012, b * 0.85)
            } else {
                let b = (t * 2.1).sin() as f32;
                let sw = (t * 1.15).sin() as f32;
                (
                    sw * 2.0,
                    1.0 - b * 0.010,
                    1.0 + b * 0.014,
                    (t * 1.15 + 0.55).sin() as f32 * 1.35,
                )
            };

        let draw_x = (w - DEFAULT_TARGET_W as f32) * 0.5 + tele_jitter_x + idle_sway_x;
        let base_char_y = (h - DEFAULT_TARGET_H as f32 - 6.0).max(72.0);
        let draw_y = (base_char_y
            + hover_y
            + if visual.reduced_motion {
                0.0
            } else {
                physics.canvas_offset_y as f32
            })
        .max(48.0);

        let pivot_x = w * 0.5 + idle_sway_x;
        let pivot_y = if physics.state == PhysicsState::Landing {
            draw_y + DEFAULT_TARGET_H as f32 - 8.0
        } else if is_perched_pose {
            // Anchor perch breathing/sway at her sitting seat so hips stay planted on the window edge
            draw_y + 266.0 * (DEFAULT_TARGET_H as f32 / 384.0)
        } else {
            draw_y + (DEFAULT_TARGET_H as f32) * 0.5
        };
        let sx = if visual.reduced_motion {
            1.0
        } else {
            (physics.scale_x as f32) * breath_sx
        };
        let sy = if visual.reduced_motion {
            1.0
        } else {
            (physics.scale_y as f32) * tele_scale_y_mul * breath_sy
        };
        let total_tilt = if visual.reduced_motion {
            0.0
        } else {
            (physics.tilt_deg as f32 + idle_sway_tilt).clamp(-14.0, 14.0)
        };
        let sprite_ts = Transform::from_translate(draw_x - pivot_x, draw_y - pivot_y)
            .post_scale(sx, sy)
            .post_rotate(total_tilt)
            .post_translate(pivot_x, pivot_y);

        let paint = PixmapPaint {
            opacity: tele_opacity.clamp(0.0, 1.0),
            blend_mode: BlendMode::SourceOver,
            quality: FilterQuality::Bilinear,
        };

        let resolved_slot = if !sprites.get_slot(active_slot).is_empty() {
            active_slot
        } else {
            "idle"
        };

        // 3a. Holographic motion-trail afterimages during fast throw / fall
        if !visual.reduced_motion && physics.state == PhysicsState::Falling {
            let speed = (physics.vx * physics.vx + physics.vy * physics.vy).sqrt() as f32;
            if speed >= 480.0 {
                let nx = -(physics.vx as f32) / speed;
                let ny = -(physics.vy as f32) / speed;
                let frames = sprites.get_slot(resolved_slot);
                if !frames.is_empty() {
                    let frame = &frames[base_frame_idx % frames.len()];
                    for (dist_px, alpha_val) in [(22.0f32, 0.14f32), (11.0f32, 0.28f32)] {
                        let ox = (nx * dist_px).clamp(-36.0, 36.0);
                        let oy = (ny * dist_px).clamp(-28.0, 28.0);
                        let ghost_paint = PixmapPaint {
                            opacity: alpha_val,
                            blend_mode: BlendMode::SourceOver,
                            quality: FilterQuality::Bilinear,
                        };
                        pixmap.draw_pixmap(
                            0,
                            0,
                            frame.as_ref(),
                            &ghost_paint,
                            sprite_ts.post_translate(ox, oy),
                            None,
                        );
                    }
                }
            }
        }

        // 3b. Primary sprite frame (+ seated chromatic ghost jitter when glitching while perched!)
        {
            let frames = sprites.get_slot(resolved_slot);
            if !frames.is_empty() {
                let frame = &frames[base_frame_idx % frames.len()];
                if !visual.reduced_motion && visual.glitch_active && is_perched_pose {
                    let jx = if visual.glitch_frame.is_multiple_of(2) { 4.5f32 } else { -4.5f32 };
                    let ghost_paint = PixmapPaint {
                        opacity: (tele_opacity * 0.36).clamp(0.0, 1.0),
                        blend_mode: BlendMode::SourceOver,
                        quality: FilterQuality::Bilinear,
                    };
                    pixmap.draw_pixmap(0, 0, frame.as_ref(), &ghost_paint, sprite_ts.post_translate(jx, 0.0), None);
                    pixmap.draw_pixmap(0, 0, frame.as_ref(), &ghost_paint, sprite_ts.post_translate(-jx * 0.7, 1.5), None);
                }
                pixmap.draw_pixmap(0, 0, frame.as_ref(), &paint, sprite_ts, None);
            }
        }

        // 3b-live. Live cursor-tracking glowing pupils & mood eyelids inside the green visor
        if !visual.glitch_active
            && !visual.is_teleporting()
            && matches!(resolved_slot, "idle" | "drag" | "perch" | "perch_music")
        {
            let perch_baked_blink = matches!(resolved_slot, "perch" | "perch_music")
                && (44..=47).contains(&(base_frame_idx % 60));
            let idle_blink = resolved_slot == "idle" && visual.blink_active;
            let drag_glitch_pop = resolved_slot == "drag" && matches!(base_frame_idx % 16, 0 | 8);
            if !perch_baked_blink && !idle_blink && !drag_glitch_pop {
                draw_live_visor_eyes(
                    pixmap,
                    sprite_ts,
                    resolved_slot,
                    base_frame_idx,
                    visual,
                    physics,
                    tele_opacity,
                );
            }
        }

        // Overlay blink & lip-sync mouth on `idle` (and procedural zigzag mouth on `perch`!)
        if resolved_slot == "idle" {
            if visual.blink_active {
                let bslot = if visual.blink_is_glitch {
                    "blink_glitch"
                } else {
                    "blink"
                };
                let bframes = sprites.get_slot(bslot);
                if !bframes.is_empty() {
                    let bf = &bframes[visual.blink_frame % bframes.len()];
                    pixmap.draw_pixmap(0, 0, bf.as_ref(), &paint, sprite_ts, None);
                }
            }
            if visual.state == "speaking" {
                draw_live_mouth(
                    pixmap,
                    sprite_ts,
                    resolved_slot,
                    base_frame_idx,
                    visual.current_mouth_idx,
                    tele_opacity,
                );
            }
        } else if matches!(resolved_slot, "perch" | "perch_music") && visual.state == "speaking" {
            draw_live_mouth(
                pixmap,
                sprite_ts,
                resolved_slot,
                base_frame_idx,
                visual.current_mouth_idx,
                tele_opacity,
            );
        }

        // 3c. Chromatic RGB cyberpunk glitch scanlines on WallSplat / glitch / teleport (calm in thinking)
        if !visual.reduced_motion
            && (physics.state == PhysicsState::WallSplat
                || visual.glitch_active
                || visual.is_teleporting())
        {
            let phase = visual.tick_count % 7;
            let bands = [
                (
                    0.24f32,
                    if phase.is_multiple_of(2) { 6.0f32 } else { -6.0f32 },
                    (242u8, 119u8, 154u8, 130u8),
                ),
                (
                    0.54,
                    if phase.is_multiple_of(2) { -5.0 } else { 5.0 },
                    (105, 213, 232, 125),
                ),
                (
                    0.76,
                    if phase.is_multiple_of(3) { 4.0 } else { -4.0 },
                    (242, 119, 154, 110),
                ),
            ];
            let mut band_paint = Paint::default();
            for (y_frac, shift_x, (r, g, b, a)) in bands {
                band_paint.set_color_rgba8(r, g, b, a);
                let by = draw_y + (DEFAULT_TARGET_H as f32) * y_frac;
                if let Some(rect) = Rect::from_xywh(
                    draw_x + 18.0 + shift_x,
                    by,
                    (DEFAULT_TARGET_W as f32) - 36.0,
                    2.5,
                ) {
                    pixmap.fill_rect(rect, &band_paint, Transform::identity(), None);
                }
            }
        }

        // 3d. Pulsing active microphone indicator while listening
        if visual.state == "listening" {
            let mic_x = draw_x + DEFAULT_TARGET_W as f32 - 22.0;
            let mic_y = draw_y + 42.0;
            let pulse = (visual.hover_phase * 2.0).sin().abs() * 2.5;
            let mut fill_p = Paint {
                anti_alias: true,
                ..Paint::default()
            };
            fill_p.set_color_rgba8(91, 205, 162, 235);
            if let Some(c) = PathBuilder::from_circle(mic_x, mic_y, 10.0 + pulse) {
                pixmap.fill_path(&c, &fill_p, tiny_skia::FillRule::Winding, Transform::identity(), None);
            }
            let mut inner_p = Paint::default();
            inner_p.set_color_rgba8(9, 12, 18, 255);
            if let Some(cap) = rounded_rect_path(mic_x - 3.5, mic_y - 5.5, 7.0, 9.0, 3.0) {
                pixmap.fill_path(&cap, &inner_p, tiny_skia::FillRule::Winding, Transform::identity(), None);
            }
        }

        // 4. Ephemeral speech bubble at the top of the canvas (clamped to visible work area!)
        if !visual.caption_text.is_empty() {
            self.draw_speech_bubble(pixmap, &visual.caption_text, visual.visible_x_min, visual.visible_x_max);
        }
    }

    fn draw_speech_bubble(&self, pixmap: &mut Pixmap, text: &str, visible_x_min: f32, visible_x_max: f32) {
        let w = pixmap.width() as f32;
        let pad_x = 12.0;
        let pad_y = 8.0;
        let left_lim = visible_x_min.clamp(0.0, (w - 100.0).max(0.0));
        let right_lim = visible_x_max.clamp((left_lim + 100.0).min(w), w);
        let bx = (left_lim + 8.0).clamp(8.0, (w - 96.0).max(8.0));
        let box_w = (right_lim - 8.0 - bx).clamp(88.0, (w - bx - 8.0).max(88.0));
        let by = 8.0;
        let px = 12.0f32;
        let max_text_w = (box_w - pad_x * 2.0).max(40.0);

        let lines = if let Some(ref font) = self.font {
            let cleaned = sanitize_caption_text(text, font);
            layout_text_lines(font, &cleaned, max_text_w, px, 2)
        } else {
            Vec::new()
        };
        let box_h = if lines.len() <= 1 { 32.0 } else { 48.0 };

        if let Some(path) = rounded_rect_path(bx, by, box_w, box_h, 10.0) {
            let mut bg = Paint::default();
            bg.set_color_rgba8(14, 16, 22, 236);
            bg.anti_alias = true;
            pixmap.fill_path(&path, &bg, tiny_skia::FillRule::Winding, Transform::identity(), None);

            let mut border = Paint::default();
            border.set_color_rgba8(225, 45, 83, 195);
            border.anti_alias = true;
            let stroke = Stroke {
                width: 1.4,
                ..Stroke::default()
            };
            pixmap.stroke_path(&path, &border, &stroke, Transform::identity(), None);
        }

        if let Some(ref font) = self.font {
            if !lines.is_empty() {
                draw_layout_lines(
                    pixmap,
                    font,
                    &lines,
                    bx + pad_x,
                    by + pad_y,
                    max_text_w,
                    px,
                    (242, 244, 248),
                );
            }
        }
    }
}

/// Convert premultiplied RGBA (`tiny-skia`) into premultiplied BGRA for Win32 `UpdateLayeredWindow`.
pub fn rgba_to_bgra_into(src: &Pixmap, dst_bgra: &mut [u8]) {
    let raw = src.data();
    let len = raw.len().min(dst_bgra.len());
    let (dst_chunks, _) = dst_bgra[..len].as_chunks_mut::<4>();
    let (src_chunks, _) = raw[..len].as_chunks::<4>();
    for (dst_px, src_px) in dst_chunks.iter_mut().zip(src_chunks.iter()) {
        dst_px[0] = src_px[2]; // B
        dst_px[1] = src_px[1]; // G
        dst_px[2] = src_px[0]; // R
        dst_px[3] = src_px[3]; // A
    }
}

fn load_windows_ui_font() -> Option<Font> {
    let candidates = [
        r"C:\Windows\Fonts\segoeui.ttf",
        r"C:\Windows\Fonts\arial.ttf",
        r"C:\Windows\Fonts\tahoma.ttf",
    ];
    for p in candidates {
        if Path::new(p).is_file() {
            if let Ok(bytes) = std::fs::read(p) {
                if let Ok(f) = Font::from_bytes(bytes, FontSettings::default()) {
                    return Some(f);
                }
            }
        }
    }
    None
}

#[allow(clippy::too_many_arguments)]
fn draw_radial_aura_glow(
    pixmap: &mut Pixmap,
    cx: f32,
    cy: f32,
    rx: f32,
    ry: f32,
    r: u8,
    g: u8,
    b: u8,
    alpha: u8,
) {
    let mid_a = ((alpha as f32) * 0.38) as u8;
    let stops = vec![
        GradientStop::new(0.0, Color::from_rgba8(r, g, b, alpha)),
        GradientStop::new(0.55, Color::from_rgba8(r, g, b, mid_a)),
        GradientStop::new(1.0, Color::from_rgba8(r, g, b, 0)),
    ];
    if let Some(shader) = RadialGradient::new(
        Point::from_xy(0.0, 0.0),
        Point::from_xy(0.0, 0.0),
        1.0,
        stops,
        SpreadMode::Pad,
        Transform::from_scale(rx.max(1.0), ry.max(1.0)).post_translate(cx, cy),
    ) {
        let mut paint = Paint {
            shader,
            anti_alias: true,
            ..Paint::default()
        };
        paint.blend_mode = BlendMode::SourceOver;
        if let Some(rect) = Rect::from_xywh(cx - rx, cy - ry, rx * 2.0, ry * 2.0) {
            pixmap.fill_rect(rect, &paint, Transform::identity(), None);
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn draw_holo_motes(
    pixmap: &mut Pixmap,
    cx: f32,
    cy: f32,
    rx: f32,
    motes: &[HoloMote],
    r: u8,
    g: u8,
    b: u8,
) {
    let mut paint = Paint {
        anti_alias: true,
        ..Paint::default()
    };
    for m in motes {
        let mx = cx + m.angle.cos() * rx * m.radius_frac;
        let my = cy - m.height_frac * 95.0;
        let alpha_curve = (m.height_frac * PI).sin().clamp(0.0, 1.0);
        let a = (alpha_curve * 165.0) as u8;
        if a < 6 {
            continue;
        }
        paint.set_color_rgba8(r, g, b, a);
        if let Some(path) = PathBuilder::from_circle(mx, my, m.size) {
            pixmap.fill_path(
                &path,
                &paint,
                tiny_skia::FillRule::Winding,
                Transform::identity(),
                None,
            );
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn draw_ellipse_stroke(
    pixmap: &mut Pixmap,
    cx: f32,
    cy: f32,
    rx: f32,
    ry: f32,
    r: u8,
    g: u8,
    b: u8,
    a: u8,
    width: f32,
) {
    let mut pb = PathBuilder::new();
    let segs = 40;
    for i in 0..=segs {
        let theta = (i as f32 / segs as f32) * TAU;
        let x = cx + theta.cos() * rx;
        let y = cy + theta.sin() * ry;
        if i == 0 {
            pb.move_to(x, y);
        } else {
            pb.line_to(x, y);
        }
    }
    pb.close();
    if let Some(path) = pb.finish() {
        let mut paint = Paint::default();
        paint.set_color_rgba8(r, g, b, a);
        paint.anti_alias = true;
        let stroke = Stroke {
            width,
            ..Stroke::default()
        };
        pixmap.stroke_path(&path, &paint, &stroke, Transform::identity(), None);
    }
}

fn draw_focus_arc(pixmap: &mut Pixmap, cx: f32, cy: f32, rx: f32, ry: f32, progress: f32) {
    let p = progress.clamp(0.02, 1.0);
    let mut pb = PathBuilder::new();
    let segs = ((p * 48.0).ceil() as usize).max(4);
    for i in 0..=segs {
        let theta = -PI * 0.5 + (i as f32 / segs as f32) * (TAU * p);
        let x = cx + theta.cos() * rx;
        let y = cy + theta.sin() * ry;
        if i == 0 {
            pb.move_to(x, y);
        } else {
            pb.line_to(x, y);
        }
    }
    if let Some(path) = pb.finish() {
        let mut paint = Paint::default();
        paint.set_color_rgba8(186, 132, 255, 220);
        paint.anti_alias = true;
        let stroke = Stroke {
            width: 2.6,
            line_cap: LineCap::Round,
            ..Stroke::default()
        };
        pixmap.stroke_path(&path, &paint, &stroke, Transform::identity(), None);
    }
}

fn sprite_frame_body_dy(_slot: &str, _frame_idx: usize) -> f32 {
    // Body & visor stay 100% locked inside idle/perch/perch_music sprite frames;
    // Rust applies smooth 60fps floating-point breathing/hover so live eyes have 0.0px jitter.
    0.0
}

#[allow(clippy::too_many_arguments)]
fn draw_live_visor_eyes(
    pixmap: &mut Pixmap,
    sprite_ts: Transform,
    slot: &str,
    frame_idx: usize,
    visual: &AvatarVisualState,
    physics: &AvatarPhysics2D,
    opacity: f32,
) {
    let alpha_u8 = (opacity.clamp(0.0, 1.0) * 255.0).round() as u8;
    if alpha_u8 < 8 {
        return;
    }

    let dy = sprite_frame_body_dy(slot, frame_idx);
    // Canonical 240x384 sprite-cell anchors scaled uniformly to DEFAULT_TARGET_W x DEFAULT_TARGET_H
    let k = DEFAULT_TARGET_W as f32 / 240.0;
    let (l_eye, r_eye, eye_r, tilt) = if matches!(slot, "idle" | "drag") {
        (
            (110.75f32 * k, 141.15f32 * k + dy),
            (123.93f32 * k, 136.45f32 * k + dy),
            2.32f32 * k,
            -0.3435f32,
        )
    } else {
        (
            (110.40f32 * k, 174.53f32 * k + dy),
            (123.86f32 * k, 170.25f32 * k + dy),
            2.21f32 * k,
            -0.3077f32,
        )
    };

    let cos_t = tilt.cos();
    let sin_t = tilt.sin();
    let rot_pt = |cx: f32, cy: f32, lx: f32, ly: f32| -> (f32, f32) {
        (cx + lx * cos_t - ly * sin_t, cy + lx * sin_t + ly * cos_t)
    };

    // Convert world gaze into slight pixel shift strictly inside the dark eye socket
    let max_shift = eye_r * 0.46;
    let gx = visual.gaze_x.clamp(-1.0, 1.0) * max_shift;
    let gy = visual.gaze_y.clamp(-1.0, 1.0) * max_shift;

    let grabbed = physics.state == PhysicsState::Grabbed;
    let speaking = visual.state == "speaking";
    let annoyed = !grabbed && !speaking && visual.mood == "annoyed";
    let thinking = !grabbed && visual.state == "thinking";
    let warm = !grabbed
        && !annoyed
        && !thinking
        && (speaking || matches!(visual.mood.as_str(), "warm" | "playful"));
    let alert = grabbed
        || (!annoyed
            && !thinking
            && (physics.state == PhysicsState::Falling || visual.state == "listening"));

    let mut dark_paint = Paint {
        anti_alias: true,
        ..Paint::default()
    };
    dark_paint.set_color_rgba8(9, 6, 18, alpha_u8);

    let mut iris_outer = Paint {
        anti_alias: true,
        ..Paint::default()
    };
    if warm {
        iris_outer.set_color_rgba8(0, 168, 255, alpha_u8);
    } else {
        iris_outer.set_color_rgba8(0, 146, 255, alpha_u8);
    }

    let mut iris_inner = Paint {
        anti_alias: true,
        ..Paint::default()
    };
    if alert {
        iris_inner.set_color_rgba8(120, 244, 255, alpha_u8);
    } else if warm {
        iris_inner.set_color_rgba8(92, 232, 255, alpha_u8);
    } else {
        iris_inner.set_color_rgba8(56, 206, 255, alpha_u8);
    }

    let mut core_paint = Paint {
        anti_alias: true,
        ..Paint::default()
    };
    core_paint.set_color_rgba8(9, 18, 42, alpha_u8);

    let mut spec_paint = Paint {
        anti_alias: true,
        ..Paint::default()
    };
    spec_paint.set_color_rgba8(255, 255, 255, alpha_u8);

    let mut lid_paint = Paint {
        anti_alias: true,
        ..Paint::default()
    };
    lid_paint.set_color_rgba8(0, 238, 152, alpha_u8);

    let lash_stroke = Stroke {
        width: (eye_r * 0.40).max(0.9),
        line_cap: LineCap::Round,
        ..Stroke::default()
    };

    for (eye_idx, (ex, ey)) in [l_eye, r_eye].into_iter().enumerate() {
        // 1. Clean obsidian eye interior (eye_r * 1.36 covers 100% of static iris on both idle and perch)
        if let Some(bg_c) = PathBuilder::from_circle(ex, ey, eye_r * 1.36) {
            pixmap.fill_path(&bg_c, &dark_paint, tiny_skia::FillRule::Winding, sprite_ts, None);
        }

        // 2. Cursor-tracking electric-blue iris + deep core + crisp specular dot (always open & vivid when speaking!)
        let (px, py) = rot_pt(ex, ey, gx, gy);
        let iris_r = if alert {
            eye_r * 0.98
        } else if warm {
            eye_r * 0.93
        } else {
            eye_r * 0.88
        };
        if let Some(c) = PathBuilder::from_circle(px, py, iris_r) {
            pixmap.fill_path(&c, &iris_outer, tiny_skia::FillRule::Winding, sprite_ts, None);
        }
        if let Some(c) = PathBuilder::from_circle(px, py, iris_r * 0.72) {
            pixmap.fill_path(&c, &iris_inner, tiny_skia::FillRule::Winding, sprite_ts, None);
        }
        if let Some(c) = PathBuilder::from_circle(px, py, iris_r * 0.44) {
            pixmap.fill_path(&c, &core_paint, tiny_skia::FillRule::Winding, sprite_ts, None);
        }
        let (sx, sy) = rot_pt(px, py, -iris_r * 0.24, -iris_r * 0.24);
        if let Some(c) = PathBuilder::from_circle(sx, sy, (iris_r * 0.28).max(0.55)) {
            pixmap.fill_path(&c, &spec_paint, tiny_skia::FillRule::Winding, sprite_ts, None);
        }

        // 3. Subtle upper-brow accents strictly for `annoyed` and `thinking` (NEVER pinch eyes during speaking/warm!)
        let w_lid = eye_r * 1.48;
        let top_y = -eye_r * 1.38;
        if annoyed {
            // Crisp high-angle Trigger brow for genuine annoyance (keeps pupils 100% open & readable)
            let inner_drop = -eye_r * 0.28;
            let outer_drop = -eye_r * 0.76;
            let (left_y, right_y) = if eye_idx == 0 {
                (outer_drop, inner_drop)
            } else {
                (inner_drop, outer_drop)
            };
            let p1 = rot_pt(ex, ey, -w_lid, top_y);
            let p2 = rot_pt(ex, ey, w_lid, top_y);
            let p3 = rot_pt(ex, ey, w_lid, right_y);
            let p4 = rot_pt(ex, ey, -w_lid, left_y);
            let mut pb = PathBuilder::new();
            pb.move_to(p1.0, p1.1);
            pb.line_to(p2.0, p2.1);
            pb.line_to(p3.0, p3.1);
            pb.line_to(p4.0, p4.1);
            pb.close();
            if let Some(poly) = pb.finish() {
                pixmap.fill_path(&poly, &lid_paint, tiny_skia::FillRule::Winding, sprite_ts, None);
            }
            let mut edge = PathBuilder::new();
            edge.move_to(p4.0, p4.1);
            edge.line_to(p3.0, p3.1);
            if let Some(line) = edge.finish() {
                pixmap.stroke_path(&line, &dark_paint, &lash_stroke, sprite_ts, None);
            }
        } else if thinking {
            // Subtle analytical upper brow (keeps pupils completely clear)
            let lid_y = -eye_r * 0.42;
            let p1 = rot_pt(ex, ey, -w_lid, top_y);
            let p2 = rot_pt(ex, ey, w_lid, top_y);
            let p3 = rot_pt(ex, ey, w_lid, lid_y);
            let p4 = rot_pt(ex, ey, -w_lid, lid_y);
            let mut pb = PathBuilder::new();
            pb.move_to(p1.0, p1.1);
            pb.line_to(p2.0, p2.1);
            pb.line_to(p3.0, p3.1);
            pb.line_to(p4.0, p4.1);
            pb.close();
            if let Some(poly) = pb.finish() {
                pixmap.fill_path(&poly, &lid_paint, tiny_skia::FillRule::Winding, sprite_ts, None);
            }
            let mut edge = PathBuilder::new();
            edge.move_to(p4.0, p4.1);
            edge.line_to(p3.0, p3.1);
            if let Some(line) = edge.finish() {
                pixmap.stroke_path(&line, &dark_paint, &lash_stroke, sprite_ts, None);
            }
        }
    }
}

fn draw_live_mouth(
    pixmap: &mut Pixmap,
    sprite_ts: Transform,
    slot: &str,
    frame_idx: usize,
    mouth_idx: usize,
    opacity: f32,
) {
    let alpha_u8 = (opacity.clamp(0.0, 1.0) * 245.0).round() as u8;
    if alpha_u8 < 8 {
        return;
    }
    let dy = sprite_frame_body_dy(slot, frame_idx);
    let k = DEFAULT_TARGET_W as f32 / 240.0;
    let (cx, cy, tilt) = if slot == "idle" {
        (117.6f32 * k, 148.0f32 * k + dy, -0.3435f32)
    } else {
        (118.55f32 * k, 182.24f32 * k + dy, -0.3077f32)
    };
    let cos_t = tilt.cos();
    let sin_t = tilt.sin();
    let rot_pt = |lx: f32, ly: f32| -> (f32, f32) {
        (cx + lx * cos_t - ly * sin_t, cy + lx * sin_t + ly * cos_t)
    };

    let s = DEFAULT_TARGET_W as f32 / 210.0;
    let amps = [0.45f32, 0.90, 1.45, 1.95, 1.25];
    let amp = amps[mouth_idx % 5] * s;

    // Compact obsidian backing strictly inside black lower chin when speaking (never clips green visor)
    if mouth_idx > 0 {
        let mut bg_paint = Paint {
            anti_alias: true,
            ..Paint::default()
        };
        bg_paint.set_color_rgba8(9, 6, 18, alpha_u8);
        let p1 = rot_pt(-3.6 * s, -1.3 * s);
        let p2 = rot_pt(3.6 * s, -1.3 * s);
        let p3 = rot_pt(3.6 * s, 1.5 * s);
        let p4 = rot_pt(-3.6 * s, 1.5 * s);
        let mut bg_pb = PathBuilder::new();
        bg_pb.move_to(p1.0, p1.1);
        bg_pb.line_to(p2.0, p2.1);
        bg_pb.line_to(p3.0, p3.1);
        bg_pb.line_to(p4.0, p4.1);
        bg_pb.close();
        if let Some(poly) = bg_pb.finish() {
            pixmap.fill_path(&poly, &bg_paint, tiny_skia::FillRule::Winding, sprite_ts, None);
        }
    }

    let step_x = 1.32f32 * s;
    if mouth_idx == 0 {
        let mut pb = PathBuilder::new();
        for i in 0..7 {
            let (px, py) = rot_pt((i as f32 - 3.0) * step_x, if i % 2 == 0 { amp } else { -amp });
            if i == 0 {
                pb.move_to(px, py);
            } else {
                pb.line_to(px, py);
            }
        }
        if let Some(path) = pb.finish() {
            let mut p = Paint {
                anti_alias: true,
                ..Paint::default()
            };
            p.set_color_rgba8(226, 232, 240, alpha_u8);
            let st = Stroke {
                width: 0.85,
                line_cap: LineCap::Round,
                ..Stroke::default()
            };
            pixmap.stroke_path(&path, &p, &st, sprite_ts, None);
        }
    } else {
        let mut pb = PathBuilder::new();
        for i in 0..7 {
            let (px, py) = rot_pt(
                (i as f32 - 3.0) * step_x,
                -amp * if i % 2 == 0 { 0.52 } else { 0.92 },
            );
            if i == 0 {
                pb.move_to(px, py);
            } else {
                pb.line_to(px, py);
            }
        }
        for i in (0..7).rev() {
            let (px, py) = rot_pt(
                (i as f32 - 3.0) * step_x,
                amp * if i % 2 == 0 { 0.92 } else { 0.52 },
            );
            pb.line_to(px, py);
        }
        pb.close();
        if let Some(poly) = pb.finish() {
            let mut fill_p = Paint {
                anti_alias: true,
                ..Paint::default()
            };
            if mouth_idx >= 3 {
                fill_p.set_color_rgba8(255, 42, 109, alpha_u8);
            } else {
                fill_p.set_color_rgba8(0, 245, 160, alpha_u8);
            }
            pixmap.fill_path(&poly, &fill_p, tiny_skia::FillRule::Winding, sprite_ts, None);
        }
    }
}

fn rounded_rect_path(x: f32, y: f32, w: f32, h: f32, r: f32) -> Option<tiny_skia::Path> {
    let r = r.min(w * 0.5).min(h * 0.5);
    let mut pb = PathBuilder::new();
    pb.move_to(x + r, y);
    pb.line_to(x + w - r, y);
    pb.quad_to(x + w, y, x + w, y + r);
    pb.line_to(x + w, y + h - r);
    pb.quad_to(x + w, y + h, x + w - r, y + h);
    pb.line_to(x + r, y + h);
    pb.quad_to(x, y + h, x, y + h - r);
    pb.line_to(x, y + r);
    pb.quad_to(x, y, x + r, y);
    pb.close();
    pb.finish()
}

fn sanitize_caption_text(text: &str, font: &Font) -> String {
    let mut out = String::with_capacity(text.len());
    for ch in text.chars() {
        match ch {
            '✅' | '✔' => out.push_str("OK"),
            '⚠' => out.push('!'),
            '⏹' | '×' => out.push('x'),
            '●' | '⚡' => out.push('*'),
            '\u{FE0F}' | '\u{200D}' => {}
            c if c.is_whitespace() => out.push(' '),
            c if font.lookup_glyph_index(c) != 0 => out.push(c),
            _ => {}
        }
    }
    out.split_whitespace().collect::<Vec<_>>().join(" ")
}

fn measure_text_width(font: &Font, text: &str, px: f32) -> f32 {
    text.chars().map(|c| font.metrics(c, px).advance_width).sum()
}

fn ellipsize_line(font: &Font, line: &str, max_w: f32, px: f32) -> String {
    let ell = "...";
    let ell_w = measure_text_width(font, ell, px);
    if max_w <= ell_w {
        return String::new();
    }
    let mut out = String::new();
    let mut w = 0.0f32;
    for ch in line.chars() {
        let cw = font.metrics(ch, px).advance_width;
        if w + cw + ell_w > max_w {
            break;
        }
        out.push(ch);
        w += cw;
    }
    out.push_str(ell);
    out
}

fn layout_text_lines(font: &Font, text: &str, max_w: f32, px: f32, max_lines: usize) -> Vec<String> {
    if max_lines == 0 || text.trim().is_empty() {
        return Vec::new();
    }
    let mut lines: Vec<String> = Vec::new();
    let mut cur = String::new();
    let mut cur_w = 0.0f32;
    let space_adv = font.metrics(' ', px).advance_width;
    let mut truncated = false;

    for word in text.split_whitespace() {
        let word_w = measure_text_width(font, word, px);
        if !cur.is_empty() && (cur_w + space_adv + word_w) <= max_w {
            cur.push(' ');
            cur.push_str(word);
            cur_w += space_adv + word_w;
            continue;
        }
        if !cur.is_empty() {
            lines.push(std::mem::take(&mut cur));
            if lines.len() >= max_lines {
                truncated = true;
                break;
            }
        }
        if word_w <= max_w {
            cur = word.to_string();
            cur_w = word_w;
        } else {
            let mut chunk = String::new();
            let mut chunk_w = 0.0f32;
            for ch in word.chars() {
                let cw = font.metrics(ch, px).advance_width;
                if !chunk.is_empty() && chunk_w + cw > max_w {
                    lines.push(std::mem::take(&mut chunk));
                    chunk_w = 0.0;
                    if lines.len() >= max_lines {
                        truncated = true;
                        break;
                    }
                }
                chunk.push(ch);
                chunk_w += cw;
            }
            if truncated {
                break;
            }
            cur = chunk;
            cur_w = chunk_w;
        }
    }
    if !truncated && !cur.is_empty() && lines.len() < max_lines {
        lines.push(cur);
    } else if !cur.is_empty() && lines.len() >= max_lines {
        truncated = true;
    }
    if truncated {
        if let Some(last) = lines.last_mut() {
            *last = ellipsize_line(font, last, max_w, px);
        }
    }
    lines
}

#[allow(clippy::too_many_arguments)]
fn draw_layout_lines(
    pixmap: &mut Pixmap,
    font: &Font,
    lines: &[String],
    start_x: f32,
    start_y: f32,
    max_w: f32,
    px: f32,
    rgb: (u8, u8, u8),
) {
    let pm_w = pixmap.width() as i32;
    let pm_h = pixmap.height() as i32;
    let clip_right = (start_x + max_w).ceil().min(pm_w as f32) as i32;
    let pixels = pixmap.pixels_mut();

    for (line_idx, line) in lines.iter().enumerate() {
        let mut pen_x = start_x;
        let baseline_y = start_y + (line_idx as f32 + 1.0) * (px + 2.5) - 2.0;
        for ch in line.chars() {
            let (metrics, bitmap) = font.rasterize(ch, px);
            let gx0 = (pen_x + metrics.xmin as f32).round() as i32;
            let gy0 = (baseline_y - metrics.height as f32 - metrics.ymin as f32).round() as i32;
            for row in 0..metrics.height {
                let py = gy0 + row as i32;
                if py < 0 || py >= pm_h {
                    continue;
                }
                for col in 0..metrics.width {
                    let px_i = gx0 + col as i32;
                    if px_i < 0 || px_i >= clip_right {
                        continue;
                    }
                    let cov = bitmap[row * metrics.width + col];
                    if cov == 0 {
                        continue;
                    }
                    let idx = (py as usize) * (pm_w as usize) + (px_i as usize);
                    let dst = pixels[idx];
                    let sa = cov as u32;
                    let inv = 255 - sa;
                    let sr = (rgb.0 as u32 * sa + 127) / 255;
                    let sg = (rgb.1 as u32 * sa + 127) / 255;
                    let sb = (rgb.2 as u32 * sa + 127) / 255;
                    let out_r = (sr + (dst.red() as u32 * inv + 127) / 255).min(255) as u8;
                    let out_g = (sg + (dst.green() as u32 * inv + 127) / 255).min(255) as u8;
                    let out_b = (sb + (dst.blue() as u32 * inv + 127) / 255).min(255) as u8;
                    let out_a = (sa + (dst.alpha() as u32 * inv + 127) / 255).min(255) as u8;
                    if let Some(c) = PremultipliedColorU8::from_rgba(
                        out_r.min(out_a),
                        out_g.min(out_a),
                        out_b.min(out_a),
                        out_a,
                    ) {
                        pixels[idx] = c;
                    }
                }
            }
            pen_x += metrics.advance_width;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::path::PathBuf;

    #[test]
    fn renders_catch_hitbox_in_flight_and_full_transparency_in_game_mode() {
        let bundled = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("..")
            .join("capri")
            .join("assets")
            .join("sprites_v2");
        let mut sprites = SpriteStore::new(bundled, Some(PathBuf::from("__nonexistent__")));
        let mut visual = AvatarVisualState::default();
        let mut physics = AvatarPhysics2D::new(300.0, 420.0, 100.0, 100.0);
        let renderer = AvatarRenderer::new();
        let mut pm = Pixmap::new(CANVAS_W, CANVAS_H).unwrap();

        // Advance 1s of real time and confirm frames animate (hover + tick_count advances ~60 ticks)
        for _ in 0..30 {
            visual.tick(1.0 / 30.0, &mut sprites, &mut physics);
        }
        assert!(visual.tick_count >= 55);
        assert!(visual.hover_phase > 0.5);

        // Idle: upper-left transparent corner (inside catch-hitbox rect, outside silhouette) has alpha == 0
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        let idle_px = pm.pixel(46, 62).unwrap();
        assert_eq!(idle_px.alpha(), 0);
        let idle_snapshot = pm.data().to_vec();

        // Grabbed renders live alert visor expression + catch hitbox (cohesive silhouette, no marionette flail)
        physics.state = PhysicsState::Grabbed;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        assert_ne!(pm.data(), idle_snapshot.as_slice());

        // Falling: invisible catch hitbox sets alpha >= 1
        physics.state = PhysicsState::Falling;
        physics.vx = 600.0;
        physics.vy = 200.0;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        let fall_px = pm.pixel(46, 62).unwrap();
        assert!(fall_px.alpha() >= 1);

        // Game Mode: every pixel is fully transparent
        visual.power_saver_active = true;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        assert!(pm.pixels().iter().all(|p| p.alpha() == 0));
    }

    #[test]
    fn teleport_transitions_through_dissolve_jump_and_materialize() {
        let bundled = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("..")
            .join("capri")
            .join("assets")
            .join("sprites_v2");
        let mut sprites = SpriteStore::new(bundled, Some(PathBuf::from("__nonexistent__")));
        let mut visual = AvatarVisualState::default();
        let mut physics = AvatarPhysics2D::new(300.0, 420.0, 100.0, 100.0);

        visual.start_teleport(640.0, 320.0, None, &mut physics, &mut sprites);
        assert_eq!(visual.teleport_phase, TeleportPhase::Dissolve);
        assert!(!visual.teleport_just_landed);
        assert!((physics.x - 100.0).abs() < 0.01);

        // Advance through Dissolve (~0.14s)
        for _ in 0..10 {
            visual.tick(0.02, &mut sprites, &mut physics);
        }
        assert_eq!(visual.teleport_phase, TeleportPhase::Materialize);
        assert!(visual.teleport_just_landed);
        assert!((physics.x - 640.0).abs() < 0.01);
        assert!((physics.y - 320.0).abs() < 0.01);
        assert_eq!(physics.state, PhysicsState::Landing);

        // Advance through Materialize (~0.18s)
        for _ in 0..12 {
            visual.tick(0.02, &mut sprites, &mut physics);
        }
        assert_eq!(visual.teleport_phase, TeleportPhase::None);

        // Reduced motion jumps immediately
        visual.teleport_just_landed = false;
        visual.reduced_motion = true;
        visual.start_teleport(250.0, 180.0, None, &mut physics, &mut sprites);
        assert_eq!(visual.teleport_phase, TeleportPhase::None);
        assert!(visual.teleport_just_landed);
        assert!((physics.x - 250.0).abs() < 0.01);
    }

    #[test]
    fn auto_pose_respects_manual_override_and_clears_on_unperch() {
        let bundled = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("..")
            .join("capri")
            .join("assets")
            .join("sprites_v2");
        let mut sprites = SpriteStore::new(bundled, Some(PathBuf::from("__nonexistent__")));
        let mut visual = AvatarVisualState::default();
        let mut physics = AvatarPhysics2D::new(300.0, 420.0, 100.0, 100.0);

        // 1. Auto perch_music sets pose without manual_pose_override
        physics.perched = true;
        visual.auto_poses_enabled = true;
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: None,
                text: None,
                pose: Some("perch_music".to_string()),
                pose_auto: true,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.pose, "perch_music");
        assert!(visual.manual_pose_override.is_none());

        // 2. Unperching clears auto perch_music on tick
        physics.perched = false;
        visual.tick(0.02, &mut sprites, &mut physics);
        assert_eq!(visual.pose, "normal");

        // 3. Re-engaging auto perch_music while perched, then turning off auto_poses_enabled clears it
        physics.perched = true;
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: None,
                text: None,
                pose: Some("perch_music".to_string()),
                pose_auto: true,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.pose, "perch_music");
        visual.auto_poses_enabled = false;
        visual.tick(0.02, &mut sprites, &mut physics);
        assert_eq!(visual.pose, "normal");

        // 4. Manual pose override protects against subsequent auto pose updates
        visual.auto_poses_enabled = true;
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: None,
                text: None,
                pose: Some("dance".to_string()),
                pose_auto: false,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.pose, "dance");
        assert_eq!(visual.manual_pose_override.as_deref(), Some("dance"));

        for auto_pose in ["perch_music", "normal"] {
            visual.apply_ipc(
                IpcCommand::StateUpdate {
                    state: None,
                    text: None,
                    pose: Some(auto_pose.to_string()),
                    pose_auto: true,
                    mood: None,
                    mouth_envelope: None,
                },
                &mut sprites,
                &mut physics,
            );
            assert_eq!(visual.pose, "dance");
            assert_eq!(visual.manual_pose_override.as_deref(), Some("dance"));
        }
    }

    #[test]
    fn autonomous_life_stays_calm_in_place_without_random_locomotion() {
        let bundled = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("..")
            .join("capri")
            .join("assets")
            .join("sprites_v2");
        let mut sprites = SpriteStore::new(bundled, Some(PathBuf::from("__nonexistent__")));
        let mut visual = AvatarVisualState::default();
        let mut physics = AvatarPhysics2D::new(300.0, 420.0, 100.0, 100.0);
        visual.autonomous_life_enabled = true;

        let mut saw_micro_life = false;
        // Simulate 65 seconds at 30Hz
        for _ in 0..(65 * 30) {
            visual.tick(1.0 / 30.0, &mut sprites, &mut physics);
            assert!(
                visual.pending_locomotion.is_none(),
                "Autonomous life must never trigger unsolicited locomotion"
            );
            assert_eq!(
                physics.state,
                PhysicsState::Idle,
                "Autonomous life must never launch random floor hops"
            );
            if visual.glitch_active || visual.blink_active || physics.impact_ripple > 0.05 {
                saw_micro_life = true;
            }
        }
        assert!(saw_micro_life, "Calm micro-life (blinks/glitches/aura pulse) should run");
    }

    #[test]
    fn live_visor_eyes_track_gaze_and_express_moods() {
        let bundled = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("..")
            .join("capri")
            .join("assets")
            .join("sprites_v2");
        let mut sprites = SpriteStore::new(bundled, Some(PathBuf::from("__nonexistent__")));
        let mut visual = AvatarVisualState::default();
        let mut physics = AvatarPhysics2D::new(300.0, 420.0, 100.0, 100.0);
        let renderer = AvatarRenderer::new();
        let mut pm = Pixmap::new(CANVAS_W, CANVAS_H).unwrap();

        // Smooth gaze easing toward target
        visual.set_gaze_target(1.0, -0.5);
        for _ in 0..15 {
            visual.tick(1.0 / 60.0, &mut sprites, &mut physics);
        }
        assert!(visual.gaze_x > 0.7, "gaze_x should smoothly ease toward target");
        assert!(visual.gaze_y < -0.35, "gaze_y should smoothly ease toward target");

        // Neutral vs sarcastic (visor eyes must stay open & identical!) vs annoyed (visibly furrowed brow)
        let visor_slice = |data: &[u8]| -> Vec<u8> {
            let mut out = Vec::new();
            for y in 188..236usize {
                let row = y * CANVAS_W as usize * 4;
                out.extend_from_slice(&data[row + 128 * 4..row + 188 * 4]);
            }
            out
        };
        visual.blink_active = false;
        visual.glitch_active = false;
        visual.mood = "neutral".to_string();
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        let neutral_eyes = visor_slice(pm.data());

        visual.mood = "sarcastic".to_string();
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        assert_eq!(
            visor_slice(pm.data()),
            neutral_eyes,
            "Sarcastic mood must keep open visor eyes without frowning eyelids"
        );

        visual.mood = "annoyed".to_string();
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        assert_ne!(
            visor_slice(pm.data()),
            neutral_eyes,
            "Annoyed eyelids must update visor rendering"
        );

        // Live audio pause closes mouth cleanly to 0 during speaking
        visual.mood = "neutral".to_string();
        visual.state = "speaking".to_string();
        visual.mouth_envelope.clear();
        visual.audio_level_target = 0.0;
        visual.audio_energy = 0.0;
        visual.audio_level_ts = Some(Instant::now());
        visual.current_mouth_idx = 3;
        for _ in 0..8 {
            visual.tick(1.0 / 60.0, &mut sprites, &mut physics);
        }
        assert_eq!(
            visual.current_mouth_idx, 0,
            "Silent live audio stream must close speaking mouth cleanly to 0"
        );

        // Perch speaking renders live zigzag mouth cleanly
        visual.mood = "neutral".to_string();
        visual.pose = "perch".to_string();
        physics.perched = true;
        visual.state = "idle".to_string();
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        let perch_idle = pm.data().to_vec();

        visual.state = "speaking".to_string();
        visual.current_mouth_idx = 3;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        assert_ne!(pm.data(), perch_idle.as_slice(), "Perched speaking must animate mouth");

        // Entering thinking must stay calm (zero jarring full-screen glitch burst)
        visual.glitch_active = false;
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: Some("thinking".to_string()),
                text: None,
                pose: None,
                pose_auto: false,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.state, "thinking");
        assert!(!visual.glitch_active, "Thinking state must remain calm without full-screen glitch");

        // Stale mouth_envelope must NOT override silent live audio, and leaving speaking clears it
        visual.state = "speaking".to_string();
        visual.mouth_envelope = vec![4, 4, 4, 4];
        visual.mouth_env_pos = 0;
        visual.audio_level_target = 0.0;
        visual.audio_energy = 0.0;
        visual.audio_level_ts = Some(Instant::now());
        visual.current_mouth_idx = 3;
        for _ in 0..8 {
            visual.tick(1.0 / 60.0, &mut sprites, &mut physics);
        }
        assert_eq!(
            visual.current_mouth_idx, 0,
            "Live audio silence must override stale mouth_envelope"
        );
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: Some("idle".to_string()),
                text: None,
                pose: None,
                pose_auto: false,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert!(visual.mouth_envelope.is_empty(), "Leaving speaking must clear mouth_envelope");

        // Clamped speech bubble stays strictly inside visible_x_min..visible_x_max and sanitizes emoji
        let mut bubble_pm = Pixmap::new(CANVAS_W, CANVAS_H).unwrap();
        let vis_max = 260.0f32;
        renderer.draw_speech_bubble(
            &mut bubble_pm,
            "✅ Готово за 0.3с: Write-Output 'capri-watch-ok' verylongunbrokenstring1234567890",
            0.0,
            vis_max,
        );
        let raw_b = bubble_pm.data();
        for y in 0..64usize {
            for x in (vis_max as usize)..(CANVAS_W as usize) {
                let a = raw_b[(y * CANVAS_W as usize + x) * 4 + 3];
                assert_eq!(a, 0, "Speech bubble must not draw past visible_x_max at ({x}, {y})");
            }
        }
        if let Some(ref font) = renderer.font {
            let san = sanitize_caption_text("✅ Готово за 0.3с: ok", font);
            assert!(san.contains("OK") && !san.contains('✅'));
        }

        // Continuous anim_time stays strictly monotonic across 10s (zero % TAU snap-back)
        let mut prev_t = visual.anim_time;
        for _ in 0..300 {
            visual.tick(1.0 / 30.0, &mut sprites, &mut physics);
            assert!(visual.anim_time > prev_t, "anim_time must increase monotonically without wrapping");
            assert!(!visual.glitch_active, "Ambient glitch must not interrupt thinking state");
            prev_t = visual.anim_time;
        }

        // Perched glitch must glitch in-place while seated (never snap to standing `glitch.png`)
        visual.pose = "perch".to_string();
        physics.perched = true;
        visual.state = "idle".to_string();
        visual.glitch_active = false;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        let perch_clean_top = pm.pixel(158, 120).unwrap().alpha();
        assert_eq!(perch_clean_top, 0, "Perched silhouette hair starts below y=120");

        visual.glitch_active = true;
        visual.glitch_frame = 2;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        assert_eq!(
            pm.pixel(158, 120).unwrap().alpha(),
            0,
            "Glitching while perched must stay seated (never jump up to standing glitch pose)"
        );
    }

    #[test]
    fn self_commanded_sleep_curls_immediately_survives_tts_and_wakes_cleanly() {
        let bundled = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("..")
            .join("capri")
            .join("assets")
            .join("sprites_v2");
        let mut sprites = SpriteStore::new(bundled, Some(PathBuf::from("__nonexistent__")));
        let mut visual = AvatarVisualState::default();
        let mut physics = AvatarPhysics2D::new(300.0, 420.0, 100.0, 100.0);

        // 1. Chat turn starts (`thinking`), then Capri invokes `avatar_action("sleep")` tool mid-turn
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: Some("thinking".to_string()),
                text: None,
                pose: None,
                pose_auto: false,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: None,
                text: None,
                pose: Some("sleep".to_string()),
                pose_auto: false,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.pose, "sleep", "Capri must curl into sleep immediately on tool call");
        assert_eq!(visual.manual_pose_override.as_deref(), Some("sleep"));
        assert!(visual.sleep_turn_shield, "Turn shield must protect sleep during reply/TTS");

        // 2. Final reply streams (`thinking` / multi-chunk `speaking`) — must NOT wake her up
        for st in ["thinking", "speaking", "idle", "speaking", "idle"] {
            visual.apply_ipc(
                IpcCommand::StateUpdate {
                    state: Some(st.to_string()),
                    text: None,
                    pose: None,
                    pose_auto: false,
                    mood: None,
                    mouth_envelope: None,
                },
                &mut sprites,
                &mut physics,
            );
            assert_eq!(visual.pose, "sleep", "In-flight reply/TTS state '{st}' must not cancel sleep");
        }
        assert!(!visual.sleep_turn_shield);
        assert_eq!(visual.manual_pose_override.as_deref(), Some("sleep"));

        // 3. After grace window expires, a brand-new user chat turn (`thinking`) wakes her up!
        visual.sleep_shield_until = None;
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: Some("thinking".to_string()),
                text: None,
                pose: None,
                pose_auto: false,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.pose, "normal", "Next user turn must wake Capri up");
        assert!(visual.manual_pose_override.is_none());
        assert!(visual.waking_active);
        visual.waking_active = false;

        // 4. Put her to sleep while idle, verify blink_timer stays frozen, and tap wakes cleanly
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: Some("idle".to_string()),
                text: None,
                pose: Some("sleep".to_string()),
                pose_auto: false,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.pose, "sleep");
        let timer_before = visual.blink_timer;
        for _ in 0..120 {
            visual.tick(1.0 / 60.0, &mut sprites, &mut physics);
        }
        assert_eq!(visual.blink_timer, timer_before);

        visual.trigger_tap_reaction(&mut sprites, &mut physics);
        assert_eq!(visual.pose, "normal");
        assert!(
            visual.manual_pose_override.is_none(),
            "Waking from manual sleep must clear manual_pose_override so auto-poses & auto-sleep work again"
        );
        assert!(visual.waking_active, "Wake animation should play cleanly");
        assert!(!visual.glitch_active, "Tap wake-up must not overwrite wake animation with glitch");
        assert!(!visual.blink_active, "Tap wake-up must not overwrite wake animation with blink");

        // 5. Auto poses (`perch_music`) work again after waking from manual sleep
        physics.perched = true;
        visual.apply_ipc(
            IpcCommand::StateUpdate {
                state: None,
                text: None,
                pose: Some("perch_music".to_string()),
                pose_auto: true,
                mood: None,
                mouth_envelope: None,
            },
            &mut sprites,
            &mut physics,
        );
        assert_eq!(visual.pose, "perch_music");
    }
}
