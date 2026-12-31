use egui::{Color32, RichText, ScrollArea, Ui};

use crate::app::{LibrarySourceTab, OsuReplayStudioApp};
use crate::models::{SidebarMode, UiSettings, UiThemePreset};
use crate::ui::{
    theme::{self, GlassPalette},
    widgets,
};

pub fn render_settings_page(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    ScrollArea::vertical()
        .id_salt("settings_page_scroll")
        .auto_shrink([false, false])
        .show(ui, |ui| {
            let avail_w = ui.available_width();
            let is_wide = avail_w >= 960.0;
            if is_wide {
                let col_gap = 10.0_f32;
                let col_w = ((avail_w - col_gap) * 0.5).max(320.0);
                ui.horizontal_top(|ui| {
                    ui.spacing_mut().item_spacing.x = col_gap;
                    ui.allocate_ui_with_layout(
                        egui::vec2(col_w, 0.0),
                        egui::Layout::top_down(egui::Align::LEFT),
                        |ui| {
                            ui.set_max_width(col_w);
                            render_ui_customization_card(app, ui, pal);
                            ui.add_space(8.0);
                            render_video_codec_card(app, ui, pal);
                        },
                    );
                    ui.allocate_ui_with_layout(
                        egui::vec2(col_w, 0.0),
                        egui::Layout::top_down(egui::Align::LEFT),
                        |ui| {
                            ui.set_max_width(col_w);
                            render_paths_card(app, ui, pal);
                        },
                    );
                });
            } else {
                render_ui_customization_card(app, ui, pal);
                ui.add_space(8.0);
                render_paths_card(app, ui, pal);
                ui.add_space(8.0);
                render_video_codec_card(app, ui, pal);
            }
        });
}

fn render_ui_customization_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "自定义玻璃 UI 外观与自适应布局", pal.accent, |ui| {
        ui.horizontal_wrapped(|ui| {
            ui.label("玻璃主题预设:");
            let presets = [
                UiThemePreset::ObsidianGlass,
                UiThemePreset::SakuraFrosted,
                UiThemePreset::ArcticAurora,
                UiThemePreset::LightFrosted,
            ];
            egui::ComboBox::from_id_salt("ui_theme_preset")
                .selected_text(app.ui_settings.theme_preset.display_name())
                .width(220.0)
                .show_ui(ui, |ui| {
                    for p in presets {
                        ui.selectable_value(
                            &mut app.ui_settings.theme_preset,
                            p,
                            p.display_name(),
                        );
                    }
                });
        });

        ui.add_space(6.0);
        ui.horizontal_wrapped(|ui| {
            ui.label("主题强调色:");
            let swatches: [(&str, [u8; 3]); 6] = [
                ("樱粉", [255, 102, 171]),
                ("极光蓝", [76, 214, 255]),
                ("星云紫", [162, 128, 255]),
                ("薄荷绿", [80, 227, 164]),
                ("琥珀金", [255, 196, 87]),
                ("绯红", [255, 96, 114]),
            ];
            for (name, rgb) in swatches {
                let c = Color32::from_rgb(rgb[0], rgb[1], rgb[2]);
                let active = app.ui_settings.accent_rgb == rgb;
                let btn = egui::Button::new(RichText::new("  ").size(10.0))
                    .fill(c)
                    .stroke(if active {
                        egui::Stroke::new(2.0_f32, pal.text_primary)
                    } else {
                        egui::Stroke::new(1.0_f32, pal.border_glass)
                    })
                    .rounding(egui::Rounding::same(10.0));
                if ui.add(btn).on_hover_text(name).clicked() {
                    app.ui_settings.accent_rgb = rgb;
                }
            }
            let mut rgb = app.ui_settings.accent_rgb;
            if ui.color_edit_button_srgb(&mut rgb).changed() {
                app.ui_settings.accent_rgb = rgb;
            }
        });

        ui.add_space(6.0);
        ui.horizontal(|ui| {
            ui.label("玻璃质感不透明度:");
            let mut op = (app.ui_settings.glass_opacity * 100.0).round();
            if ui.add(egui::Slider::new(&mut op, 50.0..=98.0).suffix("%")).changed() {
                app.ui_settings.glass_opacity = op / 100.0;
            }
        });
        ui.horizontal(|ui| {
            ui.label("卡片圆角大小:");
            ui.add(
                egui::Slider::new(&mut app.ui_settings.corner_radius, 6.0..=18.0)
                    .fixed_decimals(0)
                    .suffix(" px"),
            );
        });
        ui.horizontal(|ui| {
            ui.label("界面全局缩放:");
            ui.add(
                egui::Slider::new(&mut app.ui_settings.ui_scale, 0.85..=1.30)
                    .fixed_decimals(2)
                    .suffix("x"),
            );
        });

        ui.add_space(4.0);
        ui.horizontal_wrapped(|ui| {
            ui.label("侧边导航栏:");
            ui.selectable_value(&mut app.ui_settings.sidebar_mode, SidebarMode::Auto, "自适应窗口");
            ui.selectable_value(&mut app.ui_settings.sidebar_mode, SidebarMode::Expanded, "始终展开");
            ui.selectable_value(&mut app.ui_settings.sidebar_mode, SidebarMode::Compact, "紧凑图标栏");
        });

        ui.add_space(4.0);
        ui.horizontal_wrapped(|ui| {
            ui.checkbox(&mut app.ui_settings.ambient_glow, "启用环境光晕玻璃底纹");
            ui.checkbox(&mut app.ui_settings.compact_density, "紧凑控件间距");
            ui.checkbox(&mut app.ui_settings.show_header_telemetry, "顶栏显示硬件遥测");
        });

        ui.add_space(6.0);
        if ui.button("恢复默认玻璃外观").clicked() {
            app.ui_settings = UiSettings::default();
        }
    });
}

