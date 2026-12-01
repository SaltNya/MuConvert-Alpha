using System.Globalization;
using System.Text.RegularExpressions;
using AquaMai.ChartVisuals;
using Rationals;

namespace MuConvert.mai;

public partial class SimaiParser
{
    internal bool Direct;
    private bool animatedChart;
    private static readonly Regex AnimatedCommand = new(@"<ANGLEV?\*|tapline\s*=|,\s*(?:linear|(?:ease|circ|sine|expo|elastic|bounce|back)(?:inout|in|out)|smooth(?:er)?step)\s*[,)]", RegexOptions.IgnoreCase);

    // Fixed values also belong to the timeline so a later fixed value or NULL ends a tween.
    private bool ReadAnimation(string kind, ref string value)
    {
        if (!Direct) return false;
        var property = kind == "sv" ? "sv" : kind.TrimEnd('v');
        if (property is not ("sv" or "hs" or "color" or "size" or "alpha" or "angle" or "spawn" or "destroy")) return false;
        if (!animatedChart && !value.Contains('(')) return false;

        var parts = NoteRamp.Split(value);
        for (int i = 0; i < parts.Count; i++)
        {
            int equal = parts[i].IndexOf('=');
            var target = equal < 0 ? "" : parts[i].Substring(0, equal).Trim().ToLowerInvariant();
            if (NoiseControls.IsTarget(target)) target = "blockarea";
            var raw = parts[i].Substring(equal + 1).Trim();
            var args = raw.StartsWith("(") && raw.EndsWith(")") ? NoteRamp.Split(raw.Substring(1, raw.Length - 2)) : null;
            if (args?.Count == 1) raw = args[0];
            if (property is "spawn" or "destroy")
            {
                // MajdataEdit 0.6.2 accepts only a single radius or NULL for either command.
                if (args?.Count > 1) return true;
            }
            else
            {
                if (chart.BpmList.Count == 0) AddDefaultBpm();
                var ramp = NoteRamp.Read(property, raw, (float)chart.BpmList.Find(now).Bpm);
                chart.AnimationEvents.Add((now, new ChartAnimation { Kind = property, Target = target,
                    Live = property != kind, Value = ramp }));
                if (args?.Count >= 4) raw = ramp!.duration == 0 ? args[1] : args[0];
            }
            parts[i] = equal < 0 ? raw : target + "=" + raw;
        }
        value = string.Join(",", parts);
        if (property == "angle") chart.HasVisualCommands = true;
        return property == "angle";
    }

    private void ExpandScrollRamps()
    {
        foreach (var target in chart.AnimationEvents.Where(e => e.Change.Kind == "sv").GroupBy(e => e.Change.Target))
        {
            var changes = target.OrderBy(e => e.Time).ToArray();
            var prefix = target.Key.Length == 0 ? "" : target.Key + "=";
            for (int i = 0; i < changes.Length; i++)
            {
                var (time, change) = changes[i];
                var ramp = change.Value;
                if (ramp == null || ramp.duration <= 0 || ramp.From[0] == ramp.To[0]) continue;
                var start = (double)chart.ToSecond(time);
                var cutoff = i + 1 < changes.Length ? (double)chart.ToSecond(changes[i + 1].Time) : double.PositiveInfinity;
                // A cabinet segment has constant velocity. Sample the interval average at 120 Hz,
                // up to the 128 intervals used by Majdata. Keep the final velocity after the ramp.
                int count = (int)Math.Min(128, Math.Max(1, Math.Ceiling(ramp.duration * 120)));
                for (int k = 0; k <= count; k++)
                {
                    var at = start + (double)ramp.duration * k / count;
                    if (at >= cutoff) break;
                    var next = Math.Min(cutoff, start + (double)ramp.duration * Math.Min(k + 1, count) / count);
                    var speed = ramp.At(0, ramp.Progress((at + next) / 2 - start));
                    var bar = k == 0 ? time : chart.BpmList.ConvertTime(0, (Rational)(decimal)at, 240, null);
                    chart.Commands.Add((bar, "sv", prefix + speed.ToString("R", CultureInfo.InvariantCulture)));
                }
            }
        }
    }
}
