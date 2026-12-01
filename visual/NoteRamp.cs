using System.Globalization;
namespace MuConvert.mai;

// Easing equations from MajdataAlpha 0.6.2, MajdataCore.NoteValueTransition (GPL-3.0).
public sealed class NoteRamp
{
    public string easing = "linear";
    public float duration, parameter = 2;
    public float[] From = [], To = [];
    public bool Untinted;
    public static readonly string[] Functions =
    {
        "linear", "easein", "easeout", "easeinout", "sinein", "sineout", "sineinout", "expoin", "expoout", "expoinout",
        "circin", "circout", "circinout", "smoothstep", "smootherstep", "backin", "backout", "backinout", "elasticin", "elasticout",
        "elasticinout", "bouncein", "bounceout", "bounceinout"
    };

    public float Progress(double elapsed)
    {
        double t = duration <= 0 ? 1 : Math.Max(0, Math.Min(1, elapsed / duration));
        double value = easing switch
        {
            "easein" => Math.Pow(t, parameter),
            "easeout" => 1 - Math.Pow(1 - t, parameter),
            "easeinout" => t < .5 ? Math.Pow(2 * t, parameter) / 2 : 1 - Math.Pow(2 * (1 - t), parameter) / 2,
            "smoothstep" => t * t * (3 - 2 * t),
            "smootherstep" => t * t * t * (t * (6 * t - 15) + 10),
            "sinein" => 1 - Math.Cos(Math.PI * t / 2),
            "sineout" => Math.Sin(Math.PI * t / 2),
            "sineinout" => (1 - Math.Cos(Math.PI * t)) / 2,
            "expoin" => t == 0 ? 0 : Math.Pow(2, 10 * t - 10),
            "expoout" => t == 1 ? 1 : 1 - Math.Pow(2, -10 * t),
            "expoinout" => t == 0 || t == 1 ? t : t < .5 ? Math.Pow(2, 20 * t - 10) / 2 : 1 - Math.Pow(2, 10 - 20 * t) / 2,
            "circin" => 1 - Math.Sqrt(1 - t * t),
            "circout" => Math.Sqrt(1 - (t - 1) * (t - 1)),
            "circinout" => t < .5 ? (1 - Math.Sqrt(1 - 4 * t * t)) / 2 : (1 + Math.Sqrt(1 - 4 * (1 - t) * (1 - t))) / 2,
            "backin" => 1 - BackOut(1 - t),
            "backout" => BackOut(t),
            "backinout" => t < .5 ? Math.Pow(2 * t, 2) * (7.189819 * t - 2.5949095) / 2
                                   : 1 + Math.Pow(2 * t - 2, 2) * (3.5949095 * (2 * t - 2) + 2.5949095) / 2,
            "elasticin" => 1 - ElasticOut(1 - t),
            "elasticout" => ElasticOut(t),
            "elasticinout" => ElasticInOut(t),
            "bouncein" => 1 - BounceOut(1 - t),
            "bounceout" => BounceOut(t),
            "bounceinout" => t < .5 ? (1 - BounceOut(1 - 2 * t)) / 2 : (1 + BounceOut(2 * t - 1)) / 2,
            _ => t
        };
        return (float)value;
    }

    private static double ElasticInOut(double t)
    {
        if (t == 0 || t == 1) return t;
        double wave = Math.Sin((20 * t - 11.125) * 2 * Math.PI / 4.5);
        return t < .5 ? -Math.Pow(2, 20 * t - 10) * wave / 2 : 1 + Math.Pow(2, 10 - 20 * t) * wave / 2;
    }

    private static double BackOut(double t)
    {
        return 1.0 + 2.70158 * Math.Pow(t - 1.0, 3.0) + 1.70158 * Math.Pow(t - 1.0, 2.0);
    }

    private static double ElasticOut(double t)
    {
        if (t <= 0 || t >= 1) return t;
        return Math.Pow(2, -10 * t) * Math.Sin((10 * t - .75) * 2 * Math.PI / 3) + 1;
    }

