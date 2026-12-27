use egui::{Color32, Pos2, Rect, RichText, Rounding, ScrollArea, Sense, Stroke, Ui, Vec2};

use crate::app::{LibrarySourceTab, LibraryViewMode, OsuReplayStudioApp};
use crate::models::{format_duration_ms, LibraryBeatmapItem, LibraryScoreItem, MAX_COMPARE_SLOTS};
use crate::search::{BeatmapSetGroup, SortField};
use crate::ui::{
    theme::{self, GlassPalette},
    widgets,
};

pub fn render_library_page(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette) {
    let avail_w = ui.available_width();
    let is_three_col = avail_w >= 1060.0;

    // 1. Top Source & View Switcher Glass Card (osu!lazer vs osu!stable strictly separated)
    widgets::glass_card(ui, pal, "", pal.accent, |ui| {
        ui.horizontal_wrapped(|ui| {
            let lazer_count = app.lazer_library.beatmaps.len();
            let lazer_scores = app.lazer_library.scores.len();
            let stable_count = app.stable_library.beatmaps.len();
            let stable_scores = app.stable_library.scores.len();

            let lazer_label = if app.lazer_library_loading {
                "● osu!lazer (加载中...)".to_string()
            } else {
                format!("● osu!lazer  ({lazer_count} 谱面 · {lazer_scores} 成绩)")
            };
            let stable_label = if app.stable_library_loading {
                "● osu!stable (加载中...)".to_string()
            } else {
                format!("● osu!stable  ({stable_count} 谱面 · {stable_scores} 成绩)")
            };

            let lazer_active = app.library_source == LibrarySourceTab::Lazer;
            if ui
                .selectable_label(
                    lazer_active,
                    RichText::new(lazer_label).strong().size(13.5).color(if lazer_active {
                        if pal.is_light { pal.text_primary } else { Color32::WHITE }
                    } else {
                        pal.text_muted
                    }),
                )
                .clicked()
            {
                app.library_source = LibrarySourceTab::Lazer;
                app.library_cache_dirty = true;
            }

            ui.separator();

            let stable_active = app.library_source == LibrarySourceTab::Stable;
            if ui
                .selectable_label(
                    stable_active,
                    RichText::new(stable_label).strong().size(13.5).color(if stable_active {
                        if pal.is_light { pal.text_primary } else { Color32::WHITE }
                    } else {
                        pal.text_muted
                    }),
                )
                .clicked()
            {
                app.library_source = LibrarySourceTab::Stable;
                app.library_cache_dirty = true;
            }

            ui.separator();

            if ui.selectable_label(app.library_view_mode == LibraryViewMode::Beatmaps, "谱面列表 (三级层级)").clicked() {
                app.library_view_mode = LibraryViewMode::Beatmaps;
            }
            if ui.selectable_label(app.library_view_mode == LibraryViewMode::AllScores, "全部本地成绩").clicked() {
                app.library_view_mode = LibraryViewMode::AllScores;
            }

            ui.separator();
            if ui.button("刷新当前库").clicked() {
                app.trigger_load_library(app.library_source);
            }
        });

        ui.add_space(6.0);

        // 2. Official osu! Search Bar + Filter Ribbon
        let mut filter_changed = false;
        let filter = app.active_library_filter_mut();

        ui.horizontal_wrapped(|ui| {
            ui.label(RichText::new("搜索:").size(12.5).color(pal.text_muted));
            let search_w = (avail_w - 390.0).clamp(170.0, 440.0);
            let resp = ui.add_sized(
                [search_w, 26.0],
                egui::TextEdit::singleline(&mut filter.query).hint_text(
                    "搜索: 歌名/谱师  star>5  keys=4  bpm>=180  status=ranked  rank=s",
                ),
            );
            if resp.changed() { filter_changed = true; }
            if !filter.query.is_empty() && ui.small_button("x").clicked() {
                filter.query.clear();
                filter_changed = true;
            }
            ui.label(RichText::new("?").color(pal.accent_secondary)).on_hover_text(
                "支持与官方一致的搜索筛选语法:\n\
                 • 数值比较 (< <= > >= = !=): star / sr / ar / cs / keys / od / hp / bpm / length / objects / scores / acc / pp / combo / miss\n\
                 • 属性筛选: mode=osu|taiko|catch|mania, status=ranked|loved|qualified|pending|graveyard\n\
                 • 文本属性: artist= title= creator= diff= tag= source= rank=ss|s|a|b|c|d mod=dt player= played=true hasreplay=true",
            );

            ui.separator();
            for (m_opt, label) in [(None, "全模式"), (Some(0), "osu!"), (Some(1), "Taiko"), (Some(2), "Catch"), (Some(3), "Mania")] {
                if ui.selectable_label(filter.mode_filter == m_opt, label).clicked() {
                    filter.mode_filter = m_opt;
                    if m_opt != Some(3) { filter.mania_keys_filter = None; }
                    filter_changed = true;
                }
            }
        });

        ui.add_space(4.0);

        let collections: Vec<(String, usize)> = app
            .active_library()
            .collections
            .iter()
            .map(|c| (c.name.clone(), c.count))
            .collect();
        let src_id = match app.library_source {
            LibrarySourceTab::Lazer => "lazer",
            LibrarySourceTab::Stable => "stable",
        };
        let filter = app.active_library_filter_mut();

        ui.horizontal_wrapped(|ui| {
            let col_text = filter
                .selected_collection
                .as_deref()
                .map(|c| format!("收藏夹: {c}"))
                .unwrap_or_else(|| format!("全部收藏夹 ({})", collections.len()));
            egui::ComboBox::from_id_salt(format!("lib_col_{src_id}"))
                .selected_text(col_text)
                .width(175.0)
                .show_ui(ui, |ui| {
                    if ui.selectable_label(filter.selected_collection.is_none(), "全部谱面").clicked() {
                        filter.selected_collection = None;
                        filter_changed = true;
                    }
                    for (name, count) in &collections {
                        if ui.selectable_label(filter.selected_collection.as_deref() == Some(name.as_str()), format!("{name} ({count})")).clicked() {
                            filter.selected_collection = Some(name.clone());
                            filter_changed = true;
                        }
                    }
                });

            let statuses = [
                ("all", "全部状态"), ("ranked", "Ranked"), ("loved", "Loved"),
                ("qualified", "Qualified"), ("pending", "Pending"), ("graveyard", "Graveyard"),
            ];
            let status_cur = statuses.iter().find(|(k, _)| *k == filter.status_filter).map(|(_, l)| *l).unwrap_or("全部状态");
            egui::ComboBox::from_id_salt(format!("lib_status_{src_id}"))
                .selected_text(status_cur)
                .width(102.0)
                .show_ui(ui, |ui| {
                    for (k, l) in statuses {
                        if ui.selectable_label(filter.status_filter == k, l).clicked() {
                            filter.status_filter = k.to_string();
                            filter_changed = true;
                        }
                    }
                });

            let sort_fields = [
                SortField::LastPlayed, SortField::ScoreCount, SortField::StarRating,
                SortField::Title, SortField::Artist, SortField::Bpm, SortField::Length,
                SortField::Creator, SortField::DateAdded,
            ];
            egui::ComboBox::from_id_salt(format!("lib_sort_{src_id}"))
                .selected_text(format!("排序: {}", filter.sort_field.label()))
                .width(148.0)
                .show_ui(ui, |ui| {
                    for sf in sort_fields {
                        if ui.selectable_label(filter.sort_field == sf, sf.label()).clicked() {
                            filter.sort_field = sf;
                            filter_changed = true;
                        }
                    }
                });

            if ui.button(if filter.sort_descending { "降序" } else { "升序" }).clicked() {
                filter.sort_descending = !filter.sort_descending;
                filter_changed = true;
            }
            if ui.checkbox(&mut filter.only_with_scores, "仅看有成绩").changed() { filter_changed = true; }
            if ui.checkbox(&mut filter.only_with_replays, "仅看可导出").changed() { filter_changed = true; }

            if filter.mode_filter == Some(3) {
                ui.separator();
                for (k_opt, k_lbl) in [(None, "全Key"), (Some(4), "4K"), (Some(7), "7K")] {
                    if ui.selectable_label(filter.mania_keys_filter == k_opt, k_lbl).clicked() {
                        filter.mania_keys_filter = k_opt;
                        filter_changed = true;
                    }
                }
            }
        });

        if filter_changed {
            app.library_cache_dirty = true;
        }
    });

    app.ensure_library_filter_cache();

    let is_loading = match app.library_source {
        LibrarySourceTab::Lazer => app.lazer_library_loading,
        LibrarySourceTab::Stable => app.stable_library_loading,
    };
    let lib_err = match app.library_source {
        LibrarySourceTab::Lazer => app.lazer_library_error.clone(),
        LibrarySourceTab::Stable => app.stable_library_error.clone(),
    };
    if is_loading {
        ui.add_space(6.0);
        widgets::glass_card(ui, pal, "正在读取本地游戏数据库...", pal.accent_secondary, |ui| {
            ui.horizontal(|ui| {
                ui.spinner();
                ui.label("正在解析谱面集、收藏夹与本地成绩索引（不锁定数据库）...");
            });
        });
        return;
    }
    if let Some(err) = lib_err {
        ui.add_space(6.0);
        widgets::glass_card(ui, pal, "读取本地库失败", theme::ACCENT_RED, |ui| {
            ui.label(RichText::new(err).color(theme::legible_color(theme::ACCENT_RED, pal.is_light)));
        });
    }

    // Batch Selection Action Bar
    let selected_count = app.selected_library_score_ids.len();
    ui.add_space(6.0);
    widgets::glass_card(ui, pal, "", pal.accent_secondary, |ui| {
        ui.horizontal_wrapped(|ui| {
            let set_cnt = app.cached_beatmap_sets.len();
            let diff_cnt = app.cached_filtered_beatmaps.len();
            let sc_cnt = app.cached_filtered_scores.len();
            ui.label(
                RichText::new(format!("谱面集: {set_cnt}  ·  难度: {diff_cnt}  ·  成绩: {sc_cnt}  ·  已勾选: {selected_count}"))
                    .strong()
                    .size(12.5)
                    .color(pal.text_primary),
            );
            ui.separator();
            let add_btn = egui::Button::new(
                RichText::new(format!("批量加入队列 ({selected_count})")).strong().color(Color32::WHITE),
            )
            .fill(if selected_count > 0 { pal.accent } else { Color32::from_rgb(75, 80, 98) });
            if ui.add_enabled(selected_count > 0, add_btn).clicked() {
                app.add_selected_library_scores_to_queue();
            }
            if selected_count > 0 && ui.button("清空勾选").clicked() {
                app.selected_library_score_ids.clear();
            }
        });
    });

    ui.add_space(6.0);

    match app.library_view_mode {
        LibraryViewMode::Beatmaps => {
            if is_three_col {
                let col1_w = (avail_w * 0.37).max(330.0);
                let col2_w = (avail_w * 0.28).max(260.0);
                let col3_w = (avail_w - col1_w - col2_w - 16.0).max(280.0);
                let avail_h = ui.available_height().max(320.0);

                ui.horizontal_top(|ui| {
                    ui.allocate_ui_with_layout(egui::vec2(col1_w, avail_h), egui::Layout::top_down(egui::Align::LEFT), |ui| {
                        render_beatmap_set_column(app, ui, pal, avail_h);
                    });
                    ui.add_space(8.0);
                    ui.allocate_ui_with_layout(egui::vec2(col2_w, avail_h), egui::Layout::top_down(egui::Align::LEFT), |ui| {
                        render_difficulty_column(app, ui, pal, avail_h);
                    });
                    ui.add_space(8.0);
                    ui.allocate_ui_with_layout(egui::vec2(col3_w, avail_h), egui::Layout::top_down(egui::Align::LEFT), |ui| {
                        render_scores_column(app, ui, pal, avail_h);
                    });
                });
            } else {
                ScrollArea::vertical()
                    .id_salt("library_narrow_scroll")
                    .auto_shrink([false, false])
                    .show(ui, |ui| {
                        render_beatmap_set_column(app, ui, pal, 280.0);
                        ui.add_space(8.0);
                        render_difficulty_column(app, ui, pal, 260.0);
                        ui.add_space(8.0);
                        render_scores_column(app, ui, pal, 300.0);
                    });
            }
        }
        LibraryViewMode::AllScores => {
            let avail_h = ui.available_height().max(320.0);
            render_all_scores_list(app, ui, pal, avail_h);
        }
    }
}

