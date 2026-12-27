using System.Globalization;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Game.Graphics;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Skinning;
using OsuReplayRenderer.Models;
using osuTK;
using osuTK.Graphics;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Authentic osu!stable-style skinned Ranking / Results Screen rendered inside osu!lazer's
/// headless pipeline. Resolves classic legacy skin textures (ranking-panel, ranking-title,
/// ranking-S/A/B/C/D/X/XH/SH, hit300/300g/100/100k/50/0, ranking-accuracy, ranking-maxcombo,
/// ranking-perfect, mod icons, and applause sample) with crisp vector fallbacks when missing.
/// </summary>
public sealed partial class StableResultsOverlay : Container
{
    private readonly ISkinSource? skin;
    private readonly ScoreInfo scoreInfo;
    private readonly BeatmapSummary beatmapSummary;
    private readonly string[] formattedMods;
    private readonly double unstableRate;
    private readonly double meanErrorMs;
    private readonly IReadOnlyList<double> hitErrorsMs;
    private readonly Texture? backgroundTexture;
    private readonly double backgroundDim;

    private Container? contentRoot;
    private Container? rankEmblem;
    private Container? leftPanel;
    private Container? headerBanner;

    public StableResultsOverlay(
        ISkinSource? skin,
        ScoreInfo scoreInfo,
        BeatmapSummary beatmapSummary,
        string[] formattedMods,
        double unstableRate,
        double meanErrorMs,
        IReadOnlyList<double> hitErrorsMs,
        Texture? backgroundTexture,
        double backgroundDim)
    {
        this.skin = skin;
        this.scoreInfo = scoreInfo;
        this.beatmapSummary = beatmapSummary;
        this.formattedMods = formattedMods ?? Array.Empty<string>();
        this.unstableRate = double.IsFinite(unstableRate) ? Math.Max(0.0, unstableRate) : 0.0;
        this.meanErrorMs = double.IsFinite(meanErrorMs) ? meanErrorMs : 0.0;
        this.hitErrorsMs = hitErrorsMs ?? Array.Empty<double>();
        this.backgroundTexture = backgroundTexture;
        this.backgroundDim = Math.Clamp(backgroundDim, 0.0, 1.0);

        RelativeSizeAxes = Axes.Both;
        Alpha = 0f;
        BuildLayout();
    }

    private Texture? GetSkinTexture(params string[] names)
    {
        if (skin == null)
            return null;

        foreach (var n in names)
        {
            if (string.IsNullOrWhiteSpace(n))
                continue;
            try
            {
                var tex = skin.GetTexture(n);
                if (tex != null && (tex.DisplayWidth > 4f || tex.DisplayHeight > 4f))
                    return tex;
            }
            catch { }
        }
        return null;
    }

    private static Drawable CreateFitSprite(Texture tex, float maxW, float maxH, Anchor anchor = Anchor.Centre, Anchor origin = Anchor.Centre)
    {
        float tw = Math.Max(1f, tex.DisplayWidth);
        float th = Math.Max(1f, tex.DisplayHeight);
        float scale = Math.Min(maxW / tw, maxH / th);
        return new Sprite
        {
            Anchor = anchor,
            Origin = origin,
            Texture = tex,
            Size = new Vector2(tw * scale, th * scale)
        };
    }

