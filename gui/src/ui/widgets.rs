use egui::{Align2, Color32, FontId, Pos2, Rect, Rounding, Sense, Stroke, Ui, Vec2};

use crate::models::{NavPage, TosuOverlayConfig};
use crate::ui::theme::{self, GlassPalette};

/// Paints the full-viewport atmospheric glassmorphism background with soft layered radial glow orbs.
pub fn paint_ambient_glass_backdrop(ctx: &egui::Context, pal: &GlassPalette, ambient_glow: bool) {
    let rect = ctx.screen_rect();
    let p = ctx.layer_painter(egui::LayerId::background());
    p.rect_filled(rect, Rounding::ZERO, pal.bg_base);

    if !ambient_glow {
        return;
    }

    let w = rect.width();
    let h = rect.height();
    // Soft multi-ring radial halo illusion (zero texture allocation, pure GPU triangles)
    let draw_orb = |center: Pos2, radius: f32, col: Color32| {
        for i in (1..=5).rev() {
            let frac = i as f32 / 5.0;
            let alpha = ((col.a() as f32) * (1.15 - frac) * 0.55).clamp(2.0, 70.0) as u8;
            let c = Color32::from_rgba_unmultiplied(col.r(), col.g(), col.b(), alpha);
            p.circle_filled(center, radius * frac, c);
        }
    };

    draw_orb(Pos2::new(rect.left() + w * 0.14, rect.top() + h * 0.16), w.max(h) * 0.34, pal.bg_orb_a);
    draw_orb(Pos2::new(rect.left() + w * 0.84, rect.top() + h * 0.24), w.max(h) * 0.32, pal.bg_orb_b);
    draw_orb(Pos2::new(rect.left() + w * 0.52, rect.top() + h * 0.88), w.max(h) * 0.36, pal.bg_orb_c);
}

/// Frosted glass card container with translucent fill, subtle outer glow rim, top specular edge, and accent bar.
pub fn glass_card(
    ui: &mut Ui,
    pal: &GlassPalette,
    title: &str,
    accent: Color32,
    add_contents: impl FnOnce(&mut Ui),
) {
    let target_width = ui.available_width();
    let r = Rounding::same(pal.corner_radius);
    let resp = egui::Frame::none()
        .fill(pal.glass_card)
        .stroke(Stroke::new(1.0_f32, pal.border_glass))
        .rounding(r)
        .inner_margin(egui::Margin::symmetric(14.0, 11.0))
        .show(ui, |ui| {
            let inner_w = (target_width - 28.0).max(160.0);
            ui.set_min_width(inner_w);
            ui.set_max_width(inner_w);
            if !title.is_empty() {
                ui.horizontal(|ui| {
                    let (bar, _) = ui.allocate_exact_size(Vec2::new(4.0, 16.0), Sense::hover());
                    ui.painter().rect_filled(bar, Rounding::same(2.0), accent);
                    ui.add(
                        egui::Label::new(
                            egui::RichText::new(title)
                                .strong()
                                .size(14.0)
                                .color(pal.text_primary),
                        )
                        .truncate(),
                    );
                });
                ui.add_space(6.0);
            }
            add_contents(ui);
        });

    // Subtle frosted glass top specular rim highlight
    let card_rect = resp.response.rect;
    let inset = pal.corner_radius.min(card_rect.width() * 0.25);
    ui.painter().line_segment(
        [
            Pos2::new(card_rect.left() + inset, card_rect.top() + 1.0),
            Pos2::new(card_rect.right() - inset, card_rect.top() + 1.0),
        ],
        Stroke::new(1.0_f32, pal.specular_top),
    );
}

/// Pure GPU vector icon for each navigation page (zero font/tofu dependency).
fn draw_nav_icon(p: &egui::Painter, page: NavPage, center: Pos2, color: Color32) {
    let s = 7.0_f32;
    let stroke = Stroke::new(1.5_f32, color);
    match page {
        NavPage::Library => {
            // Music note / library stack
            p.circle_filled(Pos2::new(center.x - 3.0, center.y + 4.0), 2.5, color);
            p.circle_filled(Pos2::new(center.x + 3.5, center.y + 2.5), 2.5, color);
            p.line_segment([Pos2::new(center.x - 1.0, center.y + 3.5), Pos2::new(center.x - 1.0, center.y - 5.0)], stroke);
            p.line_segment([Pos2::new(center.x + 5.5, center.y + 2.0), Pos2::new(center.x + 5.5, center.y - 6.0)], stroke);
            p.line_segment([Pos2::new(center.x - 1.0, center.y - 5.0), Pos2::new(center.x + 5.5, center.y - 6.0)], Stroke::new(2.0_f32, color));
        }
        NavPage::Studio => {
            // Play triangle inside rounded frame
            let r = Rect::from_center_size(center, Vec2::new(15.0, 12.0));
            p.rect_stroke(r, Rounding::same(2.5), stroke);
            p.add(egui::Shape::convex_polygon(
                vec![
                    Pos2::new(center.x - 2.2, center.y - 3.2),
                    Pos2::new(center.x + 3.8, center.y),
                    Pos2::new(center.x - 2.2, center.y + 3.2),
                ],
                color,
                Stroke::NONE,
            ));
        }
        NavPage::Compare => {
            // Split-screen comparison frame
            let r = Rect::from_center_size(center, Vec2::new(15.0, 12.0));
            p.rect_stroke(r, Rounding::same(2.5), stroke);
            p.line_segment([Pos2::new(center.x, r.top() + 1.0), Pos2::new(center.x, r.bottom() - 1.0)], stroke);
            p.rect_filled(
                Rect::from_min_max(Pos2::new(r.left() + 2.0, r.top() + 2.0), Pos2::new(center.x - 1.5, r.bottom() - 2.0)),
                Rounding::same(1.0),
                Color32::from_rgba_unmultiplied(color.r(), color.g(), color.b(), 110),
            );
        }
        NavPage::Plugins => {
            // 4-point sparkle / HUD overlay icon
            let pts = vec![
                Pos2::new(center.x, center.y - s),
                Pos2::new(center.x + 2.2, center.y - 2.2),
                Pos2::new(center.x + s, center.y),
                Pos2::new(center.x + 2.2, center.y + 2.2),
                Pos2::new(center.x, center.y + s),
                Pos2::new(center.x - 2.2, center.y + 2.2),
                Pos2::new(center.x - s, center.y),
                Pos2::new(center.x - 2.2, center.y - 2.2),
            ];
            p.add(egui::Shape::closed_line(pts, stroke));
            p.circle_filled(center, 2.0, color);
        }
        NavPage::Queue => {
            // Stacked queue layers
            for dy in [-4.0_f32, 0.0, 4.0] {
                p.line_segment(
                    [Pos2::new(center.x - 6.0, center.y + dy), Pos2::new(center.x + 6.0, center.y + dy)],
                    Stroke::new(1.8_f32, color),
                );
            }
        }
        NavPage::Settings => {
            // Sliders / settings gear
            p.circle_stroke(center, 5.2, stroke);
            p.circle_filled(center, 2.2, color);
            for i in 0..6 {
                let a = (i as f32) * std::f32::consts::TAU / 6.0;
                let p1 = Pos2::new(center.x + a.cos() * 5.2, center.y + a.sin() * 5.2);
                let p2 = Pos2::new(center.x + a.cos() * 7.6, center.y + a.sin() * 7.6);
                p.line_segment([p1, p2], Stroke::new(1.8_f32, color));
            }
        }
    }
}

