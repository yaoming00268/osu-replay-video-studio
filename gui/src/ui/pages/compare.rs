use egui::{Color32, RichText, ScrollArea, Ui};

use crate::app::OsuReplayStudioApp;
use crate::models::{CompareSlotState, MAX_COMPARE_SLOTS};
use crate::ui::{
    theme::{self, GlassPalette},
    widgets::{self, COMPARE_SLOT_COLORS},
};

const COMPARE_LAYOUTS: [(&str, &str); 10] = [
    ("auto_grid", "智能自适应网格 (推荐)"),
    ("horizontal_strip", "横向一字排开 (1xN · Mania 推荐)"),
    ("vertical_strip", "纵向叠放 (Nx1 · 竖屏 9:16 推荐)"),
    ("grid_2x2", "2x2 四宫格"),
    ("grid_3x2", "3x2 六宫格"),
    ("grid_4x2", "4x2 八宫格 (横屏)"),
    ("grid_2x4", "2x4 八宫格 (竖屏)"),
    ("featured_left", "左侧主画面 + 右侧列阵"),
    ("featured_top", "顶部主画面 + 底部并排"),
    ("pip_bottom_right", "主画面 + 右下角画中画"),
];

pub fn render_compare_page(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    app.compare_settings.migrate_legacy();
    ScrollArea::vertical()
        .id_salt("compare_page_scroll")
        .auto_shrink([false, false])
        .show(ui, |ui| {
            let avail_w = ui.available_width();
            let is_wide = avail_w >= 960.0;

            // 1. Slot Management Bar (up to 8 slots)
            widgets::glass_card(
                ui,
                pal,
                "多路同屏对比工作室 (最高支持 8 路同屏 · 每路参数完全独立 · 帧级起跳同步)",
                theme::ACCENT_CYAN,
                |ui| {
                    ui.horizontal_wrapped(|ui| {
                        let slot_count = app.compare_settings.slots.len();
                        let mut remove_idx: Option<usize> = None;

                        for i in 0..slot_count {
                            let col = COMPARE_SLOT_COLORS[i % COMPARE_SLOT_COLORS.len()];
                            let selected = app.compare_settings.selected_slot_idx == i;
                            let has_replay = !app.compare_settings.slots[i].replay_path.trim().is_empty();
                            let short_lbl = {
                                let l = app.compare_settings.slots[i].label.trim();
                                if l.is_empty() {
                                    format!("#{}", i + 1)
                                } else {
                                    let trunc: String = l.chars().take(10).collect();
                                    format!("#{} {trunc}", i + 1)
                                }
                            };
                            let status_dot = if has_replay { "●" } else { "○" };
                            let fill = if selected {
                                Color32::from_rgba_unmultiplied(col.r(), col.g(), col.b(), 65)
                            } else {
                                pal.glass_input
                            };
                            let stroke = egui::Stroke::new(
                                if selected { 1.8_f32 } else { 1.0_f32 },
                                if selected { col } else { pal.border_glass },
                            );

                            egui::Frame::none()
                                .fill(fill)
                                .stroke(stroke)
                                .rounding(egui::Rounding::same(8.0))
                                .inner_margin(egui::Margin::symmetric(8.0, 4.0))
                                .show(ui, |ui| {
                                    ui.horizontal(|ui| {
                                        let label_col = if selected {
                                            pal.text_primary
                                        } else if has_replay {
                                            theme::legible_color(col, pal.is_light)
                                        } else {
                                            pal.text_muted
                                        };
                                        let txt = RichText::new(format!("{status_dot} {short_lbl}"))
                                            .strong()
                                            .size(12.0)
                                            .color(label_col);
                                        if ui.add(egui::Label::new(txt).sense(egui::Sense::click())).clicked() {
                                            app.compare_settings.selected_slot_idx = i;
                                        }
                                        if slot_count > 2 && ui.small_button("x").clicked() {
                                            remove_idx = Some(i);
                                        }
                                    });
                                });
                        }

                        if let Some(rm) = remove_idx {
                            app.compare_settings.slots.remove(rm);
                            if app.compare_settings.selected_slot_idx >= app.compare_settings.slots.len() {
                                app.compare_settings.selected_slot_idx = app.compare_settings.slots.len() - 1;
                            }
                            app.compare_settings.sync_legacy_mirrors();
                        }

                        if app.compare_settings.slots.len() < MAX_COMPARE_SLOTS
                            && ui.button(format!("+ 添加槽位 ({}/{MAX_COMPARE_SLOTS})", app.compare_settings.slots.len())).clicked()
                        {
                            let idx = app.compare_settings.slots.len();
                            let ns = CompareSlotState {
                                label: format!("Player {}", idx + 1),
                                ..Default::default()
                            };
                            app.compare_settings.slots.push(ns);
                            app.compare_settings.selected_slot_idx = idx;
                        }
                    });

                    ui.add_space(6.0);
                    ui.horizontal_wrapped(|ui| {
                        if ui.small_button("复制 #1 回放到全部槽位 (多皮肤对比)").clicked() {
                            if let Some(first) = app.compare_settings.slots.first().cloned() {
                                for s in app.compare_settings.slots.iter_mut().skip(1) {
                                    s.replay_path = first.replay_path.clone();
                                    s.beatmap_path = first.beatmap_path.clone();
                                    s.source = first.source.clone();
                                }
                                app.compare_settings.sync_legacy_mirrors();
                            }
                        }
                        if ui.small_button("批量添加本地 .osr").clicked() {
                            if let Some(files) = rfd::FileDialog::new()
                                .add_filter("osu! Replay", &["osr"])
                                .pick_files()
                            {
                                for path in files {
                                    let p_str = path.to_string_lossy().to_string();
                                    if let Some(empty) = app
                                        .compare_settings
                                        .slots
                                        .iter_mut()
                                        .find(|s| s.replay_path.trim().is_empty())
                                    {
                                        empty.replay_path = p_str;
                                    } else if app.compare_settings.slots.len() < MAX_COMPARE_SLOTS {
                                        let ns = CompareSlotState {
                                            label: format!("Slot {}", app.compare_settings.slots.len() + 1),
                                            replay_path: p_str,
                                            ..Default::default()
                                        };
                                        app.compare_settings.slots.push(ns);
                                    } else {
                                        break;
                                    }
                                }
                                app.compare_settings.sync_legacy_mirrors();
                            }
                        }
                        if ui.small_button("清空空白多余槽位").clicked() {
                            let mut kept: Vec<CompareSlotState> = app
                                .compare_settings
                                .slots
                                .iter()
                                .filter(|s| !s.replay_path.trim().is_empty())
                                .cloned()
                                .collect();
                            while kept.len() < 2 {
                                let ns = CompareSlotState {
                                    label: format!("Player {}", kept.len() + 1),
                                    ..Default::default()
                                };
                                kept.push(ns);
                            }
                            app.compare_settings.slots = kept;
                            app.compare_settings.selected_slot_idx = 0;
                            app.compare_settings.sync_legacy_mirrors();
                        }
                    });
                },
            );

            ui.add_space(8.0);

            // 2. Selected Slot Full Independent Editor + Interactive Preview
            let sel_idx = app
                .compare_settings
                .selected_slot_idx
                .min(app.compare_settings.slots.len().saturating_sub(1));
            let skins = app.available_skins.clone();
            let slot_accent = COMPARE_SLOT_COLORS[sel_idx % COMPARE_SLOT_COLORS.len()];
            let slot_labels: Vec<String> = app
                .compare_settings
                .slots
                .iter()
                .map(|s| s.label.clone())
                .collect();

            if is_wide {
                let col_gap = 10.0_f32;
                let editor_w = ((avail_w - col_gap) * 0.56).clamp(440.0, (avail_w - col_gap - 340.0).max(440.0));
                let prev_w = (avail_w - editor_w - col_gap).max(320.0);
                ui.horizontal_top(|ui| {
                    ui.spacing_mut().item_spacing.x = col_gap;
                    ui.allocate_ui_with_layout(
                        egui::vec2(editor_w, 0.0),
                        egui::Layout::top_down(egui::Align::LEFT),
                        |ui| {
                            ui.set_max_width(editor_w);
                            render_slot_editor_card(
                                ui,
                                pal,
                                sel_idx,
                                slot_accent,
                                &mut app.compare_settings.slots[sel_idx],
                                &skins,
                            );
                        },
                    );
                    ui.allocate_ui_with_layout(
                        egui::vec2(prev_w, 0.0),
                        egui::Layout::top_down(egui::Align::LEFT),
                        |ui| {
                            ui.set_max_width(prev_w);
                            render_composite_card(app, ui, pal, &slot_labels);
                        },
                    );
                });
            } else {
                render_slot_editor_card(
                    ui,
                    pal,
                    sel_idx,
                    slot_accent,
                    &mut app.compare_settings.slots[sel_idx],
                    &skins,
                );
                ui.add_space(8.0);
                render_composite_card(app, ui, pal, &slot_labels);
            }

            app.compare_settings.sync_legacy_mirrors();
        });
}

