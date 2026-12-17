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

pub const CANVAS_W: u32 = 300;
pub const CANVAS_H: u32 = 420;
const IDLE_SLEEP_TICKS: u64 = 60 * 180;

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum LocomotionRequest {
    Come {
        target_x: Option<f64>,
        target_y: Option<f64>,
    },
    Teleport {
        target_x: Option<f64>,
        target_y: Option<f64>,
    },
    TeleportWindow,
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

    pub focus_active: bool,
    pub focus_progress: f32,
    focus_started_at: Option<Instant>,
    focus_duration_secs: f64,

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
            focus_active: false,
            focus_progress: 0.0,
            focus_started_at: None,
            focus_duration_secs: 25.0 * 60.0,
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
        if self.pose == "sleep" {
            self.pose = "normal".to_string();
            if !sprites.get_slot("wake").is_empty() {
                self.waking_active = true;
                self.wake_frame = 0;
            }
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
        self.wake_up(sprites);
        if !self.reduced_motion {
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
            } => {
                self.wake_up(sprites);
                match action.as_str() {
                    "home" => {
                        self.follow_cursor = false;
                        self.pending_locomotion = Some(LocomotionRequest::Home);
                    }
                    "come" | "glide" => {
                        self.pending_locomotion = Some(LocomotionRequest::Come {
                            target_x,
                            target_y,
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
                    if s != "idle" {
                        self.wake_up(sprites);
                    }
                    if s == "thinking" && self.state != "thinking" {
                        self.trigger_glitch(sprites);
                    }
                    self.state = s;
                }
                if let Some(p) = pose {
                    if pose_auto {
                        if self.manual_pose_override.is_none() {
                            self.pose = p;
                        }
                    } else {
                        self.pose = p.clone();
                        if p == "normal" {
                            self.manual_pose_override = None;
                        } else {
                            self.manual_pose_override = Some(p);
                        }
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
            let phase_step = if self.pose == "sleep" { 0.024 } else { 0.048 };
            self.hover_phase = (self.hover_phase + phase_step * dt60) % TAU;
            for mote in &mut self.motes {
                mote.height_frac += mote.speed * dt60;
                mote.angle = (mote.angle + 0.012 * dt60) % TAU;
                if mote.height_frac >= 1.0 {
                    mote.height_frac -= 1.0;
                }
            }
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
        let target_e = if self.state == "speaking" && self.audio_level_target < 0.05 {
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
                if !self.mouth_envelope.is_empty() {
                    self.mouth_env_pos = (self.mouth_env_pos + step_4 as usize) % self.mouth_envelope.len();
                    self.current_mouth_idx = self.mouth_envelope[self.mouth_env_pos] as usize;
                } else if self.audio_energy > 0.04 {
                    self.current_mouth_idx = ((self.audio_energy * 4.5).round() as usize).min(4);
                } else {
                    self.current_mouth_idx = ((self.tick_count / 4) % 5) as usize;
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
        } else {
            self.blink_timer -= step_ticks as i64;
            if self.blink_timer <= 0 && self.pose != "sleep" {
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

        // Ambient cyberpunk micro-glitch every ~22-42s (subtle, zero unsolicited movement)
        if self.autonomous_life_enabled
            && !self.reduced_motion
            && self.pose == "normal"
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

        // Determine active sprite slot with exact 1:1 parity to Python AvatarV2Canvas:
        // WallSplat -> glitch, Falling/Grabbed -> dance (active flailing!), Thinking -> glitch, etc.
        let phys_active = matches!(
            physics.state,
            PhysicsState::Grabbed
                | PhysicsState::Falling
                | PhysicsState::WallSplat
                | PhysicsState::Landing
        );
        let (active_slot, default_div, use_glitch_idx, use_wake_idx) = match physics.state {
            PhysicsState::WallSplat => ("glitch", 2u64, false, false),
            PhysicsState::Falling | PhysicsState::Grabbed => ("dance", 3u64, false, false),
            _ => {
                if visual.glitch_active || visual.state == "thinking" {
                    ("glitch", 3u64, visual.glitch_active, false)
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

        // 2. Soft mood-driven holographic ground glow (hidden while perched on window titles;
        // matches Python sprite_view.py — NO hard solid target ovals in calm idle!)
        let foot_dx = if active_slot == "idle" { 18.0 } else { 0.0 };
        let cx = w * 0.5 + foot_dx;
        let aura_cy = h - 24.0;
        let (ar, ag, ab, base_alpha) = if visual.focus_active && visual.state == "idle" {
            (181u8, 155u8, 255u8, 96u8)
        } else {
            match visual.state.as_str() {
                "speaking" => (105u8, 213u8, 232u8, 108u8),
                "thinking" => (233u8, 183u8, 101u8, 92u8),
                "listening" => (242u8, 119u8, 154u8, 102u8),
                _ if visual.pose == "sleep" => (109u8, 123u8, 146u8, 52u8),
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

        let rx = 66.0 + audio_e * 22.0;
        let ry = 15.0 + audio_e * 5.0;
        let glow_alpha = ((base_alpha as f32 + audio_e * 72.0).min(195.0) * tele_opacity) as u8;

        if !is_perched_pose && glow_alpha > 2 {
            draw_radial_aura_glow(pixmap, cx, aura_cy, rx, ry, ar, ag, ab, glow_alpha);
            if !visual.reduced_motion && tele_opacity > 0.25 {
                draw_holo_motes(pixmap, cx, aura_cy, rx * 0.72, &visual.motes, ar, ag, ab);
            }
        }

        // 2a. Concentric holographic audio projection & echo ripple during speaking / listening
        if !visual.reduced_motion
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

        let hover_y = if visual.reduced_motion || phys_active || is_perched_pose {
            0.0
        } else if visual.pose == "sleep" {
            visual.hover_phase.sin() * 2.0
        } else {
            // Dual-harmonic gentle breathing levitation (feels organic, not robotic sine)
            visual.hover_phase.sin() * 4.2 + (visual.hover_phase * 0.43).sin() * 1.1
        };

        let draw_x = (w - DEFAULT_TARGET_W as f32) * 0.5 + tele_jitter_x;
        let base_char_y = (h - DEFAULT_TARGET_H as f32 - 6.0).max(72.0);
        let draw_y = (base_char_y
            + hover_y
            + if visual.reduced_motion {
                0.0
            } else {
                physics.canvas_offset_y as f32
            })
        .max(48.0);

        let pivot_x = w * 0.5;
        let pivot_y = if physics.state == PhysicsState::Landing {
            draw_y + DEFAULT_TARGET_H as f32 - 8.0
        } else {
            draw_y + (DEFAULT_TARGET_H as f32) * 0.5
        };
        let sx = if visual.reduced_motion {
            1.0
        } else {
            physics.scale_x as f32
        };
        let sy = if visual.reduced_motion {
            1.0
        } else {
            (physics.scale_y as f32) * tele_scale_y_mul
        };
        let total_tilt = if visual.reduced_motion || physics.state == PhysicsState::Grabbed {
            0.0
        } else {
            physics.tilt_deg as f32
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

        // 3b. Primary sprite frame
        {
            let frames = sprites.get_slot(resolved_slot);
            if !frames.is_empty() {
                let frame = &frames[base_frame_idx % frames.len()];
                pixmap.draw_pixmap(0, 0, frame.as_ref(), &paint, sprite_ts, None);
            }
        }

        // Overlay blink & lip-sync mouth on `idle`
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
                let mframes = sprites.get_slot("mouth");
                if !mframes.is_empty() {
                    let mf = &mframes[visual.current_mouth_idx % mframes.len()];
                    pixmap.draw_pixmap(0, 0, mf.as_ref(), &paint, sprite_ts, None);
                }
            }
        }

        // 3c. Chromatic RGB cyberpunk glitch scanlines on WallSplat / glitch / thinking / teleport
        if !visual.reduced_motion
            && (physics.state == PhysicsState::WallSplat
                || visual.glitch_active
                || visual.is_teleporting()
                || visual.state == "thinking")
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

        // 4. Ephemeral speech bubble at the top of the 300x420 canvas
        if !visual.caption_text.is_empty() {
            self.draw_speech_bubble(pixmap, &visual.caption_text);
        }
    }

    fn draw_speech_bubble(&self, pixmap: &mut Pixmap, text: &str) {
        let w = pixmap.width() as f32;
        let pad_x = 12.0;
        let pad_y = 8.0;
        let box_w = w - 20.0;
        let box_h = 46.0;
        let bx = 10.0;
        let by = 8.0;

        if let Some(path) = rounded_rect_path(bx, by, box_w, box_h, 10.0) {
            let mut bg = Paint::default();
            bg.set_color_rgba8(14, 16, 22, 232);
            bg.anti_alias = true;
            pixmap.fill_path(&path, &bg, tiny_skia::FillRule::Winding, Transform::identity(), None);

            let mut border = Paint::default();
            border.set_color_rgba8(225, 45, 83, 185);
            border.anti_alias = true;
            let stroke = Stroke {
                width: 1.4,
                ..Stroke::default()
            };
            pixmap.stroke_path(&path, &border, &stroke, Transform::identity(), None);
        }

        if let Some(ref font) = self.font {
            draw_text_lines(
                pixmap,
                font,
                text,
                bx + pad_x,
                by + pad_y,
                box_w - pad_x * 2.0,
                12.5,
                2,
                (242, 244, 248),
            );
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

#[allow(clippy::too_many_arguments)]
fn draw_text_lines(
    pixmap: &mut Pixmap,
    font: &Font,
    text: &str,
    start_x: f32,
    start_y: f32,
    max_w: f32,
    px: f32,
    max_lines: usize,
    rgb: (u8, u8, u8),
) {
    let mut lines: Vec<String> = Vec::new();
    let mut cur = String::new();
    let mut cur_w = 0.0f32;
    let space_adv = font.metrics(' ', px).advance_width;

    for word in text.split_whitespace() {
        let word_w: f32 = word.chars().map(|c| font.metrics(c, px).advance_width).sum();
        if !cur.is_empty() && (cur_w + space_adv + word_w) > max_w {
            lines.push(std::mem::take(&mut cur));
            if lines.len() >= max_lines {
                break;
            }
            cur = word.to_string();
            cur_w = word_w;
        } else {
            if !cur.is_empty() {
                cur.push(' ');
                cur_w += space_adv;
            }
            cur.push_str(word);
            cur_w += word_w;
        }
    }
    if lines.len() < max_lines && !cur.is_empty() {
        lines.push(cur);
    }

    let pm_w = pixmap.width() as i32;
    let pm_h = pixmap.height() as i32;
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
                    if px_i < 0 || px_i >= pm_w {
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

        // Idle: upper-left transparent corner has alpha == 0
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        let idle_px = pm.pixel(60, 160).unwrap();
        assert_eq!(idle_px.alpha(), 0);
        let idle_snapshot = pm.data().to_vec();

        // Grabbed & Falling must switch to active `dance` flailing frames (not stay static idle)
        physics.state = PhysicsState::Grabbed;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        assert_ne!(pm.data(), idle_snapshot.as_slice());

        // Falling: invisible catch hitbox sets alpha >= 1
        physics.state = PhysicsState::Falling;
        physics.vx = 600.0;
        physics.vy = 200.0;
        renderer.render(&mut pm, &visual, &physics, &mut sprites);
        let fall_px = pm.pixel(60, 160).unwrap();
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
}