/// Sleek glass navigation item for expanded sidebar or compact icon rail.
pub fn nav_rail_item(
    ui: &mut Ui,
    pal: &GlassPalette,
    page: NavPage,
    label: &str,
    selected: bool,
    compact: bool,
    badge: Option<String>,
) -> egui::Response {
    let height = if compact { 42.0 } else { 38.0 };
    let desired = Vec2::new(ui.available_width(), height);
    let (rect, resp) = ui.allocate_exact_size(desired, Sense::click());
    let p = ui.painter();

    let fill = if selected {
        Color32::from_rgba_unmultiplied(pal.accent.r(), pal.accent.g(), pal.accent.b(), if pal.is_light { 42 } else { 56 })
    } else if resp.hovered() {
        pal.glass_card_hover
    } else {
        Color32::TRANSPARENT
    };

    let stroke = if selected {
        Stroke::new(1.2_f32, Color32::from_rgba_unmultiplied(pal.accent.r(), pal.accent.g(), pal.accent.b(), 175))
    } else if resp.hovered() {
        Stroke::new(1.0_f32, pal.border_glass)
    } else {
        Stroke::NONE
    };

    p.rect_filled(rect, Rounding::same(10.0), fill);
    if stroke != Stroke::NONE {
        p.rect_stroke(rect, Rounding::same(10.0), stroke);
    }

    if selected {
        let ind = Rect::from_min_size(
            Pos2::new(rect.left() + 3.0, rect.top() + 8.0),
            Vec2::new(3.5, rect.height() - 16.0),
        );
        p.rect_filled(ind, Rounding::same(2.0), pal.accent);
    }

    let fg = if selected { pal.text_primary } else { pal.text_muted };
    let icon_color = if selected {
        theme::legible_color(pal.accent, pal.is_light)
    } else {
        fg
    };

    if compact {
        draw_nav_icon(p, page, rect.center(), icon_color);
        if let Some(b) = badge {
            let bpos = Pos2::new(rect.right() - 10.0, rect.top() + 10.0);
            p.circle_filled(bpos, 7.5, pal.accent);
            p.text(bpos, Align2::CENTER_CENTER, b, FontId::proportional(9.0), Color32::WHITE);
        }
        resp.on_hover_text(label)
    } else {
        draw_nav_icon(p, page, Pos2::new(rect.left() + 23.0, rect.center().y), icon_color);
        p.text(
            Pos2::new(rect.left() + 42.0, rect.center().y),
            Align2::LEFT_CENTER,
            label,
            FontId::proportional(13.5),
            if selected { pal.text_primary } else { fg },
        );
        if let Some(b) = badge {
            let pill = Rect::from_center_size(
                Pos2::new(rect.right() - 22.0, rect.center().y),
                Vec2::new(26.0, 18.0),
            );
            p.rect_filled(pill, Rounding::same(9.0), pal.accent);
            p.text(pill.center(), Align2::CENTER_CENTER, b, FontId::proportional(10.5), Color32::WHITE);
        }
        resp
    }
}

pub fn badge_pill(ui: &mut Ui, text: &str, color: Color32, text_color: Color32) {
    let is_light = !ui.visuals().dark_mode;
    let fg = theme::legible_color(text_color, is_light);
    let bg = if is_light {
        Color32::from_rgba_unmultiplied(color.r(), color.g(), color.b(), color.a().max(48))
    } else {
        color
    };
    let stroke = if is_light {
        Stroke::new(
            0.75_f32,
            Color32::from_rgba_unmultiplied(fg.r(), fg.g(), fg.b(), 72),
        )
    } else {
        Stroke::NONE
    };
    egui::Frame::none()
        .fill(bg)
        .stroke(stroke)
        .rounding(Rounding::same(6.0))
        .inner_margin(egui::Margin::symmetric(6.0, 2.0))
        .show(ui, |ui| {
            ui.add(
                egui::Label::new(egui::RichText::new(text).size(11.0).strong().color(fg))
                    .wrap_mode(egui::TextWrapMode::Extend),
            );
        });
}

pub fn source_badge(ui: &mut Ui, pal: &GlassPalette, source: &str) {
    let is_stable = source.eq_ignore_ascii_case("stable");
    let bg = if is_stable {
        Color32::from_rgba_unmultiplied(76, 196, 255, if pal.is_light { 58 } else { 55 })
    } else {
        Color32::from_rgba_unmultiplied(255, 102, 171, if pal.is_light { 52 } else { 55 })
    };
    let fg = if is_stable {
        if pal.is_light {
            Color32::from_rgb(12, 108, 182)
        } else {
            theme::ACCENT_CYAN
        }
    } else if pal.is_light {
        Color32::from_rgb(190, 32, 108)
    } else {
        theme::ACCENT_PINK
    };
    badge_pill(ui, if is_stable { "STABLE" } else { "LAZER" }, bg, fg);
}

pub fn grade_badge(ui: &mut Ui, pal: &GlassPalette, grade: &str) {
    let g = if grade.is_empty() { "-" } else { grade };
    let fg = theme::grade_color(g, pal.is_light);
    let tint = theme::grade_color(g, false);
    let bg = if pal.is_light {
        Color32::from_rgba_unmultiplied(tint.r(), tint.g(), tint.b(), 64)
    } else {
        Color32::from_rgba_unmultiplied(fg.r(), fg.g(), fg.b(), 36)
    };
    badge_pill(ui, g, bg, fg);
}

pub fn star_badge(ui: &mut Ui, pal: &GlassPalette, sr: f64) {
    let fg = theme::star_rating_color(sr, pal.is_light);
    let tint = theme::star_rating_color(sr, false);
    let bg = if pal.is_light {
        Color32::from_rgba_unmultiplied(tint.r(), tint.g(), tint.b(), 64)
    } else {
        Color32::from_rgba_unmultiplied(fg.r(), fg.g(), fg.b(), 34)
    };
    badge_pill(ui, &format!("★ {sr:.2}"), bg, fg);
}

