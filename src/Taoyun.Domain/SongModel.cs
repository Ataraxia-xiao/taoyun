using System.Globalization;

namespace Taoyun.Domain;

/// <summary>曲谱中的单个音符（或休止符）。</summary>
public sealed record SongNote(
    int Index,
    int BarIndex,
    double StartBeat,
    double Beats,
    bool IsRest,
    int? NoteIndex,
    int Degree,
    int Octave,
    OcarinaNote? Note)
{
    public string NumberText => IsRest ? "0" : Degree.ToString();

    public bool HasLowDot => !IsRest && Octave < 0;

    public bool HasHighDot => !IsRest && Octave > 0;

    /// <summary>时值小于 1 拍（八分音符）时显示下划线。</summary>
    public bool IsShort => Beats < 0.999;

    /// <summary>长音后面跟的延长线数量，如 2 拍显示「5 —」。</summary>
    public int DashCount => Beats >= 1.999 ? (int)Math.Floor(Beats + 0.0001) - 1 : 0;

    public string DisplayText => IsRest
        ? "0"
        : Octave < 0 ? $"{Degree}\u0323" : Octave > 0 ? $"{Degree}\u0307" : Degree.ToString();
}

/// <summary>曲谱中的一个小节。</summary>
public sealed record SongBar(int Index, double StartBeat, IReadOnlyList<SongNote> Notes);

public sealed class ParsedSheet
{
    public ParsedSheet(IReadOnlyList<SongBar> bars, IReadOnlyList<SongNote> notes, double totalBeats)
    {
        Bars = bars;
        Notes = notes;
        TotalBeats = totalBeats;
    }

    public IReadOnlyList<SongBar> Bars { get; }
    public IReadOnlyList<SongNote> Notes { get; }
    public double TotalBeats { get; }
}

/// <summary>
/// 简谱解析器。语法：
///  - 1~7 为音级，默认中音区（1 = C5）；后缀 ',' 降八度（低音），后缀 '\'' 升八度（高音）。例如 5, 6, 7, 1' 2' 3' 4'
///  - 0 为休止符
///  - '|' 为小节线（仅用于排版）
///  - '-' 表示把前一个音符延长 1 拍
///  - 时值默认 1 拍，可用 ':数值' 指定，如 5:0.5 表示半拍
/// </summary>
public static class JianpuParser
{
    public static ParsedSheet Parse(string jianpu)
    {
        if (string.IsNullOrWhiteSpace(jianpu))
            throw new FormatException("简谱内容不能为空。");

        var bars = new List<SongBar>();
        var allNotes = new List<SongNote>();
        var current = new List<SongNote>();
        var barIndex = 0;
        var barStartBeat = 0.0;
        var runningBeat = 0.0;
        var globalIndex = 0;

        foreach (var rawToken in Tokenize(jianpu))
        {
            var token = rawToken.Trim();
            if (token.Length == 0) continue;

            if (token == "|")
            {
                if (current.Count > 0)
                {
                    bars.Add(new SongBar(barIndex, barStartBeat, current.ToArray()));
                    barIndex++;
                    barStartBeat = runningBeat;
                    current = new List<SongNote>();
                }
                continue;
            }

            if (token == "-")
            {
                if (allNotes.Count == 0)
                    throw new FormatException("延长线 \"-\" 前面缺少音符。");
                var last = current.Count > 0 ? current[^1] : allNotes[^1];
                var extended = last with { Beats = last.Beats + 1.0 };
                if (current.Count > 0)
                {
                    current[^1] = extended;
                    allNotes[^1] = extended;
                }
                else
                {
                    // 跨小节线的延长线：延长上一小节的最后一个音，同时保留在本小节中体现
                    var next = extended with { Index = globalIndex++, BarIndex = barIndex, StartBeat = runningBeat };
                    current.Add(next);
                    allNotes.Add(next);
                }
                runningBeat += 1.0;
                continue;
            }

            var note = ParseToken(token, globalIndex, barIndex, runningBeat, out var beats);
            globalIndex++;
            current.Add(note);
            allNotes.Add(note);
            runningBeat += beats;
        }

        if (current.Count > 0)
            bars.Add(new SongBar(barIndex, barStartBeat, current.ToArray()));

        if (allNotes.Count == 0)
            throw new FormatException("简谱中没有解析到任何音符。");

        return new ParsedSheet(bars, allNotes, runningBeat);
    }