fn ranked_accent_color(status: &str) -> Color32 {
    match status.to_ascii_lowercase().as_str() {
        "ranked" | "approved" => theme::ACCENT_CYAN,
        "loved" => theme::ACCENT_PINK,
        "qualified" => Color32::from_rgb(120, 176, 255),
        "pending" | "wip" => theme::ACCENT_AMBER,
        _ => Color32::from_rgb(130, 140, 165),
    }
}

/// Level 1: Virtualized BeatmapSet cards with full-bleed cover art, scrim, and difficulty spectrum strip.
fn render_beatmap_set_column(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette, height: f32) {
    let total_sets = app.cached_beatmap_sets.len();
    let title = format!("1. 谱面列表 ({total_sets} 组)");
    widgets::glass_card(ui, pal, &title, pal.accent, |ui| {
        if total_sets == 0 {
            ui.label(RichText::new("没有符合条件的谱面。").color(pal.text_muted));
            return;
        }

        let row_h = 84.0_f32;
        let selected_set_key = app.selected_beatmap_set_key.clone();
        let mut clicked_set: Option<(String, Option<String>)> = None;

        ScrollArea::vertical()
            .id_salt("lib_sets_scroll")
            .max_height((height - 54.0).max(160.0))
            .auto_shrink([false, false])
            .show_rows(ui, row_h, total_sets, |ui, row_range| {
                let lib = match app.library_source {
                    LibrarySourceTab::Lazer => &app.lazer_library,
                    LibrarySourceTab::Stable => &app.stable_library,
                };
                let sets_slice: Vec<BeatmapSetGroup> = row_range
                    .map(|r| app.cached_beatmap_sets[r].clone())
                    .collect();

                for group in &sets_slice {
                    let rep = &lib.beatmaps[group.representative_index];
                    let is_sel = selected_set_key.as_deref() == Some(group.set_key.as_str());
                    let card_w = (ui.available_width() - 4.0).max(180.0);
                    let card_h = row_h - 6.0;
                    let (rect, resp) = ui.allocate_exact_size(Vec2::new(card_w, card_h), Sense::click());
                    let border_stroke = if is_sel {
                        Stroke::new(2.0_f32, pal.accent)
                    } else if resp.hovered() {
                        Stroke::new(1.4_f32, ranked_accent_color(&rep.ranked_status_name))
                    } else {
                        Stroke::new(1.0_f32, Color32::from_rgba_unmultiplied(255, 255, 255, 42))
                    };
                    let stroke_rect = rect.shrink(border_stroke.width * 0.5);
                    let vis_clip = ui.clip_rect();
                    let p = ui.painter().with_clip_rect(rect.intersect(vis_clip));
                    let outer_p = ui.painter().with_clip_rect(rect.expand(1.5).intersect(vis_clip));
                    let rnd = Rounding::same(9.0);

                    // Background cover art (async cached, natural aspect ratio with CSS cover UV crop — zero stretching!)
                    let cover_tex = app.cover_cache.request_cover(
                        &group.set_key,
                        &rep.background_path,
                        &rep.osu_file_path,
                        512,
                    );
                    if let Some(tex) = cover_tex {
                        let uv = crate::cover_cache::compute_cover_uv(tex.size_vec2(), stroke_rect.size());
                        widgets::paint_rounded_image(&p, tex.id(), stroke_rect, uv, rnd, Color32::WHITE);
                    } else {
                        let base_tint = ranked_accent_color(&rep.ranked_status_name);
                        p.rect_filled(stroke_rect, rnd, Color32::from_rgb(24, 28, 44));
                        p.circle_filled(
                            Pos2::new(rect.right() - 28.0, rect.center().y),
                            52.0,
                            Color32::from_rgba_unmultiplied(base_tint.r(), base_tint.g(), base_tint.b(), 36),
                        );
                    }

                    // osu!lazer left-to-right readability scrim
                    p.rect_filled(stroke_rect, rnd, Color32::from_rgba_unmultiplied(10, 12, 22, if is_sel { 138 } else { 166 }));
                    let left_scrim = Rect::from_min_size(stroke_rect.min, Vec2::new(stroke_rect.width() * 0.68, stroke_rect.height()));
                    p.rect_filled(left_scrim, rnd, Color32::from_rgba_unmultiplied(8, 10, 18, 92));

                    // Left ranked-status accent strip
                    let accent = ranked_accent_color(&rep.ranked_status_name);
                    p.rect_filled(
                        Rect::from_min_size(stroke_rect.min, Vec2::new(4.0, stroke_rect.height())),
                        Rounding::same(3.0),
                        accent,
                    );

                    // Title & Artist
                    let text_left = rect.left() + 12.0;
                    p.text(
                        Pos2::new(text_left, rect.top() + 8.0),
                        egui::Align2::LEFT_TOP,
                        truncate_chars(&rep.title, 34),
                        egui::FontId::proportional(13.0),
                        Color32::WHITE,
                    );
                    p.text(
                        Pos2::new(text_left, rect.top() + 26.0),
                        egui::Align2::LEFT_TOP,
                        truncate_chars(&format!("{} · {}", rep.artist, rep.creator), 38),
                        egui::FontId::proportional(11.0),
                        Color32::from_rgb(212, 220, 240),
                    );

                    // Difficulty spectrum strip (bottom left)
                    let mut dx = text_left;
                    let dy = rect.bottom() - 18.0;
                    let max_pills = group.difficulty_indices.len().min(10);
                    for (idx_i, &bm_idx) in group.difficulty_indices.iter().take(max_pills).enumerate() {
                        let d = &lib.beatmaps[bm_idx];
                        let sc = theme::star_rating_color(d.star_rating, false);
                        if max_pills <= 4 {
                            let pill_w = 40.0;
                            let pr = Rect::from_min_size(Pos2::new(dx, dy - 2.0), Vec2::new(pill_w, 15.0));
                            p.rect_filled(pr, Rounding::same(4.0), Color32::from_rgba_unmultiplied(sc.r(), sc.g(), sc.b(), 220));
                            p.text(pr.center(), egui::Align2::CENTER_CENTER, format!("{:.1}*", d.star_rating), egui::FontId::proportional(9.5), Color32::from_rgb(16, 18, 24));
                            dx += pill_w + 4.0;
                        } else {
                            p.circle_filled(Pos2::new(dx + 5.0, dy + 5.0), 4.5, sc);
                            dx += 12.0;
                            if idx_i == max_pills - 1 && group.difficulty_indices.len() > max_pills {
                                p.text(Pos2::new(dx + 2.0, dy + 5.0), egui::Align2::LEFT_CENTER, format!("+{}", group.difficulty_indices.len() - max_pills), egui::FontId::proportional(9.5), Color32::from_rgb(220, 226, 244));
                            }
                        }
                    }

                    // Bottom-right replay/score count badge
                    let stat_txt = if group.total_replays > 0 {
                        format!("{} 回放 · {} 难度", group.total_replays, group.difficulty_indices.len())
                    } else if group.total_scores > 0 {
                        format!("{} 成绩 · {} 难度", group.total_scores, group.difficulty_indices.len())
                    } else {
                        format!("{} 难度", group.difficulty_indices.len())
                    };
                    p.text(
                        Pos2::new(rect.right() - 10.0, rect.bottom() - 11.0),
                        egui::Align2::RIGHT_CENTER,
                        stat_txt,
                        egui::FontId::proportional(10.0),
                        if group.total_replays > 0 { theme::ACCENT_GREEN } else { Color32::from_rgb(200, 208, 230) },
                    );

                    // Top-right status pill
                    p.text(
                        Pos2::new(rect.right() - 10.0, rect.top() + 10.0),
                        egui::Align2::RIGHT_TOP,
                        &rep.ranked_status_name,
                        egui::FontId::proportional(9.5),
                        accent,
                    );

                    // Selection / hover border (unclipped on inset stroke_rect so all 4 edges stay full thickness)
                    outer_p.rect_stroke(stroke_rect, rnd, border_stroke);

                    if resp.clicked() {
                        let best_md5 = group
                            .difficulty_indices
                            .iter()
                            .copied()
                            .max_by_key(|&idx| (lib.beatmaps[idx].replay_count, lib.beatmaps[idx].score_count))
                            .or_else(|| group.difficulty_indices.first().copied())
                            .map(|idx| lib.beatmaps[idx].md5.clone());
                        clicked_set = Some((group.set_key.clone(), best_md5));
                    }
                    ui.add_space(6.0);
                }
            });

        if let Some((sk, md5_opt)) = clicked_set {
            app.selected_beatmap_set_key = Some(sk);
            app.selected_beatmap_md5 = md5_opt;
        }
    });
}