/// Pure vector-drawn icon for all 4 osu! game modes (0=osu!, 1=taiko, 2=catch, 3=mania).
pub fn draw_mode_icon(ui: &mut Ui, mode: i32, size: f32, active: bool) {
    let (rect, _) = ui.allocate_exact_size(Vec2::splat(size), Sense::hover());
    let p = ui.painter();
    let center = rect.center();
    let r = size * 0.44;
    let color = match mode {
        0 => theme::ACCENT_PINK,
        1 => theme::ACCENT_RED,
        2 => theme::ACCENT_GREEN,
        3 => theme::ACCENT_CYAN,
        _ => theme::ACCENT_VIOLET,
    };
    let is_light = !ui.visuals().dark_mode;
    let fg = if active {
        theme::legible_color(color, is_light)
    } else if is_light {
        Color32::from_rgb(104, 114, 138)
    } else {
        Color32::from_rgb(138, 148, 174)
    };

    p.circle_stroke(center, r, Stroke::new(1.8_f32, fg));

    match mode {
        0 => {
            p.circle_filled(center, r * 0.36, fg);
        }
        1 => {
            p.circle_stroke(center, r * 0.56, Stroke::new(1.5_f32, fg));
            p.line_segment(
                [Pos2::new(center.x, center.y - r * 0.56), Pos2::new(center.x, center.y + r * 0.56)],
                Stroke::new(1.5_f32, fg),
            );
        }
        2 => {
            let f_r = r * 0.17;
            p.circle_filled(Pos2::new(center.x - r * 0.34, center.y - r * 0.18), f_r, fg);
            p.circle_filled(Pos2::new(center.x + r * 0.06, center.y - r * 0.38), f_r, fg);
            p.circle_filled(Pos2::new(center.x + r * 0.34, center.y + r * 0.04), f_r, fg);
            p.line_segment(
                [Pos2::new(center.x - r * 0.45, center.y + r * 0.45), Pos2::new(center.x + r * 0.45, center.y + r * 0.45)],
                Stroke::new(2.0_f32, fg),
            );
        }
        3 => {
            let bar_w = r * 0.20;
            let heights = [0.65_f32, 0.95, 0.55, 0.80];
            let start_x = center.x - r * 0.54;
            for (i, h) in heights.iter().enumerate() {
                let x = start_x + i as f32 * (r * 0.36);
                let half_h = r * 0.48 * h;
                let bar = Rect::from_center_size(Pos2::new(x, center.y), Vec2::new(bar_w, half_h * 2.0));
                p.rect_filled(bar, Rounding::same(2.0), fg);
            }
        }
        _ => {
            p.circle_filled(center, r * 0.3, fg);
        }
    }
}

/// Vector preview widget showing live background dim + mania/playfield silhouette.
pub fn draw_dim_preview(
    ui: &mut Ui,
    pal: &GlassPalette,
    dim_level: f64,
    show_video_sb: bool,
    is_mania: bool,
    scroll_speed: f64,
) {
    let desired = Vec2::new(ui.available_width().min(360.0), 60.0);
    let (rect, _) = ui.allocate_exact_size(desired, Sense::hover());
    let stroke_rect = rect.shrink(0.5);
    let inner_clip = rect.intersect(ui.clip_rect());
    let p = ui.painter().with_clip_rect(inner_clip);
    let outer_p = ui.painter().with_clip_rect(rect.expand(1.5).intersect(ui.clip_rect()));

    p.rect_filled(stroke_rect, Rounding::same(8.0), Color32::from_rgb(65, 92, 168));
    p.circle_filled(
        Pos2::new(rect.left() + rect.width() * 0.25, rect.top() + rect.height() * 0.38),
        22.0,
        Color32::from_rgba_unmultiplied(255, 130, 195, 160),
    );
    p.circle_filled(
        Pos2::new(rect.left() + rect.width() * 0.78, rect.top() + rect.height() * 0.62),
        26.0,
        Color32::from_rgba_unmultiplied(92, 224, 255, 150),
    );

    if show_video_sb {
        p.text(
            Pos2::new(rect.left() + 8.0, rect.top() + 6.0),
            Align2::LEFT_TOP,
            "BG / VIDEO / SB",
            FontId::proportional(9.5),
            Color32::from_rgba_unmultiplied(255, 255, 255, 190),
        );
    }

    let dim_alpha = (dim_level.clamp(0.0, 1.0) * 255.0).round() as u8;
    p.rect_filled(stroke_rect, Rounding::same(8.0), Color32::from_rgba_unmultiplied(0, 0, 0, dim_alpha));

    if is_mania {
        let stage = Rect::from_center_size(rect.center(), Vec2::new(rect.width() * 0.32, rect.height() - 6.0));
        p.rect_filled(stage, Rounding::same(2.0), Color32::from_rgba_unmultiplied(8, 10, 16, 220));
        let lane_w = stage.width() / 4.0;
        let note_h = (6.0 - (scroll_speed as f32 / 40.0) * 2.0).clamp(3.0, 6.0);
        let ys = [0.22_f32, 0.50, 0.35, 0.68];
        for (i, y_rel) in ys.iter().enumerate() {
            let nx = stage.left() + lane_w * i as f32 + 2.0;
            let ny = stage.top() + stage.height() * y_rel;
            let nrect = Rect::from_min_size(Pos2::new(nx, ny), Vec2::new(lane_w - 4.0, note_h));
            let nc = if i == 1 || i == 2 { theme::ACCENT_CYAN } else { Color32::WHITE };
            p.rect_filled(nrect, Rounding::same(1.5), nc);
        }
        let rec_y = stage.bottom() - 10.0;
        p.line_segment(
            [Pos2::new(stage.left(), rec_y), Pos2::new(stage.right(), rec_y)],
            Stroke::new(1.5_f32, theme::ACCENT_PINK),
        );
    } else {
        let c1 = Pos2::new(rect.center().x - 24.0, rect.center().y - 8.0);
        let c2 = Pos2::new(rect.center().x + 24.0, rect.center().y + 10.0);
        p.circle_stroke(c1, 14.0, Stroke::new(2.0_f32, theme::ACCENT_PINK));
        p.circle_stroke(c1, 20.0, Stroke::new(1.0_f32, Color32::from_rgba_unmultiplied(255, 102, 171, 160)));
        p.circle_stroke(c2, 14.0, Stroke::new(2.0_f32, theme::ACCENT_CYAN));
    }

    outer_p.rect_stroke(stroke_rect, Rounding::same(8.0), Stroke::new(1.0_f32, pal.border_glass));
    p.text(
        Pos2::new(rect.right() - 8.0, rect.bottom() - 6.0),
        Align2::RIGHT_BOTTOM,
        format!("暗度 {:.0}%", dim_level * 100.0),
        FontId::proportional(10.5),
        Color32::WHITE,
    );
}

