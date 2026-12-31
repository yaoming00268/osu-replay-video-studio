use egui::{Color32, RichText, ScrollArea, Ui};

use crate::app::OsuReplayStudioApp;
use crate::models::format_duration_ms;
use crate::ui::{
    theme::{self, GlassPalette},
    widgets,
};

pub fn render_studio_page(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    ScrollArea::vertical()
        .id_salt("studio_page_scroll")
        .auto_shrink([false, false])
        .show(ui, |ui| {
            let avail_w = ui.available_width();
            let is_wide = avail_w >= 960.0;
            if is_wide {
                let col_gap = 10.0_f32;
                let left_w = ((avail_w - col_gap) * 0.56).clamp(440.0, (avail_w - col_gap - 340.0).max(440.0));
                let right_w = (avail_w - left_w - col_gap).max(320.0);
                ui.horizontal_top(|ui| {
                    ui.spacing_mut().item_spacing.x = col_gap;
                    ui.allocate_ui_with_layout(
                        egui::vec2(left_w, 0.0),
                        egui::Layout::top_down(egui::Align::LEFT),
                        |ui| {
                            ui.set_max_width(left_w);
                            render_input_and_skin_card(app, ui, pal);
                            ui.add_space(8.0);
                            render_gameplay_visual_card(app, ui, pal);
                            ui.add_space(8.0);
                            render_audio_card(app, ui, pal);
                        },
                    );
                    ui.allocate_ui_with_layout(
                        egui::vec2(right_w, 0.0),
                        egui::Layout::top_down(egui::Align::LEFT),
                        |ui| {
                            ui.set_max_width(right_w);
                            render_preview_and_action_card(app, ui, pal);
                            ui.add_space(8.0);
                            render_replay_summary_card(app, ui, pal);
                            ui.add_space(8.0);
                            render_output_and_speed_card(app, ui, pal);
                        },
                    );
                });
            } else {
                render_preview_and_action_card(app, ui, pal);
                ui.add_space(8.0);
                render_input_and_skin_card(app, ui, pal);
                ui.add_space(8.0);
                render_replay_summary_card(app, ui, pal);
                ui.add_space(8.0);
                render_gameplay_visual_card(app, ui, pal);
                ui.add_space(8.0);
                render_audio_card(app, ui, pal);
                ui.add_space(8.0);
                render_output_and_speed_card(app, ui, pal);
            }
        });
}

