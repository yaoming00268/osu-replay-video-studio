use egui::{Color32, Rounding, Stroke, Style, Visuals};

use crate::models::{UiSettings, UiThemePreset};

pub const ACCENT_PINK: Color32 = Color32::from_rgb(255, 102, 171);
pub const ACCENT_CYAN: Color32 = Color32::from_rgb(76, 214, 255);
pub const ACCENT_VIOLET: Color32 = Color32::from_rgb(162, 128, 255);
pub const ACCENT_GREEN: Color32 = Color32::from_rgb(80, 227, 164);
pub const ACCENT_AMBER: Color32 = Color32::from_rgb(255, 196, 87);
pub const ACCENT_RED: Color32 = Color32::from_rgb(255, 96, 114);

#[derive(Debug, Clone, Copy)]
pub struct GlassPalette {
    pub is_light: bool,
    pub bg_base: Color32,
    pub bg_orb_a: Color32,
    pub bg_orb_b: Color32,
    pub bg_orb_c: Color32,
    pub glass_rail: Color32,
    pub glass_header: Color32,
    pub glass_card: Color32,
    pub glass_card_hover: Color32,
    pub glass_input: Color32,
    pub border_glass: Color32,
    pub specular_top: Color32,
    pub text_primary: Color32,
    pub text_muted: Color32,
    pub accent: Color32,
    pub accent_secondary: Color32,
    pub corner_radius: f32,
}

impl GlassPalette {
    pub fn from_settings(ui: &UiSettings) -> Self {
        let opacity = ui.glass_opacity.clamp(0.45, 0.98);
        let accent = Color32::from_rgb(ui.accent_rgb[0], ui.accent_rgb[1], ui.accent_rgb[2]);
        let r = ui.corner_radius.clamp(6.0, 20.0);

        let a_card = (opacity * 218.0).round() as u8;
        let a_rail = (opacity * 228.0).round() as u8;
        let a_hdr = (opacity * 222.0).round() as u8;
        let a_input = (opacity * 238.0).round() as u8;

        match ui.theme_preset {
            UiThemePreset::ObsidianGlass => Self {
                is_light: false,
                bg_base: Color32::from_rgb(11, 13, 22),
                bg_orb_a: Color32::from_rgba_unmultiplied(accent.r(), accent.g(), accent.b(), 36),
                bg_orb_b: Color32::from_rgba_unmultiplied(64, 196, 255, 32),
                bg_orb_c: Color32::from_rgba_unmultiplied(142, 98, 255, 28),
                glass_rail: Color32::from_rgba_unmultiplied(18, 21, 35, a_rail),
                glass_header: Color32::from_rgba_unmultiplied(20, 24, 40, a_hdr),
                glass_card: Color32::from_rgba_unmultiplied(26, 31, 50, a_card),
                glass_card_hover: Color32::from_rgba_unmultiplied(38, 45, 72, a_card.saturating_add(16)),
                glass_input: Color32::from_rgba_unmultiplied(18, 22, 36, a_input),
                border_glass: Color32::from_rgba_unmultiplied(255, 255, 255, 34),
                specular_top: Color32::from_rgba_unmultiplied(255, 255, 255, 58),
                text_primary: Color32::from_rgb(240, 244, 255),
                text_muted: Color32::from_rgb(154, 165, 194),
                accent,
                accent_secondary: ACCENT_CYAN,
                corner_radius: r,
            },
            UiThemePreset::SakuraFrosted => Self {
                is_light: false,
                bg_base: Color32::from_rgb(20, 14, 26),
                bg_orb_a: Color32::from_rgba_unmultiplied(255, 118, 186, 44),
                bg_orb_b: Color32::from_rgba_unmultiplied(255, 178, 132, 30),
                bg_orb_c: Color32::from_rgba_unmultiplied(186, 114, 255, 34),
                glass_rail: Color32::from_rgba_unmultiplied(29, 20, 38, a_rail),
                glass_header: Color32::from_rgba_unmultiplied(33, 22, 43, a_hdr),
                glass_card: Color32::from_rgba_unmultiplied(41, 28, 54, a_card),
                glass_card_hover: Color32::from_rgba_unmultiplied(56, 38, 72, a_card.saturating_add(16)),
                glass_input: Color32::from_rgba_unmultiplied(26, 18, 36, a_input),
                border_glass: Color32::from_rgba_unmultiplied(255, 218, 238, 38),
                specular_top: Color32::from_rgba_unmultiplied(255, 232, 245, 64),
                text_primary: Color32::from_rgb(252, 242, 248),
                text_muted: Color32::from_rgb(186, 160, 184),
                accent,
                accent_secondary: Color32::from_rgb(255, 182, 134),
                corner_radius: r,
            },
            UiThemePreset::ArcticAurora => Self {
                is_light: false,
                bg_base: Color32::from_rgb(9, 18, 26),
                bg_orb_a: Color32::from_rgba_unmultiplied(56, 228, 206, 40),
                bg_orb_b: Color32::from_rgba_unmultiplied(64, 164, 255, 38),
                bg_orb_c: Color32::from_rgba_unmultiplied(116, 128, 255, 30),
                glass_rail: Color32::from_rgba_unmultiplied(14, 27, 38, a_rail),
                glass_header: Color32::from_rgba_unmultiplied(16, 31, 44, a_hdr),
                glass_card: Color32::from_rgba_unmultiplied(21, 39, 55, a_card),
                glass_card_hover: Color32::from_rgba_unmultiplied(29, 54, 74, a_card.saturating_add(16)),
                glass_input: Color32::from_rgba_unmultiplied(14, 26, 38, a_input),
                border_glass: Color32::from_rgba_unmultiplied(178, 242, 255, 36),
                specular_top: Color32::from_rgba_unmultiplied(210, 250, 255, 60),
                text_primary: Color32::from_rgb(234, 249, 255),
                text_muted: Color32::from_rgb(142, 182, 198),
                accent,
                accent_secondary: ACCENT_GREEN,
                corner_radius: r,
            },
            UiThemePreset::LightFrosted => Self {
                is_light: true,
                bg_base: Color32::from_rgb(232, 239, 252),
                bg_orb_a: Color32::from_rgba_unmultiplied(accent.r(), accent.g(), accent.b(), 46),
                bg_orb_b: Color32::from_rgba_unmultiplied(84, 192, 255, 48),
                bg_orb_c: Color32::from_rgba_unmultiplied(168, 134, 255, 40),
                glass_rail: Color32::from_rgba_unmultiplied(246, 250, 255, a_rail.max(205)),
                glass_header: Color32::from_rgba_unmultiplied(249, 252, 255, a_hdr.max(205)),
                glass_card: Color32::from_rgba_unmultiplied(255, 255, 255, a_card.max(198)),
                glass_card_hover: Color32::from_rgba_unmultiplied(234, 241, 254, 245),
                glass_input: Color32::from_rgba_unmultiplied(226, 234, 248, 248),
                border_glass: Color32::from_rgba_unmultiplied(98, 116, 156, 175),
                specular_top: Color32::from_rgba_unmultiplied(255, 255, 255, 240),
                text_primary: Color32::from_rgb(22, 28, 44),
                text_muted: Color32::from_rgb(84, 96, 126),
                accent,
                accent_secondary: Color32::from_rgb(16, 126, 204),
                corner_radius: r,
            },
        }
    }
}

