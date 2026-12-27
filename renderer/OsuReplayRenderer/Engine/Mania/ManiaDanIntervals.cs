// Ported from LeoBlackMT/osumania_map_analyser (MIT License)
// Source: js/estimator/intervals/*, js/estimator/reworkEstimatorUtils.js, js/estimator/rcDifficultyFormat.js

using System.Globalization;
using System.Text.RegularExpressions;

namespace OsuReplayRenderer.Engine.Mania;

public readonly record struct DanInterval(double Lower, double Upper, string Label);

public sealed class ManiaDanEstimate
{
    public string RcLabel { get; init; } = string.Empty;
    public string RcBase { get; init; } = string.Empty;
    public string RcDegree { get; init; } = string.Empty;
    public double? RcNumeric { get; init; }
    public double RcTierProgress { get; init; }

    public bool ShowLnDan { get; init; }
    public string LnLabel { get; init; } = string.Empty;
    public string LnBase { get; init; } = string.Empty;
    public string LnDegree { get; init; } = string.Empty;
    public double LnTierProgress { get; init; }
    public double LnEffectiveSr { get; init; }

    public string CombinedLabel => ShowLnDan && !string.IsNullOrEmpty(LnLabel)
        ? $"{RcLabel} || {LnLabel}"
        : RcLabel;
}

public static class ManiaDanIntervals
{
    public static readonly DanInterval[] Rc4K =
    [
        new(1.502, 1.631, "Intro 1 low"),
        new(1.631, 1.760, "Intro 1 mid/low"),
        new(1.760, 1.890, "Intro 1 mid"),
        new(1.890, 2.019, "Intro 1 mid/high"),
        new(2.019, 2.148, "Intro 1 high"),
        new(2.148, 2.278, "Intro 2 low"),
        new(2.278, 2.407, "Intro 2 mid/low"),
        new(2.407, 2.502, "Intro 2 mid"),
        new(2.502, 2.560, "Intro 2 mid/high"),
        new(2.560, 2.619, "Intro 2 high"),
        new(2.619, 2.679, "Intro 3 low"),
        new(2.679, 2.737, "Intro 3 mid/low"),
        new(2.737, 2.821, "Intro 3 mid"),
        new(2.821, 2.929, "Intro 3 mid/high"),
        new(2.929, 3.037, "Intro 3 high"),
        new(3.037, 3.145, "Reform 1 low"),
        new(3.145, 3.253, "Reform 1 mid/low"),
        new(3.253, 3.346, "Reform 1 mid"),
        new(3.346, 3.424, "Reform 1 mid/high"),
        new(3.424, 3.503, "Reform 1 high"),
        new(3.503, 3.581, "Reform 2 low"),
        new(3.581, 3.659, "Reform 2 mid/low"),
        new(3.659, 3.701, "Reform 2 mid"),
        new(3.701, 3.708, "Reform 2 mid/high"),
        new(3.708, 3.714, "Reform 2 high"),
        new(3.714, 3.720, "Reform 3 low"),
        new(3.720, 3.727, "Reform 3 mid/low"),
        new(3.727, 3.810, "Reform 3 mid"),
        new(3.810, 3.970, "Reform 3 mid/high"),
        new(3.970, 4.130, "Reform 3 high"),
        new(4.130, 4.290, "Reform 4 low"),
        new(4.290, 4.450, "Reform 4 mid/low"),
        new(4.450, 4.569, "Reform 4 mid"),
        new(4.569, 4.648, "Reform 4 mid/high"),
        new(4.648, 4.726, "Reform 4 high"),
        new(4.726, 4.804, "Reform 5 low"),
        new(4.804, 4.883, "Reform 5 mid/low"),
        new(4.883, 4.972, "Reform 5 mid"),
        new(4.972, 5.072, "Reform 5 mid/high"),
        new(5.072, 5.173, "Reform 5 high"),
        new(5.173, 5.273, "Reform 6 low"),
        new(5.273, 5.373, "Reform 6 mid/low"),
        new(5.373, 5.441, "Reform 6 mid"),
        new(5.441, 5.476, "Reform 6 mid/high"),
        new(5.476, 5.511, "Reform 6 high"),
        new(5.511, 5.547, "Reform 7 low"),
        new(5.547, 5.582, "Reform 7 mid/low"),
        new(5.582, 5.646, "Reform 7 mid"),
        new(5.646, 5.738, "Reform 7 mid/high"),
        new(5.738, 5.829, "Reform 7 high"),
        new(5.829, 5.921, "Reform 8 low"),
        new(5.921, 6.013, "Reform 8 mid/low"),
        new(6.013, 6.069, "Reform 8 mid"),
        new(6.069, 6.090, "Reform 8 mid/high"),
        new(6.090, 6.110, "Reform 8 high"),
        new(6.110, 6.130, "Reform 9 low"),
        new(6.130, 6.151, "Reform 9 mid/low"),
        new(6.151, 6.205, "Reform 9 mid"),
        new(6.205, 6.294, "Reform 9 mid/high"),
        new(6.294, 6.382, "Reform 9 high"),
        new(6.382, 6.471, "Reform 10 low"),
        new(6.471, 6.560, "Reform 10 mid/low"),
        new(6.560, 6.616, "Reform 10 mid"),
        new(6.616, 6.641, "Reform 10 mid/high"),
        new(6.641, 6.666, "Reform 10 high"),
        new(6.666, 6.691, "Alpha low"),
        new(6.691, 6.716, "Alpha mid/low"),
        new(6.716, 6.773, "Alpha mid"),
        new(6.773, 6.860, "Alpha mid/high"),
        new(6.860, 6.947, "Alpha high"),
        new(6.947, 7.034, "Beta low"),
        new(7.034, 7.121, "Beta mid/low"),
        new(7.121, 7.214, "Beta mid"),
        new(7.214, 7.312, "Beta mid/high"),
        new(7.312, 7.410, "Beta high"),
        new(7.410, 7.509, "Gamma low"),
        new(7.509, 7.607, "Gamma mid/low"),
        new(7.607, 7.705, "Gamma mid"),
        new(7.705, 7.803, "Gamma mid/high"),
        new(7.803, 7.901, "Gamma high"),
        new(7.901, 8.000, "Delta low"),
        new(8.000, 8.098, "Delta mid/low"),
        new(8.098, 8.244, "Delta mid"),
        new(8.244, 8.438, "Delta mid/high"),
        new(8.438, 8.631, "Delta high"),
        new(8.631, 8.825, "Epsilon low"),
        new(8.825, 9.019, "Epsilon mid/low"),
        new(9.019, 9.172, "Epsilon mid"),
        new(9.172, 9.285, "Epsilon mid/high"),
        new(9.285, 9.398, "Epsilon high"),
        new(9.398, 9.511, "Emik Zeta low"),
        new(9.511, 9.624, "Emik Zeta mid/low"),
        new(9.624, 9.742, "Emik Zeta mid"),
        new(9.742, 9.867, "Emik Zeta mid/high"),
        new(9.867, 9.991, "Emik Zeta high"),
        new(9.991, 10.116, "Thaumiel Eta low"),
        new(10.116, 10.241, "Thaumiel Eta mid/low"),
        new(10.241, 10.358, "Thaumiel Eta mid"),
        new(10.358, 10.468, "Thaumiel Eta mid/high"),
        new(10.468, 10.578, "Thaumiel Eta high"),
        new(10.578, 10.689, "CloverWisp Theta low"),
        new(10.689, 10.799, "CloverWisp Theta mid/low"),
        new(10.799, 10.909, "CloverWisp Theta mid"),
        new(10.909, 11.019, "CloverWisp Theta mid/high"),
        new(11.019, 11.129, "CloverWisp Theta high"),
    ];