    private static double BounceOut(double t)
    {
        if (t < 372.0 / 1023.0)
        {
            return 7.5625 * t * t;
        }
        if (t < 744.0 / 1023.0)
        {
            t -= 558.0 / 1023.0;
            return 7.5625 * t * t + 0.75;
        }
        if (t < 930.0 / 1023.0)
        {
            t -= 837.0 / 1023.0;
            return 7.5625 * t * t + 0.9375;
        }
        t -= 21.0 / 22.0;
        return 7.5625 * t * t + 63.0 / 64.0;
    }


    public float At(int axis, float progress) => From[axis] + (To[axis] - From[axis]) * progress;

    public static List<string> Split(string value)
    {
        var parts = new List<string>();
        int start = 0, depth = 0;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '(') depth++;
            if (value[i] == ')') depth--;
            if (value[i] != ',' || depth != 0) continue;
            parts.Add(value.Substring(start, i-start).Trim());
            start = i+1;
        }
        parts.Add(value.Substring(start).Trim());
        return parts;
    }

    public static NoteRamp? Read(string kind, string value, float bpm)
    {
        if (value.Equals("null", StringComparison.OrdinalIgnoreCase) ||
            ((kind == "sv" || kind == "hs") && value.Equals("false", StringComparison.OrdinalIgnoreCase))) return null;
        float Number(string word)
        {
            if ((kind == "sv" || kind == "hs") && word.Contains(':') &&
                AquaMai.ChartVisuals.PresentationCommands.Duration(word, bpm, out var seconds)) return seconds;
            float number = float.Parse(word, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (float.IsNaN(number) || float.IsInfinity(number)) throw new FormatException("Non-finite " + kind + " value.");
            return number;
        }
        float[] Components(string word)
        {
            word = word.Trim().Trim('(',')');
            if (kind == "color")
            {
                int rgb = int.Parse(word.TrimStart('#'), NumberStyles.HexNumber,CultureInfo.InvariantCulture);
                return [(rgb>>16)&255,(rgb>>8)&255,rgb&255];
            }
            var axes = word.Split(',').Select(Number).ToArray();
            if (kind == "size" && axes.Length == 1) return [axes[0],axes[0]];
            if (axes.Length != (kind == "size" ? 2 : 1)) throw new FormatException("Invalid "+kind+" value "+word);
            return axes;
        }
        var ramp = new NoteRamp();
        var args = Split(value.StartsWith("(") && value.EndsWith(")") ? value.Substring(1,value.Length-2) : value);
        if (args.Count < 4) { ramp.From = ramp.To = Components(value); return ramp; }
        ramp.easing = args[3].ToLowerInvariant();
        if (args.Count > 5 || !Functions.Contains(ramp.easing)) throw new FormatException("Invalid easing: "+value);
        if (args.Count == 5) ramp.parameter = Number(args[4]);
        if (ramp.parameter < 0.1f || ramp.parameter > 100 || (args.Count==5 && !ramp.easing.StartsWith("ease")))
            throw new FormatException("Invalid easing power: "+value);
        if (!AquaMai.ChartVisuals.PresentationCommands.Duration(args[2],bpm,out ramp.duration) || ramp.duration < 0)
            throw new FormatException("Invalid transition duration: "+value);
        ramp.Untinted = kind == "color" && args[0].Equals("null", StringComparison.OrdinalIgnoreCase);
        ramp.To = Components(args[1]); ramp.From = ramp.Untinted ? ramp.To : Components(args[0]);
        return ramp;
    }
}

public sealed class ChartAnimation
{
    public string Kind = "", Target = "", Stream = "";
    public bool Live;
    public double Ms;
    public NoteRamp? Value;
    public ChartAnimation At(string stream, double ms) => new() {Kind=Kind,Target=Target,Stream=stream,Live=Live,Ms=ms,Value=Value};
}
