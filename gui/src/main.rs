#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod app;
mod cover_cache;
mod ipc;
mod models;
mod search;
mod system_monitor;
mod ui;

use app::OsuReplayStudioApp;
use egui::{FontData, FontDefinitions, FontFamily};

fn setup_cjk_fonts(ctx: &egui::Context) {
    let mut fonts = FontDefinitions::default();

    let font_candidates = [
        r"C:\Windows\Fonts\msyh.ttc",
        r"C:\Windows\Fonts\msyhbd.ttc",
        r"C:\Windows\Fonts\simhei.ttf",
        r"C:\Windows\Fonts\simsun.ttc",
    ];

    for path in font_candidates {
        if let Ok(bytes) = std::fs::read(path) {
            fonts
                .font_data
                .insert("cjk_fallback".to_owned(), FontData::from_owned(bytes));
            fonts
                .families
                .entry(FontFamily::Proportional)
                .or_default()
                .push("cjk_fallback".to_owned());
            fonts
                .families
                .entry(FontFamily::Monospace)
                .or_default()
                .push("cjk_fallback".to_owned());
            break;
        }
    }

    ctx.set_fonts(fonts);
}

fn main() -> eframe::Result<()> {
    let native_options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_title("osu! Replay Video Studio")
            .with_inner_size([1360.0, 880.0])
            .with_min_inner_size([820.0, 560.0])
            .with_drag_and_drop(true),
        ..Default::default()
    };

    eframe::run_native(
        "osu! Replay Video Studio",
        native_options,
        Box::new(|cc| {
            cc.egui_ctx.options_mut(|o| {
                o.theme_preference = egui::ThemePreference::Dark;
            });
            cc.egui_ctx.set_theme(egui::Theme::Dark);
            setup_cjk_fonts(&cc.egui_ctx);
            Ok(Box::new(OsuReplayStudioApp::new(cc)))
        }),
    )
}