    public static readonly DanInterval[] RcExt4K =
    [
        new(1.502, 1.631, "Intro 1 low"),
        new(1.631, 1.760, "Intro 1 mid/low"),
        new(1.760, 1.890, "Intro 1 mid"),
        new(1.890, 2.019, "Intro 1 mid/high"),
        new(2.019, 2.148, "Intro 1 high"),
        new(2.148, 2.278, "Intro 2 low"),
        new(2.278, 2.407, "Intro 2 mid/low"),
        new(2.407, 2.502, "Intro 2 mid"),
        new(2.502, 2.560, "Intro 2 mid/high"),
        new(2.560, 2.619, "Intro 2 high"),
        new(2.619, 2.679, "Intro 3 low"),
        new(2.679, 2.737, "Intro 3 mid/low"),
        new(2.737, 2.821, "Intro 3 mid"),
        new(2.821, 2.929, "Intro 3 mid/high"),
        new(2.929, 3.037, "Intro 3 high"),
        new(3.037, 3.145, "Reform 1 low"),
        new(3.145, 3.253, "Reform 1 mid/low"),
        new(3.253, 3.346, "Reform 1 mid"),
        new(3.346, 3.424, "Reform 1 mid/high"),
        new(3.424, 3.503, "Reform 1 high"),
        new(3.503, 3.581, "Reform 2 low"),
        new(3.581, 3.659, "Reform 2 mid/low"),
        new(3.659, 3.701, "Reform 2 mid"),
        new(3.701, 3.708, "Reform 2 mid/high"),
        new(3.708, 3.714, "Reform 2 high"),
        new(3.714, 3.720, "Reform 3 low"),
        new(3.720, 3.727, "Reform 3 mid/low"),
        new(3.727, 3.810, "Reform 3 mid"),
        new(3.810, 3.970, "Reform 3 mid/high"),
        new(3.970, 4.130, "Reform 3 high"),
        new(4.130, 4.290, "Reform 4 low"),
        new(4.290, 4.450, "Reform 4 mid/low"),
        new(4.450, 4.569, "Reform 4 mid"),
        new(4.569, 4.648, "Reform 4 mid/high"),
        new(4.648, 4.726, "Reform 4 high"),
        new(4.726, 4.804, "Reform 5 low"),
        new(4.804, 4.883, "Reform 5 mid/low"),
        new(4.883, 4.972, "Reform 5 mid"),
        new(4.972, 5.072, "Reform 5 mid/high"),
        new(5.072, 5.173, "Reform 5 high"),
        new(5.173, 5.273, "Reform 6 low"),
        new(5.273, 5.373, "Reform 6 mid/low"),
        new(5.373, 5.441, "Reform 6 mid"),
        new(5.441, 5.476, "Reform 6 mid/high"),
        new(5.476, 5.511, "Reform 6 high"),
        new(5.511, 5.547, "Reform 7 low"),
        new(5.547, 5.582, "Reform 7 mid/low"),
        new(5.582, 5.646, "Reform 7 mid"),
        new(5.646, 5.738, "Reform 7 mid/high"),
        new(5.738, 5.829, "Reform 7 high"),
        new(5.829, 5.921, "Reform 8 low"),
        new(5.921, 6.013, "Reform 8 mid/low"),
        new(6.013, 6.069, "Reform 8 mid"),
        new(6.069, 6.090, "Reform 8 mid/high"),
        new(6.090, 6.110, "Reform 8 high"),
        new(6.110, 6.130, "Reform 9 low"),
        new(6.130, 6.151, "Reform 9 mid/low"),
        new(6.151, 6.205, "Reform 9 mid"),
        new(6.205, 6.294, "Reform 9 mid/high"),
        new(6.294, 6.382, "Reform 9 high"),
        new(6.382, 6.471, "Reform 10 low"),
        new(6.471, 6.560, "Reform 10 mid/low"),
        new(6.560, 6.616, "Reform 10 mid"),
        new(6.616, 6.641, "Reform 10 mid/high"),
        new(6.641, 6.666, "Reform 10 high"),
        new(6.666, 6.691, "Alpha low"),
        new(6.691, 6.716, "Alpha mid/low"),
        new(6.716, 6.773, "Alpha mid"),
        new(6.773, 6.860, "Alpha mid/high"),
        new(6.860, 6.947, "Alpha high"),
        new(6.947, 7.034, "Beta low"),
        new(7.034, 7.121, "Beta mid/low"),
        new(7.121, 7.214, "Beta mid"),
        new(7.214, 7.312, "Beta mid/high"),
        new(7.312, 7.410, "Beta high"),
        new(7.410, 7.509, "Gamma low"),
        new(7.509, 7.607, "Gamma mid/low"),
        new(7.607, 7.705, "Gamma mid"),
        new(7.705, 7.803, "Gamma mid/high"),
        new(7.803, 7.901, "Gamma high"),
        new(7.901, 8.000, "Delta low"),
        new(8.000, 8.098, "Delta mid/low"),
        new(8.098, 8.244, "Delta mid"),
        new(8.244, 8.438, "Delta mid/high"),
        new(8.438, 8.631, "Delta high"),
        new(8.631, 8.825, "Epsilon low"),
        new(8.825, 9.019, "Epsilon mid/low"),
        new(9.019, 9.172, "Epsilon mid"),
        new(9.172, 9.285, "Epsilon mid/high"),
        new(9.285, 9.398, "Epsilon high"),
        new(9.398, 9.511, "Emik Zeta low"),
        new(9.511, 9.624, "Emik Zeta mid/low"),
        new(9.624, 9.742, "Emik Zeta mid"),
        new(9.742, 9.867, "Emik Zeta mid/high"),
        new(9.867, 9.991, "Emik Zeta high"),
        new(9.991, 10.116, "Thaumiel Eta low"),
        new(10.116, 10.241, "Thaumiel Eta mid/low"),
        new(10.241, 10.358, "Thaumiel Eta mid"),
        new(10.358, 10.468, "Thaumiel Eta mid/high"),
        new(10.468, 10.578, "Thaumiel Eta high"),
        new(10.578, 10.689, "CloverWisp Theta low"),
        new(10.689, 10.799, "CloverWisp Theta mid/low"),
        new(10.799, 10.909, "CloverWisp Theta mid"),
        new(10.909, 11.019, "CloverWisp Theta mid/high"),
        new(11.019, 11.129, "CloverWisp Theta high"),
        new(11.1290, 11.544, "Iota low"),
        new(11.544, 11.7373, "Iota mid/low"),
        new(11.7373, 11.919, "Iota mid"),
        new(11.919, 12.0888, "Iota mid/high"),
        new(12.0888, 12.2586, "Iota high"),
        new(12.2586, 12.4285, "Kappa low"),
        new(12.4285, 12.5983, "Kappa mid/low"),
        new(12.5983, 12.7319, "Kappa mid"),
        new(12.7319, 12.8291, "Kappa mid/high"),
        new(12.8291, 12.9264, "Kappa high"),
        new(12.9264, 13.0236, "Lambda low"),
        new(13.0236, 13.1209, "Lambda mid/low"),
        new(13.1209, 13.2368, "Lambda mid"),
        new(13.2368, 13.3715, "Lambda mid/high"),
        new(13.3715, 13.5061, "Lambda high"),
        new(13.5061, 13.6407, "Mu low"),
        new(13.6407, 13.7754, "Mu mid/low"),
        new(13.7754, 13.952, "Mu mid"),
        new(13.952, 14.1707, "Mu mid/high"),
        new(14.1707, 14.3894, "Mu high"),
        new(14.3894, 14.6081, "Nu low"),
        new(14.6081, 14.8268, "Nu mid/low"),
        new(14.8268, 15.1225, "Nu mid"),
        new(15.1225, 15.4952, "Nu mid/high"),
        new(15.4952, 15.8678, "Nu high"),
        new(15.8678, 16.2405, "Xi low"),
        new(16.2405, 16.6132, "Xi mid/low"),
        new(16.6132, 16.837, "Xi mid"),
        new(16.837, 16.9121, "Xi mid/high"),
        new(16.9121, 16.9871, "Xi high"),
        new(16.9871, 17.0621, "Omicron low"),
        new(17.0621, 17.1371, "Omicron mid/low"),
        new(17.1371, 17.5279, "Omicron mid"),
        new(17.5279, 18.2344, "Omicron mid/high"),
        new(18.2344, 18.941, "Omicron high"),
        new(18.941, 19.6475, "Pi low"),
        new(19.6475, 20.3541, "Pi mid/low"),
        new(20.3541, 21.0125, "Pi mid"),
        new(21.0125, 21.6229, "Pi mid/high"),
        new(21.6229, 22.2332, "Pi high"),
        new(22.2332, 22.8436, "Rho low"),
        new(22.8436, 23.4539, "Rho mid/low"),
        new(23.4539, 24.0643, "Rho mid"),
        new(24.0643, 24.6747, "Rho mid/high"),
        new(24.6747, 25.285, "Rho high"),
    ];

