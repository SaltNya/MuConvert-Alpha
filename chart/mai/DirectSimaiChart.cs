
using MuConvert.utils;
using Rationals;

namespace MuConvert.mai;

// Typed gameplay events for the Unity reader. No MA2 generator participates.
public static class DirectSimaiChart
{
    public static DirectChart Read(Maidata file, int level, double? offsetSeconds, bool bigTouch)
    {
        if (!file.Levels.TryGetValue(level, out var section)) throw new FormatException($"No &inote_{level} in maidata.");
        var (chart, alerts) = Parse(section.Inote, bigTouch, file.ClockCount);
        if (alerts.Any(a => a.Level == Alert.LEVEL.Error))
            throw new FormatException(string.Join(", ", alerts.Select(a => a.Description)));
        return Project(chart, offsetSeconds ?? file.First);
    }

    public static (MaiChart Chart, List<Alert> Alerts) Parse(string inote, bool bigTouch, int clockCount)
    {
        var (chart, alerts) = new SimaiParser(bigTouch, clockCount) { Direct = true }.Parse(inote);
        var warning = alerts.FirstOrDefault(a => a.Level == Alert.LEVEL.Warning &&
            (a.Description.StartsWith("Unsupported command", StringComparison.OrdinalIgnoreCase) ||
             a.Description.StartsWith("Invalid ", StringComparison.OrdinalIgnoreCase)));
        if (warning != null) throw new NotSupportedException(warning.Description);
        return (chart, alerts);
    }

