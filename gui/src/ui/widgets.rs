use egui::{Align2, Color32, FontId, Pos2, Rect, Rounding, Sense, Stroke, Ui, Vec2};

use crate::ui::theme;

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
    let fg = if active { color } else { theme::TEXT_MUTED };

    p.circle_stroke(center, r, Stroke::new(1.8_f32, fg));

    match mode {
        0 => {
            // osu! standard: concentric hit circle + core dot
            p.circle_filled(center, r * 0.36, fg);
        }
        1 => {
            // osu!taiko: drum split vertical line + inner ring
            p.circle_stroke(center, r * 0.56, Stroke::new(1.5_f32, fg));
            p.line_segment(
                [Pos2::new(center.x, center.y - r * 0.56), Pos2::new(center.x, center.y + r * 0.56)],
                Stroke::new(1.5_f32, fg),
            );
        }
        2 => {
            // osu!catch: 3 falling fruits + catcher tray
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
            // osu!mania: 4 crisp vertical bars / falling notes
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

/// Pure vector-drawn card container with crisp border & subtle header stripe.
pub fn vector_card(ui: &mut Ui, title: &str, accent: Color32, add_contents: impl FnOnce(&mut Ui)) {
    let target_width = ui.available_width();
    egui::Frame::none()
        .fill(theme::BG_CARD)
        .stroke(Stroke::new(1.0_f32, theme::BORDER_SUBTLE))
        .rounding(Rounding::same(10.0))
        .inner_margin(egui::Margin::symmetric(12.0, 9.0))
        .show(ui, |ui| {
            let inner_w = (target_width - 24.0).max(160.0);
            ui.set_min_width(inner_w);
            ui.set_max_width(inner_w);
            ui.horizontal(|ui| {
                let (bar, _) = ui.allocate_exact_size(Vec2::new(4.0, 16.0), Sense::hover());
                ui.painter().rect_filled(bar, Rounding::same(2.0), accent);
                ui.add(
                    egui::Label::new(
                        egui::RichText::new(title)
                            .strong()
                            .size(14.0)
                            .color(theme::TEXT_PRIMARY),
                    )
                    .truncate(),
                );
            });
            ui.add_space(4.0);
            add_contents(ui);
        });
}

/// Vector preview widget showing live background dim + mania/playfield silhouette.
pub fn draw_dim_preview(ui: &mut Ui, dim_level: f64, show_video_sb: bool, is_mania: bool, scroll_speed: f64) {
    let desired = Vec2::new(ui.available_width().min(340.0), 56.0);
    let (rect, _) = ui.allocate_exact_size(desired, Sense::hover());
    let p = ui.painter().with_clip_rect(rect);

    // Stylized gradient-like vector background backdrop
    p.rect_filled(rect, Rounding::same(8.0), Color32::from_rgb(65, 92, 168));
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

    // Dim overlay matching osu!lazer DimLevel
    let dim_alpha = (dim_level.clamp(0.0, 1.0) * 255.0).round() as u8;
    p.rect_filled(
        rect,
        Rounding::same(8.0),
        Color32::from_rgba_unmultiplied(0, 0, 0, dim_alpha),
    );

    // Vector mini playfield silhouette on top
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

    p.rect_stroke(rect, Rounding::same(8.0), Stroke::new(1.0_f32, theme::BORDER_SUBTLE));
    p.text(
        Pos2::new(rect.right() - 8.0, rect.bottom() - 6.0),
        Align2::RIGHT_BOTTOM,
        format!("暗度 {:.0}%", dim_level * 100.0),
        FontId::proportional(10.5),
        theme::TEXT_PRIMARY,
    );
}

/// Vector-drawn progress bar with glowing fill and centered status caption.
pub fn draw_vector_progress_bar(ui: &mut Ui, fraction: f32, label: &str, color: Color32) {
    let desired = Vec2::new(ui.available_width(), 24.0);
    let (rect, _) = ui.allocate_exact_size(desired, Sense::hover());
    let p = ui.painter();

    p.rect_filled(rect, Rounding::same(12.0), Color32::from_rgb(18, 21, 32));
    let f = fraction.clamp(0.0, 1.0);
    if f > 0.005 {
        let fill_rect = Rect::from_min_size(rect.min, Vec2::new((rect.width() * f).max(16.0), rect.height()));
        p.rect_filled(fill_rect, Rounding::same(12.0), color);
    }
    p.rect_stroke(rect, Rounding::same(12.0), Stroke::new(1.0_f32, theme::BORDER_SUBTLE));
    p.text(
        rect.center(),
        Align2::CENTER_CENTER,
        label,
        FontId::proportional(12.0),
        Color32::WHITE,
    );
}

/// Vector drop-zone overlay drawn across the entire viewport when dragging files over the app.
pub fn draw_drag_drop_overlay(ctx: &egui::Context, hovered_count: usize) {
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
    painter.rect_stroke(box_rect, Rounding::same(18.0), Stroke::new(3.0_f32, theme::ACCENT_PINK));

    let label = format!(
        "松开鼠标导入文件 ({hovered_count} 个)\n支持拖入多个 .osr 自动加入批量队列 / .osk 皮肤 / .osu & .osz 谱面 / 文件夹"
    );
    painter.text(
        box_rect.center(),
        Align2::CENTER_CENTER,
        label,
        FontId::proportional(20.0),
        Color32::WHITE,
    );
}