    public static readonly DanInterval[] Ln4K =
    [
        new(4.832, 4.898, "LN 5 mid"),
        new(4.898, 4.963, "LN 5 mid/high"),
        new(4.963, 5.029, "LN 5 high"),
        new(5.029, 5.095, "LN 6 low"),
        new(5.095, 5.160, "LN 6 mid/low"),
        new(5.160, 5.213, "LN 6 mid"),
        new(5.213, 5.264, "LN 6 mid/high"),
        new(5.264, 5.314, "LN 6 high"),
        new(5.314, 5.446, "LN 7 low"),
        new(5.446, 5.521, "LN 7 mid/low"),
        new(5.521, 5.577, "LN 7 mid"),
        new(5.577, 5.631, "LN 7 mid/high"),
        new(5.631, 5.686, "LN 7 high"),
        new(5.686, 5.740, "LN 8 low"),
        new(5.740, 5.794, "LN 8 mid/low"),
        new(5.794, 5.853, "LN 8 mid"),
        new(5.853, 5.917, "LN 8 mid/high"),
        new(5.917, 5.981, "LN 8 high"),
        new(5.981, 6.044, "LN 9 low"),
        new(6.044, 6.108, "LN 9 mid/low"),
        new(6.108, 6.175, "LN 9 mid"),
        new(6.175, 6.246, "LN 9 mid/high"),
        new(6.246, 6.318, "LN 9 high"),
        new(6.318, 6.389, "LN 10 low"),
        new(6.389, 6.461, "LN 10 mid/low"),
        new(6.461, 6.534, "LN 10 mid"),
        new(6.534, 6.611, "LN 10 mid/high"),
        new(6.611, 6.687, "LN 10 high"),
        new(6.687, 6.763, "LN 11 low"),
        new(6.763, 6.839, "LN 11 mid/low"),
        new(6.839, 6.898, "LN 11 mid"),
        new(6.898, 6.920, "LN 11 mid/high"),
        new(6.920, 6.941, "LN 11 high"),
        new(6.941, 7.023, "LN 12 low"),
        new(7.023, 7.068, "LN 12 mid/low"),
        new(7.068, 7.136, "LN 12 mid"),
        new(7.136, 7.225, "LN 12 mid/high"),
        new(7.225, 7.313, "LN 12 high"),
        new(7.313, 7.401, "LN 13 low"),
        new(7.401, 7.490, "LN 13 mid/low"),
        new(7.490, 7.578, "LN 13 mid"),
        new(7.578, 7.665, "LN 13 mid/high"),
        new(7.665, 7.753, "LN 13 high"),
        new(7.753, 7.841, "LN 14 low"),
        new(7.841, 7.929, "LN 14 mid/low"),
        new(7.929, 8.013, "LN 14 mid"),
        new(8.013, 8.093, "LN 14 mid/high"),
        new(8.093, 8.173, "LN 14 high"),
        new(8.173, 8.253, "LN 15 low"),
        new(8.253, 8.333, "LN 15 mid/low"),
        new(8.333, 8.389, "LN 15 mid"),
        new(8.389, 8.428, "LN 15 mid/high"),
        new(8.428, 8.470, "LN 15 high"),
        new(8.470, 8.509, "Hypersovae LN 16 low"),
        new(8.509, 8.548, "Hypersovae LN 16 mid/low"),
        new(8.548, 8.586, "Hypersovae LN 16 mid"),
        new(8.586, 8.635, "Hypersovae LN 16 mid/high"),
        new(8.635, 8.908, "Hypersovae LN 16 high"),
        new(8.908, 9.044, "Lnlism LN 17 low"),
        new(9.044, 9.180, "Lnlism LN 17 mid/low"),
        new(9.180, 9.316, "Lnlism LN 17 mid"),
        new(9.316, 9.452, "Lnlism LN 17 mid/high"),
        new(9.452, 9.589, "Lnlism LN 17 high"),
    ];