pub fn apply_glass_theme(ctx: &egui::Context, settings: &UiSettings) -> GlassPalette {
    let pal = GlassPalette::from_settings(settings);
    let mut visuals = if pal.is_light {
        Visuals::light()
    } else {
        Visuals::dark()
    };

    visuals.dark_mode = !pal.is_light;
    visuals.override_text_color = Some(pal.text_primary);
    visuals.window_fill = pal.glass_card;
    visuals.panel_fill = Color32::TRANSPARENT;
    visuals.extreme_bg_color = pal.glass_input;
    visuals.faint_bg_color = pal.glass_rail;
    visuals.code_bg_color = pal.glass_input;

    let widget_r = Rounding::same((pal.corner_radius * 0.72).clamp(6.0, 14.0));
    let control_border = if pal.is_light {
        Color32::from_rgb(138, 152, 184)
    } else {
        pal.border_glass
    };

    visuals.widgets.noninteractive.bg_fill = pal.glass_card;
    visuals.widgets.noninteractive.weak_bg_fill = pal.glass_card;
    visuals.widgets.noninteractive.bg_stroke = Stroke::new(1.0_f32, control_border);
    visuals.widgets.noninteractive.fg_stroke = Stroke::new(1.0_f32, pal.text_primary);
    visuals.widgets.noninteractive.rounding = widget_r;

    visuals.widgets.inactive.bg_fill = pal.glass_input;
    visuals.widgets.inactive.weak_bg_fill = pal.glass_input;
    visuals.widgets.inactive.bg_stroke = Stroke::new(1.0_f32, control_border);
    visuals.widgets.inactive.fg_stroke = Stroke::new(1.0_f32, pal.text_primary);
    visuals.widgets.inactive.rounding = widget_r;

    visuals.widgets.hovered.bg_fill = pal.glass_card_hover;
    visuals.widgets.hovered.weak_bg_fill = pal.glass_card_hover;
    visuals.widgets.hovered.bg_stroke = Stroke::new(1.25_f32, pal.accent);
    visuals.widgets.hovered.fg_stroke = Stroke::new(1.0_f32, pal.text_primary);
    visuals.widgets.hovered.rounding = widget_r;

    let active_bg = if pal.is_light {
        Color32::from_rgba_unmultiplied(pal.accent.r(), pal.accent.g(), pal.accent.b(), 44)
    } else {
        Color32::from_rgba_unmultiplied(pal.accent.r(), pal.accent.g(), pal.accent.b(), 72)
    };
    visuals.widgets.active.bg_fill = active_bg;
    visuals.widgets.active.weak_bg_fill = active_bg;
    visuals.widgets.active.bg_stroke = Stroke::new(1.5_f32, pal.accent);
    visuals.widgets.active.fg_stroke = Stroke::new(1.0_f32, pal.text_primary);
    visuals.widgets.active.rounding = widget_r;

    visuals.widgets.open.bg_fill = pal.glass_card_hover;
    visuals.widgets.open.weak_bg_fill = pal.glass_card_hover;
    visuals.widgets.open.bg_stroke = Stroke::new(1.25_f32, pal.accent_secondary);
    visuals.widgets.open.fg_stroke = Stroke::new(1.0_f32, pal.text_primary);
    visuals.widgets.open.rounding = widget_r;

    visuals.selection.bg_fill =
        Color32::from_rgba_unmultiplied(pal.accent.r(), pal.accent.g(), pal.accent.b(), 88);
    visuals.selection.stroke = Stroke::new(1.2_f32, pal.accent);
    visuals.window_rounding = Rounding::same(pal.corner_radius);
    visuals.window_stroke = Stroke::new(1.0_f32, pal.border_glass);

    let mut style: Style = (*ctx.style()).clone();
    style.visuals = visuals;
    if settings.compact_density {
        style.spacing.item_spacing = egui::vec2(6.0, 5.0);
        style.spacing.button_padding = egui::vec2(7.0, 3.5);
        style.spacing.slider_width = 145.0;
    } else {
        style.spacing.item_spacing = egui::vec2(8.0, 7.0);
        style.spacing.button_padding = egui::vec2(10.0, 5.0);
        style.spacing.slider_width = 165.0;
    }

    let theme_slot = if pal.is_light {
        egui::Theme::Light
    } else {
        egui::Theme::Dark
    };
    ctx.set_theme(theme_slot);
    ctx.set_style_of(egui::Theme::Dark, style.clone());
    ctx.set_style_of(egui::Theme::Light, style.clone());
    ctx.set_style(style);

    let zoom = settings.ui_scale.clamp(0.82, 1.35);
    if (ctx.zoom_factor() - zoom).abs() > 0.005 {
        ctx.set_zoom_factor(zoom);
    }

    pal
}