fn render_input_and_skin_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "回放、计分规则与皮肤选择", pal.accent, |ui| {
        // Replay picker
        ui.horizontal(|ui| {
            ui.label("回放 (.osr):");
            ui.add(
                egui::TextEdit::singleline(&mut app.config.replay_path)
                    .hint_text("拖入 .osr 文件、点击浏览，或从「本地谱面库」一键导出")
                    .desired_width((ui.available_width() - 135.0).max(120.0)),
            );
            if ui.button("浏览").clicked() {
                if let Some(p) = rfd::FileDialog::new()
                    .add_filter("osu! Replay", &["osr"])
                    .pick_file()
                {
                    let s = p.to_string_lossy().to_string();
                    app.load_replay_path(s, None);
                }
            }
            if ui.button("解析").clicked() && !app.config.replay_path.trim().is_empty() {
                let p = app.config.replay_path.clone();
                app.load_replay_path(p, None);
            }
        });

        ui.add_space(4.0);

        // Client Mode (Auto / osu!lazer / osu!stable) + Classic Scoring
        ui.horizontal_wrapped(|ui| {
            ui.label("游戏客户端引擎源:");
            let modes = [
                ("auto", "自动识别 (Auto)"),
                ("lazer", "osu!lazer 优先"),
                ("stable", "osu!stable 兼容模式"),
            ];
            let cur = modes
                .iter()
                .find(|(k, _)| *k == app.config.client_mode)
                .map(|(_, l)| *l)
                .unwrap_or("自动识别");
            egui::ComboBox::from_id_salt("studio_client_mode")
                .selected_text(cur)
                .width(165.0)
                .show_ui(ui, |ui| {
                    for (k, l) in modes {
                        if ui
                            .selectable_value(&mut app.config.client_mode, k.to_string(), l)
                            .clicked()
                        {
                            app.config.preferred_beatmap_source = k.to_string();
                        }
                    }
                });
        });

        ui.add_space(4.0);
        ui.horizontal_wrapped(|ui| {
            ui.label(RichText::new("计分规则:").strong())
                .on_hover_text("强制按所选版本重算 cb、面条(LN)、黄彩、Acc、分数与结算（不受原回放打在哪个客户端影响）");
            let sv_opts = [
                ("auto", "跟随回放 (Auto)"),
                ("v1", "v1 (ScoreV1 经典)"),
                ("v2", "v2 (ScoreV2)"),
                ("v3", "v3 (osu!lazer)"),
            ];
            if widgets::segmented_pill_group(ui, pal, &mut app.config.scoring_version, &sv_opts) {
                app.config.use_classic_scoring = app.config.scoring_version == "v1";
            }
        });

        ui.add_space(3.0);
        ui.horizontal_wrapped(|ui| {
            ui.label("计分显示:")
                .on_hover_text("控制游戏内 HUD 分数显示制式（Mania ScoreV1 自动保持 100 万分直出以避免双重换算）");
            let dm_opts = [
                ("auto", "跟随规则"),
                ("standardised", "标准化 (100万)"),
                ("classic", "经典 (Classic)"),
            ];
            widgets::segmented_pill_group(ui, pal, &mut app.config.score_display_mode, &dm_opts);
        });

        let scoring_hint = match app.config.scoring_version.as_str() {
            "v1" => "当前计分: ScoreV1 经典（Mania 合并面条不因提前松手断连 · 黄彩=300 · 100 万分 Bonus）",
            "v2" => "当前计分: ScoreV2（精确面条尾判 · 100 万分标准权重）",
            "v3" => "当前计分: osu!lazer (v3) 现代标准化判定与计分",
            _ => "当前计分: 跟随回放原客户端与 Mod 自动判定",
        };
        ui.label(RichText::new(scoring_hint).size(11.0).color(pal.text_muted));

        ui.add_space(4.0);

        // Skin picker with search filter
        ui.horizontal(|ui| {
            ui.label("皮肤筛选:");
            ui.add(
                egui::TextEdit::singleline(&mut app.skin_filter)
                    .hint_text("输入皮肤名过滤 (Lazer / Stable)")
                    .desired_width((ui.available_width() - 230.0).clamp(160.0, 320.0)),
            );
            if ui.small_button(".osk").clicked() {
                if let Some(p) = rfd::FileDialog::new()
                    .add_filter("osu! Skin", &["osk"])
                    .pick_file()
                {
                    app.config.skin_path = p.to_string_lossy().to_string();
                }
            }
            if ui.small_button("皮肤文件夹").clicked() {
                if let Some(p) = rfd::FileDialog::new().pick_folder() {
                    app.config.skin_path = p.to_string_lossy().to_string();
                }
            }
            if ui.small_button("刷新").on_hover_text("重新扫描本地皮肤").clicked() {
                app.refresh_skins();
            }
        });

        ui.horizontal(|ui| {
            ui.label("当前皮肤:");
            let cur_name = if app.config.skin_path.is_empty() || app.config.skin_path == "default" {
                "默认皮肤 (Default)".to_string()
            } else {
                app.available_skins
                    .iter()
                    .find(|s| s.path_or_id == app.config.skin_path)
                    .map(|s| format!("[{}] {}", s.source, s.name))
                    .unwrap_or_else(|| app.config.skin_path.clone())
            };
            let filter_q = app.skin_filter.trim().to_lowercase();
            let skins_clone = app.available_skins.clone();
            egui::ComboBox::from_id_salt("studio_skin_combo")
                .selected_text(cur_name)
                .width((ui.available_width() - 80.0).clamp(180.0, 420.0))
                .show_ui(ui, |ui| {
                    ui.selectable_value(
                        &mut app.config.skin_path,
                        "default".to_string(),
                        "默认皮肤 (Default)",
                    );
                    for sk in &skins_clone {
                        if !filter_q.is_empty()
                            && !sk.name.to_lowercase().contains(&filter_q)
                            && !sk.source.to_lowercase().contains(&filter_q)
                        {
                            continue;
                        }
                        ui.selectable_value(
                            &mut app.config.skin_path,
                            sk.path_or_id.clone(),
                            format!("[{}] {}", sk.source, sk.name),
                        );
                    }
                });
        });

        ui.add_space(4.0);
        ui.horizontal(|ui| {
            ui.label("手动谱面 (可选):");
            let mut bm = app.config.beatmap_path.clone().unwrap_or_default();
            if ui
                .add(
                    egui::TextEdit::singleline(&mut bm)
                        .hint_text("留空则自动从 osu!lazer / osu!stable 匹配 MD5")
                        .desired_width((ui.available_width() - 95.0).max(120.0)),
                )
                .changed()
            {
                app.config.beatmap_path = if bm.trim().is_empty() { None } else { Some(bm) };
            }
            if ui.small_button("浏览").clicked() {
                if let Some(p) = rfd::FileDialog::new()
                    .add_filter("osu! Beatmap", &["osu", "osz"])
                    .pick_file()
                {
                    app.config.beatmap_path = Some(p.to_string_lossy().to_string());
                }
            }
        });
    });
}

