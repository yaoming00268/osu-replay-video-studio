use egui::{RichText, ScrollArea, Ui};

use crate::app::OsuReplayStudioApp;
use crate::models::TosuOverlayConfig;
use crate::ui::{
    theme::{self, GlassPalette},
    widgets,
};

const TOSU_THEMES: [(&str, &str); 7] = [
    ("argon_lazer", "Lazer Argon 竞技风 (默认推荐)"),
    ("acrylic_pill", "社区圆润毛玻璃 (Acrylic Pill)"),
    ("tosu_minimal", "透明悬浮极简 (Streamer Minimal)"),
    ("stream_dock", "主播紧凑信息条 (Stream Dock)"),
    ("sakura_glass", "樱雾柔粉 (Sakura Glass)"),
    ("neon_cyber", "赛博霓虹 (Neon Cyber)"),
    ("clean_light", "晴空浅色 (Clean Light)"),
];

const TOSU_FONTS: [(&str, &str); 4] = [
    ("torus", "Torus (osu!lazer 默认)"),
    ("torus_alternate", "Torus Alternate (圆润数字)"),
    ("inter", "Inter (极简无衬线)"),
    ("venera", "Venera (科幻硬朗)"),
];

const WIDGET_NAMES: [&str; 7] = [
    "段位与难度",
    "UR 误差条",
    "实时 PP 判定",
    "难度密度曲线",
    "KPS 按键速率",
    "实时段位监控",
    "自定义键位显示",
];