/// Level 2: Cover Art Hero Banner + Clickable Difficulty Cards for the selected BeatmapSet.
fn render_difficulty_column(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette, height: f32) {
    let sel_key = app.selected_beatmap_set_key.clone();
    let group_opt = sel_key
        .as_deref()
        .and_then(|k| app.cached_beatmap_sets.iter().find(|g| g.set_key == k).cloned());

    let Some(group) = group_opt else {
        widgets::glass_card(ui, pal, "2. 难度列表", pal.accent_secondary, |ui| {
            ui.label(RichText::new("请在左侧选择一组谱面。").color(pal.text_muted));
        });
        return;
    };

    let diffs: Vec<LibraryBeatmapItem> = {
        let lib = app.active_library();
        group
            .difficulty_indices
            .iter()
            .filter_map(|&idx| lib.beatmaps.get(idx).cloned())
            .collect()
    };
    let Some(rep) = diffs.first().cloned() else {
        return;
    };

    let title = format!("2. 难度列表 ({})", diffs.len());
    widgets::glass_card(ui, pal, &title, pal.accent_secondary, |ui| {
        // Cover Art Hero Banner
        let bw = (ui.available_width() - 2.0).max(160.0);
        let bh = 104.0_f32;
        let (brect, _) = ui.allocate_exact_size(Vec2::new(bw, bh), Sense::hover());
        let bstroke_rect = brect.shrink(0.5);
        let bvis_clip = ui.clip_rect();
        let bp = ui.painter().with_clip_rect(brect.intersect(bvis_clip));
        let bouter_p = ui.painter().with_clip_rect(brect.expand(1.5).intersect(bvis_clip));
        let rnd = Rounding::same(9.0);

        let hero_tex = app.cover_cache.request_cover(
            &group.set_key,
            &rep.background_path,
            &rep.osu_file_path,
            512,
        );
        if let Some(tex) = hero_tex {
            let uv = crate::cover_cache::compute_cover_uv(tex.size_vec2(), bstroke_rect.size());
            widgets::paint_rounded_image(&bp, tex.id(), bstroke_rect, uv, rnd, Color32::WHITE);
        } else {
            bp.rect_filled(bstroke_rect, rnd, Color32::from_rgb(28, 32, 50));
        }
        bp.rect_filled(bstroke_rect, rnd, Color32::from_rgba_unmultiplied(10, 12, 22, 155));
        bouter_p.rect_stroke(bstroke_rect, rnd, Stroke::new(1.0_f32, pal.border_glass));

        bp.text(Pos2::new(brect.left() + 10.0, brect.top() + 10.0), egui::Align2::LEFT_TOP, truncate_chars(&rep.title, 30), egui::FontId::proportional(14.5), Color32::WHITE);
        bp.text(Pos2::new(brect.left() + 10.0, brect.top() + 31.0), egui::Align2::LEFT_TOP, truncate_chars(&rep.artist, 34), egui::FontId::proportional(11.5), Color32::from_rgb(220, 228, 245));
        bp.text(Pos2::new(brect.left() + 10.0, brect.bottom() - 28.0), egui::Align2::LEFT_TOP, truncate_chars(&format!("谱师: {} · {}", rep.creator, rep.ranked_status_name), 36), egui::FontId::proportional(10.5), pal.accent_secondary);
        if !rep.collections.is_empty() {
            bp.text(Pos2::new(brect.left() + 10.0, brect.bottom() - 13.0), egui::Align2::LEFT_CENTER, truncate_chars(&format!("收藏夹: {}", rep.collections.join(", ")), 34), egui::FontId::proportional(10.0), theme::ACCENT_AMBER);
        }

        ui.add_space(6.0);

        let sel_md5 = app.selected_beatmap_md5.clone();
        let mut clicked_md5: Option<String> = None;

        ScrollArea::vertical()
            .id_salt("lib_diffs_scroll")
            .max_height((height - 168.0).max(120.0))
            .auto_shrink([false, false])
            .show(ui, |ui| {
                for bm in &diffs {
                    let is_sel = sel_md5.as_deref().is_some_and(|m| m.eq_ignore_ascii_case(&bm.md5));
                    let fill = if is_sel {
                        Color32::from_rgba_unmultiplied(pal.accent.r(), pal.accent.g(), pal.accent.b(), if pal.is_light { 28 } else { 32 })
                    } else {
                        pal.glass_input
                    };
                    let stroke = Stroke::new(if is_sel { 1.6_f32 } else { 1.0_f32 }, if is_sel { pal.accent } else { pal.border_glass });

                    let resp = egui::Frame::none()
                        .fill(fill)
                        .stroke(stroke)
                        .rounding(Rounding::same(8.0))
                        .inner_margin(egui::Margin::symmetric(8.0, 6.0))
                        .show(ui, |ui| {
                            ui.set_min_width((ui.available_width() - 4.0).max(120.0));
                            ui.horizontal(|ui| {
                                widgets::draw_mode_icon(ui, bm.mode, 18.0, true);
                                widgets::star_badge(ui, pal, bm.star_rating);
                                ui.add(
                                    egui::Label::new(
                                        RichText::new(&bm.version).strong().size(12.5).color(pal.text_primary),
                                    )
                                    .truncate(),
                                );
                                if !bm.best_grade.is_empty() {
                                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                                        widgets::grade_badge(ui, pal, &bm.best_grade);
                                    });
                                }
                            });
                            let cs_lbl = if bm.mode == 3 { format!("{}K", bm.cs.round() as i32) } else { format!("CS{:.1}", bm.cs) };
                            ui.horizontal_wrapped(|ui| {
                                ui.label(
                                    RichText::new(format!(
                                        "{cs_lbl} AR{:.1} OD{:.1} HP{:.1} · {:.0}BPM · {}",
                                        bm.ar, bm.od, bm.hp, bm.bpm, format_duration_ms(bm.length_ms)
                                    ))
                                    .size(10.5)
                                    .color(pal.text_muted),
                                );
                                if bm.replay_count > 0 {
                                    widgets::badge_pill(
                                        ui,
                                        &format!("{}回放", bm.replay_count),
                                        Color32::from_rgba_unmultiplied(80, 227, 164, 42),
                                        theme::ACCENT_GREEN,
                                    );
                                } else if bm.score_count > 0 {
                                    widgets::badge_pill(
                                        ui,
                                        &format!("{}成绩", bm.score_count),
                                        Color32::from_rgba_unmultiplied(150, 160, 185, 36),
                                        pal.text_muted,
                                    );
                                }
                            });
                        })
                        .response
                        .interact(Sense::click());

                    if resp.clicked() {
                        clicked_md5 = Some(bm.md5.clone());
                    }
                    ui.add_space(4.0);
                }
            });

        if let Some(m) = clicked_md5 {
            app.selected_beatmap_md5 = Some(m);
        }
    });
}