fn render_gameplay_visual_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "画面、背景、Mania 流速与结算设置", theme::ACCENT_CYAN, |ui| {
        let is_mania = app
            .replay_summary
            .as_ref()
            .map(|r| r.mode == 3)
            .unwrap_or(true);

        ui.horizontal(|ui| {
            ui.label("背景暗度:");
            let mut dim_pct = (app.config.background_dim * 100.0).round();
            if ui
                .add(egui::Slider::new(&mut dim_pct, 0.0..=100.0).suffix("%"))
                .changed()
            {
                app.config.background_dim = dim_pct / 100.0;
            }
            ui.label("模糊:");
            let mut blur_pct = (app.config.background_blur * 100.0).round();
            if ui
                .add(egui::Slider::new(&mut blur_pct, 0.0..=100.0).suffix("%"))
                .changed()
            {
                app.config.background_blur = blur_pct / 100.0;
            }
        });

        widgets::draw_dim_preview(
            ui,
            pal,
            app.config.background_dim,
            app.config.show_storyboard_and_video,
            is_mania,
            app.config.mania_scroll_speed,
        );

        ui.add_space(4.0);
        ui.horizontal_wrapped(|ui| {
            ui.checkbox(&mut app.config.show_storyboard_and_video, "背景视频/故事板");
            ui.checkbox(&mut app.config.lighten_during_breaks, "休息段变亮");
            ui.checkbox(&mut app.config.use_beatmap_skins, "谱面皮肤");
            ui.checkbox(&mut app.config.use_beatmap_colours, "谱面配色");
        });

        ui.horizontal_wrapped(|ui| {
            ui.label("Mania 流速:");
            ui.add(
                egui::Slider::new(&mut app.config.mania_scroll_speed, 1.0..=40.0)
                    .fixed_decimals(1),
            );
            ui.label("方向:");
            egui::ComboBox::from_id_salt("studio_scroll_dir")
                .selected_text(&app.config.mania_scroll_direction)
                .width(74.0)
                .show_ui(ui, |ui| {
                    ui.selectable_value(
                        &mut app.config.mania_scroll_direction,
                        "Down".to_string(),
                        "Down",
                    );
                    ui.selectable_value(
                        &mut app.config.mania_scroll_direction,
                        "Up".to_string(),
                        "Up",
                    );
                });
        });

        ui.horizontal_wrapped(|ui| {
            ui.checkbox(&mut app.config.show_hud, "显示 HUD");
            ui.checkbox(&mut app.config.show_key_overlay, "按键统计");
            ui.checkbox(&mut app.config.show_leaderboard, "本地排行榜+头像");
            ui.checkbox(&mut app.config.auto_skip_intro, "跳过前奏");
            ui.checkbox(&mut app.config.show_results_screen, "导出结算界面");
        });

        if app.config.show_results_screen {
            ui.horizontal_wrapped(|ui| {
                ui.label("结算界面风格:");
                widgets::segmented_pill_group(
                    ui,
                    pal,
                    &mut app.config.results_screen_style,
                    &[("lazer", "osu!lazer 结算"), ("stable", "osu!stable 结算")],
                );
                if app.config.results_screen_style != "stable" {
                    ui.checkbox(&mut app.config.use_skinned_results_v2, "皮肤化结算 V2");
                }
            });
            ui.horizontal(|ui| {
                ui.label("结算界面停留:");
                ui.add(
                    egui::Slider::new(&mut app.config.results_duration_seconds, 1.0..=15.0)
                        .suffix(" 秒")
                        .fixed_decimals(1),
                );
            });
        }

        // Quick Tosu plugin status shortcut
        let tosu_on = app
            .config
            .tosu_overlay
            .as_ref()
            .map(|t| t.enabled)
            .unwrap_or(false);
        ui.horizontal(|ui| {
            let mut enabled = tosu_on;
            if ui
                .checkbox(&mut enabled, "启用 Tosu 插件叠加 (段位/UR/实时PP/曲线)")
                .changed()
            {
                app.config
                    .tosu_overlay
                    .get_or_insert_with(Default::default)
                    .enabled = enabled;
            }
            if ui.small_button("⚙ 调整插件位置与样式").clicked() {
                app.active_page = crate::models::NavPage::Plugins;
            }
        });
    });
}