    public static readonly DanInterval[] LnExt4K =
    [
        new(4.832, 4.898, "LN 5 mid"),
        new(4.898, 4.963, "LN 5 mid/high"),
        new(4.963, 5.095, "LN 5 high"),
        new(5.095, 5.143, "LN 6 low"),
        new(5.143, 5.160, "LN 6 mid/low"),
        new(5.160, 5.213, "LN 6 mid"),
        new(5.213, 5.264, "LN 6 mid/high"),
        new(5.264, 5.314, "LN 6 high"),
        new(5.314, 5.446, "LN 7 low"),
        new(5.446, 5.521, "LN 7 mid/low"),
        new(5.521, 5.577, "LN 7 mid"),
        new(5.577, 5.631, "LN 7 mid/high"),
        new(5.631, 5.686, "LN 7 high"),
        new(5.686, 5.740, "LN 8 low"),
        new(5.740, 5.794, "LN 8 mid/low"),
        new(5.794, 5.853, "LN 8 mid"),
        new(5.853, 5.917, "LN 8 mid/high"),
        new(5.917, 5.981, "LN 8 high"),
        new(5.981, 6.044, "LN 9 low"),
        new(6.044, 6.108, "LN 9 mid/low"),
        new(6.108, 6.175, "LN 9 mid"),
        new(6.175, 6.246, "LN 9 mid/high"),
        new(6.246, 6.318, "LN 9 high"),
        new(6.318, 6.389, "LN 10 low"),
        new(6.389, 6.461, "LN 10 mid/low"),
        new(6.461, 6.534, "LN 10 mid"),
        new(6.534, 6.611, "LN 10 mid/high"),
        new(6.611, 6.687, "LN 10 high"),
        new(6.687, 6.763, "LN 11 low"),
        new(6.763, 6.839, "LN 11 mid/low"),
        new(6.839, 6.898, "LN 11 mid"),
        new(6.898, 6.920, "LN 11 mid/high"),
        new(6.920, 6.941, "LN 11 high"),
        new(6.941, 7.023, "LN 12 low"),
        new(7.023, 7.068, "LN 12 mid/low"),
        new(7.068, 7.136, "LN 12 mid"),
        new(7.136, 7.225, "LN 12 mid/high"),
        new(7.225, 7.313, "LN 12 high"),
        new(7.313, 7.401, "LN 13 low"),
        new(7.401, 7.490, "LN 13 mid/low"),
        new(7.490, 7.578, "LN 13 mid"),
        new(7.578, 7.665, "LN 13 mid/high"),
        new(7.665, 7.753, "LN 13 high"),
        new(7.753, 7.841, "LN 14 low"),
        new(7.841, 7.929, "LN 14 mid/low"),
        new(7.929, 8.013, "LN 14 mid"),
        new(8.013, 8.093, "LN 14 mid/high"),
        new(8.093, 8.173, "LN 14 high"),
        new(8.173, 8.253, "LN 15 low"),
        new(8.253, 8.333, "LN 15 mid/low"),
        new(8.333, 8.389, "LN 15 mid"),
        new(8.389, 8.428, "LN 15 mid/high"),
        new(8.428, 8.470, "LN 15 high"),
        new(8.470, 8.509, "Hypersovae LN 16 low"),
        new(8.509, 8.548, "Hypersovae LN 16 mid/low"),
        new(8.548, 8.586, "Hypersovae LN 16 mid"),
        new(8.586, 8.635, "Hypersovae LN 16 mid/high"),
        new(8.635, 8.908, "Hypersovae LN 16 high"),
        new(8.908, 9.044, "Lnlism LN 17 low"),
        new(9.044, 9.180, "Lnlism LN 17 mid/low"),
        new(9.180, 9.2059, "Lnlism LN 17 mid"),
        new(9.2059, 9.2546, "Lnlism LN 17 mid/high"),
        new(9.2546, 9.3034, "Lnlism LN 17 high"),
        new(9.3034, 9.3522, "LN 18 low"),
        new(9.3522, 9.401, "LN 18 mid/low"),
        new(9.401, 9.486, "LN 18 mid"),
        new(9.486, 9.6074, "LN 18 mid/high"),
        new(9.6074, 9.7287, "LN 18 high"),
        new(9.7287, 9.85, "LN 19 low"),
        new(9.85, 9.9713, "LN 19 mid/low"),
        new(9.9713, 10.0612, "LN 19 mid"),
        new(10.0612, 10.1196, "LN 19 mid/high"),
        new(10.1196, 10.178, "LN 19 high"),
        new(10.178, 10.2364, "LN 20 low"),
        new(10.2364, 10.2949, "LN 20 mid/low"),
        new(10.2949, 10.3533, "LN 20 mid"),
        new(10.3533, 10.4117, "LN 20 mid/high"),
        new(10.4117, 10.4702, "LN 20 high"),
    ];

    public static readonly DanInterval[] Rc6K =
    [
        new(3.430, 3.526, "Regular 0 low"),
        new(3.526, 3.622, "Regular 0 mid/low"),
        new(3.622, 3.718, "Regular 0 mid"),
        new(3.718, 3.814, "Regular 0 mid/high"),
        new(3.814, 3.910, "Regular 0 high"),
        new(3.910, 4.006, "Regular 1 low"),
        new(4.006, 4.102, "Regular 1 mid/low"),
        new(4.102, 4.210, "Regular 1 mid"),
        new(4.210, 4.330, "Regular 1 mid/high"),
        new(4.330, 4.450, "Regular 1 high"),
        new(4.450, 4.570, "Regular 2 low"),
        new(4.570, 4.690, "Regular 2 mid/low"),
        new(4.690, 4.831, "Regular 2 mid"),
        new(4.831, 4.993, "Regular 2 mid/high"),
        new(4.993, 5.155, "Regular 2 high"),
        new(5.155, 5.317, "Regular 3 low"),
        new(5.317, 5.479, "Regular 3 mid/low"),
        new(5.479, 5.590, "Regular 3 mid"),
        new(5.590, 5.650, "Regular 3 mid/high"),
        new(5.650, 5.710, "Regular 3 high"),
        new(5.710, 5.770, "Regular 4 low"),
        new(5.770, 5.830, "Regular 4 mid/low"),
        new(5.830, 5.919, "Regular 4 mid"),
        new(5.919, 6.037, "Regular 4 mid/high"),
        new(6.037, 6.155, "Regular 4 high"),
        new(6.155, 6.273, "Regular 5 low"),
        new(6.273, 6.391, "Regular 5 mid/low"),
        new(6.391, 6.490, "Regular 5 mid"),
        new(6.490, 6.570, "Regular 5 mid/high"),
        new(6.570, 6.650, "Regular 5 high"),
        new(6.650, 6.730, "Regular 6 low"),
        new(6.730, 6.810, "Regular 6 mid/low"),
        new(6.810, 6.873, "Regular 6 mid"),
        new(6.873, 6.919, "Regular 6 mid/high"),
        new(6.919, 6.965, "Regular 6 high"),
        new(6.965, 7.011, "Regular 7 low"),
        new(7.011, 7.057, "Regular 7 mid/low"),
        new(7.057, 7.119, "Regular 7 mid"),
        new(7.119, 7.197, "Regular 7 mid/high"),
        new(7.197, 7.275, "Regular 7 high"),
        new(7.275, 7.353, "Regular 8 low"),
        new(7.353, 7.431, "Regular 8 mid/low"),
        new(7.431, 7.503, "Regular 8 mid"),
        new(7.503, 7.569, "Regular 8 mid/high"),
        new(7.569, 7.635, "Regular 8 high"),
        new(7.635, 7.701, "Regular 9 low"),
        new(7.701, 7.767, "Regular 9 mid/low"),
        new(7.767, 7.833, "Regular 9 mid"),
        new(7.833, 7.899, "Regular 9 mid/high"),
        new(7.899, 7.965, "Regular 9 high"),
    ];

