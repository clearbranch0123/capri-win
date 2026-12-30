//! 2D Ballistic Physics, Drag/Throw, Pendulum Tilt, Squash-and-Stretch & Real Window Shelves.

use std::collections::VecDeque;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PhysicsState {
    Idle,
    Grabbed,
    Falling,
    Landing,
    WallSplat,
    Gliding,
}

impl PhysicsState {
    pub fn is_airborne_catchable(self) -> bool {
        matches!(self, Self::Falling | Self::Grabbed | Self::WallSplat)
    }
}

#[derive(Debug, Clone, Copy)]
pub struct MonitorWorkArea {
    pub left: f64,
    pub top: f64,
    pub width: f64,
    pub height: f64,
}

impl MonitorWorkArea {
    #[cfg(any(test, not(windows)))]
    pub fn from_size(width: i32, height: i32) -> Self {
        Self {
            left: 0.0,
            top: 0.0,
            width: width.max(300) as f64,
            height: height.max(420) as f64,
        }
    }

    pub fn right(&self) -> f64 {
        self.left + self.width
    }

    pub fn bottom(&self) -> f64 {
        self.top + self.height
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SurfaceKind {
    Floor,
    WindowTop,
}

#[derive(Debug, Clone)]
pub struct LandingSurface {
    pub kind: SurfaceKind,
    pub hwnd: isize,
    pub x_min: f64,
    pub x_max: f64,
    pub y: f64,
    #[allow(dead_code)]
    pub priority: i32,
}

impl LandingSurface {
    pub fn contains_foot_x(&self, foot_x: f64, margin: f64) -> bool {
        foot_x >= (self.x_min - margin) && foot_x <= (self.x_max + margin)
    }

    pub fn clamp_avatar_x(&self, x: f64, avatar_w: f64) -> f64 {
        let lo = self.x_min - avatar_w * 0.25;
        let hi = self.x_max - avatar_w * 0.75;
        if lo <= hi {
            x.clamp(lo, hi)
        } else {
            ((self.x_min + self.x_max) * 0.5) - avatar_w * 0.5
        }
    }
}

#[derive(Debug, Clone, Copy)]
pub struct PhysicsConfig {
    pub gravity: f64,
    pub air_drag: f64,
    pub restitution: f64,
    pub wall_restitution: f64,
    pub min_bounce_vy: f64,
    pub min_throw_speed: f64,
    pub max_throw_speed: f64,
    pub throw_scale: f64,
    pub pause_zero_window: f64,
    pub wall_splat_speed: f64,
    pub wall_splat_duration: f64,
    pub landing_duration: f64,
    pub perch_seat_offset: f64,
    pub shelf_snap_margin: f64,
    pub pendulum_stiffness: f64,
    pub pendulum_damping: f64,
    pub max_tilt_deg: f64,
    pub squash_stiffness: f64,
    pub squash_damping: f64,
    pub edge_pad_x: f64,
    pub edge_pad_top: f64,
    pub perch_pad_top: f64,
}

impl Default for PhysicsConfig {
    fn default() -> Self {
        Self {
            gravity: 1550.0,
            air_drag: 0.992,
            restitution: 0.16,
            wall_restitution: 0.30,
            min_bounce_vy: 950.0,
            min_throw_speed: 180.0,
            max_throw_speed: 1450.0,
            throw_scale: 0.85,
            pause_zero_window: 0.09,
            wall_splat_speed: 760.0,
            wall_splat_duration: 0.14,
            landing_duration: 0.26,
            perch_seat_offset: 112.0,
            shelf_snap_margin: 24.0,
            pendulum_stiffness: 32.0,
            pendulum_damping: 10.5,
            max_tilt_deg: 8.0,
            squash_stiffness: 85.0,
            squash_damping: 15.5,
            edge_pad_x: 52.0,
            edge_pad_top: 74.0,
            perch_pad_top: 190.0,
        }
    }
}

#[derive(Debug, Clone, Default)]
pub struct PhysicsStepEvents {
    pub landed: bool,
    pub wall_hit: bool,
    pub perched: bool,
}

pub struct AvatarPhysics2D {
    pub cfg: PhysicsConfig,
    pub avatar_w: f64,
    pub avatar_h: f64,
    pub x: f64,
    pub y: f64,
    pub vx: f64,
    pub vy: f64,
    pub state: PhysicsState,
    pub pinned: bool,
    pub reduced_motion: bool,
    pub physics_enabled: bool,
    pub game_mode: bool,

    pub facing: i8,
    pub tilt_deg: f64,
    tilt_vel: f64,
    pub flail_phase: f64,
    pub scale_x: f64,
    pub scale_y: f64,
    scale_vx: f64,
    scale_vy: f64,
    pub canvas_offset_y: f64,

    state_timer: f64,
    bounce_count: u8,
    sim_clock: f64,
    drag_history: VecDeque<(f64, f64, f64)>,
    grab_accum_dx: f64,
    pub active_surface: Option<LandingSurface>,
    pub perched: bool,
    pub peeking_edge_clamp: bool,
    perch_rel_x: Option<f64>,
    ignored_hwnd: Option<isize>,
    ignored_until: f64,
    glide_target: Option<(f64, f64)>,
}

impl AvatarPhysics2D {
    pub fn new(avatar_w: f64, avatar_h: f64, x: f64, y: f64) -> Self {
        Self {
            cfg: PhysicsConfig::default(),
            avatar_w,
            avatar_h,
            x,
            y,
            vx: 0.0,
            vy: 0.0,
            state: PhysicsState::Idle,
            pinned: false,
            reduced_motion: false,
            physics_enabled: true,
            game_mode: false,
            facing: 1,
            tilt_deg: 0.0,
            tilt_vel: 0.0,
            flail_phase: 0.0,
            scale_x: 1.0,
            scale_y: 1.0,
            scale_vx: 0.0,
            scale_vy: 0.0,
            canvas_offset_y: 0.0,
            state_timer: 0.0,
            bounce_count: 0,
            sim_clock: 0.0,
            drag_history: VecDeque::with_capacity(32),
            grab_accum_dx: 0.0,
            active_surface: None,
            perched: false,
            peeking_edge_clamp: false,
            perch_rel_x: None,
            ignored_hwnd: None,
            ignored_until: 0.0,
            glide_target: None,
        }
    }

    pub fn is_animating(&self) -> bool {
        self.state != PhysicsState::Idle
            || self.tilt_deg.abs() > 0.15
            || (self.scale_x - 1.0).abs() > 0.005
            || (self.scale_y - 1.0).abs() > 0.005
    }

    pub fn foot_x(&self) -> f64 {
        self.x + self.avatar_w * 0.5
    }

    fn is_hwnd_ignored(&self, hwnd: isize) -> bool {
        if hwnd == 0 {
            return false;
        }
        self.ignored_hwnd == Some(hwnd) && self.sim_clock < self.ignored_until
    }

    pub fn y_for_surface(&self, surface: &LandingSurface, area: MonitorWorkArea) -> f64 {
        let pad_top = match surface.kind {
            SurfaceKind::WindowTop => self.cfg.edge_pad_top.max(self.cfg.perch_pad_top),
            SurfaceKind::Floor => self.cfg.edge_pad_top,
        };
        let min_y = area.top - pad_top;
        let max_y = area.bottom() - self.avatar_h + 2.0;
        let raw = match surface.kind {
            SurfaceKind::WindowTop => surface.y - (self.avatar_h - self.cfg.perch_seat_offset),
            SurfaceKind::Floor => surface.y - self.avatar_h + 2.0,
        };
        raw.clamp(min_y, max_y.max(min_y))
    }

    pub fn reposition_after_scale(&mut self, old_w: f64, old_h: f64, area: MonitorWorkArea) {
        self.x += (old_w - self.avatar_w) * 0.5;
        if self.perched {
            if let Some(surf) = self.active_surface.clone() {
                self.x = surf.clamp_avatar_x(self.x, self.avatar_w);
                self.y = self.y_for_surface(&surf, area);
                self.perch_rel_x = Some(self.x - surf.x_min);
            } else {
                self.y += old_h - self.avatar_h;
            }
        } else {
            self.y += old_h - self.avatar_h;
        }
        self.clamp_to_area(area);
    }

    pub fn home_position(&self, area: MonitorWorkArea) -> (f64, f64) {
        let hx = area.right() - self.avatar_w + self.cfg.edge_pad_x - 24.0;
        let hy = area.bottom() - self.avatar_h + 2.0;
        (hx, hy)
    }

    pub fn begin_grab(&mut self, x: f64, y: f64, now_secs: f64) {
        self.x = x;
        self.y = y;
        self.vx = 0.0;
        self.vy = 0.0;
        self.state = PhysicsState::Grabbed;
        self.pinned = false;
        self.peeking_edge_clamp = false;
        self.perched = false;
        self.active_surface = None;
        self.perch_rel_x = None;
        self.ignored_hwnd = None;
        self.ignored_until = 0.0;
        self.glide_target = None;
        self.bounce_count = 0;
        self.tilt_deg = 0.0;
        self.tilt_vel = 0.0;
        self.flail_phase = 0.0;
        self.grab_accum_dx = 0.0;
        self.scale_x = 1.0;
        self.scale_y = 1.0;
        self.scale_vx = 0.0;
        self.scale_vy = 0.0;
        self.drag_history.clear();
        self.drag_history.push_back((now_secs, x, y));
    }

    /// Record real monotonic drag coordinates, coalescing sub-8ms samples (1000 Hz gaming mice)
    /// into ~125 Hz buckets so throw velocity stays accurate and never collapses on upward flicks.
    pub fn update_grab(&mut self, x: f64, y: f64, now_secs: f64) {
        let dx = x - self.x;
        self.x = x;
        self.y = y;
        if dx.abs() > 0.5 {
            self.facing = if dx > 0.0 { 1 } else { -1 };
        }
        // Accumulate horizontal drag displacement so tilt is 100% invariant to mouse poll-rate (60Hz..1000Hz)
        self.grab_accum_dx += dx;

        if self.drag_history.len() >= 2 {
            let prev_t = self.drag_history[self.drag_history.len() - 2].0;
            if (now_secs - prev_t) < 0.008 {
                if let Some(last) = self.drag_history.back_mut() {
                    *last = (now_secs, x, y);
                }
            } else {
                self.drag_history.push_back((now_secs, x, y));
            }
        } else {
            self.drag_history.push_back((now_secs, x, y));
        }

        let cutoff = now_secs - 0.22;
        while self.drag_history.len() > 2 && self.drag_history[0].0 < cutoff {
            self.drag_history.pop_front();
        }
    }

    pub fn release_grab(
        &mut self,
        shift_pin: bool,
        now_secs: f64,
        area: MonitorWorkArea,
        shelves: &[LandingSurface],
    ) {
        self.clamp_to_area(area);
        if shift_pin || !self.physics_enabled || self.reduced_motion {
            self.pinned = shift_pin;
            self.vx = 0.0;
            self.vy = 0.0;
            self.state = PhysicsState::Idle;
            self.clamp_to_area(area);
            return;
        }

        let (vx, vy) = self.compute_release_velocity(now_secs);
        self.vx = vx;
        self.vy = vy;
        let speed = (vx * vx + vy * vy).sqrt();

        // Snap gently onto a nearby window shelf if dropped softly right above its seated Y
        if speed < self.cfg.min_throw_speed {
            let fx = self.foot_x();
            if let Some(best) = shelves
                .iter()
                .filter(|s| {
                    if s.kind != SurfaceKind::WindowTop || self.is_hwnd_ignored(s.hwnd) {
                        return false;
                    }
                    if !s.contains_foot_x(fx, -24.0) {
                        return false;
                    }
                    let sy = self.y_for_surface(s, area);
                    (self.y - sy).abs() <= 46.0
                })
                .min_by(|a, b| {
                    let da = (self.y - self.y_for_surface(a, area)).abs();
                    let db = (self.y - self.y_for_surface(b, area)).abs();
                    da.total_cmp(&db)
                })
            {
                self.x = best.clamp_avatar_x(self.x, self.avatar_w);
                self.y = self.y_for_surface(best, area);
                self.vx = 0.0;
                self.vy = 0.0;
                self.perched = true;
                self.perch_rel_x = Some(self.x - best.x_min);
                self.active_surface = Some(best.clone());
                self.state = PhysicsState::Landing;
                self.state_timer = self.cfg.landing_duration;
                self.scale_x = 1.05;
                self.scale_y = 0.95;
                return;
            }
        }

        self.state = PhysicsState::Falling;
        self.bounce_count = 0;
    }

    fn compute_release_velocity(&self, now_secs: f64) -> (f64, f64) {
        if self.drag_history.len() < 2 {
            return (0.0, 0.0);
        }
        // Find most recent sample where cursor actually moved >= 0.5px
        let mut last_move_idx = None;
        for i in (1..self.drag_history.len()).rev() {
            let (_, x1, y1) = self.drag_history[i];
            let (_, x0, y0) = self.drag_history[i - 1];
            if ((x1 - x0).powi(2) + (y1 - y0).powi(2)).sqrt() >= 0.5 {
                last_move_idx = Some(i);
                break;
            }
        }
        let Some(end_idx) = last_move_idx else {
            return (0.0, 0.0);
        };
        let (t1, x1, y1) = self.drag_history[end_idx];
        // User stopped hand before releasing -> clean vertical drop
        if (now_secs - t1) >= self.cfg.pause_zero_window {
            return (0.0, 0.0);
        }
        // Walk back ~90ms before last_move_idx (ignores earlier opposite movement)
        let mut start_idx = end_idx - 1;
        for j in (0..end_idx).rev() {
            start_idx = j;
            if (t1 - self.drag_history[j].0) >= 0.09 {
                break;
            }
        }
        let (t0, x0, y0) = self.drag_history[start_idx];
        if ((x1 - x0).powi(2) + (y1 - y0).powi(2)).sqrt() < 4.0 {
            return (0.0, 0.0);
        }
        let span = (t1 - t0).max(0.035);
        let mut vx = ((x1 - x0) / span) * self.cfg.throw_scale;
        let mut vy = ((y1 - y0) / span) * self.cfg.throw_scale;
        let speed = (vx * vx + vy * vy).sqrt();
        if speed < self.cfg.min_throw_speed {
            return (0.0, 0.0);
        }
        if speed > self.cfg.max_throw_speed {
            let k = self.cfg.max_throw_speed / speed;
            vx *= k;
            vy *= k;
        }
        (vx, vy)
    }

    pub fn glide_to(&mut self, tx: f64, ty: f64) {
        self.pinned = false;
        self.perched = false;
        self.active_surface = None;
        self.perch_rel_x = None;
        self.vx = 0.0;
        self.vy = 0.0;
        self.glide_target = Some((tx, ty));
        self.state = PhysicsState::Gliding;
    }

    pub fn teleport_land_at(
        &mut self,
        tx: f64,
        ty: f64,
        target_surface: Option<LandingSurface>,
    ) {
        self.x = tx;
        self.y = ty;
        self.vx = 0.0;
        self.vy = 0.0;
        self.glide_target = None;
        self.pinned = false;
        self.peeking_edge_clamp = false;
        self.ignored_hwnd = None;
        self.ignored_until = 0.0;
        self.state = PhysicsState::Landing;
        self.state_timer = self.cfg.landing_duration;
        self.scale_x = 1.07;
        self.scale_y = 0.93;
        if let Some(surf) = target_surface {
            self.perched = true;
            self.perch_rel_x = Some(tx - surf.x_min);
            self.active_surface = Some(surf);
        } else {
            self.perched = false;
            self.perch_rel_x = None;
            self.active_surface = None;
        }
    }

    pub fn drop_off_surface(&mut self, ignore_hwnd: isize, vx: f64, vy: f64) {
        if ignore_hwnd != 0 {
            self.ignored_hwnd = Some(ignore_hwnd);
            self.ignored_until = self.sim_clock + 0.65;
        }
        self.perched = false;
        self.active_surface = None;
        self.perch_rel_x = None;
        if self.physics_enabled && !self.pinned {
            self.vx = vx;
            self.vy = vy;
            self.bounce_count = 0;
            self.state = PhysicsState::Falling;
        }
    }

    /// 60 Hz smooth single-HWND perched window tracking (called every frame while perched).
    pub fn sync_perched_single(&mut self, updated: Option<LandingSurface>, area: MonitorWorkArea, dt: f64) {
        if !self.perched || !matches!(self.state, PhysicsState::Idle | PhysicsState::Landing) {
            return;
        }
        let Some(cur) = self.active_surface.clone() else {
            self.perched = false;
            return;
        };
        if cur.kind != SurfaceKind::WindowTop {
            return;
        }
        let Some(upd) = updated else {
            self.drop_off_surface(cur.hwnd, 0.0, -50.0);
            return;
        };
        let old_y = self.y_for_surface(&cur, area);
        let new_y = self.y_for_surface(&upd, area);
        let dx_win = upd.x_min - cur.x_min;
        let dy_win = new_y - old_y;
        let step_dt = dt.clamp(0.012, 0.1);
        let step_dist = (dx_win * dx_win + dy_win * dy_win).sqrt();
        // Instant snap (Win+Arrow) or violent downward yank faster than gravity -> drop off naturally
        if step_dist > 220.0 || (dy_win > 54.0 && (dy_win / step_dt) > 1650.0) {
            let ivx = ((dx_win / step_dt) * 0.22).clamp(-240.0, 240.0);
            self.drop_off_surface(cur.hwnd, ivx, -60.0);
            return;
        }
        let rel_x = self.perch_rel_x.unwrap_or(self.x - cur.x_min);
        let new_x = upd.clamp_avatar_x(upd.x_min + rel_x, self.avatar_w);
        self.x = new_x;
        self.y = new_y;
        self.perch_rel_x = Some(self.x - upd.x_min);
        self.active_surface = Some(upd);
        self.clamp_to_area(area);
    }

    pub fn sync_perched_window(&mut self, shelves: &[LandingSurface], area: MonitorWorkArea) {
        if !self.perched || self.state != PhysicsState::Idle {
            return;
        }
        let Some(ref cur) = self.active_surface else {
            self.perched = false;
            return;
        };
        if cur.kind != SurfaceKind::WindowTop {
            return;
        }
        let found = shelves
            .iter()
            .find(|s| s.kind == SurfaceKind::WindowTop && s.hwnd == cur.hwnd)
            .cloned();
        self.sync_perched_single(found, area, 1.0 / 60.0);
    }

    pub fn clamp_to_area(&mut self, area: MonitorWorkArea) {
        let pad_x = if self.peeking_edge_clamp {
            self.avatar_w * 0.56
        } else {
            self.cfg.edge_pad_x
        };
        let min_x = area.left - pad_x;
        let max_x = area.right() - self.avatar_w + pad_x;
        let pad_top = if self.perched {
            self.cfg.edge_pad_top.max(190.0)
        } else {
            self.cfg.edge_pad_top
        };
        let min_y = area.top - pad_top;
        let max_y = area.bottom() - self.avatar_h + 2.0;
        self.x = self.x.clamp(min_x, max_x.max(min_x));
        self.y = self.y.clamp(min_y, max_y.max(min_y));
    }

    pub fn step(
        &mut self,
        dt: f64,
        area: MonitorWorkArea,
        shelves: &[LandingSurface],
    ) -> PhysicsStepEvents {
        let dt = dt.clamp(0.001, 0.05);
        self.sim_clock += dt;
        let mut events = PhysicsStepEvents::default();

        // Spring-return tilt & squash
        if self.state != PhysicsState::Grabbed {
            let acc_t = -self.cfg.pendulum_stiffness * self.tilt_deg
                - self.cfg.pendulum_damping * self.tilt_vel;
            self.tilt_vel += acc_t * dt;
            self.tilt_deg += self.tilt_vel * dt;
            if self.tilt_deg.abs() < 0.05 && self.tilt_vel.abs() < 0.05 {
                self.tilt_deg = 0.0;
                self.tilt_vel = 0.0;
            }
        } else {
            // Smooth, weighty damped pendulum driven by real horizontal drag velocity (px/sec)
            self.flail_phase += dt;
            let vx_drag = self.grab_accum_dx / dt;
            self.grab_accum_dx = 0.0;
            let target_tilt = if vx_drag.abs() > 18.0 {
                (-vx_drag * 0.009).clamp(-12.0, 12.0)
            } else {
                0.0
            };
            let acc_t = 45.0 * (target_tilt - self.tilt_deg) - 11.5 * self.tilt_vel;
            self.tilt_vel += acc_t * dt;
            self.tilt_deg = (self.tilt_deg + self.tilt_vel * dt).clamp(-14.0, 14.0);
            if target_tilt == 0.0 && self.tilt_deg.abs() < 0.05 && self.tilt_vel.abs() < 0.05 {
                self.tilt_deg = 0.0;
                self.tilt_vel = 0.0;
            }
        }
        let acc_sx = -self.cfg.squash_stiffness * (self.scale_x - 1.0)
            - self.cfg.squash_damping * self.scale_vx;
        let acc_sy = -self.cfg.squash_stiffness * (self.scale_y - 1.0)
            - self.cfg.squash_damping * self.scale_vy;
        self.scale_vx += acc_sx * dt;
        self.scale_vy += acc_sy * dt;
        self.scale_x = (self.scale_x + self.scale_vx * dt).clamp(0.78, 1.25);
        self.scale_y = (self.scale_y + self.scale_vy * dt).clamp(0.78, 1.25);

        match self.state {
            PhysicsState::Idle | PhysicsState::Grabbed => {
                if self.state == PhysicsState::Idle {
                    self.sync_perched_window(shelves, area);
                }
            }
            PhysicsState::Landing => {
                // Smooth horizontal deceleration slide on floor landing (never stops dead on a single frame)
                if !self.perched && self.vx.abs() > 1.0 {
                    self.x += self.vx * dt;
                    self.vx *= (-14.0 * dt).exp();
                    self.clamp_to_area(area);
                } else {
                    self.vx = 0.0;
                }
                self.state_timer -= dt;
                if self.state_timer <= 0.0 {
                    self.vx = 0.0;
                    self.state = PhysicsState::Idle;
                }
            }
            PhysicsState::WallSplat => {
                self.state_timer -= dt;
                if self.state_timer <= 0.0 {
                    self.state = PhysicsState::Falling;
                }
            }
            PhysicsState::Gliding => {
                if let Some((tx, ty)) = self.glide_target {
                    let dx = tx - self.x;
                    let dy = ty - self.y;
                    let dist = (dx * dx + dy * dy).sqrt();
                    if dist < 4.0 {
                        self.x = tx;
                        self.y = ty;
                        self.glide_target = None;
                        self.state = PhysicsState::Idle;
                    } else {
                        let step_dist = (dist * 8.5 * dt).clamp(180.0 * dt, dist);
                        self.x += (dx / dist) * step_dist;
                        self.y += (dy / dist) * step_dist;
                        if dx.abs() > 1.0 {
                            self.facing = if dx > 0.0 { 1 } else { -1 };
                        }
                    }
                    self.clamp_to_area(area);
                } else {
                    self.state = PhysicsState::Idle;
                }
            }
            PhysicsState::Falling => {
                // Keep flail_phase in exact seconds so Grabbed -> Falling continues seamlessly on the same frame
                self.flail_phase += dt;
                let prev_y = self.y;
                self.vy += self.cfg.gravity * dt;
                self.vx *= self.cfg.air_drag.powf(dt * 60.0);
                self.x += self.vx * dt;
                self.y += self.vy * dt;

                if self.vx.abs() > 12.0 {
                    self.facing = if self.vx > 0.0 { 1 } else { -1 };
                }
                let target_flight_tilt =
                    (self.vx / 95.0).clamp(-self.cfg.max_tilt_deg, self.cfg.max_tilt_deg);
                self.tilt_deg += (target_flight_tilt - self.tilt_deg) * (dt * 12.0).min(1.0);

                // Side walls
                let min_x = area.left - self.cfg.edge_pad_x;
                let max_x = area.right() - self.avatar_w + self.cfg.edge_pad_x;
                if self.x < min_x {
                    self.x = min_x;
                    if self.vx.abs() >= self.cfg.wall_splat_speed {
                        self.state = PhysicsState::WallSplat;
                        self.state_timer = self.cfg.wall_splat_duration;
                        self.scale_x = 0.84;
                        self.scale_y = 1.14;
                    }
                    self.vx = self.vx.abs() * self.cfg.wall_restitution;
                    events.wall_hit = true;
                } else if self.x > max_x {
                    self.x = max_x;
                    if self.vx.abs() >= self.cfg.wall_splat_speed {
                        self.state = PhysicsState::WallSplat;
                        self.state_timer = self.cfg.wall_splat_duration;
                        self.scale_x = 0.84;
                        self.scale_y = 1.14;
                    }
                    self.vx = -self.vx.abs() * self.cfg.wall_restitution;
                    events.wall_hit = true;
                }

                // Ceiling
                let min_y = area.top - self.cfg.edge_pad_top;
                if self.y < min_y {
                    self.y = min_y;
                    if self.vy < 0.0 {
                        self.vy = -self.vy * 0.25;
                    }
                }

                // Downward landing check on window shelves using exact seated Y (zero snap-teleport!)
                let fx = self.foot_x();
                if self.vy > 0.0 {
                    if let Some(shelf) = shelves
                        .iter()
                        .filter(|s| {
                            if s.kind != SurfaceKind::WindowTop || self.is_hwnd_ignored(s.hwnd) {
                                return false;
                            }
                            if !s.contains_foot_x(fx, -24.0) {
                                return false;
                            }
                            let sy = self.y_for_surface(s, area);
                            prev_y <= sy + self.cfg.shelf_snap_margin && self.y >= sy - 1.0
                        })
                        .min_by(|a, b| {
                            let sa = self.y_for_surface(a, area);
                            let sb = self.y_for_surface(b, area);
                            sa.total_cmp(&sb)
                        })
                    {
                        let impact_k = (self.vy.abs() / 900.0).clamp(0.25, 1.0);
                        self.x = shelf.clamp_avatar_x(self.x, self.avatar_w);
                        self.y = self.y_for_surface(shelf, area);
                        self.vx = 0.0;
                        self.vy = 0.0;
                        self.perched = true;
                        self.perch_rel_x = Some(self.x - shelf.x_min);
                        self.active_surface = Some(shelf.clone());
                        self.state = PhysicsState::Landing;
                        self.state_timer = self.cfg.landing_duration;
                        self.scale_x = 1.0 + 0.07 * impact_k;
                        self.scale_y = 1.0 - 0.07 * impact_k;
                        events.landed = true;
                        events.perched = true;
                        return events;
                    }
                }

                // Floor collision
                let floor_y = area.bottom() - self.avatar_h + 2.0;
                if self.y >= floor_y {
                    self.y = floor_y;
                    let impact_vy = self.vy.abs();
                    let impact_k = (impact_vy / 900.0).clamp(0.22, 1.0);
                    if impact_vy >= self.cfg.min_bounce_vy && self.bounce_count < 1 {
                        self.vy = -impact_vy * self.cfg.restitution;
                        self.vx *= 0.55;
                        self.bounce_count += 1;
                        self.scale_x = 1.0 + 0.09 * impact_k;
                        self.scale_y = 1.0 - 0.09 * impact_k;
                    } else {
                        // Preserve a gentle fraction of horizontal momentum for a soft landing slide
                        self.vx = (self.vx * 0.32).clamp(-220.0, 220.0);
                        self.vy = 0.0;
                        self.perched = false;
                        self.active_surface = Some(LandingSurface {
                            kind: SurfaceKind::Floor,
                            hwnd: 0,
                            x_min: area.left,
                            x_max: area.right(),
                            y: area.bottom(),
                            priority: 0,
                        });
                        self.state = PhysicsState::Landing;
                        self.state_timer = self.cfg.landing_duration;
                        self.scale_x = 1.0 + 0.08 * impact_k;
                        self.scale_y = 1.0 - 0.08 * impact_k;
                        events.landed = true;
                    }
                }
            }
        }

        events
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn lands_on_window_shelf_and_tracks_window_move_and_close() {
        let area = MonitorWorkArea::from_size(1920, 1080);
        let shelf = LandingSurface {
            kind: SurfaceKind::WindowTop,
            hwnd: 42,
            x_min: 400.0,
            x_max: 1100.0,
            y: 450.0,
            priority: 10,
        };
        let mut p = AvatarPhysics2D::new(300.0, 420.0, 600.0, 20.0);
        p.state = PhysicsState::Falling;

        let mut perched = false;
        for _ in 0..120 {
            let ev = p.step(1.0 / 60.0, area, std::slice::from_ref(&shelf));
            if ev.perched {
                perched = true;
                break;
            }
        }
        assert!(perched && p.perched);
        // Let landing settle to Idle
        for _ in 0..20 {
            p.step(1.0 / 60.0, area, std::slice::from_ref(&shelf));
        }
        assert_eq!(p.state, PhysicsState::Idle);
        let old_x = p.x;
        let old_y = p.y;

        // Window moves right by 100 and down by 50 -> avatar shifts smoothly with it
        let moved = LandingSurface {
            x_min: 500.0,
            x_max: 1200.0,
            y: 500.0,
            ..shelf.clone()
        };
        p.step(1.0 / 60.0, area, std::slice::from_ref(&moved));
        assert!((p.x - (old_x + 100.0)).abs() < 1.0);
        assert!((p.y - (old_y + 50.0)).abs() < 1.0);

        // Window closes -> avatar drops naturally
        p.step(1.0 / 60.0, area, &[]);
        assert!(!p.perched);
        assert_eq!(p.state, PhysicsState::Falling);
    }

    #[test]
    fn high_frequency_1000hz_upward_throw_computes_accurate_velocity() {
        let area = MonitorWorkArea::from_size(1920, 1080);
        let mut p = AvatarPhysics2D::new(300.0, 420.0, 800.0, 600.0);
        p.begin_grab(800.0, 600.0, 10.0);
        // Simulate 120ms upward flick at 1000 Hz moving at -1000 px/s in Y and +400 px/s in X
        for ms in 1..=120 {
            let t = 10.0 + (ms as f64) * 0.001;
            let x = 800.0 + (ms as f64) * 0.4;
            let y = 600.0 - (ms as f64) * 1.0;
            p.update_grab(x, y, t);
        }
        p.release_grab(false, 10.122, area, &[]);
        assert_eq!(p.state, PhysicsState::Falling);
        // Expected vy ~= -1000 * 0.85 = -850 px/s (strong clean upward arc, NOT dragged down!)
        assert!(p.vy < -650.0, "expected strong upward throw vy, got {}", p.vy);
        assert!(p.vx > 250.0, "expected positive horizontal throw vx, got {}", p.vx);
    }

    #[test]
    fn peek_glide_reaches_both_edges_and_settles_to_idle() {
        let area = MonitorWorkArea::from_size(1920, 1080);

        for target_x in [area.right() - 300.0 * 0.55, area.left - 300.0 * 0.45] {
            let target_y = 640.0;
            let mut p = AvatarPhysics2D::new(300.0, 420.0, 900.0, target_y);
            p.glide_to(target_x, target_y);
            p.peeking_edge_clamp = true;
            p.pinned = true;

            for _ in 0..180 {
                p.step(1.0 / 60.0, area, &[]);
            }
            assert_eq!(p.state, PhysicsState::Idle);
            assert!((p.x - target_x).abs() < 1.0, "peek failed to reach x={target_x}, got {}", p.x);
            assert!(!p.is_animating());
        }
    }

    #[test]
    fn grab_tilt_is_poll_rate_independent() {
        let area = MonitorWorkArea::from_size(1920, 1080);

        // 60 Hz mouse: 1 move of +15 px per 16.67ms frame (~900 px/s)
        let mut p60 = AvatarPhysics2D::new(300.0, 420.0, 500.0, 500.0);
        p60.begin_grab(500.0, 500.0, 0.0);
        let mut x60 = 500.0;
        for f in 1..=20 {
            x60 += 15.0;
            p60.update_grab(x60, 500.0, (f as f64) / 60.0);
            p60.step(1.0 / 60.0, area, &[]);
        }

        // 1000 Hz mouse: 16 tiny moves summing to the exact same +15 px per frame (~900 px/s)
        let mut p1000 = AvatarPhysics2D::new(300.0, 420.0, 500.0, 500.0);
        p1000.begin_grab(500.0, 500.0, 0.0);
        let mut x1000 = 500.0;
        for f in 1..=20 {
            for s in 1..=16 {
                x1000 += 15.0 / 16.0;
                p1000.update_grab(x1000, 500.0, ((f - 1) as f64) / 60.0 + (s as f64) * 0.001);
            }
            p1000.step(1.0 / 60.0, area, &[]);
        }

        assert!(
            p60.tilt_deg < -5.0 && p60.tilt_deg >= -12.5,
            "expected smooth pendulum lean in [-12.5°, -5°), got {}",
            p60.tilt_deg
        );
        assert!(
            (p60.tilt_deg - p1000.tilt_deg).abs() < 0.05,
            "tilt must be poll-rate independent: 60Hz={} vs 1000Hz={}",
            p60.tilt_deg,
            p1000.tilt_deg
        );
    }
}