/// Level 3: Local Scores for the selected difficulty with batch select, export, queue, and +对比 slot 1..8 menu.
fn render_scores_column(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette, height: f32) {
    let selected_md5 = app.selected_beatmap_md5.clone();
    let bm_opt = selected_md5.as_deref().and_then(|md5| {
        app.active_library()
            .beatmaps
            .iter()
            .find(|b| b.md5.eq_ignore_ascii_case(md5))
            .cloned()
    });

    let Some(bm) = bm_opt else {
        widgets::glass_card(ui, pal, "3. 难度成绩列表", theme::ACCENT_GREEN, |ui| {
            ui.label(RichText::new("请在中间列选择一个难度查看本地成绩。").color(pal.text_muted));
        });
        return;
    };

    let scores_for_bm: Vec<LibraryScoreItem> = app
        .active_library()
        .scores
        .iter()
        .filter(|s| s.beatmap_md5.eq_ignore_ascii_case(&bm.md5))
        .cloned()
        .collect();

    let title = format!("3. 难度成绩 ({})", scores_for_bm.len());
    widgets::glass_card(ui, pal, &title, theme::ACCENT_GREEN, |ui| {
        ui.horizontal_wrapped(|ui| {
            widgets::source_badge(ui, pal, &bm.source);
            widgets::star_badge(ui, pal, bm.star_rating);
            ui.label(RichText::new(format!("[{}]", bm.version)).strong().size(12.0));
            let exportable: Vec<&LibraryScoreItem> = scores_for_bm.iter().filter(|s| s.has_replay).collect();
            if !exportable.is_empty() && ui.small_button("全选可导出").clicked() {
                for s in &exportable {
                    app.selected_library_score_ids.insert(s.score_id.clone());
                }
            }
        });
        ui.separator();

        if scores_for_bm.is_empty() {
            ui.label(RichText::new("该难度暂无本地成绩记录。").color(pal.text_muted));
            return;
        }

        let mut export_now_score: Option<LibraryScoreItem> = None;
        let mut queue_add_score: Option<LibraryScoreItem> = None;
        let mut compare_assign: Option<(LibraryScoreItem, Option<usize>)> = None;

        ScrollArea::vertical()
            .id_salt("lib_scores_col_scroll")
            .max_height((height - 96.0).max(140.0))
            .auto_shrink([false, false])
            .show(ui, |ui| {
                for sc in &scores_for_bm {
                    render_score_card(
                        app,
                        ui,
                        pal,
                        sc,
                        false,
                        &mut export_now_score,
                        &mut queue_add_score,
                        &mut compare_assign,
                    );
                    ui.add_space(5.0);
                }
            });

        if let Some(sc) = export_now_score { app.export_library_score_immediately(&sc); }
        if let Some(sc) = queue_add_score { app.enqueue_library_score(&sc); }
        if let Some((sc, slot_opt)) = compare_assign { app.assign_library_score_to_compare(&sc, slot_opt); }
    });
}