    public static readonly DanInterval[] Ln6K =
    [
        new(3.530, 3.718, "LN 0 low"),
        new(3.718, 3.906, "LN 0 mid/low"),
        new(3.906, 4.094, "LN 0 mid"),
        new(4.094, 4.282, "LN 0 mid/high"),
        new(4.282, 4.470, "LN 0 high"),
        new(4.470, 4.658, "LN 1 low"),
        new(4.658, 4.846, "LN 1 mid/low"),
        new(4.846, 4.974, "LN 1 mid"),
        new(4.974, 5.042, "LN 1 mid/high"),
        new(5.042, 5.110, "LN 1 high"),
        new(5.110, 5.178, "LN 2 low"),
        new(5.178, 5.246, "LN 2 mid/low"),
        new(5.246, 5.294, "LN 2 mid"),
        new(5.294, 5.322, "LN 2 mid/high"),
        new(5.322, 5.350, "LN 2 high"),
        new(5.350, 5.378, "LN 3 low"),
        new(5.378, 5.406, "LN 3 mid/low"),
        new(5.406, 5.513, "LN 3 mid"),
        new(5.513, 5.699, "LN 3 mid/high"),
        new(5.699, 5.885, "LN 3 high"),
        new(5.885, 6.071, "LN 4 low"),
        new(6.071, 6.257, "LN 4 mid/low"),
        new(6.257, 6.347, "LN 4 mid"),
        new(6.347, 6.341, "LN 4 mid/high"),
        new(6.341, 6.335, "LN 4 high"),
        new(6.335, 6.329, "LN 5 low"),
        new(6.329, 6.323, "LN 5 mid/low"),
        new(6.323, 6.371, "LN 5 mid"),
        new(6.371, 6.473, "LN 5 mid/high"),
        new(6.473, 6.575, "LN 5 high"),
        new(6.575, 6.677, "LN 6 low"),
        new(6.677, 6.779, "LN 6 mid/low"),
        new(6.779, 6.840, "LN 6 mid"),
        new(6.840, 6.860, "LN 6 mid/high"),
        new(6.860, 6.880, "LN 6 high"),
        new(6.880, 6.900, "LN 7 low"),
        new(6.900, 6.920, "LN 7 mid/low"),
        new(6.920, 6.973, "LN 7 mid"),
        new(6.973, 7.059, "LN 7 mid/high"),
        new(7.059, 7.145, "LN 7 high"),
        new(7.145, 7.231, "LN 8 low"),
        new(7.231, 7.317, "LN 8 mid/low"),
        new(7.317, 7.366, "LN 8 mid"),
        new(7.366, 7.378, "LN 8 mid/high"),
        new(7.378, 7.390, "LN 8 high"),
        new(7.390, 7.402, "LN 9 low"),
        new(7.402, 7.414, "LN 9 mid/low"),
        new(7.414, 7.469, "LN 9 mid"),
        new(7.469, 7.567, "LN 9 mid/high"),
        new(7.567, 7.665, "LN 9 high"),
        new(7.665, 7.763, "LN Terra low"),
        new(7.763, 7.861, "LN Terra mid/low"),
        new(7.861, 7.952, "LN Terra mid"),
        new(7.952, 8.036, "LN Terra mid/high"),
        new(8.036, 8.120, "LN Terra high"),
        new(8.120, 8.204, "LN Celestial low"),
        new(8.204, 8.288, "LN Celestial mid/low"),
        new(8.288, 8.367, "LN Celestial mid"),
        new(8.367, 8.441, "LN Celestial mid/high"),
        new(8.441, 8.515, "LN Celestial high"),
        new(8.515, 8.589, "LN Mystery low"),
        new(8.589, 8.663, "LN Mystery mid/low"),
        new(8.663, 8.737, "LN Mystery mid"),
        new(8.737, 8.811, "LN Mystery mid/high"),
        new(8.811, 8.885, "LN Mystery high"),
        new(8.885, 8.959, "LN Nihility low"),
        new(8.959, 9.033, "LN Nihility mid/low"),
        new(9.033, 9.112, "LN Nihility mid"),
        new(9.112, 9.196, "LN Nihility mid/high"),
        new(9.196, 9.280, "LN Nihility high"),
        new(9.280, 9.364, "LN Finish low"),
        new(9.364, 9.448, "LN Finish mid/low"),
        new(9.448, 9.532, "LN Finish mid"),
        new(9.532, 9.616, "LN Finish mid/high"),
        new(9.616, 9.700, "LN Finish high"),
    ];

    public static readonly DanInterval[] Rc7K =
    [
        new(3.5085, 3.6631, "Regular 0 low"),
        new(3.6631, 3.8177, "Regular 0 mid/low"),
        new(3.8177, 3.9723, "Regular 0 mid"),
        new(3.9723, 4.1269, "Regular 0 mid/high"),
        new(4.1269, 4.2815, "Regular 0 high"),
        new(4.2815, 4.4361, "Regular 1 low"),
        new(4.4361, 4.5907, "Regular 1 mid/low"),
        new(4.5907, 4.7202, "Regular 1 mid"),
        new(4.7202, 4.8246, "Regular 1 mid/high"),
        new(4.8246, 4.929, "Regular 1 high"),
        new(4.929, 5.0334, "Regular 2 low"),
        new(5.0334, 5.1378, "Regular 2 mid/low"),
        new(5.1378, 5.2379, "Regular 2 mid"),
        new(5.2379, 5.3337, "Regular 2 mid/high"),
        new(5.3337, 5.4295, "Regular 2 high"),
        new(5.4295, 5.5253, "Regular 3 low"),
        new(5.5253, 5.6211, "Regular 3 mid/low"),
        new(5.6211, 5.6927, "Regular 3 mid"),
        new(5.6927, 5.7401, "Regular 3 mid/high"),
        new(5.7401, 5.7875, "Regular 3 high"),
        new(5.7875, 5.8349, "Regular 4 low"),
        new(5.8349, 5.8823, "Regular 4 mid/low"),
        new(5.8823, 5.9313, "Regular 4 mid"),
        new(5.9313, 5.9819, "Regular 4 mid/high"),
        new(5.9819, 6.0325, "Regular 4 high"),
        new(6.0325, 6.0831, "Regular 5 low"),
        new(6.0831, 6.1337, "Regular 5 mid/low"),
        new(6.1337, 6.2176, "Regular 5 mid"),
        new(6.2176, 6.3348, "Regular 5 mid/high"),
        new(6.3348, 6.452, "Regular 5 high"),
        new(6.452, 6.5692, "Regular 6 low"),
        new(6.5692, 6.6864, "Regular 6 mid/low"),
        new(6.6864, 6.7772, "Regular 6 mid"),
        new(6.7772, 6.8416, "Regular 6 mid/high"),
        new(6.8416, 6.906, "Regular 6 high"),
        new(6.906, 6.9704, "Regular 7 low"),
        new(6.9704, 7.0348, "Regular 7 mid/low"),
        new(7.0348, 7.1085, "Regular 7 mid"),
        new(7.1085, 7.1915, "Regular 7 mid/high"),
        new(7.1915, 7.2745, "Regular 7 high"),
        new(7.2745, 7.3575, "Regular 8 low"),
        new(7.3575, 7.4405, "Regular 8 mid/low"),
        new(7.4405, 7.5096, "Regular 8 mid"),
        new(7.5096, 7.5648, "Regular 8 mid/high"),
        new(7.5648, 7.62, "Regular 8 high"),
        new(7.62, 7.6752, "Regular 9 low"),
        new(7.6752, 7.7304, "Regular 9 mid/low"),
        new(7.7304, 7.8134, "Regular 9 mid"),
        new(7.8134, 7.9242, "Regular 9 mid/high"),
        new(7.9242, 8.035, "Regular 9 high"),
        new(8.035, 8.1458, "Regular 10 low"),
        new(8.1458, 8.2566, "Regular 10 mid/low"),
        new(8.2566, 8.357, "Regular 10 mid"),
        new(8.357, 8.447, "Regular 10 mid/high"),
        new(8.447, 8.537, "Regular 10 high"),
        new(8.537, 8.627, "Regular Gamma low"),
        new(8.627, 8.717, "Regular Gamma mid/low"),
        new(8.717, 8.8079, "Regular Gamma mid"),
        new(8.8079, 8.8997, "Regular Gamma mid/high"),
        new(8.8997, 8.9915, "Regular Gamma high"),
        new(8.9915, 9.0833, "Regular Azimuth low"),
        new(9.0833, 9.1751, "Regular Azimuth mid/low"),
        new(9.1751, 9.2921, "Regular Azimuth mid"),
        new(9.2921, 9.4343, "Regular Azimuth mid/high"),
        new(9.4343, 9.5765, "Regular Azimuth high"),
        new(9.5765, 9.7187, "Regular Zenith low"),
        new(9.7187, 9.8609, "Regular Zenith mid/low"),
        new(9.8609, 9.9728, "Regular Zenith mid"),
        new(9.9728, 10.0544, "Regular Zenith mid/high"),
        new(10.0544, 10.136, "Regular Zenith high"),
        new(10.136, 10.2176, "Regular Stellium low"),
        new(10.2176, 10.2992, "Regular Stellium mid/low"),
        new(10.2992, 10.3808, "Regular Stellium mid"),
        new(10.3808, 10.4624, "Regular Stellium mid/high"),
        new(10.4624, 10.544, "Regular Stellium high"),
    ];

