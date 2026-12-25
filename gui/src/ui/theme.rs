use egui::{Color32, Rounding, Stroke, Style, Visuals};

pub const BG_DEEP: Color32 = Color32::from_rgb(15, 17, 26);
pub const BG_PANEL: Color32 = Color32::from_rgb(22, 25, 38);
pub const BG_CARD: Color32 = Color32::from_rgb(29, 33, 50);
pub const BG_CARD_HOVER: Color32 = Color32::from_rgb(38, 43, 66);

pub const ACCENT_PINK: Color32 = Color32::from_rgb(255, 102, 171);
pub const ACCENT_CYAN: Color32 = Color32::from_rgb(76, 214, 255);
pub const ACCENT_VIOLET: Color32 = Color32::from_rgb(162, 128, 255);
pub const ACCENT_GREEN: Color32 = Color32::from_rgb(80, 227, 164);
pub const ACCENT_AMBER: Color32 = Color32::from_rgb(255, 196, 87);
pub const ACCENT_RED: Color32 = Color32::from_rgb(255, 96, 114);

pub const TEXT_PRIMARY: Color32 = Color32::from_rgb(238, 241, 250);
pub const TEXT_MUTED: Color32 = Color32::from_rgb(152, 160, 184);
pub const BORDER_SUBTLE: Color32 = Color32::from_rgb(52, 58, 84);

pub fn apply_vector_theme(ctx: &egui::Context) {
    let mut visuals = Visuals::dark();
    visuals.dark_mode = true;
    visuals.override_text_color = Some(TEXT_PRIMARY);
    visuals.window_fill = BG_DEEP;
    visuals.panel_fill = BG_DEEP;
    visuals.extreme_bg_color = Color32::from_rgb(16, 19, 30);
    visuals.faint_bg_color = BG_PANEL;
    visuals.code_bg_color = Color32::from_rgb(18, 21, 33);

    visuals.widgets.noninteractive.bg_fill = BG_CARD;
    visuals.widgets.noninteractive.weak_bg_fill = BG_CARD;
    visuals.widgets.noninteractive.bg_stroke = Stroke::new(1.0_f32, BORDER_SUBTLE);
    visuals.widgets.noninteractive.fg_stroke = Stroke::new(1.0_f32, TEXT_PRIMARY);
    visuals.widgets.noninteractive.rounding = Rounding::same(8.0);

    visuals.widgets.inactive.bg_fill = Color32::from_rgb(36, 41, 62);
    visuals.widgets.inactive.weak_bg_fill = Color32::from_rgb(36, 41, 62);
    visuals.widgets.inactive.bg_stroke = Stroke::new(1.0_f32, BORDER_SUBTLE);
    visuals.widgets.inactive.fg_stroke = Stroke::new(1.0_f32, TEXT_PRIMARY);
    visuals.widgets.inactive.rounding = Rounding::same(8.0);

    visuals.widgets.hovered.bg_fill = BG_CARD_HOVER;
    visuals.widgets.hovered.weak_bg_fill = BG_CARD_HOVER;
    visuals.widgets.hovered.bg_stroke = Stroke::new(1.2_f32, ACCENT_PINK);
    visuals.widgets.hovered.fg_stroke = Stroke::new(1.0_f32, Color32::WHITE);
    visuals.widgets.hovered.rounding = Rounding::same(8.0);

    visuals.widgets.active.bg_fill = Color32::from_rgb(56, 38, 66);
    visuals.widgets.active.weak_bg_fill = Color32::from_rgb(56, 38, 66);
    visuals.widgets.active.bg_stroke = Stroke::new(1.5_f32, ACCENT_PINK);
    visuals.widgets.active.fg_stroke = Stroke::new(1.0_f32, Color32::WHITE);
    visuals.widgets.active.rounding = Rounding::same(8.0);

    visuals.widgets.open.bg_fill = Color32::from_rgb(40, 46, 70);
    visuals.widgets.open.weak_bg_fill = Color32::from_rgb(40, 46, 70);
    visuals.widgets.open.bg_stroke = Stroke::new(1.2_f32, ACCENT_CYAN);
    visuals.widgets.open.fg_stroke = Stroke::new(1.0_f32, Color32::WHITE);
    visuals.widgets.open.rounding = Rounding::same(8.0);

    visuals.selection.bg_fill = Color32::from_rgba_unmultiplied(255, 102, 171, 96);
    visuals.selection.stroke = Stroke::new(1.2_f32, ACCENT_PINK);

    let mut style: Style = (*ctx.style()).clone();
    style.visuals = visuals;
    style.spacing.item_spacing = egui::vec2(8.0, 6.0);
    style.spacing.button_padding = egui::vec2(8.0, 4.0);
    style.spacing.slider_width = 165.0;

    // Force dark vector style for both Theme slots so Windows system Light Mode can never override it
    ctx.set_theme(egui::Theme::Dark);
    ctx.set_style_of(egui::Theme::Dark, style.clone());
    ctx.set_style_of(egui::Theme::Light, style.clone());
    ctx.set_style(style);
}