    private static IEnumerable<string> Tokenize(string text)
    {
        var current = new System.Text.StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || ch == '|')
            {
                if (current.Length > 0) { yield return current.ToString(); current.Clear(); }
                if (ch == '|') yield return "|";
            }
            else
            {
                current.Append(ch);
            }
        }
        if (current.Length > 0) yield return current.ToString();
    }

    private static SongNote ParseToken(string token, int globalIndex, int barIndex, double startBeat, out double beats)
    {
        beats = 1.0;
        var pitchPart = token;

        var colon = token.IndexOf(':');
        if (colon >= 0)
        {
            pitchPart = token[..colon];
            var beatText = token[(colon + 1)..];
            if (!double.TryParse(beatText, NumberStyles.Float, CultureInfo.InvariantCulture, out beats) || beats <= 0)
                throw new FormatException($"无法识别的时值：\"{token}\"。");
        }

        if (pitchPart.Length == 0)
            throw new FormatException($"无法识别的简谱记号：\"{token}\"。");

        var head = pitchPart[0];
        var octave = 0;
        for (var i = 1; i < pitchPart.Length; i++)
        {
            switch (pitchPart[i])
            {
                case ',': octave--; break;
                case '\'': octave++; break;
                default:
                    throw new FormatException($"无法识别的简谱记号：\"{token}\"。");
            }
        }

        if (head == '0')
        {
            if (octave != 0) throw new FormatException($"休止符不应带高低音记号和位置：\"{token}\"。");
            return new SongNote(globalIndex, barIndex, startBeat, beats, true, null, 0, 0, null);
        }

        if (head < '1' || head > '7')
            throw new FormatException($"无法识别的简谱记号：\"{token}\"。");

        var degree = head - '0';
        if (!FingeringChart.TryGetByDegree(degree, octave, out var note))
            throw new FormatException($"音符 \"{token}\" 超出 12 孔陶笛音域（简谱低音6 ~ 高音4，即 A4 ~ F6）。");

        return new SongNote(globalIndex, barIndex, startBeat, beats, false, note.Index, degree, octave, note);
    }
}

/// <summary>内置曲目。</summary>
public sealed class Song
{
    public Song(string id, string title, string subtitle, int difficulty, int bpm, string jianpu, string tip)
    {
        Id = id;
        Title = title;
        Subtitle = subtitle;
        Difficulty = difficulty;
        Bpm = bpm;
        Jianpu = jianpu;
        Tip = tip;

        var sheet = JianpuParser.Parse(jianpu);
        Bars = sheet.Bars;
        Notes = sheet.Notes;
        TotalBeats = sheet.TotalBeats;
        var playable = sheet.Notes.Where(n => !n.IsRest).ToList();
        PlayableCount = playable.Count;
        MinNoteIndex = playable.Min(n => n.NoteIndex!.Value);
        MaxNoteIndex = playable.Max(n => n.NoteIndex!.Value);
    }

    public string Id { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public int Difficulty { get; }
    public int Bpm { get; }
    public string Jianpu { get; }
    public string Tip { get; }
    public IReadOnlyList<SongBar> Bars { get; }
    public IReadOnlyList<SongNote> Notes { get; }
    public double TotalBeats { get; }
    public int PlayableCount { get; }
    public int MinNoteIndex { get; }
    public int MaxNoteIndex { get; }

    public string DifficultyLabel => Difficulty switch { 1 => "入门", 2 => "进阶", _ => "挑战" };

    public string RangeLabel
    {
        get
        {
            var lo = FingeringChart.Get(MinNoteIndex);
            var hi = FingeringChart.Get(MaxNoteIndex);
            return $"{lo.DisplayName} ~ {hi.DisplayName}";
        }
    }

    public int EstimateSeconds(int bpm)
    {
        if (bpm <= 0) bpm = 80;
        return (int)Math.Ceiling(TotalBeats * 60.0 / bpm);
    }
}

public static class SongScorer
{
    /// <summary>准确率 0~100（四舍五入）。</summary>
    public static int Accuracy(int correct, int wrong)
    {
        var total = correct + wrong;
        if (total <= 0) return 0;
        return (int)Math.Round(correct * 100.0 / total, MidpointRounding.AwayFromZero);
    }

    /// <summary>得分 0~1000：准确率 × 10。</summary>
    public static int Score(int accuracy) => Math.Clamp(accuracy, 0, 100) * 10;
}