/// Reusable arbitrary aspect-ratio & resolution controls shared by Studio and Settings pages.
#[allow(clippy::too_many_arguments)]
pub fn render_aspect_ratio_resolution_controls(
    ui: &mut Ui,
    pal: &GlassPalette,
    id_prefix: &str,
    width: &mut u32,
    height: &mut u32,
    preset: &mut String,
    lock_ratio: &mut bool,
    custom_rw: &mut u32,
    custom_rh: &mut u32,
) {
    use crate::models::{
        compute_dimensions_for_tier, make_even_clamped, preset_ratio, simplified_ratio_label,
        ASPECT_PRESETS, MAX_VIDEO_DIM, MIN_VIDEO_DIM,
    };

    ui.horizontal_wrapped(|ui| {
        ui.label("画面比例:");
        egui::Frame::none()
            .fill(pal.glass_input)
            .stroke(Stroke::new(1.0_f32, pal.border_glass))
            .rounding(Rounding::same(9.0))
            .inner_margin(egui::Margin::symmetric(3.0, 2.5))
            .show(ui, |ui| {
                ui.horizontal_wrapped(|ui| {
                    ui.spacing_mut().item_spacing.x = 3.0;
                    for (id, label, rw, rh) in ASPECT_PRESETS {
                        let active = preset.as_str() == id;
                        if framed_pill_button(ui, pal, label, active).clicked() && !active {
                            *preset = id.to_string();
                            *custom_rw = rw;
                            *custom_rh = rh;
                            let short_edge = (*width).min(*height).clamp(MIN_VIDEO_DIM, MAX_VIDEO_DIM);
                            let (nw, nh) = compute_dimensions_for_tier(rw, rh, short_edge);
                            *width = nw;
                            *height = nh;
                        }
                    }
                    let custom_active = preset.as_str() == "custom";
                    if framed_pill_button(ui, pal, "自定义", custom_active).clicked() && !custom_active {
                        *preset = "custom".to_string();
                    }
                });
            });
    });

    ui.horizontal_wrapped(|ui| {
        ui.label("清晰度档位:");
        let active_ratio = if preset.as_str() == "custom" {
            ((*custom_rw).max(1), (*custom_rh).max(1))
        } else {
            preset_ratio(preset).unwrap_or((*width, *height))
        };
        let short_cur = (*width).min(*height);
        egui::Frame::none()
            .fill(pal.glass_input)
            .stroke(Stroke::new(1.0_f32, pal.border_glass))
            .rounding(Rounding::same(9.0))
            .inner_margin(egui::Margin::symmetric(3.0, 2.5))
            .show(ui, |ui| {
                ui.horizontal_wrapped(|ui| {
                    ui.spacing_mut().item_spacing.x = 3.0;
                    for (lbl, short_edge) in [
                        ("480p", 480_u32),
                        ("720p", 720),
                        ("1080p", 1080),
                        ("1440p", 1440),
                        ("4K", 2160),
                    ] {
                        let active = short_cur == short_edge;
                        if framed_pill_button(ui, pal, lbl, active).clicked() && !active {
                            let (nw, nh) = compute_dimensions_for_tier(active_ratio.0, active_ratio.1, short_edge);
                            *width = nw;
                            *height = nh;
                        }
                    }
                });
            });

        if ui.small_button("交换宽/高").clicked() {
            std::mem::swap(width, height);
            std::mem::swap(custom_rw, custom_rh);
            *preset = match preset.as_str() {
                "16:9" => "9:16".to_string(),
                "9:16" => "16:9".to_string(),
                _ => "custom".to_string(),
            };
        }
    });

    ui.horizontal_wrapped(|ui| {
        ui.label("宽:");
        let mut w_val = *width;
        if ui
            .add(
                egui::DragValue::new(&mut w_val)
                    .range(MIN_VIDEO_DIM..=MAX_VIDEO_DIM)
                    .speed(2.0),
            )
            .changed()
        {
            let even_w = make_even_clamped(w_val);
            if *lock_ratio && *width > 0 {
                let ratio = (*custom_rh).max(1) as f64 / (*custom_rw).max(1) as f64;
                *height = make_even_clamped((even_w as f64 * ratio).round() as u32);
            } else {
                *preset = "custom".to_string();
                *custom_rw = even_w;
                *custom_rh = *height;
            }
            *width = even_w;
        }

        ui.label("高:");
        let mut h_val = *height;
        if ui
            .add(
                egui::DragValue::new(&mut h_val)
                    .range(MIN_VIDEO_DIM..=MAX_VIDEO_DIM)
                    .speed(2.0),
            )
            .changed()
        {
            let even_h = make_even_clamped(h_val);
            if *lock_ratio && *height > 0 {
                let ratio = (*custom_rw).max(1) as f64 / (*custom_rh).max(1) as f64;
                *width = make_even_clamped((even_h as f64 * ratio).round() as u32);
            } else {
                *preset = "custom".to_string();
                *custom_rw = *width;
                *custom_rh = even_h;
            }
            *height = even_h;
        }

        ui.checkbox(lock_ratio, "锁定比例");
        let ratio_str = simplified_ratio_label(*width, *height);
        badge_pill(
            ui,
            &format!("{width}x{height} ({ratio_str})"),
            Color32::from_rgba_unmultiplied(pal.accent_secondary.r(), pal.accent_secondary.g(), pal.accent_secondary.b(), 36),
            pal.accent_secondary,
        );
        let _ = id_prefix;
    });
}

/// Draws a texture cleanly clipped to rounded corners using egui 0.29's native textured RectShape
/// so cover art never pokes square corners outside rounded card frames.
pub fn paint_rounded_image(
    painter: &egui::Painter,
    tex_id: egui::TextureId,
    rect: Rect,
    uv: Rect,
    rounding: Rounding,
    tint: Color32,
) {
    let mut shape = egui::epaint::RectShape::filled(rect, rounding, tint);
    shape.fill_texture_id = tex_id;
    shape.uv = uv;
    painter.add(egui::Shape::Rect(shape));
}

fn framed_pill_button(ui: &mut Ui, pal: &GlassPalette, label: &str, selected: bool) -> egui::Response {
    let fill = if selected {
        pal.accent
    } else if pal.is_light {
        Color32::from_rgba_unmultiplied(255, 255, 255, 185)
    } else {
        Color32::from_rgba_unmultiplied(255, 255, 255, 14)
    };
    let stroke = if selected {
        Stroke::new(1.0_f32, pal.accent)
    } else {
        Stroke::new(0.8_f32, pal.border_glass)
    };
    let text_col = if selected {
        Color32::WHITE
    } else {
        pal.text_primary
    };
    let btn = egui::Button::new(
        egui::RichText::new(label)
            .size(12.0)
            .strong()
            .color(text_col),
    )
    .fill(fill)
    .stroke(stroke)
    .rounding(Rounding::same(6.5))
    .min_size(Vec2::new(0.0, 22.0));
    ui.add(btn)
}

/// Framed segmented pill selector with unmistakable clickable borders on both active and inactive options.
/// Returns `true` if the active value changed.
pub fn segmented_pill_group(
    ui: &mut Ui,
    pal: &GlassPalette,
    current: &mut String,
    options: &[(&str, &str)],
) -> bool {
    let mut changed = false;
    egui::Frame::none()
        .fill(pal.glass_input)
        .stroke(Stroke::new(1.0_f32, pal.border_glass))
        .rounding(Rounding::same(9.0))
        .inner_margin(egui::Margin::symmetric(3.0, 2.5))
        .show(ui, |ui| {
            ui.horizontal_wrapped(|ui| {
                ui.spacing_mut().item_spacing.x = 3.0;
                for &(key, label) in options {
                    let selected = current.as_str() == key;
                    if framed_pill_button(ui, pal, label, selected).clicked() && !selected {
                        *current = key.to_string();
                        changed = true;
                    }
                }
            });
        });
    changed
}

