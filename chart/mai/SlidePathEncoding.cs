using System.Text;
using MuConvert.utils;

namespace MuConvert.mai;

// Geometry shared by the direct reader and file export.
internal static class SlidePathEncoding
{
    internal static string BuildNativeTouchCode(Slide slide)
    {
        return "TG1:" + slide.GetTouchPathExpression();
    }

    internal static string? BuildNativeDCode(Slide slide)
    {
        var start = slide.startKeyOverride >= 0 ? slide.startKeyOverride : slide.Key;
        if (slide.segments.Count == 1 && (slide.segments[0].RawShape == "w" || slide.segments[0].Type == SlideType.SF_))
        {
            var fan = slide.segments[0];
            return $"DF1:{start}{(slide.StartIsDZone ? "d" : "")}w{fan.EndKey}{(fan.EndIsDZone ? "d" : "")}";
        }
        var expression = new StringBuilder("DG1:").Append(start);
        if (slide.StartIsDZone) expression.Append('d');
        var previousKey = start;
        var previousD = slide.StartIsDZone;
        var count = 0;
        foreach (var segment in slide.segments)
        {
            var shape = segment.RawShape ?? segment.Type.ToSimai(segment.StartKey);
            // A chained D wifi needs its own stem/fork transition; do not send
            // it to the single-lane root.
            if (shape == "w") return null;
            if (shape == "-" && segment.EndKey == previousKey && segment.EndIsDZone == previousD) continue;
            expression.Append(shape).Append(segment.EndKey);
            if (segment.EndIsDZone) expression.Append('d');
            previousKey = segment.EndKey;
            previousD = segment.EndIsDZone;
            count++;
        }
        return count > 0 ? expression.ToString() : null;
    }

    /// <summary>把1-indexed键位编码为自定义slide code的位置文本。
    /// ""=按键环数字（NodeA），C=中心（NodeC），A=两键中间（NodeF），其余=字母+数字（B/D/E区）。
    /// 规则：C(中心)之后禁止裸数字（游戏端 SlideCodeParser 报 digit should not follow 'C'），
    /// 因此 C 之后接环键节点时必须先输出 'A' 切回环键区。</summary>
    private static void AppendPos(StringBuilder sb, ref char currentCmd, string area, int key1)
    {
        switch (area)
        {
            case "":
                // 数字=环键(NodeA)。C 之后禁止裸数字，B/E/D/F 区之后裸数字也会被游戏端
                // 挂到该区（位置错），因此只要当前不是环键区就补 'A' 切回 NodeA。
                // 已是环键区时也要补：游戏端要求 code[1] 必须是命令字符（"the 2nd char should be a command"），
                // 起点后紧跟第二个环键节点（如 4-8 直线、v 折点、L 折点）会生成 "48..." 而被整条拒绝，
                // 补成 "4A8..." 才合法（2026-09 实测 4 个难度共 9 条被拒绝）。
                if (currentCmd != '\0')
                {
                    sb.Append('A');
                }
                currentCmd = 'A';
                sb.Append(key1);
                break;
            case "C":
                sb.Append('C');
                currentCmd = 'C';
                break;
            case "A":
                sb.Append('F').Append(key1); // A 区=相邻环键中间的触摸区，游戏端 NodeF
                currentCmd = 'F';
                break;
            default:
                sb.Append(area).Append(key1);
                currentCmd = area[0];
                break;
        }
    }

    /// <summary>K(终点命令)之后的编码——游戏端 SlideCodeParser 要求 code 倒数第二字符必须是 'K'
    /// （否则报 "should end with 'K' command"），即 K 后恰好 1 个字符：
    /// 环键=裸数字（NodeEnd→环键），C=C，A=F，B/D/E=区字母（1 字符）。
    /// 终点键号由 K 前最后一个节点（AppendPos 已输出完整 area+key）承担，
    /// K 后的 1 字符只是满足校验/冗余标记。</summary>
    private static void AppendEnd(StringBuilder sb, string area, int key1)
    {
        switch (area)
        {
            case "": sb.Append(key1); break; // NodeEnd+数字=环键终点
            case "C": sb.Append('C'); break;
            case "A": sb.Append('F'); break; // A 区终点：键号在 K 前节点（F+数字）
            default: sb.Append(area[0]); break; // B/D/E：键号在 K 前节点
        }
    }

    private static int ReflectKey(int startKey1, int delta) => (startKey1 - 1 + delta + 8) % 8 + 1;