    public static readonly DanInterval[] RcExt7K =
    [
        new(3.5085, 3.6631, "Regular 0 low"),
        new(3.6631, 3.8177, "Regular 0 mid/low"),
        new(3.8177, 3.9723, "Regular 0 mid"),
        new(3.9723, 4.1269, "Regular 0 mid/high"),
        new(4.1269, 4.2815, "Regular 0 high"),
        new(4.2815, 4.4361, "Regular 1 low"),
        new(4.4361, 4.5907, "Regular 1 mid/low"),
        new(4.5907, 4.7202, "Regular 1 mid"),
        new(4.7202, 4.8246, "Regular 1 mid/high"),
        new(4.8246, 4.929, "Regular 1 high"),
        new(4.929, 5.0334, "Regular 2 low"),
        new(5.0334, 5.1378, "Regular 2 mid/low"),
        new(5.1378, 5.2379, "Regular 2 mid"),
        new(5.2379, 5.3337, "Regular 2 mid/high"),
        new(5.3337, 5.4295, "Regular 2 high"),
        new(5.4295, 5.5253, "Regular 3 low"),
        new(5.5253, 5.6211, "Regular 3 mid/low"),
        new(5.6211, 5.6927, "Regular 3 mid"),
        new(5.6927, 5.7401, "Regular 3 mid/high"),
        new(5.7401, 5.7875, "Regular 3 high"),
        new(5.7875, 5.8349, "Regular 4 low"),
        new(5.8349, 5.8823, "Regular 4 mid/low"),
        new(5.8823, 5.9313, "Regular 4 mid"),
        new(5.9313, 5.9819, "Regular 4 mid/high"),
        new(5.9819, 6.0325, "Regular 4 high"),
        new(6.0325, 6.0831, "Regular 5 low"),
        new(6.0831, 6.1337, "Regular 5 mid/low"),
        new(6.1337, 6.2176, "Regular 5 mid"),
        new(6.2176, 6.3348, "Regular 5 mid/high"),
        new(6.3348, 6.452, "Regular 5 high"),
        new(6.452, 6.5692, "Regular 6 low"),
        new(6.5692, 6.6864, "Regular 6 mid/low"),
        new(6.6864, 6.7772, "Regular 6 mid"),
        new(6.7772, 6.8416, "Regular 6 mid/high"),
        new(6.8416, 6.906, "Regular 6 high"),
        new(6.906, 6.9704, "Regular 7 low"),
        new(6.9704, 7.0348, "Regular 7 mid/low"),
        new(7.0348, 7.1085, "Regular 7 mid"),
        new(7.1085, 7.1915, "Regular 7 mid/high"),
        new(7.1915, 7.2745, "Regular 7 high"),
        new(7.2745, 7.3575, "Regular 8 low"),
        new(7.3575, 7.4405, "Regular 8 mid/low"),
        new(7.4405, 7.5096, "Regular 8 mid"),
        new(7.5096, 7.5648, "Regular 8 mid/high"),
        new(7.5648, 7.62, "Regular 8 high"),
        new(7.62, 7.6752, "Regular 9 low"),
        new(7.6752, 7.7304, "Regular 9 mid/low"),
        new(7.7304, 7.8134, "Regular 9 mid"),
        new(7.8134, 7.9242, "Regular 9 mid/high"),
        new(7.9242, 8.035, "Regular 9 high"),
        new(8.035, 8.1458, "Regular 10 low"),
        new(8.1458, 8.2566, "Regular 10 mid/low"),
        new(8.2566, 8.357, "Regular 10 mid"),
        new(8.357, 8.447, "Regular 10 mid/high"),
        new(8.447, 8.537, "Regular 10 high"),
        new(8.537, 8.627, "Regular Gamma low"),
        new(8.627, 8.717, "Regular Gamma mid/low"),
        new(8.717, 8.8079, "Regular Gamma mid"),
        new(8.8079, 8.8997, "Regular Gamma mid/high"),
        new(8.8997, 8.9915, "Regular Gamma high"),
        new(8.9915, 9.0833, "Regular Azimuth low"),
        new(9.0833, 9.1751, "Regular Azimuth mid/low"),
        new(9.1751, 9.2921, "Regular Azimuth mid"),
        new(9.2921, 9.4343, "Regular Azimuth mid/high"),
        new(9.4343, 9.5765, "Regular Azimuth high"),
        new(9.5765, 9.7187, "Regular Zenith low"),
        new(9.7187, 9.8609, "Regular Zenith mid/low"),
        new(9.8609, 9.9728, "Regular Zenith mid"),
        new(9.9728, 10.0544, "Regular Zenith mid/high"),
        new(10.0544, 10.136, "Regular Zenith high"),
        new(10.1360, 10.2468, "Regular Stellium low"),
        new(10.2468, 10.3102, "Regular Stellium mid/low"),
        new(10.3102, 10.3737, "Regular Stellium mid"),
        new(10.3737, 10.4371, "Regular Stellium mid/high"),
        new(10.4371, 10.5006, "Regular Stellium high"),
        new(10.5006, 10.564, "Wild 8 low"),
        new(10.564, 10.6274, "Wild 8 mid/low"),
        new(10.6274, 10.6907, "Wild 8 mid"),
        new(10.6907, 10.7539, "Wild 8 mid/high"),
        new(10.7539, 10.8171, "Wild 8 high"),
        new(10.8171, 10.8803, "Wild 9 low"),
        new(10.8803, 10.9435, "Wild 9 mid/low"),
        new(10.9435, 11.0067, "Wild 9 mid"),
        new(11.0067, 11.0699, "Wild 9 mid/high"),
        new(11.0699, 11.1331, "Wild 9 high"),
    ];