/// Interactive drag-and-drop aspect-adaptive Tosu overlay layout canvas.
#[allow(clippy::too_many_arguments)]
pub fn draw_tosu_layout_preview(
    ui: &mut Ui,
    pal: &GlassPalette,
    cfg: &mut TosuOverlayConfig,
    video_width: u32,
    video_height: u32,
    selected_widget: &mut Option<usize>,
) {
    let vw = video_width.max(360) as f32;
    let vh = video_height.max(360) as f32;
    let aspect = vw / vh;

    let max_w = ui.available_width().clamp(260.0, 560.0);
    let max_h = 340.0_f32;
    let (cw, ch) = if max_w / aspect <= max_h {
        (max_w, max_w / aspect)
    } else {
        (max_h * aspect, max_h)
    };

    let (rect, canvas_resp) = ui.allocate_exact_size(Vec2::new(cw, ch), Sense::click());
    let stroke_rect = rect.shrink(0.5);
    let inner_clip = rect.intersect(ui.clip_rect());
    let p = ui.painter().with_clip_rect(inner_clip);
    let outer_p = ui.painter().with_clip_rect(rect.expand(1.5).intersect(ui.clip_rect()));

    // Subtle gameplay canvas mockup
    p.rect_filled(stroke_rect, Rounding::same(10.0), Color32::from_rgb(12, 15, 24));
    let stage_w = (cw * 0.25).min(ch * 0.45);
    let stage = Rect::from_center_size(rect.center(), Vec2::new(stage_w, ch * 0.94));
    p.rect_filled(stage, Rounding::same(2.0), Color32::from_rgba_unmultiplied(6, 8, 14, 210));
    p.rect_stroke(stage, Rounding::same(2.0), Stroke::new(1.0_f32, Color32::from_rgba_unmultiplied(255, 255, 255, 26)));

    // Faint center guide grid
    let guide_col = Color32::from_rgba_unmultiplied(255, 255, 255, 20);
    p.line_segment([Pos2::new(rect.center().x, rect.top()), Pos2::new(rect.center().x, rect.bottom())], Stroke::new(1.0_f32, guide_col));
    p.line_segment([Pos2::new(rect.left(), rect.center().y), Pos2::new(rect.right(), rect.center().y)], Stroke::new(1.0_f32, guide_col));

    // Aspect ratio badge at top-center
    let ratio_lbl = crate::models::simplified_ratio_label(video_width, video_height);
    p.text(
        Pos2::new(rect.center().x, rect.top() + 8.0),
        Align2::CENTER_TOP,
        format!("{video_width}x{video_height} ({ratio_lbl}) · 拖拽组件定位 / 点击空白取消选中"),
        FontId::proportional(10.0),
        Color32::from_rgba_unmultiplied(220, 228, 250, 175),
    );

    if !cfg.enabled {
        p.text(
            rect.center(),
            Align2::CENTER_CENTER,
            "Tosu 插件叠加已关闭（开启上方总开关以拖拽编辑）",
            FontId::proportional(12.5),
            Color32::from_rgb(176, 188, 216),
        );
        outer_p.rect_stroke(stroke_rect, Rounding::same(10.0), Stroke::new(1.0_f32, pal.border_glass));
        return;
    }

    let theme_name = cfg.theme.as_str();
    let global_op = cfg.opacity.clamp(0.1, 1.0) as f32;
    let bg_op = cfg.card_bg_opacity.clamp(0.0, 1.0) as f32;
    let radius = (cfg.corner_radius * (cw / 960.0).clamp(0.35, 1.0)).clamp(0.0, 16.0);

    let (base_bg, card_fg, base_bd, accent_a, accent_b) = match theme_name {
        "clean_light" => (Color32::from_rgb(245, 248, 255), Color32::from_rgb(22, 28, 44), Color32::from_rgb(148, 172, 216), theme::ACCENT_PINK, theme::ACCENT_CYAN),
        "neon_cyber" => (Color32::from_rgb(11, 9, 26), Color32::from_rgb(240, 252, 255), Color32::from_rgb(0, 238, 255), Color32::from_rgb(255, 56, 178), Color32::from_rgb(0, 238, 255)),
        "sakura_glass" => (Color32::from_rgb(36, 20, 34), Color32::from_rgb(255, 240, 247), Color32::from_rgb(255, 148, 198), Color32::from_rgb(255, 118, 178), Color32::from_rgb(198, 152, 255)),
        "tosu_minimal" => (Color32::from_rgb(10, 12, 18), Color32::from_rgb(248, 250, 255), Color32::from_rgb(255, 255, 255), Color32::from_rgb(110, 232, 178), Color32::from_rgb(110, 196, 255)),
        "stream_dock" => (Color32::from_rgb(14, 15, 20), Color32::from_rgb(245, 247, 252), Color32::from_rgb(88, 96, 118), Color32::from_rgb(255, 196, 87), Color32::from_rgb(76, 214, 255)),
        "acrylic_pill" => (Color32::from_rgb(24, 28, 44), Color32::from_rgb(245, 248, 255), Color32::from_rgb(190, 210, 255), Color32::from_rgb(80, 227, 164), Color32::from_rgb(76, 214, 255)),
        _ => (Color32::from_rgb(18, 22, 36), Color32::from_rgb(244, 247, 255), Color32::from_rgb(115, 190, 255), theme::ACCENT_PINK, theme::ACCENT_CYAN), // argon_lazer
    };

    let base_scale = (cw.min(ch) / 360.0).clamp(0.45, 1.45) * (cfg.scale.clamp(0.5, 1.8) as f32);
    let free_move = ui.input(|i| i.modifiers.shift);

    struct WidgetSpec<'a> {
        idx: usize,
        enabled: bool,
        w: f32,
        h: f32,
        accent: Color32,
        title: &'a str,
        sub: &'a str,
        norm_x: f32,
        norm_y: f32,
        opacity: f32,
        scale: f32,
        border_opacity: Option<f64>,
    }

    let dan_title: &'static str = if cfg.show_ln_dan {
        "REFORM 10 M/H · LN 8 H"
    } else {
        "REFORM 10 M/H · 4K RC"
    };
    let dan_sub: &'static str = if cfg.show_pattern_analysis && cfg.show_sunny_sr {
        "SSR 6.62 · Chordjacks 138BPM"
    } else if cfg.show_pattern_analysis {
        "Chordjacks 52% · JS 28%"
    } else if cfg.show_sunny_sr {
        "★6.42 · SSR 6.62 · 4K"
    } else {
        "★6.42 · BPM 160 · 4K"
    };
    let dan_box_w = if cfg.show_pattern_analysis || cfg.show_ln_dan { 148.0 } else { 122.0 };
    let dan_box_h = if cfg.show_pattern_analysis { 44.0 } else { 36.0 };

    let key_preview_sub: String = {
        let k = cfg.key_overlay_keys.trim();
        if k.is_empty() {
            "D F J K".to_string()
        } else {
            k.replace(',', " ")
        }
    };

    let specs = [
        WidgetSpec { idx: 0, enabled: cfg.show_dan_difficulty, w: dan_box_w, h: dan_box_h, accent: accent_a, title: dan_title, sub: dan_sub, norm_x: cfg.dan_norm_x, norm_y: cfg.dan_norm_y, opacity: cfg.dan_opacity as f32, scale: cfg.dan_scale as f32, border_opacity: cfg.dan_border_opacity },
        WidgetSpec { idx: 1, enabled: cfg.show_ur_overlay, w: 136.0, h: 34.0, accent: accent_b, title: "UR 68.42 · -1.2ms", sub: "──|══●══|──", norm_x: cfg.ur_norm_x, norm_y: cfg.ur_norm_y, opacity: cfg.ur_opacity as f32, scale: cfg.ur_scale as f32, border_opacity: cfg.ur_border_opacity },
        WidgetSpec { idx: 2, enabled: cfg.show_pp_counter, w: 132.0, h: 38.0, accent: theme::ACCENT_GREEN, title: "418 pp  FC 462", sub: "●300 ●100 ●M", norm_x: cfg.pp_norm_x, norm_y: cfg.pp_norm_y, opacity: cfg.pp_opacity as f32, scale: cfg.pp_scale as f32, border_opacity: cfg.pp_border_opacity },
        WidgetSpec { idx: 3, enabled: cfg.show_strain_graph, w: 118.0, h: 34.0, accent: theme::ACCENT_VIOLET, title: "STRAIN · Peak 24", sub: "▃▅▇█▆▄▅▇█", norm_x: cfg.strain_norm_x, norm_y: cfg.strain_norm_y, opacity: cfg.strain_opacity as f32, scale: cfg.strain_scale as f32, border_opacity: cfg.strain_border_opacity },
        WidgetSpec { idx: 4, enabled: cfg.show_kps_counter, w: 86.0, h: 30.0, accent: theme::ACCENT_AMBER, title: "18.4 KPS", sub: "Peak 26.0", norm_x: cfg.kps_norm_x, norm_y: cfg.kps_norm_y, opacity: cfg.kps_opacity as f32, scale: cfg.kps_scale as f32, border_opacity: cfg.kps_border_opacity },
        WidgetSpec { idx: 5, enabled: cfg.show_live_dan, w: 122.0, h: 36.0, accent: theme::ACCENT_CYAN, title: "LIVE DAN · 10 M/H", sub: "LIVE 6.52★ ▃▅▇█", norm_x: cfg.live_dan_norm_x, norm_y: cfg.live_dan_norm_y, opacity: cfg.live_dan_opacity as f32, scale: cfg.live_dan_scale as f32, border_opacity: cfg.live_dan_border_opacity },
        WidgetSpec { idx: 6, enabled: cfg.show_key_overlay_widget, w: 108.0, h: 42.0, accent: accent_a, title: "KEY OVERLAY", sub: &key_preview_sub, norm_x: cfg.key_overlay_norm_x, norm_y: cfg.key_overlay_norm_y, opacity: cfg.key_overlay_opacity as f32, scale: cfg.key_overlay_scale as f32, border_opacity: cfg.key_overlay_border_opacity },
    ];

    let mut snap_x: Option<f32> = None;
    let mut snap_y: Option<f32> = None;
    let mut any_widget_interacted = false;

    for sp in specs {
        if !sp.enabled {
            if *selected_widget == Some(sp.idx) {
                *selected_widget = None;
            }
            continue;
        }
        let max_box_w = cw * 0.90;
        let box_scale = (base_scale * sp.scale.clamp(0.4, 2.5)).min(max_box_w / sp.w.max(1.0));
        let bw = (sp.w * box_scale).clamp(48.0, max_box_w);
        let bh = (sp.h * box_scale).clamp(20.0, ch * 0.50);
        let pad = 4.0_f32;

        let cx = (rect.left() + sp.norm_x.clamp(0.0, 1.0) * cw).clamp(rect.left() + bw * 0.5 + pad, rect.right() - bw * 0.5 - pad);
        let cy = (rect.top() + sp.norm_y.clamp(0.0, 1.0) * ch).clamp(rect.top() + bh * 0.5 + pad, rect.bottom() - bh * 0.5 - pad);
        let box_rect = Rect::from_center_size(Pos2::new(cx, cy), Vec2::new(bw, bh));

        let id = ui.make_persistent_id(("tosu_drag_w", sp.idx));
        let resp = ui.interact(box_rect, id, Sense::click_and_drag());
        if resp.clicked() || resp.drag_started() {
            *selected_widget = Some(sp.idx);
            any_widget_interacted = true;
        }
        if resp.dragged() {
            any_widget_interacted = true;
            let delta = resp.drag_delta();
            let mut nx = (sp.norm_x + delta.x / cw).clamp(0.04, 0.96);
            let mut ny = (sp.norm_y + delta.y / ch).clamp(0.05, 0.95);
            if !free_move {
                for sx in [0.11_f32, 0.50, 0.89] {
                    if (nx - sx).abs() < 0.022 {
                        nx = sx;
                        snap_x = Some(sx);
                    }
                }
                for sy in [0.22_f32, 0.50, 0.88, 0.94] {
                    if (ny - sy).abs() < 0.022 {
                        ny = sy;
                        snap_y = Some(sy);
                    }
                }
            }
            match sp.idx {
                0 => { cfg.dan_norm_x = nx; cfg.dan_norm_y = ny; }
                1 => { cfg.ur_norm_x = nx; cfg.ur_norm_y = ny; }
                2 => { cfg.pp_norm_x = nx; cfg.pp_norm_y = ny; }
                3 => { cfg.strain_norm_x = nx; cfg.strain_norm_y = ny; }
                4 => { cfg.kps_norm_x = nx; cfg.kps_norm_y = ny; }
                5 => { cfg.live_dan_norm_x = nx; cfg.live_dan_norm_y = ny; }
                6 => { cfg.key_overlay_norm_x = nx; cfg.key_overlay_norm_y = ny; }
                _ => {}
            }
            cfg.use_normalized_positions = true;
        }
        if resp.hovered() || resp.dragged() {
            ui.ctx().set_cursor_icon(egui::CursorIcon::Grab);
        }

        let eff_op = (global_op * sp.opacity.clamp(0.1, 1.0)).clamp(0.08, 1.0);
        let fill_a = (bg_op * eff_op * 235.0).round().clamp(0.0, 255.0) as u8;
        let widget_bd_op = cfg.effective_border_opacity(sp.border_opacity) as f32;
        let bd_a = if widget_bd_op <= 0.005 {
            0_u8
        } else {
            (widget_bd_op * eff_op * 230.0).round().clamp(0.0, 255.0) as u8
        };
        let text_a = (eff_op * 255.0).round().clamp(25.0, 255.0) as u8;
        let is_sel = *selected_widget == Some(sp.idx);

        let card_bg = Color32::from_rgba_unmultiplied(base_bg.r(), base_bg.g(), base_bg.b(), fill_a);
        let border_col = Color32::from_rgba_unmultiplied(base_bd.r(), base_bd.g(), base_bd.b(), bd_a);
        let fg_col = Color32::from_rgba_unmultiplied(card_fg.r(), card_fg.g(), card_fg.b(), text_a);
        let sub_base = theme::legible_color(sp.accent, theme_name == "clean_light");
        let sub_col = Color32::from_rgba_unmultiplied(sub_base.r(), sub_base.g(), sub_base.b(), text_a);

        if fill_a > 0 {
            p.rect_filled(box_rect, Rounding::same(radius), card_bg);
        }
        if theme_name != "tosu_minimal" && bg_op > 0.01 {
            p.rect_filled(
                Rect::from_min_size(box_rect.min, Vec2::new(3.0, box_rect.height())),
                Rounding::same(radius.min(3.0)),
                Color32::from_rgba_unmultiplied(sp.accent.r(), sp.accent.g(), sp.accent.b(), text_a),
            );
        }
        // Only render an actual widget border when that widget's effective border opacity > 0%.
        if bd_a > 0 {
            p.rect_stroke(box_rect, Rounding::same(radius), Stroke::new(1.0_f32, border_col));
        }
        // Selection indicator uses 4 subtle L-shaped corner drag brackets (NEVER a solid rectangle border),
        // so it can never be mistaken for a stuck card border when border opacity is 0%.
        if is_sel || resp.dragged() {
            let sel_r = box_rect.expand(2.5);
            let arm = (bw.min(bh) * 0.22).clamp(4.5, 8.5);
            let sel_stroke = Stroke::new(1.5_f32, pal.accent);
            let corners = [
                (sel_r.left_top(), Vec2::new(arm, 0.0), Vec2::new(0.0, arm)),
                (sel_r.right_top(), Vec2::new(-arm, 0.0), Vec2::new(0.0, arm)),
                (sel_r.left_bottom(), Vec2::new(arm, 0.0), Vec2::new(0.0, -arm)),
                (sel_r.right_bottom(), Vec2::new(-arm, 0.0), Vec2::new(0.0, -arm)),
            ];
            for (c, dx, dy) in corners {
                p.line_segment([c, c + dx], sel_stroke);
                p.line_segment([c, c + dy], sel_stroke);
            }
        }

        let bp = p.with_clip_rect(box_rect.shrink(2.0).intersect(inner_clip));
        let title_sz = (8.8 * box_scale.clamp(0.75, 1.15)).clamp(7.0, 10.5);
        let sub_sz = (7.6 * box_scale.clamp(0.75, 1.15)).clamp(6.5, 9.2);
        bp.text(Pos2::new(box_rect.left() + 6.0, box_rect.top() + 3.0), Align2::LEFT_TOP, sp.title, FontId::proportional(title_sz), fg_col);
        if bh >= 22.0 {
            bp.text(Pos2::new(box_rect.left() + 6.0, box_rect.bottom() - 3.0), Align2::LEFT_BOTTOM, sp.sub, FontId::proportional(sub_sz), sub_col);
        }
    }

    if canvas_resp.clicked() && !any_widget_interacted {
        *selected_widget = None;
    }

    if let Some(sx) = snap_x {
        let x = rect.left() + sx * cw;
        p.line_segment([Pos2::new(x, rect.top()), Pos2::new(x, rect.bottom())], Stroke::new(1.2_f32, Color32::from_rgba_unmultiplied(255, 102, 171, 200)));
    }
    if let Some(sy) = snap_y {
        let y = rect.top() + sy * ch;
        p.line_segment([Pos2::new(rect.left(), y), Pos2::new(rect.right(), y)], Stroke::new(1.2_f32, Color32::from_rgba_unmultiplied(76, 214, 255, 200)));
    }

    outer_p.rect_stroke(stroke_rect, Rounding::same(10.0), Stroke::new(1.0_f32, pal.border_glass));
}