fn render_all_scores_list(app: &mut OsuReplayStudioApp, ui: &mut Ui, pal: &GlassPalette, height: f32) {
    let total = app.cached_filtered_scores.len();
    let title = format!("全部本地成绩 ({total})");

    let mut export_now_score: Option<LibraryScoreItem> = None;
    let mut queue_add_score: Option<LibraryScoreItem> = None;
    let mut compare_assign: Option<(LibraryScoreItem, Option<usize>)> = None;

    widgets::glass_card(ui, pal, &title, pal.accent, |ui| {
        if total == 0 {
            ui.label(RichText::new("没有符合筛选条件的本地成绩。").color(pal.text_muted));
            return;
        }

        if ui.small_button("全选前 50 条可导出成绩").clicked() {
            let ids: Vec<String> = app
                .cached_filtered_scores
                .iter()
                .take(50)
                .filter_map(|&idx| {
                    let sc = &app.active_library().scores[idx];
                    if sc.has_replay { Some(sc.score_id.clone()) } else { None }
                })
                .collect();
            for id in ids {
                app.selected_library_score_ids.insert(id);
            }
        }
        ui.add_space(4.0);

        let row_h = 98.0;
        ScrollArea::vertical()
            .id_salt("library_all_scores_scroll")
            .max_height((height - 76.0).max(200.0))
            .auto_shrink([false, false])
            .show_rows(ui, row_h, total, |ui, row_range| {
                let batch: Vec<LibraryScoreItem> = row_range
                    .map(|r| app.active_library().scores[app.cached_filtered_scores[r]].clone())
                    .collect();
                for sc in &batch {
                    render_score_card(
                        app,
                        ui,
                        pal,
                        sc,
                        true,
                        &mut export_now_score,
                        &mut queue_add_score,
                        &mut compare_assign,
                    );
                    ui.add_space(5.0);
                }
            });
    });

    if let Some(sc) = export_now_score { app.export_library_score_immediately(&sc); }
    if let Some(sc) = queue_add_score { app.enqueue_library_score(&sc); }
    if let Some((sc, slot_opt)) = compare_assign { app.assign_library_score_to_compare(&sc, slot_opt); }
}