    /// <summary>生成自定义slide code（移植自MaiConverter的slide_to_code/merge_chain_code）。
    /// 单段：start+body+K+终点；多段：每段body带节点、最后K+终点。w/v无法表达返回null。</summary>
    internal static string? BuildSlideCode(Slide slide)
    {
        var hasD = slide.StartIsDZone || slide.segments.Any(s => s.EndIsDZone ||
            s.RawShape != null && s.RawShape.StartsWith("V", StringComparison.Ordinal) && s.RawShape.EndsWith("d", StringComparison.Ordinal));
        var sb = new StringBuilder(hasD ? "DG2:" : "");
        var currentCmd = '\0';
        void Node(string area, int key, bool dZone = false)
            => AppendPos(sb, ref currentCmd, dZone ? "A" : area, dZone ? (key + 6) % 8 + 1 : key);
        Node(slide.StartArea, slide.Key, slide.StartIsDZone);

        var prevArea = slide.StartArea;
        var prevKey = slide.Key;
        var prevD = slide.StartIsDZone;
        foreach (var seg in slide.segments)
        {
            var sameAsPrev = seg.EndArea == prevArea && seg.EndKey == prevKey && seg.EndIsDZone == prevD;
            prevArea = seg.EndArea;
            prevKey = seg.EndKey;
            prevD = seg.EndIsDZone;
            if (sameAsPrev)
            {
                // 起点 == 终点的段（如 8q8、6>6，出自 8bq8-6>6>Cb[1:8]）：Majdata 的 < > q p 都是以
                // 屏幕中心为圆心的极坐标弧，起终点角度相同 → 角度差恒为 0 的**零长度段**
                // （MajdataView Assets/Scripts/Notes/TouchSlideDrop.cs 用 Mathf.Repeat(start-end, 2π)，
                //   同点必为 0），视觉上就是相邻两段直接相连 → 不输出任何节点；游戏端
                // SlideCodeParser.NodeToNode 对同点节点同样直接忽略。
                // 2026-09 一度输出"弧线 + 同点节点"制造绕中心整圈，与制谱器表现不符（用户反馈
                // "和制谱器里呈现的效果不一样"）→ 已回退。
                continue;
            }
            // 弧线字符一律由 seg.Type 映射（游戏端 NodeA..F + 弧线语法的中转类型）。
            // 2026-09 曾尝试用源谱原始形状（q/qq/p/pp 等）直接当弧线字符，导致大量 SSS slide 方向颠倒
            //（用户反馈"好多方向反了的SSSslide"）→ 已回退：源谱形状语义 ≠ 游戏端 code 的 < / > 语义。
            if (hasD && seg.RawShape != null && seg.RawShape.StartsWith("V", StringComparison.Ordinal))
            {
                Node("", seg.RawShape[1] - '0', seg.RawShape.EndsWith("d", StringComparison.Ordinal));
            }
            else switch (seg.Type)
            {
                case SlideType.SI_ or SlideType.SSL or SlideType.SSR:
                    break; // 无弧线，节点直接续
                case SlideType.SCL:
                    sb.Append('<');
                    break;
                case SlideType.SCR:
                    sb.Append('>');
                    break;
                case SlideType.SUL or SlideType.SXL:
                    sb.Append('>'); // 沿pp相反方向=Bend_R
                    break;
                case SlideType.SUR or SlideType.SXR:
                    sb.Append('<'); // 沿qq相反方向=Bend_L
                    break;
                case SlideType.SV_:
                {
                    // v（V 形折线）到 touch/D 区端点：ma2 的 SV_ 只能用于环键端点，
                    // 自定义 slide code 里没有 V，用"起点→环键折点→终点"两段折线近似（折点取最短方向的中间键）。
                    var diff = (seg.EndKey - seg.StartKey + 8) % 8;
                    var half = diff <= 4 ? (diff + 1) / 2 : -(8 - diff + 1) / 2;
                    var mid = (seg.StartKey - 1 + half + 8) % 8 + 1;
                    AppendPos(sb, ref currentCmd, "", mid);
                    break;
                }
                case SlideType.SLL:
                    AppendPos(sb, ref currentCmd, "", ReflectKey(seg.StartKey, -2)); // V折点
                    break;
                case SlideType.SLR:
                    AppendPos(sb, ref currentCmd, "", ReflectKey(seg.StartKey, 2)); // V折点
                    break;
                default:
                    return null; // v/w 无法表达
            }
            Node(seg.EndArea, seg.EndKey, seg.EndIsDZone);
        }

        sb.Append('K');
        AppendEnd(sb, slide.segments[^1].EndIsDZone ? "A" : slide.segments[^1].EndArea, slide.segments[^1].EndKey);
        return sb.ToString();
    }
}