pub const COMPARE_SLOT_COLORS: [Color32; 8] = [
    Color32::from_rgb(255, 102, 171), // 1 pink
    Color32::from_rgb(76, 214, 255),  // 2 cyan
    Color32::from_rgb(80, 227, 164),  // 3 mint
    Color32::from_rgb(255, 196, 87),  // 4 amber
    Color32::from_rgb(162, 128, 255), // 5 violet
    Color32::from_rgb(255, 118, 118), // 6 coral
    Color32::from_rgb(120, 176, 255), // 7 sky
    Color32::from_rgb(198, 240, 102), // 8 lime
];

/// Interactive clickable N-slot (2..8) comparison layout preview matching the output aspect ratio.
#[allow(clippy::too_many_arguments)]
pub fn draw_compare_layout_preview(
    ui: &mut Ui,
    pal: &GlassPalette,
    layout: &str,
    labels: &[String],
    show_divider: bool,
    video_width: u32,
    video_height: u32,
    selected_slot: &mut usize,
) {
    let count = labels.len().clamp(2, 8);
    let aspect = (video_width.max(360) as f32) / (video_height.max(360) as f32);
    let max_w = ui.available_width().clamp(240.0, 520.0);
    let max_h = 260.0_f32;
    let (w, h) = if max_w / aspect <= max_h {
        (max_w, max_w / aspect)
    } else {
        (max_h * aspect, max_h)
    };

    let (rect, _) = ui.allocate_exact_size(Vec2::new(w, h), Sense::hover());
    let stroke_rect = rect.shrink(0.5);
    let inner_clip = rect.intersect(ui.clip_rect());
    let p = ui.painter().with_clip_rect(inner_clip);
    let outer_p = ui.painter().with_clip_rect(rect.expand(1.5).intersect(ui.clip_rect()));
    p.rect_filled(stroke_rect, Rounding::same(10.0), Color32::from_rgb(13, 16, 26));

    let rects = compute_preview_slot_rects(layout, count, rect.shrink(1.5));
    for (i, r) in rects.iter().enumerate() {
        let id = ui.make_persistent_id(("cmp_tile", i));
        let resp = ui.interact(*r, id, Sense::click());
        if resp.clicked() {
            *selected_slot = i;
        }
        let col = COMPARE_SLOT_COLORS[i % COMPARE_SLOT_COLORS.len()];
        let is_sel = *selected_slot == i;
        let fill_a = if is_sel { 88 } else if resp.hovered() { 64 } else { 42 };
        p.rect_filled(*r, Rounding::same(4.0), Color32::from_rgba_unmultiplied(col.r(), col.g(), col.b(), fill_a));
        p.rect_stroke(
            *r,
            Rounding::same(4.0),
            Stroke::new(if is_sel { 2.2_f32 } else if show_divider { 1.0_f32 } else { 0.5_f32 }, if is_sel { Color32::WHITE } else { col }),
        );
        let title = labels
            .get(i)
            .map(|s| s.trim())
            .filter(|s| !s.is_empty())
            .map(|s| format!("#{} {s}", i + 1))
            .unwrap_or_else(|| format!("#{}", i + 1));
        p.with_clip_rect(r.shrink(3.0).intersect(inner_clip)).text(
            r.center(),
            Align2::CENTER_CENTER,
            title,
            FontId::proportional(10.5),
            Color32::WHITE,
        );
    }

    outer_p.rect_stroke(stroke_rect, Rounding::same(10.0), Stroke::new(1.0_f32, pal.border_glass));
}