fn srgb_channel_to_linear(c: u8) -> f32 {
    let u = c as f32 / 255.0;
    if u <= 0.03928 {
        u / 12.92
    } else {
        ((u + 0.055) / 1.055).powf(2.4)
    }
}

/// WCAG 2.1 relative luminance in `[0.0, 1.0]`.
pub fn relative_luminance(c: Color32) -> f32 {
    0.2126 * srgb_channel_to_linear(c.r())
        + 0.7152 * srgb_channel_to_linear(c.g())
        + 0.0722 * srgb_channel_to_linear(c.b())
}

/// Darkens bright foreground accent colors when rendering on `LightFrosted` cards
/// so text and pills remain crisp and WCAG-legible on bright frosted backgrounds.
pub fn legible_color(c: Color32, is_light: bool) -> Color32 {
    if !is_light {
        return c;
    }
    let lum = relative_luminance(c);
    if lum <= 0.165 {
        return c;
    }
    // Preserve warm amber/gold richness instead of turning muddy olive when darkened.
    if c.r() >= 200 && c.g() >= 150 && c.b() <= 130 {
        return Color32::from_rgb(154, 96, 0);
    }
    let scale = (0.15 / lum).powf(1.0 / 2.2).clamp(0.28, 0.85);
    let r = (c.r() as f32 * scale).round().clamp(0.0, 255.0) as u8;
    let g = (c.g() as f32 * scale).round().clamp(0.0, 255.0) as u8;
    let b = (c.b() as f32 * scale).round().clamp(0.0, 255.0) as u8;
    Color32::from_rgba_unmultiplied(r, g, b, c.a())
}