fn render_audio_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "24-bit 离线音频与打击音混音", theme::ACCENT_GREEN, |ui| {
        ui.horizontal_wrapped(|ui| {
            ui.label("总音量:");
            let mut mv = (app.config.master_volume * 100.0).round();
            if ui.add(egui::Slider::new(&mut mv, 0.0..=150.0).suffix("%")).changed() {
                app.config.master_volume = mv / 100.0;
            }
            ui.label("音乐:");
            let mut muv = (app.config.music_volume * 100.0).round();
            if ui.add(egui::Slider::new(&mut muv, 0.0..=150.0).suffix("%")).changed() {
                app.config.music_volume = muv / 100.0;
            }
        });
        ui.horizontal_wrapped(|ui| {
            ui.label("打击音:");
            let mut kv = (app.config.keysound_volume * 100.0).round();
            if ui.add(egui::Slider::new(&mut kv, 0.0..=150.0).suffix("%")).changed() {
                app.config.keysound_volume = kv / 100.0;
            }
            ui.checkbox(&mut app.config.use_beatmap_hitsounds, "谱面自带打击音");
        });
        ui.horizontal_wrapped(|ui| {
            ui.label("音频编码:");
            let qualities = [
                ("320k", "AAC 320k (通用高质)"),
                ("flac", "FLAC 24-bit 无损"),
                ("pcm", "PCM/ALAC 24-bit 无损"),
                ("original", "原音频无损直出 (无打击音时)"),
                ("256k", "AAC 256k"),
            ];
            let cur = qualities
                .iter()
                .find(|(k, _)| *k == app.config.audio_bitrate)
                .map(|(_, l)| *l)
                .unwrap_or(&app.config.audio_bitrate);
            egui::ComboBox::from_id_salt("studio_audio_q")
                .selected_text(cur)
                .width(210.0)
                .show_ui(ui, |ui| {
                    for (k, l) in qualities {
                        ui.selectable_value(&mut app.config.audio_bitrate, k.to_string(), l);
                    }
                });
            ui.label("偏移:");
            ui.add(
                egui::DragValue::new(&mut app.config.audio_offset_ms)
                    .range(-250.0..=250.0)
                    .suffix(" ms"),
            );
        });
    });
}