fn compute_preview_slot_rects(layout: &str, count: usize, outer: Rect) -> Vec<Rect> {
    let grid = |rows: usize, cols: usize, n: usize| -> Vec<Rect> {
        let mut r = rows;
        let mut c = cols;
        while r * c < n {
            if outer.width() >= outer.height() { c += 1; } else { r += 1; }
        }
        let cell_h = outer.height() / r as f32;
        let mut out = Vec::with_capacity(n);
        let mut idx = 0;
        for row in 0..r {
            if idx >= n { break; }
            let items_in_row = (n - idx).min(c);
            let cell_w = outer.width() / items_in_row as f32;
            for col in 0..items_in_row {
                let min = Pos2::new(outer.left() + col as f32 * cell_w, outer.top() + row as f32 * cell_h);
                out.push(Rect::from_min_size(min, Vec2::new(cell_w, cell_h)).shrink(1.0));
                idx += 1;
            }
        }
        out
    };

    match layout {
        "horizontal_strip" | "side_by_side_fill" | "side_by_side_16_9" => grid(1, count, count),
        "vertical_strip" | "top_bottom" => grid(count, 1, count),
        "grid_2x2" => grid(2, 2, count),
        "grid_3x2" => grid(2, 3, count),
        "grid_4x2" => grid(2, 4, count),
        "grid_2x4" => grid(4, 2, count),
        "featured_left" => {
            let main_w = outer.width() * 0.65;
            let mut out = vec![Rect::from_min_size(outer.min, Vec2::new(main_w, outer.height())).shrink(1.0)];
            let side_n = (count - 1).max(1);
            let side_h = outer.height() / side_n as f32;
            for i in 0..(count - 1) {
                out.push(Rect::from_min_size(Pos2::new(outer.left() + main_w, outer.top() + i as f32 * side_h), Vec2::new(outer.width() - main_w, side_h)).shrink(1.0));
            }
            out
        }
        "featured_top" => {
            let main_h = outer.height() * 0.64;
            let mut out = vec![Rect::from_min_size(outer.min, Vec2::new(outer.width(), main_h)).shrink(1.0)];
            let bot_n = (count - 1).max(1);
            let bot_w = outer.width() / bot_n as f32;
            for i in 0..(count - 1) {
                out.push(Rect::from_min_size(Pos2::new(outer.left() + i as f32 * bot_w, outer.top() + main_h), Vec2::new(bot_w, outer.height() - main_h)).shrink(1.0));
            }
            out
        }
        "pip_bottom_right" => {
            let mut out = vec![outer.shrink(1.0)];
            let pip_n = (count - 1).max(1);
            let pip_w = outer.width() * if pip_n == 1 { 0.36 } else { 0.28 };
            let pip_h = (outer.height() * if pip_n == 1 { 0.36 } else { 0.26 }).min((outer.height() - 16.0) / pip_n as f32 - 3.0);
            let x = outer.right() - pip_w - 6.0;
            for i in 0..(count - 1) {
                let y = outer.bottom() - 6.0 - pip_h - i as f32 * (pip_h + 3.0);
                out.push(Rect::from_min_size(Pos2::new(x, y), Vec2::new(pip_w, pip_h)));
            }
            out
        }
        _ => {
            let portrait = outer.height() > outer.width();
            let (r, c) = match count {
                2 => if portrait { (2, 1) } else { (1, 2) },
                3 => if portrait { (3, 1) } else { (1, 3) },
                4 => (2, 2),
                5 | 6 => if portrait { (3, 2) } else { (2, 3) },
                _ => if portrait { (4, 2) } else { (2, 4) },
            };
            grid(r, c, count)
        }
    }
}