    public static readonly DanInterval[] Ln7K =
    [
        new(4.836, 4.9704, "LN 3 low"),
        new(4.9704, 5.1048, "LN 3 mid/low"),
        new(5.1048, 5.2392, "LN 3 mid"),
        new(5.2392, 5.3736, "LN 3 mid/high"),
        new(5.3736, 5.508, "LN 3 high"),
        new(5.508, 5.5592, "LN 4 low"),
        new(5.5592, 5.6104, "LN 4 mid/low"),
        new(5.6104, 5.6616, "LN 4 mid"),
        new(5.6616, 5.7128, "LN 4 mid/high"),
        new(5.7128, 5.764, "LN 4 high"),
        new(5.764, 5.8824, "LN 5 low"),
        new(5.8824, 6.0008, "LN 5 mid/low"),
        new(6.0008, 6.1192, "LN 5 mid"),
        new(6.1192, 6.2376, "LN 5 mid/high"),
        new(6.2376, 6.356, "LN 5 high"),
        new(6.356, 6.4708, "LN 6 low"),
        new(6.4708, 6.5856, "LN 6 mid/low"),
        new(6.5856, 6.7004, "LN 6 mid"),
        new(6.7004, 6.8152, "LN 6 mid/high"),
        new(6.8152, 6.93, "LN 6 high"),
        new(6.93, 6.9372, "LN 7 low"),
        new(6.9372, 6.9444, "LN 7 mid/low"),
        new(6.9444, 6.9516, "LN 7 mid"),
        new(6.9516, 6.9588, "LN 7 mid/high"),
        new(6.9588, 7.053, "LN 7 high"),
        new(7.053, 7.1472, "LN 8 low"),
        new(7.1472, 7.2414, "LN 8 mid/low"),
        new(7.2414, 7.3356, "LN 8 mid"),
        new(7.3356, 7.4298, "LN 8 mid/high"),
        new(7.4298, 7.4872, "LN 8 high"),
        new(7.4872, 7.5446, "LN 9 low"),
        new(7.5446, 7.602, "LN 9 mid/low"),
        new(7.602, 7.6594, "LN 9 mid"),
        new(7.6594, 7.7168, "LN 9 mid/high"),
        new(7.7168, 7.8572, "LN 9 high"),
        new(7.8572, 7.9976, "LN 10 low"),
        new(7.9976, 8.138, "LN 10 mid/low"),
        new(8.138, 8.2784, "LN 10 mid"),
        new(8.2784, 8.4188, "LN 10 mid/high"),
        new(8.4188, 8.4938, "LN 10 high"),
        new(8.4938, 8.5688, "LN Gamma low"),
        new(8.5688, 8.6438, "LN Gamma mid/low"),
        new(8.6438, 8.7188, "LN Gamma mid"),
        new(8.7188, 8.7938, "LN Gamma mid/high"),
        new(8.7938, 8.8878, "LN Gamma high"),
        new(8.8878, 8.9818, "LN Azimuth low"),
        new(8.9818, 9.0758, "LN Azimuth mid/low"),
        new(9.0758, 9.1698, "LN Azimuth mid"),
        new(9.1698, 9.2638, "LN Azimuth mid/high"),
        new(9.2638, 9.3784, "LN Azimuth high"),
        new(9.3784, 9.493, "LN Zenith low"),
        new(9.493, 9.6076, "LN Zenith mid/low"),
        new(9.6076, 9.7222, "LN Zenith mid"),
        new(9.7222, 9.8368, "LN Zenith mid/high"),
        new(9.8368, 9.975, "LN Zenith high"),
        new(9.975, 10.1132, "LN Stellium low"),
        new(10.1132, 10.2514, "LN Stellium mid/low"),
        new(10.2514, 10.3896, "LN Stellium mid"),
        new(10.3896, 10.5278, "LN Stellium mid/high"),
        new(10.5278, 10.666, "LN Stellium high"),
    ];

    public static readonly DanInterval[] Rc10K =
    [
        new(1.5427, 1.6496, "Level 0 low"),
        new(1.6496, 1.7565, "Level 0 mid/low"),
        new(1.7565, 1.8635, "Level 0 mid"),
        new(1.8635, 1.9704, "Level 0 mid/high"),
        new(1.9704, 2.0773, "Level 0 high"),
        new(2.0773, 2.1842, "Level 1 low"),
        new(2.1842, 2.2911, "Level 1 mid/low"),
        new(2.2911, 2.3889, "Level 1 mid"),
        new(2.3889, 2.4778, "Level 1 mid/high"),
        new(2.4778, 2.5666, "Level 1 high"),
        new(2.5666, 2.6554, "Level 2 low"),
        new(2.6554, 2.7443, "Level 2 mid/low"),
        new(2.7443, 2.8622, "Level 2 mid"),
        new(2.8622, 3.0092, "Level 2 mid/high"),
        new(3.0092, 3.1563, "Level 2 high"),
        new(3.1563, 3.3033, "Level 3 low"),
        new(3.3033, 3.4503, "Level 3 mid/low"),
        new(3.4503, 3.5455, "Level 3 mid"),
        new(3.5455, 3.5887, "Level 3 mid/high"),
        new(3.5887, 3.632, "Level 3 high"),
        new(3.632, 3.6752, "Level 4 low"),
        new(3.6752, 3.7184, "Level 4 mid/low"),
        new(3.7184, 3.7864, "Level 4 mid"),
        new(3.7864, 3.879, "Level 4 mid/high"),
        new(3.879, 3.9717, "Level 4 high"),
        new(3.9717, 4.0643, "Level 5 low"),
        new(4.0643, 4.157, "Level 5 mid/low"),
        new(4.157, 4.2547, "Level 5 mid"),
        new(4.2547, 4.3575, "Level 5 mid/high"),
        new(4.3575, 4.4602, "Level 5 high"),
        new(4.4602, 4.563, "Level 6 low"),
        new(4.563, 4.6658, "Level 6 mid/low"),
        new(4.6658, 4.7767, "Level 6 mid"),
        new(4.7767, 4.8956, "Level 6 mid/high"),
        new(4.8956, 5.0146, "Level 6 high"),
        new(5.0146, 5.1335, "Level 7 low"),
        new(5.1335, 5.2525, "Level 7 mid/low"),
        new(5.2525, 5.3615, "Level 7 mid"),
        new(5.3615, 5.4607, "Level 7 mid/high"),
        new(5.4607, 5.5598, "Level 7 high"),
        new(5.5598, 5.659, "Level 8 low"),
        new(5.659, 5.7581, "Level 8 mid/low"),
        new(5.7581, 5.8642, "Level 8 mid"),
        new(5.8642, 5.9773, "Level 8 mid/high"),
        new(5.9773, 6.0904, "Level 8 high"),
        new(6.0904, 6.2034, "Level 9 low"),
        new(6.2034, 6.3165, "Level 9 mid/low"),
        new(6.3165, 6.4809, "Level 9 mid"),
        new(6.4809, 6.6967, "Level 9 mid/high"),
        new(6.6967, 6.9125, "Level 9 high"),
        new(6.9125, 7.1283, "Level 10 low"),
        new(7.1283, 7.3441, "Level 10 mid/low"),
        new(7.3441, 7.4888, "Level 10 mid"),
        new(7.4888, 7.5624, "Level 10 mid/high"),
        new(7.5624, 7.6361, "Level 10 high"),
        new(7.6361, 7.7097, "Level XI low"),
        new(7.7097, 7.7834, "Level XI mid/low"),
        new(7.7834, 7.8989, "Level XI mid"),
        new(7.8989, 8.0564, "Level XI mid/high"),
        new(8.0564, 8.2139, "Level XI high"),
        new(8.2139, 8.3714, "Level V low"),
        new(8.3714, 8.5289, "Level V mid/low"),
        new(8.5289, 8.6864, "Level V mid"),
        new(8.6864, 8.8439, "Level V mid/high"),
        new(8.8439, 9.0014, "Level V high"),
    ];