pub fn render_plugins_page(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    let vw = app.config.width;
    let vh = app.config.height;
    let selected_widget = &mut app.selected_tosu_widget;

    let tosu = app
        .config
        .tosu_overlay
        .get_or_insert_with(TosuOverlayConfig::default);

    ScrollArea::vertical()
        .id_salt("plugins_page_scroll")
        .auto_shrink([false, false])
        .show(ui, |ui| {
            let avail_w = ui.available_width();
            let is_wide = avail_w >= 960.0;

            // Top Master & Interactive Drag-and-Drop Canvas Card
            widgets::glass_card(
                ui,
                pal,
                "Tosu 风格实时渲染插件引擎 (社区主题 · 直接拖拽定位 · 视频比例自适应)",
                theme::ACCENT_VIOLET,
                |ui| {
                    let draw_master_controls = |ui: &mut Ui, tosu: &mut TosuOverlayConfig| {
                        ui.horizontal_wrapped(|ui| {
                            ui.checkbox(
                                &mut tosu.enabled,
                                RichText::new("启用 Tosu 插件渲染叠加").strong().size(14.5),
                            );
                            if ui.small_button("恢复默认").clicked() {
                                let was_enabled = tosu.enabled;
                                *tosu = TosuOverlayConfig {
                                    enabled: was_enabled,
                                    ..Default::default()
                                };
                            }
                        });

                        ui.add_space(4.0);
                        ui.horizontal_wrapped(|ui| {
                            ui.label("快速自适应预设:");
                            if ui.small_button("默认均衡").clicked() {
                                tosu.use_normalized_positions = true;
                                tosu.dan_norm_x = 0.11; tosu.dan_norm_y = 0.22;
                                tosu.ur_norm_x = 0.50; tosu.ur_norm_y = 0.94;
                                tosu.pp_norm_x = 0.89; tosu.pp_norm_y = 0.84;
                                tosu.strain_norm_x = 0.11; tosu.strain_norm_y = 0.87;
                                tosu.kps_norm_x = 0.91; tosu.kps_norm_y = 0.22;
                            }
                            if ui.small_button("竖屏 9:16 适配").clicked() {
                                tosu.use_normalized_positions = true;
                                tosu.dan_norm_x = 0.50; tosu.dan_norm_y = 0.08;
                                tosu.kps_norm_x = 0.50; tosu.kps_norm_y = 0.15;
                                tosu.strain_norm_x = 0.50; tosu.strain_norm_y = 0.78;
                                tosu.pp_norm_x = 0.50; tosu.pp_norm_y = 0.86;
                                tosu.ur_norm_x = 0.50; tosu.ur_norm_y = 0.94;
                            }
                            if ui.small_button("Mania 左右对称").clicked() {
                                tosu.use_normalized_positions = true;
                                tosu.dan_norm_x = 0.12; tosu.dan_norm_y = 0.22;
                                tosu.strain_norm_x = 0.12; tosu.strain_norm_y = 0.86;
                                tosu.kps_norm_x = 0.88; tosu.kps_norm_y = 0.22;
                                tosu.pp_norm_x = 0.88; tosu.pp_norm_y = 0.86;
                                tosu.ur_norm_x = 0.50; tosu.ur_norm_y = 0.94;
                            }
                            if ui.small_button("底栏极简").clicked() {
                                tosu.use_normalized_positions = true;
                                tosu.strain_norm_x = 0.16; tosu.strain_norm_y = 0.93;
                                tosu.ur_norm_x = 0.50; tosu.ur_norm_y = 0.93;
                                tosu.pp_norm_x = 0.84; tosu.pp_norm_y = 0.93;
                                tosu.dan_norm_x = 0.12; tosu.dan_norm_y = 0.22;
                                tosu.kps_norm_x = 0.90; tosu.kps_norm_y = 0.22;
                            }
                        });

                        ui.add_space(6.0);
                        ui.horizontal(|ui| {
                            ui.label("社区风格主题:");
                            let cur = TOSU_THEMES
                                .iter()
                                .find(|(k, _)| *k == tosu.theme)
                                .map(|(_, l)| *l)
                                .unwrap_or("Lazer Argon 竞技风 (默认推荐)");
                            egui::ComboBox::from_id_salt("tosu_theme_combo")
                                .selected_text(cur)
                                .width(230.0)
                                .show_ui(ui, |ui| {
                                    for (k, l) in TOSU_THEMES {
                                        ui.selectable_value(&mut tosu.theme, k.to_string(), l);
                                    }
                                });
                        });

                        ui.horizontal(|ui| {
                            ui.label("组件字体:");
                            let cur_font = TOSU_FONTS
                                .iter()
                                .find(|(k, _)| *k == tosu.font_family)
                                .map(|(_, l)| *l)
                                .unwrap_or("Torus (osu!lazer 默认)");
                            egui::ComboBox::from_id_salt("tosu_font_combo")
                                .selected_text(cur_font)
                                .width(230.0)
                                .show_ui(ui, |ui| {
                                    for (k, l) in TOSU_FONTS {
                                        ui.selectable_value(&mut tosu.font_family, k.to_string(), l);
                                    }
                                });
                        });

                        ui.add_space(4.0);
                        ui.horizontal_wrapped(|ui| {
                            ui.label("快捷开关:");
                            let mut toggle_chip = |label: &str, flag: &mut bool| {
                                let prefix = if *flag { "● " } else { "○ " };
                                if ui.selectable_label(*flag, format!("{prefix}{label}")).clicked() {
                                    *flag = !*flag;
                                }
                            };
                            toggle_chip("段位", &mut tosu.show_dan_difficulty);
                            toggle_chip("UR", &mut tosu.show_ur_overlay);
                            toggle_chip("PP", &mut tosu.show_pp_counter);
                            toggle_chip("曲线", &mut tosu.show_strain_graph);
                            toggle_chip("KPS", &mut tosu.show_kps_counter);
                            toggle_chip("实时段位", &mut tosu.show_live_dan);
                            toggle_chip("键位", &mut tosu.show_key_overlay_widget);
                            if ui.small_button("全显").clicked() {
                                tosu.show_dan_difficulty = true;
                                tosu.show_ur_overlay = true;
                                tosu.show_pp_counter = true;
                                tosu.show_strain_graph = true;
                                tosu.show_kps_counter = true;
                                tosu.show_live_dan = true;
                                tosu.show_key_overlay_widget = true;
                            }
                            if ui.small_button("全隐").clicked() {
                                tosu.show_dan_difficulty = false;
                                tosu.show_ur_overlay = false;
                                tosu.show_pp_counter = false;
                                tosu.show_strain_graph = false;
                                tosu.show_kps_counter = false;
                                tosu.show_live_dan = false;
                                tosu.show_key_overlay_widget = false;
                            }
                        });

                        ui.add_space(4.0);
                        ui.horizontal(|ui| {
                            ui.label("全局缩放:");
                            ui.add(egui::Slider::new(&mut tosu.scale, 0.55..=1.6).fixed_decimals(2).suffix("x"));
                        });
                        ui.horizontal(|ui| {
                            ui.label("整体不透明度:");
                            let mut op_pct = (tosu.opacity * 100.0).round();
                            if ui.add(egui::Slider::new(&mut op_pct, 20.0..=100.0).suffix("%")).changed() {
                                tosu.opacity = op_pct / 100.0;
                            }
                        });
                        ui.horizontal(|ui| {
                            ui.label("卡片背景透明:");
                            let mut bg_pct = (tosu.card_bg_opacity * 100.0).round();
                            if ui.add(egui::Slider::new(&mut bg_pct, 0.0..=100.0).suffix("%")).changed() {
                                tosu.card_bg_opacity = bg_pct / 100.0;
                            }
                        });
                        ui.horizontal_wrapped(|ui| {
                            ui.label("全局边框透明:");
                            let mut bd_pct = (tosu.border_opacity * 100.0).round();
                            if ui.add(egui::Slider::new(&mut bd_pct, 0.0..=100.0).suffix("%")).changed() {
                                tosu.border_opacity = bd_pct / 100.0;
                            }
                            if tosu.has_any_border_override()
                                && ui
                                    .small_button("同步到全部组件")
                                    .on_hover_text("清除所有组件的独立边框覆盖，统一跟随全局边框透明度")
                                    .clicked()
                            {
                                tosu.clear_all_border_overrides();
                            }
                        });
                        ui.horizontal(|ui| {
                            ui.label("卡片圆角半径:");
                            ui.add(egui::Slider::new(&mut tosu.corner_radius, 0.0..=24.0).fixed_decimals(0).suffix("px"));
                        });
                        ui.checkbox(&mut tosu.use_normalized_positions, "按视频比例自适应定位 (切换 16:9 / 9:16 / 4:3 自动保持相对位置)");

                        ui.add_space(3.0);
                        ui.label(
                            RichText::new("操作提示：在右侧画布中直接拖拽任意组件即可调整位置（自动磁吸对齐；按住 Shift 自由微调）。")
                                .size(11.5)
                                .color(pal.text_muted),
                        );
                    };

                    if is_wide {
                        let inner_w = ui.available_width();
                        let col_gap = 12.0_f32;
                        let preview_w = ((inner_w - col_gap) * 0.45).clamp(320.0, 520.0);
                        let ctrl_w = (inner_w - preview_w - col_gap).max(280.0);
                        ui.horizontal_top(|ui| {
                            ui.spacing_mut().item_spacing.x = col_gap;
                            ui.allocate_ui_with_layout(
                                egui::vec2(ctrl_w, 0.0),
                                egui::Layout::top_down(egui::Align::LEFT),
                                |ui| {
                                    ui.set_max_width(ctrl_w);
                                    draw_master_controls(ui, tosu);
                                },
                            );
                            ui.allocate_ui_with_layout(
                                egui::vec2(preview_w, 0.0),
                                egui::Layout::top_down(egui::Align::LEFT),
                                |ui| {
                                    ui.set_max_width(preview_w);
                                    let sel_lbl = (*selected_widget)
                                        .and_then(|idx| WIDGET_NAMES.get(idx).copied())
                                        .unwrap_or("未选中（点击组件拖拽，点空白取消）");
                                    ui.label(
                                        RichText::new(format!("交互式拖拽布局预览 · 当前选中: {sel_lbl}"))
                                            .size(12.0)
                                            .color(pal.text_muted),
                                    );
                                    widgets::draw_tosu_layout_preview(ui, pal, tosu, vw, vh, selected_widget);
                                },
                            );
                        });
                    } else {
                        draw_master_controls(ui, tosu);
                        ui.add_space(8.0);
                        widgets::draw_tosu_layout_preview(ui, pal, tosu, vw, vh, selected_widget);
                    }
                },
            );

            ui.add_space(8.0);

            // Individual Plugin Cards (2-column adaptive grid)
            let render_col_a = |ui: &mut Ui, tosu: &mut TosuOverlayConfig, sel: &mut Option<usize>| {
                widgets::glass_card(ui, pal, "1. 谱面段位与难度面板 (Dan, LN Dan & Pattern Analysis)", theme::ACCENT_PINK, |ui| {
                    ui.horizontal(|ui| {
                        ui.checkbox(&mut tosu.show_dan_difficulty, "显示段位/星级/BPM/NPS/键型面板");
                        if ui.small_button("选中定位").clicked() { *sel = Some(0); }
                    });
                    ui.add_enabled_ui(tosu.show_dan_difficulty, |ui| {
                        ui.horizontal_wrapped(|ui| {
                            ui.checkbox(&mut tosu.show_ln_dan, "显示 LN 段位 (4K/6K/7K LN Dan)");
                            ui.add_enabled(
                                tosu.show_ln_dan,
                                egui::Checkbox::new(&mut tosu.always_show_ln_dan, "始终显示 LN 段位 (低 LN 占比也显示)"),
                            );
                        });
                        ui.horizontal_wrapped(|ui| {
                            ui.checkbox(&mut tosu.show_pattern_analysis, "显示键型分析 (RC/LN 键型与 BPM 占比)");
                            ui.checkbox(&mut tosu.show_sunny_sr, "显示 SunnyXxy 社区星数 (SSR / LN★)");
                            ui.checkbox(&mut tosu.extended_dan_range, "扩展段位范围 (Extended)");
                        });
                    });
                    ui.label(
                        RichText::new("算法来源：SunnyXxy Star-Rating-Rebirth + 社区开源 osumania_map_analyser（支持 4K/6K/7K RC/LN 段位、5 档难度程度 low~high、键型聚类与 SV/Vibro 识别）。")
                            .size(11.0)
                            .color(pal.text_muted),
                    );
                    let global_bd = tosu.border_opacity;
                    render_norm_controls(ui, "dan", &mut tosu.dan_norm_x, &mut tosu.dan_norm_y, &mut tosu.dan_opacity, &mut tosu.dan_scale, &mut tosu.dan_border_opacity, global_bd);
                    ui.horizontal(|ui| {
                        ui.label("自定义段位文字:");
                        let mut custom = tosu.custom_dan_label.clone().unwrap_or_default();
                        if ui
                            .add(
                                egui::TextEdit::singleline(&mut custom)
                                    .hint_text("留空=自动识别 (如 Reform 10 mid/high)")
                                    .desired_width((ui.available_width() - 108.0).clamp(140.0, 360.0)),
                            )
                            .changed()
                        {
                            tosu.custom_dan_label = if custom.trim().is_empty() { None } else { Some(custom) };
                        }
                    });
                });

                ui.add_space(8.0);

                widgets::glass_card(ui, pal, "2. UR 与击打误差监控 (UR & Hit Error Bar)", theme::ACCENT_CYAN, |ui| {
                    ui.horizontal_wrapped(|ui| {
                        ui.checkbox(&mut tosu.show_ur_overlay, "显示实时 UR / cvUR / 平均延迟");
                        ui.checkbox(&mut tosu.show_hit_error_bar, "显示彩色误差条");
                        if ui.small_button("选中定位").clicked() { *sel = Some(1); }
                    });
                    let global_bd = tosu.border_opacity;
                    render_norm_controls(ui, "ur", &mut tosu.ur_norm_x, &mut tosu.ur_norm_y, &mut tosu.ur_opacity, &mut tosu.ur_scale, &mut tosu.ur_border_opacity, global_bd);
                });

                ui.add_space(8.0);

                widgets::glass_card(ui, pal, "5. 实时按键速率 (KPS Monitor)", theme::ACCENT_AMBER, |ui| {
                    ui.horizontal(|ui| {
                        ui.checkbox(&mut tosu.show_kps_counter, "显示实时 KPS / 峰值 / 总击打数");
                        if ui.small_button("选中定位").clicked() { *sel = Some(4); }
                    });
                    let global_bd = tosu.border_opacity;
                    render_norm_controls(ui, "kps", &mut tosu.kps_norm_x, &mut tosu.kps_norm_y, &mut tosu.kps_opacity, &mut tosu.kps_scale, &mut tosu.kps_border_opacity, global_bd);
                });

                ui.add_space(8.0);

                widgets::glass_card(ui, pal, "6. 实时段位监控 (Live Dan)", theme::ACCENT_CYAN, |ui| {
                    ui.horizontal(|ui| {
                        ui.checkbox(&mut tosu.show_live_dan, "显示全曲实时 RC/LN 段位与难度走势");
                        if ui.small_button("选中定位").clicked() { *sel = Some(5); }
                    });
                    ui.add_enabled_ui(tosu.show_live_dan, |ui| {
                        ui.horizontal(|ui| {
                            ui.label("滑动窗口:");
                            ui.add(
                                egui::Slider::new(&mut tosu.live_dan_window_seconds, 2.0..=12.0)
                                    .fixed_decimals(1)
                                    .suffix(" 秒"),
                            );
                        });
                    });
                    ui.label(
                        RichText::new("按窗口内加权第 90 百分位 Sunny 难度实时映射段位，支持 sparkline 播放指针。")
                            .size(11.0)
                            .color(pal.text_muted),
                    );
                    let global_bd = tosu.border_opacity;
                    render_norm_controls(ui, "live_dan", &mut tosu.live_dan_norm_x, &mut tosu.live_dan_norm_y, &mut tosu.live_dan_opacity, &mut tosu.live_dan_scale, &mut tosu.live_dan_border_opacity, global_bd);
                });
            };

            let render_col_b = |ui: &mut Ui, tosu: &mut TosuOverlayConfig, sel: &mut Option<usize>| {
                widgets::glass_card(ui, pal, "3. 实时 PP 与判定统计 (Live PP & Hit Counter)", theme::ACCENT_GREEN, |ui| {
                    ui.horizontal_wrapped(|ui| {
                        ui.checkbox(&mut tosu.show_pp_counter, "显示实时 PP / FC PP");
                        ui.checkbox(&mut tosu.show_hit_counts, "显示分色判定计数");
                        if ui.small_button("选中定位").clicked() { *sel = Some(2); }
                    });
                    let global_bd = tosu.border_opacity;
                    render_norm_controls(ui, "pp", &mut tosu.pp_norm_x, &mut tosu.pp_norm_y, &mut tosu.pp_opacity, &mut tosu.pp_scale, &mut tosu.pp_border_opacity, global_bd);
                });

                ui.add_space(8.0);

                widgets::glass_card(ui, pal, "4. 实时难度密度曲线 (Strain / Density Graph)", theme::ACCENT_VIOLET, |ui| {
                    ui.horizontal(|ui| {
                        ui.checkbox(&mut tosu.show_strain_graph, "显示全曲密度分布与播放指针");
                        if ui.small_button("选中定位").clicked() { *sel = Some(3); }
                    });
                    let global_bd = tosu.border_opacity;
                    render_norm_controls(ui, "strain", &mut tosu.strain_norm_x, &mut tosu.strain_norm_y, &mut tosu.strain_opacity, &mut tosu.strain_scale, &mut tosu.strain_border_opacity, global_bd);
                });

                ui.add_space(8.0);

                widgets::glass_card(ui, pal, "7. 自定义键位与 KPS 显示 (Key Overlay)", theme::ACCENT_PINK, |ui| {
                    ui.horizontal(|ui| {
                        ui.checkbox(&mut tosu.show_key_overlay_widget, "启用自定义键位与滚动按键轨迹组件");
                        if ui.small_button("选中定位").clicked() { *sel = Some(6); }
                    });
                    ui.add_enabled_ui(tosu.show_key_overlay_widget, |ui| {
                        ui.horizontal(|ui| {
                            ui.label("键位标签:");
                            ui.add(
                                egui::TextEdit::singleline(&mut tosu.key_overlay_keys)
                                    .hint_text("逗号或空格分隔，如 D,F,J,K")
                                    .desired_width((ui.available_width() - 80.0).clamp(160.0, 260.0)),
                            );
                        });
                        ui.horizontal_wrapped(|ui| {
                            ui.label("预设:");
                            for (lbl, preset) in [
                                ("4K DFJK", "D,F,J,K"),
                                ("4K ASKL", "A,S,K,L"),
                                ("4K ZX./", "Z,X,.,/"),
                                ("7K SDF SPC JKL", "S,D,F,SPC,J,K,L"),
                                ("Std ZX", "Z,X"),
                                ("Taiko DFJK", "D,F,J,K"),
                            ] {
                                if ui.small_button(lbl).clicked() {
                                    tosu.key_overlay_keys = preset.to_string();
                                }
                            }
                        });
                        ui.horizontal_wrapped(|ui| {
                            ui.checkbox(&mut tosu.key_overlay_show_trails, "滚动按键轨迹");
                            ui.checkbox(&mut tosu.key_overlay_show_kps, "显示 Live/Peak/Avg KPS 与总数");
                        });
                    });
                    let global_bd = tosu.border_opacity;
                    render_norm_controls(ui, "key_ov", &mut tosu.key_overlay_norm_x, &mut tosu.key_overlay_norm_y, &mut tosu.key_overlay_opacity, &mut tosu.key_overlay_scale, &mut tosu.key_overlay_border_opacity, global_bd);
                });
            };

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
                            render_col_a(ui, tosu, selected_widget);
                        },
                    );
                    ui.allocate_ui_with_layout(
                        egui::vec2(col_w, 0.0),
                        egui::Layout::top_down(egui::Align::LEFT),
                        |ui| {
                            ui.set_max_width(col_w);
                            render_col_b(ui, tosu, selected_widget);
                        },
                    );
                });
            } else {
                render_col_a(ui, tosu, selected_widget);
                ui.add_space(8.0);
                render_col_b(ui, tosu, selected_widget);
            }
        });
}

