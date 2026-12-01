using MuConvert.utils;
using P = MuConvert.Antlr.SimaiParser;
using L = MuConvert.Antlr.SimaiLexer;
using static MuConvert.utils.Alert.LEVEL;

namespace MuConvert.mai;

public partial class SimaiParser
{
    // After *, A/B/C/P/Q/K are route commands. An omitted start belongs to
    // the shared head, not to the previous branch's endpoint.
    private Slide ReadSlideCode(P.SlideCodeNoteContext context, Slide? previous = null)
    {
        currContext = context;
        extraModifiers.Clear();
        var code = context.SLIDE_CODE().GetText();
        var root = previous?.SharedHeadWithRoot;
        var explicitStart = code[0] is >= '1' and <= '8';
        var result = new Slide(chart, now);
        if (root != null)
        {
            result.SharedHeadWith = root;
            result.StartArea = root.StartArea;
            result.StartIsDZone = root.StartIsDZone;
            if (explicitStart)
            {
                result.StartArea = "";
                result.StartIsDZone = false;
                result.startKeyOverride = code[0] - '0';
            }
            else
            {
                var start = root.StartArea == "C" ? "C" : root.StartArea + root.Key;
                code = start + code;
            }
        }
        else if (explicitStart)
        {
            result.Key = code[0] - '0';
            result.OwnHead = new Star(new Tap(chart, now) { Key = result.Key });
        }
        else if (code[0] is >= 'A' and <= 'E')
        {
            // Retain the legacy touch-start form, including its position number.
            var headLength = code.Length > 1 && code[1] is >= '1' and <= '8' ? 2 : 1;
            (result.StartArea, result.Key) = ParseTouchArea(code[..headLength]);
        }
        else
        {
            AddAlert(Error, "SlideCode needs a start key; an omitted start is only allowed after *.");
            throw new ConversionException(alerts);
        }

        if (code.All(c => "1234567890ABCPQK".Contains(c)) &&
            !AquaMai.ChartVisuals.CanonicalSlideCodeParser.TryParse(code, out _, out var error))
        {
            AddAlert(Error, error);
            throw new ConversionException(alerts);
        }
        result.RawCustomCode = code;
        currNote = result;
        ReadNoteSkin(context.noteSkin(), result);
        if (context.slideDuration() is { } timing)
        {
            var (wait, duration) = ((Duration?, Duration))VisitSlideDuration(timing);
            if (wait != null) result.WaitTime = wait;
            result.Duration = duration;
        }
        if (root != null && context.modifiers().Any(m => m.GetText().Contains('f')))
        {
            AddAlert(Error, "Firework f must be written on the slide head.");
            throw new ConversionException(alerts);
        }
        ApplyModifiers(context.modifiers(), result, false);
        // Root SC modifiers keep their existing whole-note meaning. A shared
        // branch changes only its body and never the head owned by the root.
        if (root == null)
        {
            result.HeadIsMine = result.IsMine;
            result.HeadIsBreak = result.IsBreak;
            if (result.OwnHead != null)
            {
                result.OwnHead.IsBreak = result.IsBreak;
                result.OwnHead.IsMine = result.IsMine;
                result.OwnHead.IsEx = result.IsEx;
            }
        }
        if (GetModifier(L.NO_STAR))
        {
            result.NoHead = true;
            if (result.OwnHead != null)
            {
                var key = result.Key;
                result.OwnHead = null;
                result.Key = key;
            }
        }
        return result;
    }
}