    private static readonly Dictionary<string, int> GreekBaseMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["alpha"] = 11,
        ["beta"] = 12,
        ["gamma"] = 13,
        ["delta"] = 14,
        ["epsilon"] = 15,
        ["zeta"] = 16,
        ["eta"] = 17,
        ["theta"] = 18,
        ["iota"] = 19,
        ["kappa"] = 20,
    };

    private static readonly Regex IntroRegex = new(@"\bintro\s*([123])\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NumberedDanRegex = new(@"\b(?:reform|rework|regular)\s*(-?\d+(?:\.\d+)?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DegreeSuffixRegex = new(@"\s+(mid/low|mid/high|low|mid|high)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static (DanInterval[]? RcTable, DanInterval[]? LnTable) ResolveTables(int keyCount, bool extendedRange)
    {
        return keyCount switch
        {
            4 => (extendedRange ? RcExt4K : Rc4K, extendedRange ? LnExt4K : Ln4K),
            6 => (Rc6K, Ln6K),
            7 => (extendedRange ? RcExt7K : Rc7K, Ln7K),
            10 => (Rc10K, null),
            _ => (null, null)
        };
    }

    public static (string Label, double Progress) LookupInterval(double sr, DanInterval[] table, string fallbackLabel)
    {
        if (table.Length == 0 || !double.IsFinite(sr) || sr <= 0)
            return (fallbackLabel, 0.0);

        for (int i = 0; i < table.Length; i++)
        {
            var row = table[i];
            if (row.Lower <= sr && sr <= row.Upper)
            {
                double span = Math.Max(1e-6, row.Upper - row.Lower);
                double frac = Math.Clamp((sr - row.Lower) / span, 0.0, 1.0);
                double baseProg = DegreeToBaseProgress(ExtractDegree(row.Label));
                return (row.Label, Math.Clamp(baseProg + frac * 0.2, 0.0, 1.0));
            }
        }

        if (sr < table[0].Lower)
            return ($"< {table[0].Label}", 0.0);

        if (sr > table[^1].Upper)
            return ($"> {table[^1].Label}", 1.0);

        // Handle tiny floating gaps between adjacent intervals by selecting nearest boundary
        int bestIdx = 0;
        double bestDist = double.MaxValue;
        for (int i = 0; i < table.Length; i++)
        {
            double mid = 0.5 * (table[i].Lower + table[i].Upper);
            double d = Math.Abs(sr - mid);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = i;
            }
        }
        return (table[bestIdx].Label, DegreeToBaseProgress(ExtractDegree(table[bestIdx].Label)) + 0.1);
    }

    /// <summary>
    /// Exact parity with sunnyWindowEstimator.js + reworkEstimatorUtils.js estDiff2.
    /// </summary>
    public static ManiaDanEstimate Estimate(
        int keyCount,
        double sunnySr,
        double sunnyLnSr,
        double lnRatio,
        double lnPartsRatio,
        bool extendedRange = false,
        bool alwaysShowLn = false)
    {
        var (rcTable, lnTable) = ResolveTables(keyCount, extendedRange);
        if (rcTable == null)
        {
            return new ManiaDanEstimate
            {
                RcLabel = $"{keyCount}K ★{sunnySr:0.00}",
                RcBase = $"{keyCount}K",
                RcDegree = string.Empty,
                ShowLnDan = false
            };
        }

        var (rcLabel, rcProg) = LookupInterval(sunnySr, rcTable, "Unknown RC");
        SplitBaseAndDegree(rcLabel, out string rcBase, out string rcDegree);
        double? rcNumeric = RcLabelToNumeric(rcLabel);

        // Exact trigger rule from LeoBlackMT/osumania_map_analyser sunnyWindowEstimator.js:
        // shouldShowLN = enableAlwaysShowLNDifficulty || lnRatio > 0.15 || (parsedLN.star > 1.5 && parsedLN.star > parsedResult.star * 0.7) || lnPartsRatio > 0.3
        bool shouldShowLn = lnTable != null && (
            alwaysShowLn ||
            lnRatio > 0.15 ||
            (sunnyLnSr > 1.5 && sunnyLnSr > sunnySr * 0.7) ||
            lnPartsRatio > 0.3);

        double effectiveLnSr = sunnyLnSr > 0 ? sunnyLnSr : (alwaysShowLn ? sunnySr : 0.0);
        if (!shouldShowLn || effectiveLnSr <= 0)
        {
            return new ManiaDanEstimate
            {
                RcLabel = rcLabel,
                RcBase = rcBase,
                RcDegree = rcDegree,
                RcNumeric = rcNumeric,
                RcTierProgress = rcProg,
                ShowLnDan = false,
                LnEffectiveSr = 0
            };
        }

        var (lnLabel, lnProg) = LookupInterval(effectiveLnSr, lnTable!, "Unknown LN");
        SplitBaseAndDegree(lnLabel, out string lnBase, out string lnDegree);

        return new ManiaDanEstimate
        {
            RcLabel = rcLabel,
            RcBase = rcBase,
            RcDegree = rcDegree,
            RcNumeric = rcNumeric,
            RcTierProgress = rcProg,
            ShowLnDan = true,
            LnLabel = lnLabel,
            LnBase = lnBase,
            LnDegree = lnDegree,
            LnTierProgress = lnProg,
            LnEffectiveSr = effectiveLnSr
        };
    }

    public static void SplitBaseAndDegree(string label, out string baseName, out string degree)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            baseName = string.Empty;
            degree = string.Empty;
            return;
        }

        string trimmed = label.Trim();
        // Out-of-range markers ("< LN 5 mid", "< Intro 1 low", "> Regular 9 high") represent a boundary bound,
        // not a specific intra-dan degree, so do not split off a misleading degree pill.
        if (trimmed.StartsWith('<') || trimmed.StartsWith('>'))
        {
            baseName = trimmed;
            degree = string.Empty;
            return;
        }

        var m = DegreeSuffixRegex.Match(trimmed);
        if (m.Success)
        {
            degree = m.Groups[1].Value.ToLowerInvariant();
            baseName = trimmed[..m.Index].Trim();
        }
        else
        {
            baseName = trimmed;
            degree = string.Empty;
        }
    }

    public static string ExtractDegree(string label)
    {
        SplitBaseAndDegree(label, out _, out string degree);
        return degree;
    }

    public static double DegreeToBaseProgress(string degree)
    {
        return degree.ToLowerInvariant() switch
        {
            "low" => 0.0,
            "mid/low" => 0.2,
            "mid" => 0.4,
            "mid/high" => 0.6,
            "high" => 0.8,
            _ => 0.4
        };
    }

    public static string FormatDegreeShort(string degree)
    {
        return degree.ToLowerInvariant() switch
        {
            "low" => "LOW",
            "mid/low" => "MID-LOW",
            "mid" => "MID",
            "mid/high" => "MID-HIGH",
            "high" => "HIGH",
            _ => string.Empty
        };
    }

    public static double? RcLabelToNumeric(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return null;

        string primary = label.Split("||")[0].Trim();
        if (primary.Length == 0 || primary.Contains('<') || primary.Contains('>'))
            return null;

        string lower = primary.ToLowerInvariant();
        double? baseVal = null;

        var intro = IntroRegex.Match(lower);
        if (intro.Success && int.TryParse(intro.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int introLv))
            baseVal = introLv - 3;

        if (!baseVal.HasValue)
        {
            var numbered = NumberedDanRegex.Match(lower);
            if (numbered.Success && double.TryParse(numbered.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                baseVal = num;
        }

        if (!baseVal.HasValue)
        {
            foreach (var kv in GreekBaseMap)
            {
                if (Regex.IsMatch(lower, $@"\b{kv.Key}\b"))
                {
                    baseVal = kv.Value;
                    break;
                }
            }
        }

        if (!baseVal.HasValue)
            return null;

        double adj = ExtractDegree(primary) switch
        {
            "mid/high" => 0.2,
            "mid/low" => -0.2,
            "low" => -0.4,
            "high" => 0.4,
            _ => 0.0
        };

        return Math.Round(baseVal.Value + adj, 2);
    }
}