#[allow(clippy::too_many_arguments)]
fn render_norm_controls(
    ui: &mut Ui,
    _id: &str,
    nx: &mut f32,
    ny: &mut f32,
    op: &mut f64,
    scale: &mut f64,
    border_override: &mut Option<f64>,
    global_border: f64,
) {
    ui.scope(|ui| {
        ui.spacing_mut().slider_width = 104.0;

        ui.horizontal_wrapped(|ui| {
            ui.label("X%:");
            let mut x_pct = (*nx * 100.0).clamp(0.0, 100.0);
            if ui.add(egui::DragValue::new(&mut x_pct).range(0.0..=100.0).speed(0.5).suffix("%")).changed() {
                *nx = x_pct / 100.0;
            }
            ui.label("Y%:");
            let mut y_pct = (*ny * 100.0).clamp(0.0, 100.0);
            if ui.add(egui::DragValue::new(&mut y_pct).range(0.0..=100.0).speed(0.5).suffix("%")).changed() {
                *ny = y_pct / 100.0;
            }
            ui.label("独立大小:");
            if ui.add(egui::Slider::new(scale, 0.5..=2.0).fixed_decimals(2).suffix("x")).changed() {
                *scale = scale.clamp(0.4, 2.5);
            }
        });

        ui.horizontal_wrapped(|ui| {
            ui.label("独立透明:");
            let mut op_pct = (*op * 100.0).round().clamp(15.0, 100.0);
            if ui.add(egui::Slider::new(&mut op_pct, 15.0..=100.0).suffix("%")).changed() {
                *op = op_pct / 100.0;
            }
            ui.label("独立边框:");
            let effective_bd = border_override.unwrap_or(global_border).clamp(0.0, 1.0);
            let mut bd_pct = (effective_bd * 100.0).round();
            if ui
                .add(egui::Slider::new(&mut bd_pct, 0.0..=100.0).suffix("%"))
                .on_hover_text("独立控制该组件边框透明度（即使全局为 0% 也可单独开启，或全局开启时单独隐藏）")
                .changed()
            {
                *border_override = Some((bd_pct / 100.0).clamp(0.0, 1.0));
            }
            if border_override.is_some() {
                if ui.small_button("跟随全局").clicked() {
                    *border_override = None;
                }
            } else {
                ui.label(
                    RichText::new(format!("(全局 {:.0}%)", global_border.clamp(0.0, 1.0) * 100.0))
                        .size(11.0)
                        .color(ui.visuals().weak_text_color()),
                );
            }
        });
    });
}