fn render_slot_editor_card(
    ui: &mut Ui,
    pal: &GlassPalette,
    idx: usize,
    accent: Color32,
    slot: &mut CompareSlotState,
    skins: &[crate::models::SkinSummary],
) {
    let title = format!("槽位 #{} 独立参数配置", idx + 1);
    widgets::glass_card(ui, pal, &title, accent, |ui| {
        // Replay
        ui.horizontal(|ui| {
            ui.label("回放 (.osr):");
            ui.add(
                egui::TextEdit::singleline(&mut slot.replay_path)
                    .hint_text("选择 .osr 或从「本地谱面库」点击 [+对比]")
                    .desired_width((ui.available_width() - 80.0).max(120.0)),
            );
            if ui.button("浏览").clicked() {
                if let Some(p) = rfd::FileDialog::new()
                    .add_filter("osu! Replay", &["osr"])
                    .pick_file()
                {
                    slot.replay_path = p.to_string_lossy().to_string();
                }
            }
        });

        // Skin
        ui.horizontal(|ui| {
            ui.label("独立皮肤:");
            let cur_skin_name = if slot.skin_path.is_empty() || slot.skin_path == "default" {
                "默认皮肤 (Default)".to_string()
            } else {
                skins
                    .iter()
                    .find(|s| s.path_or_id == slot.skin_path)
                    .map(|s| format!("[{}] {}", s.source, s.name))
                    .unwrap_or_else(|| {
                        std::path::Path::new(&slot.skin_path)
                            .file_name()
                            .map(|n| n.to_string_lossy().to_string())
                            .unwrap_or_else(|| slot.skin_path.clone())
                    })
            };

            egui::ComboBox::from_id_salt(format!("cmp_slot_skin_{idx}"))
                .selected_text(cur_skin_name)
                .width((ui.available_width() - 160.0).clamp(140.0, 290.0))
                .show_ui(ui, |ui| {
                    ui.selectable_value(&mut slot.skin_path, "default".to_string(), "默认皮肤 (Default)");
                    for sk in skins {
                        ui.selectable_value(
                            &mut slot.skin_path,
                            sk.path_or_id.clone(),
                            format!("[{}] {}", sk.source, sk.name),
                        );
                    }
                });

            if ui.small_button(".osk").clicked() {
                if let Some(p) = rfd::FileDialog::new()
                    .add_filter("osu! Skin", &["osk"])
                    .pick_file()
                {
                    slot.skin_path = p.to_string_lossy().to_string();
                }
            }
            if ui.small_button("目录").clicked() {
                if let Some(p) = rfd::FileDialog::new().pick_folder() {
                    slot.skin_path = p.to_string_lossy().to_string();
                }
            }
        });

        // Label + Source
        ui.horizontal_wrapped(|ui| {
            ui.label("角标标题:");
            ui.add(
                egui::TextEdit::singleline(&mut slot.label)
                    .hint_text("例如 Player · Skin")
                    .desired_width(160.0),
            );
            ui.label("客户端源:");
            egui::ComboBox::from_id_salt(format!("cmp_slot_src_{idx}"))
                .selected_text(match slot.source.as_str() {
                    "lazer" => "osu!lazer",
                    "stable" => "osu!stable",
                    _ => "自动",
                })
                .width(96.0)
                .show_ui(ui, |ui| {
                    ui.selectable_value(&mut slot.source, "auto".to_string(), "自动");
                    ui.selectable_value(&mut slot.source, "lazer".to_string(), "osu!lazer");
                    ui.selectable_value(&mut slot.source, "stable".to_string(), "osu!stable");
                });
        });

        ui.horizontal_wrapped(|ui| {
            ui.label("计分:");
            if widgets::segmented_pill_group(
                ui,
                pal,
                &mut slot.scoring_version,
                &[("auto", "跟随"), ("v1", "v1"), ("v2", "v2"), ("v3", "v3")],
            ) {
                slot.use_classic_scoring = slot.scoring_version == "v1";
            }
            ui.label("计分显示:")
                .on_hover_text("控制该槽位 HUD 分数显示制式（Mania ScoreV1 自动保持 100 万分直出）");
            widgets::segmented_pill_group(
                ui,
                pal,
                &mut slot.score_display_mode,
                &[("auto", "跟随"), ("standardised", "标准化"), ("classic", "经典")],
            );
        });

        ui.separator();

        // Independent visuals
        ui.scope(|ui| {
            ui.spacing_mut().slider_width = 104.0;
            ui.horizontal_wrapped(|ui| {
                ui.label("背景暗度:");
                let mut dim_pct = (slot.background_dim * 100.0).round();
                if ui.add(egui::Slider::new(&mut dim_pct, 0.0..=100.0).suffix("%")).changed() {
                    slot.background_dim = dim_pct / 100.0;
                }
                ui.label("模糊:");
                let mut blur_pct = (slot.background_blur * 100.0).round();
                if ui.add(egui::Slider::new(&mut blur_pct, 0.0..=100.0).suffix("%")).changed() {
                    slot.background_blur = blur_pct / 100.0;
                }
            });
            ui.horizontal_wrapped(|ui| {
                ui.label("Mania 流速:");
                ui.add(egui::Slider::new(&mut slot.mania_scroll_speed, 1.0..=40.0).fixed_decimals(1));
                ui.label("方向:");
                egui::ComboBox::from_id_salt(format!("cmp_slot_dir_{idx}"))
                    .selected_text(&slot.mania_scroll_direction)
                    .width(72.0)
                    .show_ui(ui, |ui| {
                        ui.selectable_value(&mut slot.mania_scroll_direction, "Down".to_string(), "Down");
                        ui.selectable_value(&mut slot.mania_scroll_direction, "Up".to_string(), "Up");
                    });
            });
        });

        ui.horizontal_wrapped(|ui| {
            ui.checkbox(&mut slot.show_storyboard_and_video, "背景视频/SB");
            ui.checkbox(&mut slot.lighten_during_breaks, "休息段变亮");
            ui.checkbox(&mut slot.use_beatmap_skins, "谱面皮肤");
            ui.checkbox(&mut slot.use_beatmap_colours, "谱面配色");
        });
        ui.horizontal_wrapped(|ui| {
            ui.checkbox(&mut slot.show_hud, "HUD");
            ui.checkbox(&mut slot.show_key_overlay, "按键统计");
            ui.checkbox(&mut slot.show_leaderboard, "排行榜");
            ui.checkbox(&mut slot.auto_skip_intro, "跳过前奏");
            ui.checkbox(&mut slot.show_results_screen, "结算界面");
        });
        if slot.show_results_screen {
            ui.horizontal_wrapped(|ui| {
                ui.label("结算风格:");
                widgets::segmented_pill_group(
                    ui,
                    pal,
                    &mut slot.results_screen_style,
                    &[("lazer", "osu!lazer"), ("stable", "osu!stable")],
                );
                if slot.results_screen_style != "stable" {
                    ui.checkbox(&mut slot.use_skinned_results_v2, "皮肤化结算V2");
                }
            });
        }

        ui.separator();

        // Independent audio (split cleanly so sliders never push right column off-screen)
        ui.scope(|ui| {
            ui.spacing_mut().slider_width = 100.0;
            ui.horizontal_wrapped(|ui| {
                ui.label("总音量:");
                let mut mv = (slot.master_volume * 100.0).round();
                if ui.add(egui::Slider::new(&mut mv, 0.0..=150.0).suffix("%")).changed() {
                    slot.master_volume = mv / 100.0;
                }
                ui.label("音乐:");
                let mut muv = (slot.music_volume * 100.0).round();
                if ui.add(egui::Slider::new(&mut muv, 0.0..=150.0).suffix("%")).changed() {
                    slot.music_volume = muv / 100.0;
                }
            });
            ui.horizontal_wrapped(|ui| {
                ui.label("打击音:");
                let mut kv = (slot.keysound_volume * 100.0).round();
                if ui.add(egui::Slider::new(&mut kv, 0.0..=150.0).suffix("%")).changed() {
                    slot.keysound_volume = kv / 100.0;
                }
                ui.checkbox(&mut slot.use_beatmap_hitsounds, "谱面自带打击音");
                ui.label("偏移:");
                ui.add(egui::DragValue::new(&mut slot.audio_offset_ms).range(-250.0..=250.0).suffix(" ms"));
            });
        });

        ui.separator();

        // Independent Tosu overlay toggle + theme override
        ui.horizontal_wrapped(|ui| {
            ui.checkbox(&mut slot.enable_tosu_overlay, "启用 Tosu 插件叠加");
            if slot.enable_tosu_overlay {
                ui.label("独立主题:");
                let override_opts = [
                    ("", "继承全局"),
                    ("argon_lazer", "Argon Lazer"),
                    ("acrylic_pill", "Acrylic Pill"),
                    ("tosu_minimal", "Minimal"),
                    ("stream_dock", "Stream Dock"),
                    ("sakura_glass", "Sakura"),
                    ("neon_cyber", "Neon Cyber"),
                    ("clean_light", "Clean Light"),
                ];
                let cur = override_opts
                    .iter()
                    .find(|(k, _)| *k == slot.tosu_theme_override)
                    .map(|(_, l)| *l)
                    .unwrap_or("继承全局");
                egui::ComboBox::from_id_salt(format!("cmp_slot_tosu_{idx}"))
                    .selected_text(cur)
                    .width(120.0)
                    .show_ui(ui, |ui| {
                        for (k, l) in override_opts {
                            ui.selectable_value(&mut slot.tosu_theme_override, k.to_string(), l);
                        }
                    });
            }
        });
    });
}