fn render_paths_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "游戏客户端与数据路径 (osu!lazer & osu!stable)", theme::ACCENT_CYAN, |ui| {
        let mut lazer_data = app.config.osu_lazer_data_dir.clone().unwrap_or_default();
        ui.horizontal(|ui| {
            ui.label("osu!lazer 数据目录:");
            if ui
                .add(
                    egui::TextEdit::singleline(&mut lazer_data)
                        .hint_text("包含 client.realm 的目录")
                        .desired_width((ui.available_width() - 80.0).max(120.0)),
                )
                .changed()
            {
                app.config.osu_lazer_data_dir = if lazer_data.trim().is_empty() {
                    None
                } else {
                    Some(lazer_data.clone())
                };
            }
            if ui.button("浏览").clicked() {
                if let Some(p) = rfd::FileDialog::new().pick_folder() {
                    app.config.osu_lazer_data_dir = Some(p.to_string_lossy().to_string());
                }
            }
        });

        let mut stable_dir = app.config.osu_stable_dir.clone().unwrap_or_default();
        ui.horizontal(|ui| {
            ui.label("osu!stable 安装目录:");
            if ui
                .add(
                    egui::TextEdit::singleline(&mut stable_dir)
                        .hint_text("包含 osu!.db / scores.db / Songs / Skins 的目录")
                        .desired_width((ui.available_width() - 80.0).max(120.0)),
                )
                .changed()
            {
                app.config.osu_stable_dir = if stable_dir.trim().is_empty() {
                    None
                } else {
                    Some(stable_dir.clone())
                };
            }
            if ui.button("浏览").clicked() {
                if let Some(p) = rfd::FileDialog::new().pick_folder() {
                    app.config.osu_stable_dir = Some(p.to_string_lossy().to_string());
                }
            }
        });

        ui.horizontal(|ui| {
            ui.label("默认导出目录:");
            ui.add(
                egui::TextEdit::singleline(&mut app.custom_output_dir)
                    .desired_width((ui.available_width() - 80.0).max(120.0)),
            );
            if ui.button("浏览").clicked() {
                if let Some(p) = rfd::FileDialog::new().pick_folder() {
                    app.custom_output_dir = p.to_string_lossy().to_string();
                }
            }
        });

        ui.horizontal(|ui| {
            ui.label("FFmpeg 路径:");
            ui.add(
                egui::TextEdit::singleline(&mut app.config.ffmpeg_path)
                    .desired_width((ui.available_width() - 80.0).max(120.0)),
            );
            if ui.button("浏览").clicked() {
                if let Some(p) = rfd::FileDialog::new()
                    .add_filter("Executable", &["exe"])
                    .pick_file()
                {
                    app.config.ffmpeg_path = p.to_string_lossy().to_string();
                }
            }
        });

        ui.add_space(6.0);
        ui.horizontal_wrapped(|ui| {
            if ui.button("🔍 自动检测本机路径").clicked() {
                app.redetect_paths();
            }
            if ui.button("刷新 Lazer 与 Stable 谱面库与皮肤").clicked() {
                app.refresh_skins();
                app.trigger_load_library(LibrarySourceTab::Lazer);
                app.trigger_load_library(LibrarySourceTab::Stable);
            }
        });

        ui.add_space(6.0);
        ui.separator();
        ui.label(
            RichText::new(format!(
                "已加载状态:  Lazer {} 谱面 / {} 成绩 / {} 收藏夹  |  Stable {} 谱面 / {} 成绩 / {} 收藏夹  |  皮肤 {} 套",
                app.lazer_library.beatmaps.len(),
                app.lazer_library.scores.len(),
                app.lazer_library.collections.len(),
                app.stable_library.beatmaps.len(),
                app.stable_library.scores.len(),
                app.stable_library.collections.len(),
                app.available_skins.len(),
            ))
            .size(11.5)
            .color(pal.text_muted),
        );
    });
}