fn render_preview_and_action_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "实时渲染监控与导出控制", pal.accent, |ui| {
        let aspect = (app.config.width.max(360) as f32) / (app.config.height.max(360) as f32);
        let max_w = ui.available_width().clamp(220.0, 520.0);
        let max_h = 300.0_f32;
        let (prev_w, prev_h) = if max_w / aspect <= max_h {
            (max_w, max_w / aspect)
        } else {
            (max_h * aspect, max_h)
        };
        if let Some(tex) = &app.preview_texture {
            ui.add(
                egui::Image::new(tex)
                    .fit_to_exact_size(egui::vec2(prev_w, prev_h))
                    .rounding(egui::Rounding::same(8.0)),
            );
        } else {
            let (rect, _) = ui.allocate_exact_size(egui::vec2(prev_w, prev_h), egui::Sense::hover());
            let stroke_rect = rect.shrink(0.5);
            let p = ui.painter();
            p.rect_filled(stroke_rect, egui::Rounding::same(8.0), pal.glass_input);
            p.rect_stroke(stroke_rect, egui::Rounding::same(8.0), egui::Stroke::new(1.0_f32, pal.border_glass));
            p.text(
                rect.center(),
                egui::Align2::CENTER_CENTER,
                "渲染实时画面监视器\n开始渲染后自动显示实时帧画面",
                egui::FontId::proportional(13.0),
                pal.text_muted,
            );
        }

        ui.add_space(8.0);
        let frac = if app.is_rendering {
            (app.render_frame as f32 / app.render_est_total_frames.max(1) as f32).clamp(0.0, 1.0)
        } else if app.render_phase == "completed" {
            1.0
        } else {
            0.0
        };
        let bar_text = if app.is_rendering {
            format!(
                "{} · {:.1}% · {:.1} fps · ETA {:.0}s",
                app.render_phase,
                frac * 100.0,
                app.render_fps,
                app.render_eta_sec
            )
        } else {
            app.render_status_text.clone()
        };
        widgets::draw_vector_progress_bar(ui, pal, frac, &bar_text, pal.accent);

        if let Some(err) = &app.last_error {
            ui.add_space(4.0);
            ui.label(
                RichText::new(format!("错误: {err}"))
                    .color(theme::legible_color(theme::ACCENT_RED, pal.is_light))
                    .size(12.0),
            );
        }
        if let Some(out) = &app.last_completed_output {
            ui.add_space(4.0);
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new("✓ 最近完成:")
                        .color(theme::legible_color(theme::ACCENT_GREEN, pal.is_light))
                        .strong(),
                );
                ui.label(RichText::new(out).size(11.5).color(pal.text_muted));
                if ui.small_button("打开文件夹").clicked() {
                    app.open_output_folder();
                }
            });
        }

        ui.add_space(8.0);
        ui.horizontal_wrapped(|ui| {
            let can_start = !app.config.replay_path.trim().is_empty() && !app.is_rendering;
            let start_btn = egui::Button::new(
                RichText::new("▶ 开始渲染导出")
                    .strong()
                    .size(14.0)
                    .color(Color32::WHITE),
            )
            .fill(if can_start {
                pal.accent
            } else {
                Color32::from_rgb(75, 80, 98)
            })
            .min_size(egui::vec2(148.0, 34.0));

            if ui.add_enabled(can_start, start_btn).clicked() {
                app.start_single_render();
            }

            if app.is_rendering && ui.button("■ 取消").clicked() {
                app.cancel_all_renders();
            }

            if ui.button("📂 打开输出目录").clicked() {
                app.open_output_folder();
            }
        });
    });
}