#[allow(clippy::too_many_arguments)]
fn render_score_card(
    app: &mut OsuReplayStudioApp,
    ui: &mut Ui,
    pal: &GlassPalette,
    sc: &LibraryScoreItem,
    show_beatmap_title: bool,
    export_now_score: &mut Option<LibraryScoreItem>,
    queue_add_score: &mut Option<LibraryScoreItem>,
    compare_assign: &mut Option<(LibraryScoreItem, Option<usize>)>,
) {
    let mut checked = app.selected_library_score_ids.contains(&sc.score_id);
    let border = if checked {
        Stroke::new(1.3_f32, pal.accent)
    } else {
        Stroke::new(1.0_f32, pal.border_glass)
    };

    let card_w = (ui.available_width() - 10.0).max(180.0);
    egui::Frame::none()
        .fill(pal.glass_input)
        .stroke(border)
        .rounding(Rounding::same(8.0))
        .inner_margin(egui::Margin::symmetric(8.0, 6.0))
        .show(ui, |ui| {
            ui.set_min_width(card_w);
            ui.horizontal(|ui| {
                let cb_resp = ui.add_enabled(sc.has_replay, egui::Checkbox::new(&mut checked, ""));
                if cb_resp.changed() {
                    if checked {
                        app.selected_library_score_ids.insert(sc.score_id.clone());
                    } else {
                        app.selected_library_score_ids.remove(&sc.score_id);
                    }
                }
                if !sc.has_replay {
                    cb_resp.on_disabled_hover_text("此成绩在本地没有保存 .osr 回放文件");
                }

                widgets::grade_badge(ui, pal, &sc.grade);

                ui.vertical(|ui| {
                    ui.horizontal_wrapped(|ui| {
                        if show_beatmap_title {
                            ui.label(
                                RichText::new(format!("{} - {} [{}]", sc.beatmap_artist, sc.beatmap_title, sc.beatmap_version))
                                    .strong()
                                    .size(11.5)
                                    .color(pal.text_primary),
                            );
                        }
                        ui.label(RichText::new(&sc.player_name).strong().size(12.0).color(pal.accent_secondary));
                        ui.label(RichText::new(format!("{:.2}% · {}x · {}", sc.accuracy, sc.max_combo, sc.total_score)).size(11.5));
                        if let Some(pp) = sc.pp {
                            widgets::badge_pill(ui, &format!("{pp:.0}pp"), Color32::from_rgba_unmultiplied(80, 227, 164, 38), theme::ACCENT_GREEN);
                        }
                        if !sc.mods.is_empty() {
                            widgets::badge_pill(ui, &format!("+{}", sc.mods.join("")), Color32::from_rgba_unmultiplied(255, 196, 87, 38), theme::ACCENT_AMBER);
                        }
                    });

                    let hits = if sc.mode == 3 {
                        format!("MAX:{} 300:{} 200:{} 100:{} 50:{} M:{}", sc.count_geki, sc.count_300, sc.count_katu, sc.count_100, sc.count_50, sc.count_miss)
                    } else {
                        format!("300:{} 100:{} 50:{} M:{}", sc.count_300, sc.count_100, sc.count_50, sc.count_miss)
                    };
                    ui.label(RichText::new(format!("{hits}  |  {}", sc.date_utc.chars().take(10).collect::<String>())).size(10.5).color(pal.text_muted));

                    if sc.has_replay {
                        ui.horizontal_wrapped(|ui| {
                            if ui.small_button("立即导出").clicked() {
                                *export_now_score = Some(sc.clone());
                            }
                            if ui.small_button("+队列").clicked() {
                                *queue_add_score = Some(sc.clone());
                            }
                            ui.menu_button("+对比", |ui| {
                                if ui.button("自动添加到下一空槽位").clicked() {
                                    *compare_assign = Some((sc.clone(), None));
                                    ui.close_menu();
                                }
                                ui.separator();
                                for s_idx in 0..MAX_COMPARE_SLOTS {
                                    if ui.button(format!("放入对比槽位 #{}", s_idx + 1)).clicked() {
                                        *compare_assign = Some((sc.clone(), Some(s_idx)));
                                        ui.close_menu();
                                    }
                                }
                            });
                        });
                    }
                });
            });
        });
}

fn truncate_chars(s: &str, max_chars: usize) -> String {
    let mut chars = s.chars();
    let collected: String = chars.by_ref().take(max_chars).collect();
    if chars.next().is_some() {
        format!("{collected}...")
    } else {
        collected
    }
}