    public static DirectChart Project(MaiChart chart, double offsetSeconds)
    {
        if (chart.Notes.Count == 0) throw new FormatException("Empty Simai chart.");
        const int resolution = 384;
        var offset = (Rational)(decimal)offsetSeconds * (Rational)chart.StartBpm / 240;
        if (offset != 0) chart.Shift(offset);
        int Tick(Rational bar) => checked((int)Math.Round((decimal)(bar * resolution), MidpointRounding.AwayFromZero));
        var result = new DirectChart {
            Bpm = (float)chart.StartBpm, ClockGrid = chart.ClockCount * resolution / 4, MaxNotes = chart.Statistics.Total
        };
        foreach (var zone in chart.DirectZones)
            result.Zones.Add(((double)chart.ToSecond(zone.Time) * 1000, zone.Value, zone.Stream));
        foreach (var e in chart.AnimationEvents.Where(e => e.Change.Kind != "sv"))
            result.Animations.Add(e.Change.At(e.Change.Stream, (double)chart.ToSecond(e.Time)*1000));
        foreach (var bpm in chart.BpmList) result.Tempos.Add((Tick(bpm.Time), (float)bpm.Bpm));
        foreach (var meter in chart.MetList) result.Meters.Add((Tick(meter.Time), (uint)meter.Numerator, (uint)meter.Denominator));
        foreach (var clock in chart.ExplicitClocks ?? []) result.Clicks.Add(Tick(clock));
        foreach (var command in chart.Commands)
        {
            // These commands have already been applied to the individual notes by the parser.
            if (command.Kind is "fake" or "color" or "size" or "alpha") continue;
            var ms = (double)chart.ToSecond(command.Time) * 1000;
            if (command.Kind == "noisezone")
            {
                if (chart.DirectZones.Count == 0) result.Zones.Add((ms, command.Value, ""));
            }
            else result.Events.Add((command.Kind, Tick(command.Time), ms, command.Value));
        }

        static string Kind(string name, Note n) => n.IsEx && n.IsBreak ? "ExBreak" + name
            : n.IsBreak ? name == "Tap" ? "Break" : "Break" + name : n.IsEx ? "Ex" + name : name;
        Rational EachShift(Note n) => new Rational(n.FalseEachIdx, n.Visual?.ReferenceMotion == true || n is BorrowedNote ? 128 : resolution);
        void Decorate(DirectNote hit, Note note)
        {
            hit.Fake = note.IsFake;
            hit.Mine = note.IsMine;
            hit.Stream = note.StreamId ?? "";
            hit.Skin = note.Skin;
            if (note.Visual != null && (chart.HasVisualCommands || note.Visual.SuppressGuideStarFade))
            {
                var shift = EachShift(note);
                hit.Visual = note.Visual.Encode();
                hit.HeadMs = (double)chart.ToSecond(note.Time + shift) * 1000;
                hit.TailMs = (double)chart.ToSecond(note.EndTime + shift) * 1000;
            }
            result.Notes.Add(hit);
        }
        DirectNote NoteAt(string kind, int key, int head, int end) => new() { Kind = kind, Key = key, Grid = head, End = end };
        void AddHead(Note n, int grid)
        {
            int end = n is Hold or TouchHold ? Math.Max(grid, Tick(n.EndTime + (n.Visual?.ReferenceMotion == true ? EachShift(n) : 0))) : grid;
            if (n is Touch touch)
            {
                var hit = NoteAt(n is TouchHold ? "TouchHold" : "TouchTap", Math.Max(0, touch.Key - 1), grid, end);
                hit.Area = touch.TouchArea[0].ToString();
                hit.Size = touch.TouchSize;
                hit.Firework = touch.IsFirework;
                hit.TouchBreak = touch.IsBreak;
                hit.TouchEx = touch.IsEx && n is not TouchHold;
                hit.TouchStar = touch is TouchStar;
                hit.Radius = touch.CustomRadius;
                Decorate(hit, n);
            }
            else if (n is Tap tap)
            {
                var hit = NoteAt(Kind(n is Hold ? "Hold" : n is Star ? "Star" : "Tap", n), n.Key - 1, grid, end);
                hit.DZone = tap.IsDZone;
                hit.Firework = tap.IsFirework;
                if (tap is Star { IsForcedStar: true } star) hit.Rotate = star.IsFakeRotate;
                Decorate(hit, n);
            }
            else if (n is BorrowedNote borrowed)
            {
                var hit = NoteAt("Tap", 0, grid, grid);
                hit.Trajectory = borrowed.Trajectory.Encode();
                Decorate(hit, n);
            }
            else throw new NotSupportedException("Direct Simai: " + n.GetType().Name);
        }
        var connections = new List<(DirectNote From, DirectNote To)>();
        foreach (var note in chart.Notes)
        {
            var grid = Tick(note.Time + EachShift(note));
            if (note is not Slide slide) { AddHead(note, grid); continue; }
            bool touchPath = slide.HasSelectableOrbit || slide.segments.Any(seg => seg.RawShape is { Length: > 1 } raw && raw[0] == 'V' && "ABCDE".Contains(raw[1]));
            bool acrossSensors = slide.StartArea.Length != 0 || slide.segments.Any(seg => seg.EndArea.Length != 0);
            bool dPath = slide.StartIsDZone || slide.segments.Any(seg => seg.EndIsDZone || seg.RawShape is "rp" or "rq" || seg.RawShape?.EndsWith("d", StringComparison.Ordinal) == true);
            bool fan = slide.segments.Any(seg => seg.Type == SlideType.SF_);
            if ((dPath || touchPath) && fan && (touchPath || slide.segments.Count != 1))
                throw new NotSupportedException("Direct Simai: chained or touch Wi-Fi at bar " + note.Time);
            if (slide.Visual?.ReferenceMotion == true && slide.RawCustomCode == null && !fan && !touchPath && !acrossSensors)
                slide.Visual.ReferenceSlide = slide.GetTouchPathExpression();
            if (slide.StartArea.Length != 0 && !slide.StartIsDZone && !slide.NoHead && slide.SharedHeadWith == null)
            {
                var head = new TouchStar(chart, note.Time) {
                    TouchArea = slide.StartArea == "C" ? "C" : slide.StartArea + slide.Key, IsBreak = slide.HeadIsBreak,
                    IsMine = slide.HeadIsMine, IsFake = slide.HeadIsFake, IsFirework = slide.HeadIsFirework, Visual = slide.HeadVisual,
                    StreamId = slide.HeadStreamId ?? slide.StreamId, FalseEachIdx = note.FalseEachIdx
                };
                AddHead(head, grid);
            }
            else if (slide.OwnHead != null && !slide.NoHead) AddHead(slide.OwnHead, grid);
            var timingShift = note.Visual?.ReferenceMotion == true ? EachShift(note) : 0;
            int shoot = Tick(note.Time + timingShift + slide.WaitTime.Bar);
            int tail = Tick(slide.EndTime + timingShift);
            DirectNote? previousSegment = null;
            void AddSlide(int start, int end, string shape, int arrive, string? code = null)
            {
                var hit = NoteAt(previousSegment == null ? Kind("Slide", slide) : "ConnectSlide", start - 1, grid, arrive);
                if (previousSegment != null) connections.Add((previousSegment, hit));
                previousSegment = hit;
                hit.Shape = shape;
                hit.Target = end - 1;
                hit.Shoot = shoot;
                hit.Code = code;
                Decorate(hit, slide);
                grid = shoot = arrive;
            }
            if (slide.RawCustomCode != null || touchPath || dPath || acrossSensors || slide.segments.Any(s => s.Type == SlideType.SI_ && ((s.EndKey - s.StartKey) & 7) is 1 or 7))
            {
                int start = Math.Max(1, slide.startKeyOverride >= 0 ? slide.startKeyOverride : slide.Key);
                bool ringRoute = !acrossSensors || ((slide.StartArea == "" || slide.StartIsDZone) && slide.segments.All(s => s.EndArea == "" || s.EndIsDZone));
                var code = slide.RawCustomCode ?? (touchPath || !ringRoute ? SlidePathEncoding.BuildNativeTouchCode(slide)
                    : SlidePathEncoding.BuildNativeDCode(slide));
                if (code == null || (acrossSensors && !touchPath && !dPath && slide.segments.All(s => s.RawShape == "-" && s.EndArea == slide.StartArea && s.EndKey == slide.Key)))
                    throw new NotSupportedException("Direct Simai: undefined or empty slide at bar " + note.Time);
                // A custom route supplies its own physical target. The native star head still queries a valid straight length.
                AddSlide(start, (start + 1) % 8 + 1, "Custom", tail, code);
                continue;
            }
            int remaining = tail - shoot;
            int unspecified = 1;
            var durations = new int?[slide.segments.Count];
            for (int i = 0; i < durations.Length - 1; i++)
            {
                if (slide.segments[i].Duration is { } duration) { durations[i] = Tick(duration.Bar); remaining -= durations[i]!.Value; }
                else unspecified++;
            }
            for (int i = 0; i < durations.Length; i++)
            {
                var seg = slide.segments[i];
                int arrive = i == durations.Length - 1 ? tail : shoot + (durations[i] ?? remaining / unspecified);
                AddSlide(seg.StartKey, seg.EndKey, seg.Type.ToString(), arrive);
            }
        }
        result.Notes = result.Notes.OrderBy(n => n.Grid).ToList(); // Keep simultaneous heads and segments in source order.
        if (connections.Count != 0)
        {
            var indices = new Dictionary<DirectNote, int>();
            for (int i = 0; i < result.Notes.Count; i++) indices.Add(result.Notes[i], i);
            foreach (var (from, to) in connections) result.SlideConnections.Add((indices[from], indices[to]));
        }
        return result;
    }
}