fn render_replay_summary_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "当前回放与谱面信息", theme::ACCENT_VIOLET, |ui| {
        if let Some(rs) = &app.replay_summary {
            ui.horizontal_wrapped(|ui| {
                widgets::draw_mode_icon(ui, rs.mode, 20.0, true);
                widgets::grade_badge(ui, pal, &rs.grade);
                widgets::source_badge(ui, pal, if rs.is_lazer_replay { "lazer" } else { "stable" });
                ui.label(RichText::new(&rs.player_name).strong().size(14.0));
                if !rs.mods.is_empty() {
                    widgets::badge_pill(
                        ui,
                        &format!("+{}", rs.mods.join("")),
                        Color32::from_rgba_unmultiplied(255, 196, 87, 40),
                        theme::ACCENT_AMBER,
                    );
                }
            });
            ui.label(
                RichText::new(format!(
                    "得分 {} · 准确率 {:.2}% · 最大连击 {}x · 时长 {}",
                    rs.total_score,
                    rs.accuracy,
                    rs.max_combo,
                    format_duration_ms(rs.replay_duration_ms)
                ))
                .size(12.0),
            );
            if let Some(bm) = &rs.beatmap {
                ui.add_space(3.0);
                ui.label(
                    RichText::new(format!("{} - {} [{}]", bm.artist, bm.title, bm.version))
                        .strong()
                        .color(pal.accent_secondary),
                );
                ui.label(
                    RichText::new(format!(
                        "来源: {} · ★{:.2} · BPM {:.1} · AR {:.1} CS {:.1} OD {:.1} HP {:.1}",
                        bm.source, bm.star_rating, bm.bpm, bm.ar, bm.cs, bm.od, bm.hp
                    ))
                    .size(11.5)
                    .color(pal.text_muted),
                );
            } else {
                ui.label(
                    RichText::new(format!("未在本地找到谱面 MD5: {}", rs.beatmap_md5))
                        .color(theme::legible_color(theme::ACCENT_AMBER, pal.is_light)),
                );
            }
        } else {
            ui.label(
                RichText::new("尚未加载回放。可在「本地谱面库」选择成绩，或直接拖入 .osr 文件。")
                    .color(pal.text_muted),
            );
        }
    });
}

fn render_output_and_speed_card(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    widgets::glass_card(ui, pal, "输出文件与渲染速度模式", theme::ACCENT_AMBER, |ui| {
        ui.horizontal(|ui| {
            ui.label("文件名:");
            ui.add(
                egui::TextEdit::singleline(&mut app.custom_output_filename)
                    .desired_width((ui.available_width() - 82.0).max(160.0)),
            );
            egui::ComboBox::from_id_salt("studio_ext")
                .selected_text(format!(".{}", app.output_ext))
                .width(64.0)
                .show_ui(ui, |ui| {
                    for ext in ["mp4", "mkv", "webm"] {
                        ui.selectable_value(&mut app.output_ext, ext.to_string(), format!(".{ext}"));
                    }
                });
        });
        ui.horizontal_wrapped(|ui| {
            ui.label("速度档位:");
            widgets::segmented_pill_group(
                ui,
                pal,
                &mut app.config.render_speed_mode,
                &[("turbo", "急速 Turbo"), ("balanced", "均衡"), ("low", "低占用")],
            );
        });
        ui.add_space(3.0);
        ui.horizontal_wrapped(|ui| {
            ui.label("编码后端:");
            widgets::segmented_pill_group(
                ui,
                pal,
                &mut app.config.turbo_backend,
                &[("gpu", "GPU 硬件编码"), ("cpu_multi", "CPU 多核编码")],
            );
        });
        ui.add_space(4.0);
        widgets::render_aspect_ratio_resolution_controls(
            ui,
            pal,
            "studio",
            &mut app.config.width,
            &mut app.config.height,
            &mut app.aspect_ratio_preset,
            &mut app.lock_aspect_ratio,
            &mut app.custom_ratio_w,
            &mut app.custom_ratio_h,
        );
        ui.horizontal_wrapped(|ui| {
            let backend_lbl = if app.config.turbo_backend == "cpu_multi" {
                "CPU 多核"
            } else {
                "GPU 硬件"
            };
            ui.label(
                RichText::new(format!(
                    "帧率 {}fps · {} · 编码 {} (CRF {})",
                    app.config.fps, backend_lbl, app.config.video_codec, app.config.crf
                ))
                .size(11.5)
                .color(pal.text_muted),
            );
            if ui.small_button("更多编码设置").clicked() {
                app.active_page = crate::models::NavPage::Settings;
            }
        });
    });
}
