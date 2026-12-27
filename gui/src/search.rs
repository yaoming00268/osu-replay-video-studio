use std::collections::{HashMap, HashSet};

use crate::models::{LibraryBeatmapItem, LibraryScoreItem};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SortField {
    Title,
    Artist,
    StarRating,
    Bpm,
    Length,
    Creator,
    ScoreCount,
    LastPlayed,
    DateAdded,
}

impl SortField {
    pub fn label(self) -> &'static str {
        match self {
            Self::Title => "标题 (Title)",
            Self::Artist => "艺术家 (Artist)",
            Self::StarRating => "星级难度 (Difficulty)",
            Self::Bpm => "BPM",
            Self::Length => "时长 (Length)",
            Self::Creator => "谱师 (Creator)",
            Self::ScoreCount => "本地成绩数",
            Self::LastPlayed => "最近游玩",
            Self::DateAdded => "添加时间",
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CmpOp {
    Lt,
    Le,
    Gt,
    Ge,
    Eq,
    Ne,
}

impl CmpOp {
    pub fn eval_f64(self, lhs: f64, rhs: f64) -> bool {
        let eps = 1e-4;
        match self {
            Self::Lt => lhs < rhs - eps,
            Self::Le => lhs <= rhs + eps,
            Self::Gt => lhs > rhs + eps,
            Self::Ge => lhs >= rhs - eps,
            Self::Eq => (lhs - rhs).abs() <= eps,
            Self::Ne => (lhs - rhs).abs() > eps,
        }
    }
}

#[derive(Debug, Clone)]
pub enum QueryToken {
    Numeric {
        key: String,
        op: CmpOp,
        val: f64,
        negated: bool,
    },
    TextProp {
        key: String,
        val: String,
        negated: bool,
    },
    FreeText {
        text: String,
        negated: bool,
    },
}

#[derive(Debug, Clone)]
pub struct LibraryFilterState {
    pub query: String,
    pub mode_filter: Option<i32>, // None = All, Some(0..=3)
    pub status_filter: String,    // "all", "ranked", "loved", "qualified", "pending", "graveyard"
    pub selected_collection: Option<String>,
    pub only_with_scores: bool,
    pub only_with_replays: bool,
    pub mania_keys_filter: Option<i32>, // None = All, Some(4), Some(7), etc.
    pub min_stars: f64,
    pub max_stars: f64,
    pub sort_field: SortField,
    pub sort_descending: bool,
}

impl Default for LibraryFilterState {
    fn default() -> Self {
        Self {
            query: String::new(),
            mode_filter: None,
            status_filter: "all".to_string(),
            selected_collection: None,
            only_with_scores: false,
            only_with_replays: false,
            mania_keys_filter: None,
            min_stars: 0.0,
            max_stars: 15.0,
            sort_field: SortField::LastPlayed,
            sort_descending: true,
        }
    }
}

/// Tokenizes an official osu! search query respecting double-quoted phrases and key-op-value terms.
pub fn parse_search_query(input: &str) -> Vec<QueryToken> {
    let raw_terms = split_terms_respecting_quotes(input);
    let mut tokens = Vec::with_capacity(raw_terms.len());

    for raw in raw_terms {
        let mut s = raw.as_str().trim();
        if s.is_empty() {
            continue;
        }
        let mut negated = false;
        if let Some(rest) = s.strip_prefix('-') {
            if !rest.is_empty() {
                negated = true;
                s = rest;
            }
        }

        if let Some(tok) = try_parse_property_token(s, negated) {
            tokens.push(tok);
        } else {
            let unquoted = strip_quotes(s).to_lowercase();
            if !unquoted.is_empty() {
                tokens.push(QueryToken::FreeText {
                    text: unquoted,
                    negated,
                });
            }
        }
    }

    tokens
}

fn split_terms_respecting_quotes(input: &str) -> Vec<String> {
    let mut out = Vec::new();
    let mut cur = String::new();
    let mut in_quotes = false;

    for ch in input.chars() {
        match ch {
            '"' => {
                in_quotes = !in_quotes;
                cur.push(ch);
            }
            c if c.is_whitespace() && !in_quotes => {
                if !cur.is_empty() {
                    out.push(std::mem::take(&mut cur));
                }
            }
            _ => cur.push(ch),
        }
    }
    if !cur.is_empty() {
        out.push(cur);
    }
    out
}

fn strip_quotes(s: &str) -> &str {
    s.trim().trim_matches('"')
}

fn try_parse_property_token(term: &str, negated: bool) -> Option<QueryToken> {
    // Check operators in longest-first order
    let ops: [(&str, CmpOp); 7] = [
        ("<=", CmpOp::Le),
        (">=", CmpOp::Ge),
        ("==", CmpOp::Eq),
        ("!=", CmpOp::Ne),
        ("<", CmpOp::Lt),
        (">", CmpOp::Gt),
        ("=", CmpOp::Eq),
    ];

    for (sym, op) in ops {
        if let Some(pos) = term.find(sym) {
            let key = term[..pos].trim().to_lowercase();
            let val_raw = strip_quotes(&term[pos + sym.len()..]);
            if key.is_empty() || val_raw.is_empty() {
                return None;
            }

            let is_numeric_key = matches!(
                key.as_str(),
                "star"
                    | "stars"
                    | "sr"
                    | "ar"
                    | "cs"
                    | "key"
                    | "keys"
                    | "od"
                    | "hp"
                    | "drain"
                    | "bpm"
                    | "length"
                    | "len"
                    | "objects"
                    | "obj"
                    | "scores"
                    | "id"
                    | "set"
                    | "setid"
                    | "acc"
                    | "accuracy"
                    | "pp"
                    | "combo"
                    | "miss"
                    | "misses"
            );

            if is_numeric_key {
                // Support mm:ss format for length (e.g. length>2:30)
                let parsed = if matches!(key.as_str(), "length" | "len") && val_raw.contains(':') {
                    let parts: Vec<&str> = val_raw.split(':').collect();
                    if parts.len() == 2 {
                        let m = parts[0].parse::<f64>().ok()?;
                        let s = parts[1].parse::<f64>().ok()?;
                        Some(m * 60.0 + s)
                    } else {
                        None
                    }
                } else {
                    val_raw.parse::<f64>().ok()
                };

                if let Some(v) = parsed {
                    return Some(QueryToken::Numeric {
                        key,
                        op,
                        val: v,
                        negated,
                    });
                }
            }

            let is_text_key = matches!(
                key.as_str(),
                "mode"
                    | "m"
                    | "status"
                    | "artist"
                    | "title"
                    | "creator"
                    | "mapper"
                    | "author"
                    | "diff"
                    | "version"
                    | "tag"
                    | "tags"
                    | "source"
                    | "rank"
                    | "grade"
                    | "played"
                    | "unplayed"
                    | "hasreplay"
                    | "replay"
                    | "mod"
                    | "mods"
                    | "player"
                    | "user"
            );

            if is_text_key && matches!(op, CmpOp::Eq | CmpOp::Ne) {
                let effective_neg = if op == CmpOp::Ne { !negated } else { negated };
                return Some(QueryToken::TextProp {
                    key,
                    val: val_raw.to_lowercase(),
                    negated: effective_neg,
                });
            }
        }
    }

    None
}

pub fn matches_beatmap(
    bm: &LibraryBeatmapItem,
    tokens: &[QueryToken],
    filter: &LibraryFilterState,
    collection_md5s: Option<&HashSet<String>>,
) -> bool {
    if let Some(m) = filter.mode_filter {
        if bm.mode != m {
            return false;
        }
    }

    if let Some(keys) = filter.mania_keys_filter {
        if bm.mode == 3 && (bm.cs.round() as i32) != keys {
            return false;
        }
    }

    if filter.only_with_scores && bm.score_count <= 0 {
        return false;
    }

    if filter.only_with_replays && bm.replay_count <= 0 {
        return false;
    }

    if filter.min_stars > 0.01 && bm.star_rating < filter.min_stars - 1e-4 {
        return false;
    }
    if filter.max_stars < 14.99 && bm.star_rating > filter.max_stars + 1e-4 {
        return false;
    }

    if filter.status_filter != "all"
        && !match_status_name(&bm.ranked_status_name, &filter.status_filter)
    {
        return false;
    }

    if let Some(col_set) = collection_md5s {
        if !col_set.contains(&bm.md5.to_lowercase()) {
            return false;
        }
    }

    for tok in tokens {
        let hit = eval_token(bm, tok);
        let negated = match tok {
            QueryToken::Numeric { negated, .. }
            | QueryToken::TextProp { negated, .. }
            | QueryToken::FreeText { negated, .. } => *negated,
        };
        if negated {
            if hit {
                return false;
            }
        } else if !hit {
            return false;
        }
    }

    true
}

fn eval_token(bm: &LibraryBeatmapItem, tok: &QueryToken) -> bool {
    match tok {
        QueryToken::Numeric { key, op, val, .. } => {
            let lhs = match key.as_str() {
                "star" | "stars" | "sr" => bm.star_rating,
                "ar" => bm.ar as f64,
                "cs" | "key" | "keys" => bm.cs as f64,
                "od" => bm.od as f64,
                "hp" | "drain" => bm.hp as f64,
                "bpm" => bm.bpm,
                "length" | "len" => bm.length_ms / 1000.0,
                "objects" | "obj" => bm.object_count as f64,
                "scores" => bm.score_count as f64,
                "id" => bm.beatmap_id as f64,
                "set" | "setid" => bm.beatmap_set_id as f64,
                _ => return true,
            };
            op.eval_f64(lhs, *val)
        }
        QueryToken::TextProp { key, val, .. } => match key.as_str() {
            "mode" | "m" => match val.as_str() {
                "0" | "o" | "osu" | "std" | "standard" => bm.mode == 0,
                "1" | "t" | "taiko" => bm.mode == 1,
                "2" | "c" | "catch" | "ctb" | "fruits" => bm.mode == 2,
                "3" | "m" | "mania" => bm.mode == 3,
                _ => bm.mode_name.to_lowercase().contains(val),
            },
            "status" => match_status_name(&bm.ranked_status_name, val),
            "artist" => {
                bm.artist.to_lowercase().contains(val)
                    || bm.artist_unicode.to_lowercase().contains(val)
            }
            "title" => {
                bm.title.to_lowercase().contains(val)
                    || bm.title_unicode.to_lowercase().contains(val)
            }
            "creator" | "mapper" | "author" => bm.creator.to_lowercase().contains(val),
            "diff" | "version" => bm.version.to_lowercase().contains(val),
            "tag" | "tags" => bm.tags.to_lowercase().contains(val),
            "source" => bm.source_tag.to_lowercase().contains(val),
            "rank" | "grade" => match_grade(&bm.best_grade, val),
            "played" => {
                let played = !bm.last_played_utc.is_empty() || bm.score_count > 0;
                match val.as_str() {
                    "true" | "1" | "yes" => played,
                    "false" | "0" | "no" => !played,
                    _ => true,
                }
            }
            "unplayed" => {
                let unplayed = bm.last_played_utc.is_empty() && bm.score_count == 0;
                match val.as_str() {
                    "true" | "1" | "yes" => unplayed,
                    "false" | "0" | "no" => !unplayed,
                    _ => true,
                }
            }
            "hasreplay" | "replay" => {
                let has = bm.replay_count > 0;
                match val.as_str() {
                    "true" | "1" | "yes" => has,
                    "false" | "0" | "no" => !has,
                    _ => true,
                }
            }
            _ => true,
        },
        QueryToken::FreeText { text, .. } => {
            bm.title.to_lowercase().contains(text)
                || bm.title_unicode.to_lowercase().contains(text)
                || bm.artist.to_lowercase().contains(text)
                || bm.artist_unicode.to_lowercase().contains(text)
                || bm.creator.to_lowercase().contains(text)
                || bm.version.to_lowercase().contains(text)
                || bm.tags.to_lowercase().contains(text)
                || bm.source_tag.to_lowercase().contains(text)
                || bm.md5.to_lowercase() == *text
                || bm.beatmap_id.to_string() == *text
                || bm.beatmap_set_id.to_string() == *text
        }
    }
}

fn match_status_name(actual: &str, expected: &str) -> bool {
    let a = actual.to_lowercase();
    match expected {
        "r" | "ranked" => a == "ranked" || a == "approved",
        "a" | "approved" => a == "approved",
        "q" | "qualified" => a == "qualified",
        "l" | "loved" => a == "loved",
        "p" | "pending" | "wip" => a == "pending" || a == "wip",
        "g" | "graveyard" | "unsubmitted" | "unknown" => {
            a == "graveyard" || a == "unsubmitted" || a == "unknown" || a == "locallymodified"
        }
        _ => a.contains(expected),
    }
}

fn match_grade(actual: &str, expected: &str) -> bool {
    let a = actual.to_uppercase();
    match expected {
        "ss+" | "xh" => a == "XH",
        "ss" | "x" => a == "X" || a == "XH",
        "s+" | "sh" => a == "SH",
        "s" => a == "S" || a == "SH",
        "a" => a == "A",
        "b" => a == "B",
        "c" => a == "C",
        "d" => a == "D",
        "none" | "unplayed" => a.is_empty(),
        _ => a == expected.to_uppercase(),
    }
}

pub fn filter_and_sort_beatmaps(
    beatmaps: &[LibraryBeatmapItem],
    filter: &LibraryFilterState,
    collection_md5s: Option<&HashSet<String>>,
) -> Vec<usize> {
    let tokens = parse_search_query(&filter.query);
    let mut indices: Vec<usize> = beatmaps
        .iter()
        .enumerate()
        .filter(|(_, bm)| matches_beatmap(bm, &tokens, filter, collection_md5s))
        .map(|(idx, _)| idx)
        .collect();

    indices.sort_by(|&ai, &bi| {
        let a = &beatmaps[ai];
        let b = &beatmaps[bi];
        let ord = match filter.sort_field {
            SortField::Title => a.title.to_lowercase().cmp(&b.title.to_lowercase()),
            SortField::Artist => a.artist.to_lowercase().cmp(&b.artist.to_lowercase()),
            SortField::StarRating => a
                .star_rating
                .partial_cmp(&b.star_rating)
                .unwrap_or(std::cmp::Ordering::Equal),
            SortField::Bpm => a
                .bpm
                .partial_cmp(&b.bpm)
                .unwrap_or(std::cmp::Ordering::Equal),
            SortField::Length => a
                .length_ms
                .partial_cmp(&b.length_ms)
                .unwrap_or(std::cmp::Ordering::Equal),
            SortField::Creator => a.creator.to_lowercase().cmp(&b.creator.to_lowercase()),
            SortField::ScoreCount => a.score_count.cmp(&b.score_count),
            SortField::LastPlayed => a.last_played_utc.cmp(&b.last_played_utc),
            SortField::DateAdded => a.date_added_utc.cmp(&b.date_added_utc),
        };
        if filter.sort_descending {
            ord.reverse()
        } else {
            ord
        }
    });

    indices
}

fn eval_score_token(
    sc: &LibraryScoreItem,
    bm: Option<&LibraryBeatmapItem>,
    tok: &QueryToken,
) -> bool {
    match tok {
        QueryToken::Numeric { key, op, val, .. } => {
            let lhs = match key.as_str() {
                "star" | "stars" | "sr" => bm.map(|b| b.star_rating).unwrap_or(sc.beatmap_star_rating),
                "ar" => bm.map(|b| b.ar as f64).unwrap_or(0.0),
                "cs" | "key" | "keys" => bm.map(|b| b.cs as f64).unwrap_or(0.0),
                "od" => bm.map(|b| b.od as f64).unwrap_or(0.0),
                "hp" | "drain" => bm.map(|b| b.hp as f64).unwrap_or(0.0),
                "bpm" => bm.map(|b| b.bpm).unwrap_or(0.0),
                "length" | "len" => bm.map(|b| b.length_ms / 1000.0).unwrap_or(0.0),
                "objects" | "obj" => bm.map(|b| b.object_count as f64).unwrap_or(0.0),
                "scores" => bm.map(|b| b.score_count as f64).unwrap_or(1.0),
                "id" => bm.map(|b| b.beatmap_id as f64).unwrap_or(0.0),
                "set" | "setid" => bm.map(|b| b.beatmap_set_id as f64).unwrap_or(0.0),
                "acc" | "accuracy" => sc.accuracy,
                "pp" => sc.pp.unwrap_or(0.0),
                "combo" => sc.max_combo as f64,
                "miss" | "misses" => sc.count_miss as f64,
                _ => return true,
            };
            op.eval_f64(lhs, *val)
        }
        QueryToken::TextProp { key, val, .. } => match key.as_str() {
            "mode" | "m" => match val.as_str() {
                "0" | "o" | "osu" | "std" | "standard" => sc.mode == 0,
                "1" | "t" | "taiko" => sc.mode == 1,
                "2" | "c" | "catch" | "ctb" | "fruits" => sc.mode == 2,
                "3" | "m" | "mania" => sc.mode == 3,
                _ => sc.mode_name.to_lowercase().contains(val),
            },
            "status" => bm
                .map(|b| match_status_name(&b.ranked_status_name, val))
                .unwrap_or(false),
            "artist" => {
                sc.beatmap_artist.to_lowercase().contains(val)
                    || bm
                        .map(|b| b.artist_unicode.to_lowercase().contains(val))
                        .unwrap_or(false)
            }
            "title" => {
                sc.beatmap_title.to_lowercase().contains(val)
                    || bm
                        .map(|b| b.title_unicode.to_lowercase().contains(val))
                        .unwrap_or(false)
            }
            "creator" | "mapper" | "author" => sc.beatmap_creator.to_lowercase().contains(val),
            "diff" | "version" => sc.beatmap_version.to_lowercase().contains(val),
            "tag" | "tags" => bm
                .map(|b| b.tags.to_lowercase().contains(val))
                .unwrap_or(false),
            "source" => bm
                .map(|b| b.source_tag.to_lowercase().contains(val))
                .unwrap_or(false),
            "rank" | "grade" => match_grade(&sc.grade, val),
            "mod" | "mods" => {
                if val == "nm" || val == "nomod" || val == "none" {
                    sc.mods.is_empty()
                } else {
                    sc.mods.iter().any(|m| {
                        let base = m.split('(').next().unwrap_or(m);
                        base.eq_ignore_ascii_case(val)
                            || m.eq_ignore_ascii_case(val)
                            || m.to_lowercase().contains(&val.to_lowercase())
                    })
                }
            }
            "player" | "user" => sc.player_name.to_lowercase().contains(val),
            "hasreplay" | "replay" => match val.as_str() {
                "true" | "1" | "yes" => sc.has_replay,
                "false" | "0" | "no" => !sc.has_replay,
                _ => true,
            },
            "played" => !matches!(val.as_str(), "false" | "0" | "no"),
            "unplayed" => !matches!(val.as_str(), "true" | "1" | "yes"),
            _ => true,
        },
        QueryToken::FreeText { text, .. } => {
            sc.player_name.to_lowercase().contains(text)
                || sc.beatmap_title.to_lowercase().contains(text)
                || sc.beatmap_artist.to_lowercase().contains(text)
                || sc.beatmap_version.to_lowercase().contains(text)
                || sc.beatmap_creator.to_lowercase().contains(text)
                || sc.grade.to_lowercase() == *text
                || sc.mods.iter().any(|m| m.to_lowercase().contains(text))
                || sc.beatmap_md5.to_lowercase() == *text
                || bm
                    .map(|b| {
                        b.title_unicode.to_lowercase().contains(text)
                            || b.artist_unicode.to_lowercase().contains(text)
                            || b.tags.to_lowercase().contains(text)
                            || b.source_tag.to_lowercase().contains(text)
                    })
                    .unwrap_or(false)
        }
    }
}

pub fn filter_scores(
    scores: &[LibraryScoreItem],
    beatmaps: &[LibraryBeatmapItem],
    filter: &LibraryFilterState,
    collection_md5s: Option<&HashSet<String>>,
) -> Vec<usize> {
    let tokens = parse_search_query(&filter.query);
    let bm_map: HashMap<String, &LibraryBeatmapItem> = beatmaps
        .iter()
        .map(|b| (b.md5.to_lowercase(), b))
        .collect();

    let mut indices: Vec<usize> = scores
        .iter()
        .enumerate()
        .filter(|(_, sc)| {
            if let Some(m) = filter.mode_filter {
                if sc.mode != m {
                    return false;
                }
            }
            if filter.only_with_replays && !sc.has_replay {
                return false;
            }
            let md5_lower = sc.beatmap_md5.to_lowercase();
            if let Some(col) = collection_md5s {
                if !col.contains(&md5_lower) {
                    return false;
                }
            }

            let bm = bm_map.get(&md5_lower).copied();

            if let Some(keys) = filter.mania_keys_filter {
                if sc.mode == 3 {
                    if let Some(b) = bm {
                        if (b.cs.round() as i32) != keys {
                            return false;
                        }
                    }
                }
            }

            let sr = bm.map(|b| b.star_rating).unwrap_or(sc.beatmap_star_rating);
            if filter.min_stars > 0.01 && sr < filter.min_stars - 1e-4 {
                return false;
            }
            if filter.max_stars < 14.99 && sr > filter.max_stars + 1e-4 {
                return false;
            }

            if filter.status_filter != "all" {
                if let Some(b) = bm {
                    if !match_status_name(&b.ranked_status_name, &filter.status_filter) {
                        return false;
                    }
                } else {
                    return false;
                }
            }

            for tok in &tokens {
                let hit = eval_score_token(sc, bm, tok);
                let negated = match tok {
                    QueryToken::Numeric { negated, .. }
                    | QueryToken::TextProp { negated, .. }
                    | QueryToken::FreeText { negated, .. } => *negated,
                };
                if negated {
                    if hit {
                        return false;
                    }
                } else if !hit {
                    return false;
                }
            }
            true
        })
        .map(|(idx, _)| idx)
        .collect();

    indices.sort_by(|&ai, &bi| {
        let a = &scores[ai];
        let b = &scores[bi];
        let ba = bm_map.get(&a.beatmap_md5.to_lowercase()).copied();
        let bb = bm_map.get(&b.beatmap_md5.to_lowercase()).copied();
        let ord = match filter.sort_field {
            SortField::Title => a.beatmap_title.to_lowercase().cmp(&b.beatmap_title.to_lowercase()),
            SortField::Artist => a.beatmap_artist.to_lowercase().cmp(&b.beatmap_artist.to_lowercase()),
            SortField::StarRating => {
                let sa = ba.map(|x| x.star_rating).unwrap_or(a.beatmap_star_rating);
                let sb = bb.map(|x| x.star_rating).unwrap_or(b.beatmap_star_rating);
                sa.partial_cmp(&sb).unwrap_or(std::cmp::Ordering::Equal)
            }
            SortField::Bpm => {
                let pa = ba.map(|x| x.bpm).unwrap_or(0.0);
                let pb = bb.map(|x| x.bpm).unwrap_or(0.0);
                pa.partial_cmp(&pb).unwrap_or(std::cmp::Ordering::Equal)
            }
            SortField::Length => {
                let la = ba.map(|x| x.length_ms).unwrap_or(0.0);
                let lb = bb.map(|x| x.length_ms).unwrap_or(0.0);
                la.partial_cmp(&lb).unwrap_or(std::cmp::Ordering::Equal)
            }
            SortField::Creator => a.beatmap_creator.to_lowercase().cmp(&b.beatmap_creator.to_lowercase()),
            SortField::ScoreCount => a.total_score.cmp(&b.total_score),
            SortField::LastPlayed | SortField::DateAdded => a.date_utc.cmp(&b.date_utc),
        };
        if filter.sort_descending {
            ord.reverse()
        } else {
            ord
        }
    });

    indices
}

#[derive(Debug, Clone)]
pub struct BeatmapSetGroup {
    pub set_key: String,
    pub representative_index: usize,
    pub difficulty_indices: Vec<usize>,
    pub total_scores: i32,
    pub total_replays: i32,
    pub min_star: f64,
    pub max_star: f64,
}

pub fn compute_set_key(bm: &LibraryBeatmapItem) -> String {
    let explicit = bm.set_key.trim();
    if !explicit.is_empty() {
        return explicit.to_string();
    }
    if bm.beatmap_set_id > 0 {
        return format!("id:{}", bm.beatmap_set_id);
    }
    if !bm.osu_file_path.trim().is_empty() {
        if let Some(parent) = std::path::Path::new(bm.osu_file_path.trim()).parent() {
            let p = parent.to_string_lossy().to_lowercase();
            if !p.is_empty() && !p.contains("\\files\\") {
                return format!("dir:{p}");
            }
        }
    }
    format!(
        "meta:{}|{}|{}",
        bm.artist.trim().to_lowercase(),
        bm.title.trim().to_lowercase(),
        bm.creator.trim().to_lowercase()
    )
}

/// Group filtered beatmap indices into osu!lazer-style BeatmapSet groups.
/// Preserves the representative ordering from `filtered_indices` and sorts each set's
/// difficulties by `(mode, star_rating)` ascending.
pub fn group_filtered_beatmaps(
    beatmaps: &[LibraryBeatmapItem],
    filtered_indices: &[usize],
) -> Vec<BeatmapSetGroup> {
    let mut key_to_pos: HashMap<String, usize> = HashMap::new();
    let mut groups: Vec<BeatmapSetGroup> = Vec::new();

    for &bm_idx in filtered_indices {
        let Some(bm) = beatmaps.get(bm_idx) else {
            continue;
        };
        let key = compute_set_key(bm);
        if let Some(&pos) = key_to_pos.get(&key) {
            let g = &mut groups[pos];
            g.difficulty_indices.push(bm_idx);
            g.total_scores += bm.score_count;
            g.total_replays += bm.replay_count;
            if bm.star_rating < g.min_star {
                g.min_star = bm.star_rating;
            }
            if bm.star_rating > g.max_star {
                g.max_star = bm.star_rating;
            }
        } else {
            let pos = groups.len();
            key_to_pos.insert(key.clone(), pos);
            groups.push(BeatmapSetGroup {
                set_key: key,
                representative_index: bm_idx,
                difficulty_indices: vec![bm_idx],
                total_scores: bm.score_count,
                total_replays: bm.replay_count,
                min_star: bm.star_rating,
                max_star: bm.star_rating,
            });
        }
    }

    for g in &mut groups {
        g.difficulty_indices.sort_by(|&a, &b| {
            let ba = &beatmaps[a];
            let bb = &beatmaps[b];
            ba.mode.cmp(&bb.mode).then_with(|| {
                ba.star_rating
                    .partial_cmp(&bb.star_rating)
                    .unwrap_or(std::cmp::Ordering::Equal)
            })
        });
    }

    groups
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample_beatmaps() -> Vec<LibraryBeatmapItem> {
        vec![
            LibraryBeatmapItem {
                source: "lazer".into(),
                md5: "aaaa1111".into(),
                title: "Freedom Dive".into(),
                artist: "xi".into(),
                creator: "Nakagawa-Kanon".into(),
                version: "FOUR DIMENSIONS".into(),
                tags: "bms stream speed".into(),
                mode: 0,
                mode_name: "osu!".into(),
                star_rating: 7.72,
                bpm: 222.22,
                ar: 9.0,
                cs: 4.0,
                od: 8.0,
                hp: 6.0,
                length_ms: 256_000.0,
                ranked_status_name: "Ranked".into(),
                best_grade: "S".into(),
                score_count: 3,
                replay_count: 2,
                ..Default::default()
            },
            LibraryBeatmapItem {
                source: "stable".into(),
                md5: "bbbb2222".into(),
                title: "escape (the looking-glass)".into(),
                artist: "Kurokotei".into(),
                creator: "V1do-".into(),
                version: "Reveries".into(),
                tags: "4k dan hybrid ln".into(),
                mode: 3,
                mode_name: "osu!mania".into(),
                star_rating: 7.01,
                bpm: 160.0,
                ar: 5.0,
                cs: 4.0,
                od: 7.0,
                hp: 8.0,
                length_ms: 340_000.0,
                ranked_status_name: "Loved".into(),
                best_grade: "SH".into(),
                score_count: 1,
                replay_count: 1,
                ..Default::default()
            },
            LibraryBeatmapItem {
                source: "lazer".into(),
                md5: "cccc3333".into(),
                title: "Blade".into(),
                artist: "Hiiragi Magnetite".into(),
                creator: "Lude".into(),
                version: "Hard".into(),
                tags: "7k vocaloid".into(),
                mode: 3,
                mode_name: "osu!mania".into(),
                star_rating: 3.42,
                bpm: 147.0,
                ar: 5.0,
                cs: 7.0,
                od: 7.1,
                hp: 7.5,
                length_ms: 176_000.0,
                ranked_status_name: "Pending".into(),
                best_grade: String::new(),
                score_count: 0,
                replay_count: 0,
                ..Default::default()
            },
        ]
    }

    #[test]
    fn test_official_search_numeric_and_enum_filters() {
        let maps = sample_beatmaps();
        // Numeric star + bpm
        let mut f = LibraryFilterState {
            query: "star>7 bpm>=200".into(),
            ..Default::default()
        };
        let res = filter_and_sort_beatmaps(&maps, &f, None);
        assert_eq!(res, vec![0]);

        // Mania keys=7
        f.query = "mode=mania keys=7".into();
        let res = filter_and_sort_beatmaps(&maps, &f, None);
        assert_eq!(res, vec![2]);

        // Status loved + negation
        f.query = "status=loved -7k".into();
        let res = filter_and_sort_beatmaps(&maps, &f, None);
        assert_eq!(res, vec![1]);

        // Length in mm:ss format
        f.query = "length>5:00".into();
        let res = filter_and_sort_beatmaps(&maps, &f, None);
        assert_eq!(res, vec![1]);

        // Quoted phrase & grade
        f.query = "\"freedom dive\" rank=s".into();
        let res = filter_and_sort_beatmaps(&maps, &f, None);
        assert_eq!(res, vec![0]);

        // Collection filter
        f.query.clear();
        let mut col = HashSet::new();
        col.insert("bbbb2222".to_string());
        let res = filter_and_sort_beatmaps(&maps, &f, Some(&col));
        assert_eq!(res, vec![1]);
    }

    #[test]
    fn test_sorting_by_stars_and_scores() {
        let maps = sample_beatmaps();
        let mut f = LibraryFilterState {
            sort_field: SortField::StarRating,
            sort_descending: false,
            ..Default::default()
        };
        let asc = filter_and_sort_beatmaps(&maps, &f, None);
        assert_eq!(asc, vec![2, 1, 0]);

        f.sort_field = SortField::ScoreCount;
        f.sort_descending = true;
        let by_scores = filter_and_sort_beatmaps(&maps, &f, None);
        assert_eq!(by_scores, vec![0, 1, 2]);
    }

    #[test]
    fn test_beatmap_set_grouping_and_sorting() {
        let mut maps = sample_beatmaps();
        maps[0].set_key = "set_a".into();
        maps[0].mode = 3;
        maps[0].star_rating = 7.5;
        maps[1].set_key = "set_a".into();
        maps[1].mode = 3;
        maps[1].star_rating = 4.2;
        maps[2].set_key = "set_b".into();
        maps[2].mode = 3;
        maps[2].star_rating = 3.4;

        let groups = group_filtered_beatmaps(&maps, &[0, 2, 1]);
        assert_eq!(groups.len(), 2);
        assert_eq!(groups[0].set_key, "set_a");
        assert_eq!(groups[0].difficulty_indices, vec![1, 0]);
        assert_eq!(groups[1].set_key, "set_b");
        assert_eq!(groups[1].difficulty_indices, vec![2]);
    }

    #[test]
    fn test_filter_scores_official_syntax_and_sorting() {
        let maps = sample_beatmaps();
        let scores = vec![
            LibraryScoreItem {
                score_id: "s1".into(),
                source: "lazer".into(),
                beatmap_md5: "aaaa1111".into(),
                mode: 0,
                mode_name: "osu!".into(),
                player_name: "Cookiezi".into(),
                total_score: 980_000,
                max_combo: 2385,
                accuracy: 99.83,
                grade: "SH".into(),
                pp: Some(800.0),
                mods: vec!["HD".into(), "HR".into()],
                date_utc: "2025-01-02T00:00:00Z".into(),
                has_replay: true,
                beatmap_title: "Freedom Dive".into(),
                beatmap_artist: "xi".into(),
                beatmap_version: "FOUR DIMENSIONS".into(),
                beatmap_creator: "Nakagawa-Kanon".into(),
                beatmap_star_rating: 7.72,
                ..Default::default()
            },
            LibraryScoreItem {
                score_id: "s2".into(),
                source: "stable".into(),
                beatmap_md5: "bbbb2222".into(),
                mode: 3,
                mode_name: "osu!mania".into(),
                player_name: "PlayerB".into(),
                total_score: 940_000,
                max_combo: 1200,
                accuracy: 96.2,
                grade: "S".into(),
                pp: Some(420.0),
                mods: vec!["DT".into()],
                date_utc: "2025-02-01T00:00:00Z".into(),
                has_replay: true,
                beatmap_title: "escape (the looking-glass)".into(),
                beatmap_artist: "Kurokotei".into(),
                beatmap_version: "Reveries".into(),
                beatmap_creator: "V1do-".into(),
                beatmap_star_rating: 7.01,
                ..Default::default()
            },
        ];

        let mut f = LibraryFilterState {
            query: "star>7.5 rank=s mod=hd acc>=99".into(),
            ..Default::default()
        };
        let res = filter_scores(&scores, &maps, &f, None);
        assert_eq!(res, vec![0]);

        f.query = "status=loved keys=4 -mod=hd".into();
        let res = filter_scores(&scores, &maps, &f, None);
        assert_eq!(res, vec![1]);

        f.query.clear();
        f.sort_field = SortField::StarRating;
        f.sort_descending = false;
        let res = filter_scores(&scores, &maps, &f, None);
        assert_eq!(res, vec![1, 0]);
    }

    #[test]
    fn test_parameterized_mod_filter() {
        let maps = sample_beatmaps();
        let scores = vec![LibraryScoreItem {
            score_id: "s_param".into(),
            source: "lazer".into(),
            beatmap_md5: "aaaa1111".into(),
            mode: 3,
            mode_name: "osu!mania".into(),
            player_name: "Tester".into(),
            total_score: 950_000,
            accuracy: 98.5,
            grade: "S".into(),
            mods: vec!["DT(1.2x)".into(), "DA(AR9.5/OD9)".into()],
            ..Default::default()
        }];

        let mut f = LibraryFilterState {
            query: "mod=dt".into(),
            ..Default::default()
        };
        assert_eq!(filter_scores(&scores, &maps, &f, None), vec![0]);

        f.query = "mod=1.2x".into();
        assert_eq!(filter_scores(&scores, &maps, &f, None), vec![0]);

        f.query = "mod=da".into();
        assert_eq!(filter_scores(&scores, &maps, &f, None), vec![0]);

        f.query = "mod=ht".into();
        assert!(filter_scores(&scores, &maps, &f, None).is_empty());
    }
}