    private void BuildLayout()
    {
        // Background layer: beatmap cover + dimmed vignette matching stable ranking backdrop
        var bgChildren = new List<Drawable>
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = Hex("#0D1017") }
        };

        if (backgroundTexture != null)
        {
            bgChildren.Add(new Sprite
            {
                RelativeSizeAxes = Axes.Both,
                Texture = backgroundTexture,
                FillMode = FillMode.Fill,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre
            });
        }

        float veilAlpha = (float)Math.Clamp(0.45 + backgroundDim * 0.35, 0.45, 0.85);
        bgChildren.Add(new Box
        {
            RelativeSizeAxes = Axes.Both,
            Colour = new Color4(0.04f, 0.05f, 0.08f, veilAlpha)
        });

        Add(new Container { RelativeSizeAxes = Axes.Both, Children = bgChildren.ToArray() });

        // Top classic osu!stable dark header bar
        string titleLine = string.IsNullOrWhiteSpace(beatmapSummary.Artist)
            ? beatmapSummary.Title
            : $"{beatmapSummary.Artist} - {beatmapSummary.Title} [{beatmapSummary.Version}]";
        string mapperLine = string.IsNullOrWhiteSpace(beatmapSummary.Creator)
            ? "osu!stable Classic Results"
            : $"Beatmap by {beatmapSummary.Creator}";
        string playerLine = $"Played by {scoreInfo.User?.Username ?? "Guest"} on {scoreInfo.Date.ToLocalTime():yyyy-MM-dd HH:mm}";

        var titleTex = GetSkinTexture("ranking-title");
        Drawable titleRight = titleTex != null
            ? CreateFitSprite(titleTex, 240f, 64f, Anchor.CentreRight, Anchor.CentreRight)
            : new FillFlowContainer
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 1),
                Children = new Drawable[]
                {
                    new SpriteText
                    {
                        Anchor = Anchor.TopRight,
                        Origin = Anchor.TopRight,
                        Text = "RANKING",
                        Font = OsuFont.GetFont(size: 32f, weight: FontWeight.Bold),
                        Colour = Hex("#F8FAFC")
                    },
                    new SpriteText
                    {
                        Anchor = Anchor.TopRight,
                        Origin = Anchor.TopRight,
                        Text = "osu!stable Classic",
                        Font = OsuFont.GetFont(size: 12f, weight: FontWeight.SemiBold),
                        Colour = Hex("#FF66AB")
                    }
                }
            };

        headerBanner = new Container
        {
            RelativeSizeAxes = Axes.X,
            Height = 84f,
            Anchor = Anchor.TopLeft,
            Origin = Anchor.TopLeft,
            Children = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = new Color4(0.03f, 0.04f, 0.07f, 0.86f)
                },
                new Box
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    RelativeSizeAxes = Axes.X,
                    Height = 2f,
                    Colour = Hex("#FF66AB")
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 28f, Vertical = 10f },
                    Children = new Drawable[]
                    {
                        new FillFlowContainer
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Vertical,
                            Spacing = new Vector2(0, 2),
                            Children = new Drawable[]
                            {
                                new SpriteText
                                {
                                    Text = titleLine,
                                    Font = OsuFont.GetFont(size: 23f, weight: FontWeight.Bold),
                                    Colour = Color4.White
                                },
                                new SpriteText
                                {
                                    Text = mapperLine,
                                    Font = OsuFont.GetFont(size: 14f, weight: FontWeight.Regular),
                                    Colour = Hex("#CBD5E1")
                                },
                                new SpriteText
                                {
                                    Text = playerLine,
                                    Font = OsuFont.GetFont(size: 12.5f, weight: FontWeight.Regular),
                                    Colour = Hex("#94A3B8")
                                }
                            }
                        },
                        titleRight
                    }
                }
            }
        };

        // Main content container (scaled cleanly from 1280x720 reference)
        contentRoot = new Container
        {
            RelativeSizeAxes = Axes.Both,
            Padding = new MarginPadding { Top = 96f, Bottom = 24f, Left = 28f, Right = 28f }
        };

        // Left Ranking Panel (skinned texture or classic dark translucent card)
        var panelTex = GetSkinTexture("ranking-panel");
        leftPanel = BuildLeftRankingPanel(panelTex);

        // Right Grade Emblem + Mods + Perfect badge
        rankEmblem = BuildRightGradeSection();

        // Bottom Hit Error / UR Distribution Panel
        var bottomBar = BuildHitErrorSummaryBar();

        contentRoot.Add(new GridContainer
        {
            RelativeSizeAxes = Axes.Both,
            ColumnDimensions =
            [
                new Dimension(GridSizeMode.Relative, 0.56f),
                new Dimension(GridSizeMode.Relative, 0.44f)
            ],
            RowDimensions =
            [
                new Dimension(GridSizeMode.Relative, 1f)
            ],
            Content = new[]
            {
                new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Right = 18f, Bottom = 78f },
                        Child = leftPanel
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Left = 12f, Bottom = 78f },
                        Child = rankEmblem
                    }
                }
            }
        });

        contentRoot.Add(new Container
        {
            RelativeSizeAxes = Axes.X,
            Height = 68f,
            Anchor = Anchor.BottomLeft,
            Origin = Anchor.BottomLeft,
            Child = bottomBar
        });

        Add(headerBanner);
        Add(contentRoot);
    }

    private Container BuildLeftRankingPanel(Texture? panelTex)
    {
        var panelBgChildren = new List<Drawable>
        {
            new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(0.06f, 0.08f, 0.13f, 0.80f)
            }
        };

        if (panelTex != null)
        {
            panelBgChildren.Add(new Sprite
            {
                RelativeSizeAxes = Axes.Both,
                Texture = panelTex,
                FillMode = FillMode.Fill,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Alpha = 0.16f
            });
        }

        // Classic score value (prefer legacy total score in stable results style)
        long displayScore = scoreInfo.LegacyTotalScore is > 0
            ? scoreInfo.LegacyTotalScore.Value
            : scoreInfo.TotalScore;

        int modeId = scoreInfo.Ruleset?.OnlineID ?? 0;
        var stats = scoreInfo.Statistics;

        int cGeki = GetStat(stats, HitResult.Perfect);
        int c300 = GetStat(stats, HitResult.Great);
        int cKatu = GetStat(stats, HitResult.Good);
        int c100 = GetStat(stats, HitResult.Ok);
        int c50 = GetStat(stats, HitResult.Meh);
        int cMiss = GetStat(stats, HitResult.Miss);

        // Build classic 2x3 hit judgement grid
        Drawable[] row1;
        Drawable[] row2;
        Drawable[] row3;

        if (modeId == 3) // Mania: 300g / 300 / 200 / 100 / 50 / Miss
        {
            row1 =
            [
                BuildHitCell(cGeki, "MAX", Hex("#F8FAFC"), "mania-hit300g", "hit300g"),
                BuildHitCell(c300, "300", Hex("#38BDF8"), "mania-hit300", "hit300")
            ];
            row2 =
            [
                BuildHitCell(cKatu, "200", Hex("#C084FC"), "mania-hit200", "hit300k", "hit100k"),
                BuildHitCell(c100, "100", Hex("#34D399"), "mania-hit100", "hit100")
            ];
            row3 =
            [
                BuildHitCell(c50, "50", Hex("#FBBF24"), "mania-hit50", "hit50"),
                BuildHitCell(cMiss, "MISS", Hex("#FB7185"), "mania-hit0", "hit0")
            ];
        }
        else
        {
            row1 =
            [
                BuildHitCell(c300, "300", Hex("#38BDF8"), "hit300"),
                BuildHitCell(cGeki, "GEKI", Hex("#F8FAFC"), "hit300g")
            ];
            row2 =
            [
                BuildHitCell(c100, "100", Hex("#34D399"), "hit100"),
                BuildHitCell(cKatu, "KATU", Hex("#C084FC"), "hit100k")
            ];
            row3 =
            [
                BuildHitCell(c50, "50", Hex("#FBBF24"), "hit50"),
                BuildHitCell(cMiss, "MISS", Hex("#FB7185"), "hit0")
            ];
        }

        // Max Combo & Accuracy labels (always crisp text so blank transparent skin placeholders never hide them)
        Drawable comboTitle = new SpriteText
        {
            Text = "MAX COMBO",
            Font = OsuFont.GetFont(size: 13f, weight: FontWeight.Bold),
            Colour = Hex("#94A3B8")
        };

        Drawable accTitle = new SpriteText
        {
            Anchor = Anchor.TopRight,
            Origin = Anchor.TopRight,
            Text = "ACCURACY",
            Font = OsuFont.GetFont(size: 13f, weight: FontWeight.Bold),
            Colour = Hex("#94A3B8")
        };

        var body = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.Both,
            Direction = FillDirection.Vertical,
            Spacing = new Vector2(0, 14f),
            Padding = new MarginPadding(22f),
            Children = new Drawable[]
            {
                // Score Header Strip
                new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 76f,
                    Masking = true,
                    CornerRadius = 10f,
                    BorderThickness = 1.5f,
                    BorderColour = new Color4(1f, 1f, 1f, 0.14f),
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(0.03f, 0.04f, 0.08f, 0.72f) },
                        new SpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            X = 18f,
                            Text = "SCORE",
                            Font = OsuFont.GetFont(size: 18f, weight: FontWeight.Bold),
                            Colour = Hex("#94A3B8")
                        },
                        new SpriteText
                        {
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            X = -18f,
                            Text = displayScore.ToString("00000000", CultureInfo.InvariantCulture),
                            Font = OsuFont.GetFont(size: 46f, weight: FontWeight.Bold, fixedWidth: true),
                            Colour = Color4.White
                        }
                    }
                },
                // 3x2 Hit judgements
                new GridContainer
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 200f,
                    ColumnDimensions =
                    [
                        new Dimension(GridSizeMode.Relative, 0.5f),
                        new Dimension(GridSizeMode.Relative, 0.5f)
                    ],
                    RowDimensions =
                    [
                        new Dimension(GridSizeMode.Relative, 1f / 3f),
                        new Dimension(GridSizeMode.Relative, 1f / 3f),
                        new Dimension(GridSizeMode.Relative, 1f / 3f)
                    ],
                    Content = new[] { row1, row2, row3 }
                },
                // Divider
                new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 1.5f,
                    Colour = new Color4(1f, 1f, 1f, 0.14f)
                },
                // Max Combo + Accuracy Row
                new GridContainer
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 76f,
                    ColumnDimensions =
                    [
                        new Dimension(GridSizeMode.Relative, 0.5f),
                        new Dimension(GridSizeMode.Relative, 0.5f)
                    ],
                    RowDimensions = [new Dimension(GridSizeMode.Relative, 1f)],
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            new FillFlowContainer
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 4),
                                Children = new Drawable[]
                                {
                                    comboTitle,
                                    new SpriteText
                                    {
                                        Text = $"{scoreInfo.MaxCombo}x",
                                        Font = OsuFont.GetFont(size: 36f, weight: FontWeight.Bold, fixedWidth: true),
                                        Colour = Hex("#F8FAFC")
                                    }
                                }
                            },
                            new FillFlowContainer
                            {
                                Anchor = Anchor.CentreRight,
                                Origin = Anchor.CentreRight,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 4),
                                Children = new Drawable[]
                                {
                                    accTitle,
                                    new SpriteText
                                    {
                                        Anchor = Anchor.TopRight,
                                        Origin = Anchor.TopRight,
                                        Text = $"{scoreInfo.Accuracy * 100.0:0.00}%",
                                        Font = OsuFont.GetFont(size: 36f, weight: FontWeight.Bold, fixedWidth: true),
                                        Colour = Hex("#6CE5E8")
                                    }
                                }
                            }
                        }
                    }
                }
            }
        };

        panelBgChildren.Add(body);

        return new Container
        {
            RelativeSizeAxes = Axes.Both,
            Masking = true,
            CornerRadius = 14f,
            BorderThickness = 1.5f,
            BorderColour = new Color4(1f, 1f, 1f, 0.16f),
            EdgeEffect = new EdgeEffectParameters
            {
                Type = EdgeEffectType.Shadow,
                Colour = new Color4(0f, 0f, 0f, 0.55f),
                Offset = new Vector2(0f, 6f),
                Radius = 18f,
                Roundness = 14f
            },
            Children = panelBgChildren.ToArray()
        };
    }

    private Drawable BuildHitCell(int count, string fallbackLabel, Color4 accentColor, params string[] textureNames)
    {
        var tex = GetSkinTexture(textureNames);
        Drawable icon = tex != null
            ? CreateFitSprite(tex, 64f, 40f, Anchor.CentreLeft, Anchor.CentreLeft)
            : new CircularContainer
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                AutoSizeAxes = Axes.Both,
                Masking = true,
                BorderThickness = 1.5f,
                BorderColour = new Color4(accentColor.R, accentColor.G, accentColor.B, 0.65f),
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = new Color4(accentColor.R, accentColor.G, accentColor.B, 0.22f)
                    },
                    new SpriteText
                    {
                        Text = fallbackLabel,
                        Font = OsuFont.GetFont(size: 16f, weight: FontWeight.Bold),
                        Colour = accentColor,
                        Margin = new MarginPadding { Horizontal = 12f, Vertical = 6f }
                    }
                }
            };

        return new Container
        {
            RelativeSizeAxes = Axes.Both,
            Padding = new MarginPadding { Horizontal = 10f, Vertical = 6f },
            Children = new Drawable[]
            {
                icon,
                new SpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    X = 76f,
                    Text = $"{count}x",
                    Font = OsuFont.GetFont(size: 28f, weight: FontWeight.Bold, fixedWidth: true),
                    Colour = Color4.White
                }
            }
        };
    }

    private Container BuildRightGradeSection()
    {
        string gradeKey = scoreInfo.Rank switch
        {
            ScoreRank.XH => "XH",
            ScoreRank.X => "X",
            ScoreRank.SH => "SH",
            ScoreRank.S => "S",
            ScoreRank.A => "A",
            ScoreRank.B => "B",
            ScoreRank.C => "C",
            _ => "D"
        };

        var gradeTex = GetSkinTexture($"ranking-{gradeKey}", $"ranking-{gradeKey.ToLowerInvariant()}", $"ranking-{gradeKey}-small");
        Color4 gradeColor = gradeKey switch
        {
            "XH" or "X" => Hex("#FDE047"),
            "SH" => Hex("#E2E8F0"),
            "S" => Hex("#FACC15"),
            "A" => Hex("#4ADE80"),
            "B" => Hex("#38BDF8"),
            "C" => Hex("#C084FC"),
            _ => Hex("#FB7185")
        };

        Drawable bigRank = gradeTex != null
            ? CreateFitSprite(
                gradeTex,
                (gradeTex.DisplayWidth / Math.Max(1f, gradeTex.DisplayHeight) > 2.2f) ? 560f : 300f,
                300f,
                Anchor.Centre,
                Anchor.Centre)
            : new CircularContainer
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Size = new Vector2(240f),
                Masking = true,
                BorderThickness = 6f,
                BorderColour = gradeColor,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Colour = new Color4(0f, 0f, 0f, 0.55f),
                    Offset = new Vector2(0f, 8f),
                    Radius = 22f,
                    Roundness = 120f
                },
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = new Color4(gradeColor.R, gradeColor.G, gradeColor.B, 0.16f)
                    },
                    new SpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Text = gradeKey == "XH" ? "SS+" : gradeKey == "X" ? "SS" : gradeKey == "SH" ? "S+" : gradeKey,
                        Font = OsuFont.GetFont(size: 112f, weight: FontWeight.Bold),
                        Colour = gradeColor
                    }
                }
            };

        // Parameterized Mod Pills row
        var modsRow = new FillFlowContainer
        {
            Anchor = Anchor.BottomCentre,
            Origin = Anchor.BottomCentre,
            AutoSizeAxes = Axes.Both,
            Direction = FillDirection.Full,
            Spacing = new Vector2(8f, 6f),
            Margin = new MarginPadding { Bottom = 14f }
        };

        if (formattedMods.Length == 0)
        {
            modsRow.Add(CreateModPill("NM", Hex("#64748B")));
        }
        else
        {
            foreach (var modText in formattedMods)
            {
                string baseAcr = modText.Split('(')[0].ToUpperInvariant();
                Color4 col = GetModColor(baseAcr);
                modsRow.Add(CreateModPill(modText, col));
            }
        }

        // Perfect / FC indicator badge
        bool isPerfect = GetStat(scoreInfo.Statistics, HitResult.Miss) == 0 &&
                         GetStat(scoreInfo.Statistics, HitResult.Meh) == 0 &&
                         GetStat(scoreInfo.Statistics, HitResult.Ok) == 0;
        bool isFc = GetStat(scoreInfo.Statistics, HitResult.Miss) == 0;

        var children = new List<Drawable>
        {
            bigRank,
            modsRow
        };

        if (isPerfect)
        {
            var perfectTex = GetSkinTexture("ranking-perfect");
            children.Add(perfectTex != null
                ? new Container
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Y = 12f,
                    AutoSizeAxes = Axes.Both,
                    Child = CreateFitSprite(perfectTex, 220f, 52f, Anchor.Centre, Anchor.Centre)
                }
                : CreateStatusBanner("PERFECT", Hex("#FDE047")));
        }
        else if (isFc)
        {
            children.Add(CreateStatusBanner("FULL COMBO", Hex("#4ADE80")));
        }

        return new Container
        {
            RelativeSizeAxes = Axes.Both,
            Children = children.ToArray()
        };
    }

    private Container BuildHitErrorSummaryBar()
    {
        string meanStr = TosuOverlayContainer.FormatMeanErrorMs(meanErrorMs);
        double minErr = hitErrorsMs.Count > 0 ? hitErrorsMs.Min() : 0.0;
        double maxErr = hitErrorsMs.Count > 0 ? hitErrorsMs.Max() : 0.0;

        // Histogram of hit errors (-100ms..+100ms, 40 bins)
        const int bins = 40;
        var counts = new int[bins];
        int maxCount = 1;
        foreach (double err in hitErrorsMs)
        {
            if (!double.IsFinite(err)) continue;
            int idx = Math.Clamp((int)Math.Floor(((err + 100.0) / 200.0) * bins), 0, bins - 1);
            counts[idx]++;
            if (counts[idx] > maxCount) maxCount = counts[idx];
        }

        var histContainer = new Container
        {
            RelativeSizeAxes = Axes.Both,
            Padding = new MarginPadding { Horizontal = 6f, Vertical = 4f }
        };

        float barRelW = 1f / bins;
        for (int i = 0; i < bins; i++)
        {
            if (counts[i] == 0) continue;
            float h = Math.Clamp(counts[i] / (float)maxCount, 0.14f, 1f);
            float centerMs = -100f + (i + 0.5f) * (200f / bins);
            Color4 c = Math.Abs(centerMs) <= 24f ? Hex("#38BDF8")
                : Math.Abs(centerMs) <= 55f ? Hex("#34D399")
                : Hex("#FBBF24");

            histContainer.Add(new Box
            {
                Anchor = Anchor.BottomLeft,
                Origin = Anchor.BottomLeft,
                RelativePositionAxes = Axes.X,
                RelativeSizeAxes = Axes.Both,
                X = i * barRelW,
                Width = barRelW * 0.85f,
                Height = h,
                Colour = c
            });
        }

        histContainer.Add(new Box
        {
            Anchor = Anchor.Centre,
            Origin = Anchor.Centre,
            Width = 1.5f,
            RelativeSizeAxes = Axes.Y,
            Colour = new Color4(1f, 1f, 1f, 0.55f)
        });

        return new Container
        {
            RelativeSizeAxes = Axes.Both,
            Masking = true,
            CornerRadius = 10f,
            BorderThickness = 1.2f,
            BorderColour = new Color4(1f, 1f, 1f, 0.14f),
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(0.05f, 0.06f, 0.10f, 0.82f) },
                new GridContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 18f, Vertical = 8f },
                    ColumnDimensions =
                    [
                        new Dimension(GridSizeMode.Absolute, 240f),
                        new Dimension(GridSizeMode.Distributed),
                        new Dimension(GridSizeMode.Absolute, 240f)
                    ],
                    RowDimensions = [new Dimension(GridSizeMode.Relative, 1f)],
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            new FillFlowContainer
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 2),
                                Children = new Drawable[]
                                {
                                    new SpriteText
                                    {
                                        Text = $"{unstableRate:0.00} UR",
                                        Font = OsuFont.GetFont(size: 22f, weight: FontWeight.Bold, fixedWidth: true),
                                        Colour = Hex("#F8FAFC")
                                    },
                                    new SpriteText
                                    {
                                        Text = $"AVG {meanStr}  |  SAMPLES {hitErrorsMs.Count}",
                                        Font = OsuFont.GetFont(size: 11f, weight: FontWeight.Regular, fixedWidth: true),
                                        Colour = Hex("#94A3B8")
                                    }
                                }
                            },
                            histContainer,
                            new FillFlowContainer
                            {
                                Anchor = Anchor.CentreRight,
                                Origin = Anchor.CentreRight,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 2),
                                Children = new Drawable[]
                                {
                                    new SpriteText
                                    {
                                        Anchor = Anchor.TopRight,
                                        Origin = Anchor.TopRight,
                                        Text = "HIT ERROR DISTRIBUTION",
                                        Font = OsuFont.GetFont(size: 10.5f, weight: FontWeight.Bold),
                                        Colour = Hex("#6CE5E8")
                                    },
                                    new SpriteText
                                    {
                                        Anchor = Anchor.TopRight,
                                        Origin = Anchor.TopRight,
                                        Text = $"RANGE {TosuOverlayContainer.FormatMeanErrorMs(minErr)} .. {TosuOverlayContainer.FormatMeanErrorMs(maxErr)}",
                                        Font = OsuFont.GetFont(size: 11f, weight: FontWeight.Regular, fixedWidth: true),
                                        Colour = Hex("#CBD5E1")
                                    }
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    public void PlayAppearAnimation()
    {
        this.FadeIn(320, Easing.OutQuint);
        if (headerBanner != null)
            headerBanner.MoveToY(-40f).MoveToY(0f, 380, Easing.OutQuint);
        if (leftPanel != null)
            leftPanel.MoveToX(-36f).MoveToX(0f, 420, Easing.OutQuint);
        if (rankEmblem != null)
            rankEmblem.ScaleTo(1.22f).ScaleTo(1.0f, 480, Easing.OutBack);
    }

    private static Drawable CreateStatusBanner(string label, Color4 color) => new CircularContainer
    {
        Anchor = Anchor.TopCentre,
        Origin = Anchor.TopCentre,
        Y = 14f,
        AutoSizeAxes = Axes.Both,
        Masking = true,
        BorderThickness = 1.5f,
        BorderColour = new Color4(color.R, color.G, color.B, 0.75f),
        Children = new Drawable[]
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(color.R, color.G, color.B, 0.18f) },
            new SpriteText
            {
                Text = label,
                Font = OsuFont.GetFont(size: 14f, weight: FontWeight.Bold),
                Colour = color,
                Margin = new MarginPadding { Horizontal = 16f, Vertical = 5f }
            }
        }
    };

    private static Drawable CreateModPill(string text, Color4 color) => new CircularContainer
    {
        AutoSizeAxes = Axes.Both,
        Masking = true,
        BorderThickness = 1.5f,
        BorderColour = new Color4(color.R, color.G, color.B, 0.80f),
        Children = new Drawable[]
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(color.R, color.G, color.B, 0.24f) },
            new SpriteText
            {
                Text = text,
                Font = OsuFont.GetFont(size: 14f, weight: FontWeight.Bold),
                Colour = Color4.White,
                Margin = new MarginPadding { Horizontal = 12f, Vertical = 5f }
            }
        }
    };

    private static int GetStat(Dictionary<HitResult, int> stats, HitResult key)
        => stats.TryGetValue(key, out int v) ? v : 0;

    private static Color4 GetModColor(string acr) => acr switch
    {
        "DT" or "NC" => Hex("#F472B6"),
        "HR" => Hex("#F87171"),
        "HD" => Hex("#FBBF24"),
        "FL" => Hex("#CBD5E1"),
        "EZ" => Hex("#4ADE80"),
        "HT" or "DC" => Hex("#60A5FA"),
        "DA" => Hex("#A78BFA"),
        "WU" or "WD" => Hex("#2DD4BF"),
        _ => Hex("#38BDF8")
    };

    private static Color4 Hex(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 6)
        {
            byte r = byte.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte g = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte b = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new Color4(r, g, b, 255);
        }
        return Color4.White;
    }
}