/// Vector-drawn progress bar with mathematically exact capsule clipping, unclipped 1px border stroke,
/// and dual-pass contrast-safe centered caption across both Dark and LightFrosted themes.
pub fn draw_vector_progress_bar(ui: &mut Ui, pal: &GlassPalette, fraction: f32, label: &str, color: Color32) {
    let desired = Vec2::new(ui.available_width().max(80.0), 24.0);
    let (rect, _) = ui.allocate_exact_size(desired, Sense::hover());
    let vis_clip = ui.clip_rect();
    // Expand clip slightly so the centered 1px track border stroke is never sliced off along top/bottom edges,
    // while strictly staying within the parent ScrollArea / viewport clip_rect.
    let p = ui.painter().with_clip_rect(rect.expand(1.5).intersect(vis_clip));
    let stroke_rect = rect.shrink(0.5);
    let rounding = Rounding::same(stroke_rect.height() * 0.5);

    p.rect_filled(stroke_rect, rounding, pal.glass_input);

    let inner = rect.shrink(1.0);
    let inner_rounding = Rounding::same(inner.height() * 0.5);
    let f = fraction.clamp(0.0, 1.0);
    let fill_w = (inner.width() * f).clamp(0.0, inner.width());
    let fill_clip = Rect::from_min_size(inner.min, Vec2::new(fill_w, inner.height())).intersect(inner);
    let visible_fill_clip = fill_clip.intersect(vis_clip);
    if f > 0.001 && visible_fill_clip.width() > 0.5 && visible_fill_clip.height() > 0.5 {
        // Clipping the full inset rounded capsule to visible_fill_clip guarantees zero corner bleed
        // at 0.1%..100% AND zero ScrollArea bleed.
        p.with_clip_rect(visible_fill_clip)
            .rect_filled(inner, inner_rounding, color);
    }
    p.rect_stroke(stroke_rect, rounding, Stroke::new(1.0_f32, pal.border_glass));

    let text_clip = inner.shrink2(Vec2::new(9.0, 0.5));
    let visible_text_clip = text_clip.intersect(vis_clip);
    if visible_text_clip.width() <= 0.5 || visible_text_clip.height() <= 0.5 {
        return;
    }
    let font = FontId::proportional(12.0);
    let layout_caption = |col: Color32| {
        ui.fonts(|fonts| {
            let mut job = egui::text::LayoutJob::single_section(
                label.to_string(),
                egui::TextFormat::simple(font.clone(), col),
            );
            job.wrap = egui::text::TextWrapping {
                max_width: text_clip.width().max(24.0),
                max_rows: 1,
                break_anywhere: true,
                overflow_character: Some('…'),
            };
            fonts.layout_job(job)
        })
    };

    if pal.is_light && f > 0.001 && f < 0.999 {
        // Dual-pass clipped caption: crisp white over the colored fill, dark ink over the light track.
        let filled_galley = layout_caption(Color32::WHITE);
        let text_pos = Pos2::new(
            (rect.center().x - filled_galley.size().x * 0.5).max(text_clip.left()),
            rect.center().y - filled_galley.size().y * 0.5,
        );
        let filled_text_clip = visible_fill_clip.intersect(visible_text_clip);
        if filled_text_clip.width() > 0.5 && filled_text_clip.height() > 0.5 {
            p.with_clip_rect(filled_text_clip)
                .galley(text_pos, filled_galley, Color32::WHITE);
        }
        let unfilled_clip = Rect::from_min_max(
            Pos2::new(fill_clip.right(), text_clip.top()),
            text_clip.max,
        )
        .intersect(visible_text_clip);
        if unfilled_clip.width() > 0.5 && unfilled_clip.height() > 0.5 {
            let unfilled_galley = layout_caption(pal.text_primary);
            p.with_clip_rect(unfilled_clip)
                .galley(text_pos, unfilled_galley, pal.text_primary);
        }
    } else {
        let text_col = if pal.is_light && f <= 0.001 {
            pal.text_primary
        } else {
            Color32::WHITE
        };
        let galley = layout_caption(text_col);
        let text_pos = Pos2::new(
            (rect.center().x - galley.size().x * 0.5).max(text_clip.left()),
            rect.center().y - galley.size().y * 0.5,
        );
        p.with_clip_rect(visible_text_clip)
            .galley(text_pos, galley, text_col);
    }
}

/// Vector drop-zone overlay drawn across the entire viewport when dragging files over the app.
pub fn draw_drag_drop_overlay(ctx: &egui::Context, pal: &GlassPalette, hovered_count: usize) {
    let screen = ctx.screen_rect();
    let painter = ctx.layer_painter(egui::LayerId::new(
        egui::Order::Foreground,
        egui::Id::new("drag_drop_overlay"),
    ));

    painter.rect_filled(
        screen,
        Rounding::ZERO,
        Color32::from_rgba_unmultiplied(12, 14, 24, 210),
    );

    let box_rect = screen.shrink(36.0);
    painter.rect_stroke(box_rect, Rounding::same(18.0), Stroke::new(3.0_f32, pal.accent));

    let label = format!(
        "松开鼠标导入文件 ({hovered_count} 个)\n支持拖入多个 .osr 自动加入批量队列 / .osk 皮肤 / .osu & .osz 谱面 / 文件夹"
    );
    painter.text(
        box_rect.center(),
        Align2::CENTER_CENTER,
        label,
        FontId::proportional(19.0),
        Color32::WHITE,
    );
}