fn render_composite_card(
    app: &mut OsuReplayStudioApp,
    ui: &mut Ui,
    pal: &GlassPalette,
    slot_labels: &[String],
) {
    widgets::glass_card(ui, pal, "同屏布局预览与合成设置", pal.accent, |ui| {
        ui.label(
            RichText::new("点击预览格子可直接切换编辑对应槽位")
                .size(11.5)
                .color(pal.text_muted),
        );
        widgets::draw_compare_layout_preview(
            ui,
            pal,
            &app.compare_settings.layout,
            slot_labels,
            app.compare_settings.show_divider,
            app.config.width,
            app.config.height,
            &mut app.compare_settings.selected_slot_idx,
        );

        ui.add_space(6.0);
        ui.horizontal_wrapped(|ui| {
            ui.label("布局:");
            let cur_lbl = COMPARE_LAYOUTS
                .iter()
                .find(|(k, _)| *k == app.compare_settings.layout)
                .map(|(_, l)| *l)
                .unwrap_or("智能自适应网格");
            egui::ComboBox::from_id_salt("cmp_layout_combo")
                .selected_text(cur_lbl)
                .width(210.0)
                .show_ui(ui, |ui| {
                    for (k, l) in COMPARE_LAYOUTS {
                        ui.selectable_value(&mut app.compare_settings.layout, k.to_string(), l);
                    }
                });
        });

        ui.horizontal_wrapped(|ui| {
            ui.label("格子适配:");
            egui::ComboBox::from_id_salt("cmp_fit_combo")
                .selected_text(if app.compare_settings.cell_fit_mode == "keep_16_9" {
                    "保持 16:9 完整画幅"
                } else {
                    "铺满各自格子"
                })
                .width(150.0)
                .show_ui(ui, |ui| {
                    ui.selectable_value(&mut app.compare_settings.cell_fit_mode, "fill".to_string(), "铺满各自格子");
                    ui.selectable_value(&mut app.compare_settings.cell_fit_mode, "keep_16_9".to_string(), "保持 16:9 完整画幅");
                });
        });

        ui.horizontal_wrapped(|ui| {
            ui.label("音轨:");
            let n = app.compare_settings.slots.len();
            let cur_audio = match app.compare_settings.audio_source.as_str() {
                "mix_all" => "全部混合叠加".to_string(),
                "mix_stereo" => "双声道奇偶分离".to_string(),
                s if s.starts_with("slot_") => {
                    let i = s[5..].parse::<usize>().unwrap_or(0);
                    format!("仅槽位 #{}", i + 1)
                }
                _ => "仅槽位 #1".to_string(),
            };
            egui::ComboBox::from_id_salt("cmp_audio_combo")
                .selected_text(cur_audio)
                .width(160.0)
                .show_ui(ui, |ui| {
                    for i in 0..n {
                        ui.selectable_value(
                            &mut app.compare_settings.audio_source,
                            format!("slot_{i}"),
                            format!("仅槽位 #{}", i + 1),
                        );
                    }
                    ui.selectable_value(&mut app.compare_settings.audio_source, "mix_all".to_string(), "全部混合叠加");
                    ui.selectable_value(&mut app.compare_settings.audio_source, "mix_stereo".to_string(), "双声道奇偶分离");
                });

            ui.label("并发:");
            egui::ComboBox::from_id_salt("cmp_parallel_combo")
                .selected_text(match app.compare_settings.max_parallel {
                    0 => "自动".to_string(),
                    k => format!("{k} 路"),
                })
                .width(74.0)
                .show_ui(ui, |ui| {
                    ui.selectable_value(&mut app.compare_settings.max_parallel, 0, "自动");
                    for k in [1_u32, 2, 3, 4] {
                        ui.selectable_value(&mut app.compare_settings.max_parallel, k, format!("{k} 路"));
                    }
                });
        });

        ui.checkbox(&mut app.compare_settings.show_divider, "显示分隔线/画中画边框");

        ui.horizontal(|ui| {
            ui.label("文件名:");
            ui.add(
                egui::TextEdit::singleline(&mut app.compare_settings.output_filename)
                    .desired_width((ui.available_width() - 96.0).clamp(110.0, 220.0)),
            );
            ui.label(format!(".{}", app.output_ext));
        });

        ui.add_space(6.0);
        let ready = app.compare_settings.slots.len() >= 2
            && app.compare_settings.slots.iter().all(|s| !s.replay_path.trim().is_empty())
            && !app.is_rendering;

        let btn = egui::Button::new(
            RichText::new(format!("开始渲染 {} 路同屏对比", app.compare_settings.slots.len()))
                .strong()
                .size(14.0)
                .color(Color32::WHITE),
        )
        .fill(if ready { pal.accent } else { Color32::from_rgb(75, 80, 98) })
        .min_size(egui::vec2(200.0, 34.0));

        ui.horizontal(|ui| {
            if ui.add_enabled(ready, btn).clicked() {
                app.start_compare_render();
            }
            if app.is_rendering && ui.button("取消").clicked() {
                app.cancel_all_renders();
            }
        });

        if app.is_rendering {
            ui.add_space(6.0);
            let frac = (app.render_frame as f32 / app.render_est_total_frames.max(1) as f32).clamp(0.0, 1.0);
            widgets::draw_vector_progress_bar(
                ui,
                pal,
                frac,
                &format!("{} ({:.1}%)", app.render_status_text, frac * 100.0),
                pal.accent,
            );
        }
    });
}