/// Official osu! difficulty star-rating color spectrum, adapted for dark or light frosted cards.
pub fn star_rating_color(sr: f64, is_light: bool) -> Color32 {
    if is_light {
        if sr < 2.0 {
            Color32::from_rgb(12, 108, 182)
        } else if sr < 3.0 {
            Color32::from_rgb(18, 128, 62)
        } else if sr < 4.5 {
            Color32::from_rgb(154, 98, 0)
        } else if sr < 5.8 {
            Color32::from_rgb(190, 38, 56)
        } else if sr < 7.0 {
            Color32::from_rgb(160, 30, 142)
        } else if sr < 8.5 {
            Color32::from_rgb(92, 50, 200)
        } else {
            Color32::from_rgb(142, 84, 0)
        }
    } else if sr < 2.0 {
        Color32::from_rgb(102, 204, 255)
    } else if sr < 3.0 {
        Color32::from_rgb(120, 226, 130)
    } else if sr < 4.5 {
        Color32::from_rgb(246, 212, 74)
    } else if sr < 5.8 {
        Color32::from_rgb(255, 118, 128)
    } else if sr < 7.0 {
        Color32::from_rgb(218, 86, 198)
    } else if sr < 8.5 {
        Color32::from_rgb(138, 96, 255)
    } else {
        Color32::from_rgb(255, 208, 92)
    }
}

/// Official osu! score rank/grade color, adapted for dark or light frosted cards.
pub fn grade_color(grade: &str, is_light: bool) -> Color32 {
    if is_light {
        match grade.to_uppercase().as_str() {
            "XH" | "SH" => Color32::from_rgb(66, 92, 126),
            "X" | "SS" | "S" => Color32::from_rgb(152, 94, 0),
            "A" => Color32::from_rgb(18, 128, 62),
            "B" => Color32::from_rgb(12, 108, 182),
            "C" => Color32::from_rgb(132, 48, 184),
            "D" => Color32::from_rgb(190, 38, 56),
            _ => Color32::from_rgb(86, 98, 122),
        }
    } else {
        match grade.to_uppercase().as_str() {
            "XH" | "SH" => Color32::from_rgb(220, 238, 255),
            "X" | "SS" | "S" => Color32::from_rgb(255, 208, 76),
            "A" => Color32::from_rgb(92, 230, 148),
            "B" => Color32::from_rgb(86, 184, 255),
            "C" => Color32::from_rgb(210, 126, 255),
            "D" => Color32::from_rgb(255, 102, 118),
            _ => Color32::from_rgb(150, 160, 184),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn contrast_vs_white(c: Color32) -> f32 {
        (1.0 + 0.05) / (relative_luminance(c) + 0.05)
    }

    #[test]
    fn light_frosted_badges_meet_wcag_aa_contrast() {
        let light_pal = GlassPalette::from_settings(&UiSettings {
            theme_preset: UiThemePreset::LightFrosted,
            ..Default::default()
        });
        assert!(light_pal.is_light);

        // Star rating spectrum on LightFrosted, especially yellow/amber tiers (3.0-4.5 and >=8.5)
        for sr in [1.5, 2.5, 3.8, 5.1, 6.4, 7.8, 9.2] {
            let fg = star_rating_color(sr, light_pal.is_light);
            assert!(
                contrast_vs_white(fg) >= 4.5,
                "Star rating {sr} foreground {fg:?} contrast too low: {:.2}",
                contrast_vs_white(fg)
            );
        }

        // Score grades including S/SS/X and silver SH/XH
        for g in ["XH", "SH", "X", "SS", "S", "A", "B", "C", "D"] {
            let fg = grade_color(g, light_pal.is_light);
            assert!(
                contrast_vs_white(fg) >= 4.5,
                "Grade {g} foreground {fg:?} contrast too low: {:.2}",
                contrast_vs_white(fg)
            );
        }

        // Amber/green/cyan accents passed through legible_color
        for accent in [ACCENT_AMBER, ACCENT_GREEN, ACCENT_CYAN, ACCENT_PINK] {
            let fg = legible_color(accent, light_pal.is_light);
            assert!(
                contrast_vs_white(fg) >= 4.5,
                "Accent {accent:?} darkened to {fg:?} contrast too low: {:.2}",
                contrast_vs_white(fg)
            );
        }
    }
}