fn render_video_codec_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "视频比例、分辨率、帧率与编码器参数", theme::ACCENT_VIOLET, |ui| {
        widgets::render_aspect_ratio_resolution_controls(
            ui,
            pal,
            "settings",
            &mut app.config.width,
            &mut app.config.height,
            &mut app.aspect_ratio_preset,
            &mut app.lock_aspect_ratio,
            &mut app.custom_ratio_w,
            &mut app.custom_ratio_h,
        );

        ui.add_space(4.0);
        ui.horizontal_wrapped(|ui| {
            ui.label("FPS:");
            for fps in [30_u32, 60, 120] {
                ui.selectable_value(&mut app.config.fps, fps, format!("{fps}"));
            }
        });

        ui.horizontal_wrapped(|ui| {
            ui.label("编码后端:");
            widgets::segmented_pill_group(
                ui,
                pal,
                &mut app.config.turbo_backend,
                &[("gpu", "GPU 硬件编码"), ("cpu_multi", "CPU 多核编码")],
            );
        });

        ui.horizontal_wrapped(|ui| {
            ui.label("编码器:");
            egui::ComboBox::from_id_salt("settings_codec")
                .selected_text(&app.config.video_codec)
                .width(125.0)
                .show_ui(ui, |ui| {
                    for c in [
                        "libx264",
                        "libx265",
                        "h264_nvenc",
                        "hevc_nvenc",
                        "h264_qsv",
                        "h264_amf",
                        "libvpx-vp9",
                    ] {
                        ui.selectable_value(&mut app.config.video_codec, c.to_string(), c);
                    }
                });

            ui.label("预设:");
            egui::ComboBox::from_id_salt("settings_preset")
                .selected_text(&app.config.encoder_preset)
                .width(96.0)
                .show_ui(ui, |ui| {
                    for p in ["ultrafast", "veryfast", "fast", "medium", "slow"] {
                        ui.selectable_value(&mut app.config.encoder_preset, p.to_string(), p);
                    }
                });
        });

        ui.horizontal(|ui| {
            ui.label("画质 CRF (越小越清晰):");
            ui.add(egui::Slider::new(&mut app.config.crf, 0..=35));
        });
    });
}
