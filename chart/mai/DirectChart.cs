namespace MuConvert.mai;

// Per-difficulty parse result. The game handles mirrors, player timing offsets and final object binding on load.
public sealed class DirectChart
{
    public float Bpm;
    public int ClockGrid, MaxNotes;
    public readonly List<(int Grid, float Bpm)> Tempos = [];
    public readonly List<(int Grid, uint Numerator, uint Denominator)> Meters = [];
    public readonly List<int> Clicks = [];
    public readonly List<(string Kind, int Grid, double Ms, string Value)> Events = [];
    public readonly List<ChartAnimation> Animations = [];
    public readonly List<(double Ms, string Value, string Stream)> Zones = [];
    // Indices into Notes, in authored segment order for each continuous slide.
    public readonly List<(int From, int To)> SlideConnections = [];
    public List<DirectNote> Notes = [];
}

public sealed class DirectNote
{
    public string Kind = "", Stream = "";
    public int Key, Grid, End, Target, Shoot;
    public string? Shape, Code, Area, Size, Skin, Trajectory, Visual;
    public bool Fake, Mine, Firework, DZone, TouchBreak, TouchEx, TouchStar;
    public bool? Rotate;
    public float Radius;
    public double HeadMs, TailMs;
}
