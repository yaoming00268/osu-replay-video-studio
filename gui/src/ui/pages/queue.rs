use egui::{Color32, RichText, ScrollArea, Ui};

use crate::app::OsuReplayStudioApp;
use crate::models::QueueItemStatus;
use crate::system_monitor::compute_recommended_concurrency;
use crate::ui::{
    theme::{self, GlassPalette},
    widgets,
};

pub fn render_queue_page(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    ScrollArea::vertical()
        .id_salt("queue_page_scroll")
        .auto_shrink([false, false])
        .show(ui, |ui| {
            // 1. Hardware Telemetry & Concurrency Control Card
            widgets::glass_card(ui, pal, "批量渲染引擎与实时硬件并发调度", theme::ACCENT_CYAN, |ui| {
                let rec = compute_recommended_concurrency(
                    &app.sys_resources,
                    app.config.width,
                    app.config.height,
                    &app.config.turbo_backend,
                );

                ui.horizontal_wrapped(|ui| {
                    ui.label("速度模式:");
                    widgets::segmented_pill_group(
                        ui,
                        pal,
                        &mut app.config.render_speed_mode,
                        &[
                            ("turbo", "⚡ 急速并行 (Turbo)"),
                            ("balanced", "● 均衡单任务"),
                            ("low", "🌙 低占用后台"),
                        ],
                    );
                });

                ui.add_space(3.0);
                ui.horizontal_wrapped(|ui| {
                    ui.label("计分规则:");
                    if widgets::segmented_pill_group(
                        ui,
                        pal,
                        &mut app.config.scoring_version,
                        &[
                            ("auto", "跟随回放"),
                            ("v1", "v1 (ScoreV1)"),
                            ("v2", "v2 (ScoreV2)"),
                            ("v3", "v3 (lazer)"),
                        ],
                    ) {
                        app.config.use_classic_scoring = app.config.scoring_version == "v1";
                    }
                    ui.label("计分显示:")
                        .on_hover_text("控制游戏内 HUD 分数显示制式（Mania ScoreV1 自动保持 100 万分直出）");
                    widgets::segmented_pill_group(
                        ui,
                        pal,
                        &mut app.config.score_display_mode,
                        &[
                            ("auto", "跟随规则"),
                            ("standardised", "标准化 (100万)"),
                            ("classic", "经典 (Classic)"),
                        ],
                    );
                });

                if app.config.render_speed_mode == "turbo" {
                    ui.add_space(3.0);
                    ui.horizontal_wrapped(|ui| {
                        ui.label("加速后端:");
                        widgets::segmented_pill_group(
                            ui,
                            pal,
                            &mut app.config.turbo_backend,
                            &[("gpu", "GPU 硬件编码"), ("cpu_multi", "CPU 全核多线程")],
                        );

                        ui.separator();
                        let conc_lbl = if app.config.turbo_max_concurrent == 0 {
                            format!("并发: 自动 ({rec})")
                        } else {
                            format!("并发: {}", app.config.turbo_max_concurrent)
                        };
                        egui::ComboBox::from_id_salt("queue_conc_combo")
                            .selected_text(conc_lbl)
                            .width(118.0)
                            .show_ui(ui, |ui| {
                                ui.selectable_value(
                                    &mut app.config.turbo_max_concurrent,
                                    0,
                                    format!("自动自适应 ({rec})"),
                                );
                                for n in 1..=6 {
                                    ui.selectable_value(
                                        &mut app.config.turbo_max_concurrent,
                                        n,
                                        format!("{n} 个并行"),
                                    );
                                }
                            });
                    });
                }

                ui.add_space(4.0);
                ui.horizontal_wrapped(|ui| {
                    ui.label(
                        RichText::new(format!("硬件状态: {}", app.sys_resources.short_summary()))
                            .size(12.0)
                            .color(pal.accent_secondary),
                    )
                    .on_hover_text(app.sys_resources.tooltip_text());

                    if let Some(wait) = &app.resource_wait_reason {
                        widgets::badge_pill(
                            ui,
                            wait,
                            Color32::from_rgba_unmultiplied(255, 196, 87, 45),
                            theme::ACCENT_AMBER,
                        );
                    }
                });

                ui.add_space(6.0);
                let pending = app
                    .queue_items
                    .iter()
                    .filter(|i| matches!(i.status, QueueItemStatus::Pending | QueueItemStatus::Failed(_)))
                    .count();
                let done = app
                    .queue_items
                    .iter()
                    .filter(|i| matches!(i.status, QueueItemStatus::Completed))
                    .count();

                ui.horizontal_wrapped(|ui| {
                    let start_btn = egui::Button::new(
                        RichText::new(format!("▶ 开始批量导出 ({pending} 待处理)"))
                            .strong()
                            .color(Color32::WHITE),
                    )
                    .fill(if pending > 0 && !app.is_rendering {
                        pal.accent
                    } else {
                        Color32::from_rgb(75, 80, 98)
                    })
                    .min_size(egui::vec2(180.0, 32.0));

                    if ui.add_enabled(pending > 0 && !app.is_rendering, start_btn).clicked() {
                        app.start_queue_render();
                    }

                    if app.is_rendering && ui.button("■ 停止全部任务").clicked() {
                        app.cancel_all_renders();
                    }

                    if ui.button("+ 添加 .osr 文件").clicked() {
                        if let Some(files) = rfd::FileDialog::new()
                            .add_filter("osu! Replays", &["osr"])
                            .pick_files()
                        {
                            for f in files {
                                app.add_file_to_queue(f.to_string_lossy().to_string(), "auto".to_string());
                            }
                        }
                    }

                    if done > 0 && ui.button("清理已完成").clicked() {
                        app.queue_items
                            .retain(|i| !matches!(i.status, QueueItemStatus::Completed));
                    }

                    if !app.queue_items.is_empty() && !app.is_rendering && ui.button("清空队列").clicked() {
                        app.queue_items.clear();
                    }

                    if ui.button("📂 打开输出目录").clicked() {
                        app.open_output_folder();
                    }
                });
            });

            // 2. Active Workers Panel (when rendering)
            if !app.active_workers.is_empty() {
                ui.add_space(8.0);
                widgets::glass_card(
                    ui,
                    pal,
                    &format!("活动渲染进程 ({})", app.active_workers.len()),
                    pal.accent,
                    |ui| {
                        for w in &app.active_workers {
                            let frac =
                                (w.frame as f32 / w.est_total_frames.max(1) as f32).clamp(0.0, 1.0);
                            ui.label(
                                RichText::new(format!(
                                    "#{}  {}  ({} · {:.1} fps · ETA {:.0}s)",
                                    w.slot_id, w.display_name, w.phase, w.render_fps, w.eta_seconds
                                ))
                                .size(12.0)
                                .strong(),
                            );
                            widgets::draw_vector_progress_bar(
                                ui,
                                pal,
                                frac,
                                &format!("{:.1}%", frac * 100.0),
                                pal.accent,
                            );
                            ui.add_space(4.0);
                        }
                    },
                );
            }

            // 3. Queue Items List
            ui.add_space(8.0);
            let q_title = format!("导出任务队列 ({} 项)", app.queue_items.len());
            widgets::glass_card(ui, pal, &q_title, theme::ACCENT_VIOLET, |ui| {
                if app.queue_items.is_empty() {
                    ui.label(
                        RichText::new(
                            "队列为空。你可以在「本地谱面库」勾选多个成绩批量加入队列，或直接将多个 .osr 文件拖拽进窗口。",
                        )
                        .color(pal.text_muted),
                    );
                    return;
                }

                let mut remove_idx: Option<usize> = None;
                let mut reset_idx: Option<usize> = None;

                let item_w = (ui.available_width() - 20.0).max(200.0);
                for (idx, item) in app.queue_items.iter_mut().enumerate() {
                    egui::Frame::none()
                        .fill(pal.glass_input)
                        .stroke(egui::Stroke::new(1.0_f32, pal.border_glass))
                        .rounding(egui::Rounding::same(8.0))
                        .inner_margin(egui::Margin::symmetric(10.0, 7.0))
                        .show(ui, |ui| {
                            ui.set_min_width(item_w);
                            ui.horizontal_wrapped(|ui| {
                                ui.label(RichText::new(format!("#{}", idx + 1)).strong().color(pal.text_muted));
                                if item.source != "auto" {
                                    widgets::source_badge(ui, pal, &item.source);
                                }
                                ui.label(RichText::new(&item.display_name).strong().size(12.5));
                                if !item.beatmap_label.is_empty() {
                                    ui.label(
                                        RichText::new(&item.beatmap_label)
                                            .size(11.5)
                                            .color(pal.text_muted),
                                    );
                                }

                                match &item.status {
                                    QueueItemStatus::Pending => {
                                        widgets::badge_pill(
                                            ui,
                                            "等待中",
                                            Color32::from_rgba_unmultiplied(150, 160, 185, 36),
                                            pal.text_muted,
                                        );
                                    }
                                    QueueItemStatus::Rendering => {
                                        widgets::badge_pill(
                                            ui,
                                            &format!(
                                                "渲染中 {:.0}% ({:.1}fps)",
                                                item.progress_fraction * 100.0,
                                                item.current_fps
                                            ),
                                            Color32::from_rgba_unmultiplied(255, 102, 171, 45),
                                            theme::ACCENT_PINK,
                                        );
                                    }
                                    QueueItemStatus::Completed => {
                                        widgets::badge_pill(
                                            ui,
                                            "✓ 已完成",
                                            Color32::from_rgba_unmultiplied(80, 227, 164, 42),
                                            theme::ACCENT_GREEN,
                                        );
                                    }
                                    QueueItemStatus::Failed(msg) => {
                                        widgets::badge_pill(
                                            ui,
                                            "失败",
                                            Color32::from_rgba_unmultiplied(255, 96, 114, 48),
                                            theme::ACCENT_RED,
                                        );
                                        if ui.small_button("重试").clicked() {
                                            reset_idx = Some(idx);
                                        }
                                        ui.label(
                                            RichText::new(msg)
                                                .size(11.0)
                                                .color(theme::legible_color(theme::ACCENT_RED, pal.is_light)),
                                        );
                                    }
                                }
                                if !matches!(item.status, QueueItemStatus::Rendering)
                                    && ui.small_button("× 移除").clicked()
                                {
                                    remove_idx = Some(idx);
                                }
                            });

                            ui.horizontal(|ui| {
                                ui.label(RichText::new("输出名:").size(11.0).color(pal.text_muted));
                                ui.add_enabled(
                                    !matches!(item.status, QueueItemStatus::Rendering),
                                    egui::TextEdit::singleline(&mut item.output_filename)
                                        .desired_width((ui.available_width() - 90.0).clamp(140.0, 420.0)),
                                );
                            });
                        });
                    ui.add_space(5.0);
                }

                if let Some(i) = reset_idx {
                    if let Some(it) = app.queue_items.get_mut(i) {
                        it.status = QueueItemStatus::Pending;
                        it.progress_fraction = 0.0;
                    }
                }
                if let Some(i) = remove_idx {
                    if i < app.queue_items.len() {
                        app.queue_items.remove(i);
                    }
                }
            });

            // 4. Logs Card
            ui.add_space(8.0);
            widgets::glass_card(ui, pal, "运行日志", theme::ACCENT_AMBER, |ui| {
                ScrollArea::vertical()
                    .id_salt("queue_logs_scroll")
                    .max_height(150.0)
                    .stick_to_bottom(true)
                    .show(ui, |ui| {
                        for line in &app.logs {
                            ui.label(
                                RichText::new(line)
                                    .monospace()
                                    .size(11.0)
                                    .color(pal.text_muted),
                            );
                        }
                    });
            });
        });
}
