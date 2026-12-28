using System.Numerics;

namespace Taoyun.Domain;

/// <summary>
/// 12 孔陶笛的 12 个指孔：
/// 正面 10 个孔 = 左手 4 个主音孔 + 右手 4 个主音孔 + 2 个副孔（左手中指兼管的大副孔、右手中指兼管的小副孔，一大一小）；
/// 背面 2 个拇指孔（左拇指、右拇指）。另外背面还有出音孔、笛身有挂绳孔，均不参与按孔。
/// </summary>
public enum Hole
{
    LeftThumb = 0,
    LeftIndex = 1,
    LeftMiddle = 2,
    LeftRing = 3,
    LeftPinky = 4,
    RightThumb = 5,
    RightIndex = 6,
    RightMiddle = 7,
    RightRing = 8,
    RightPinky = 9,
    LeftSub = 10,
    RightSub = 11,
}

/// <summary>音孔元数据（名称、所属手、是否副孔/背面孔），用于指法图与教学文案。</summary>
public sealed record HoleInfo(Hole Hole, string Name, string ShortName, string Hand, string Tip, bool IsSub, bool IsBack);

/// <summary>一个可演奏的音符：含 MIDI 音高、简谱唱名与对应的指法（ClosedMask 中为 1 的位表示需要按住的孔）。</summary>
public sealed record OcarinaNote(
    int Index,
    int Midi,
    string PitchName,
    int Degree,
    int Octave,
    string Solfege,
    ulong ClosedMask)
{
    public double Frequency => FingeringChart.MidiToFrequency(Midi);

    /// <summary>-1 = 低音，0 = 中音，+1 = 高音。</summary>
    public int OctaveOffset => Octave;

    public string OctaveLabel => Octave < 0 ? "低音" : Octave > 0 ? "高音" : "";

    /// <summary>简谱显示（带高低音点，使用组合字符）。</summary>
    public string JianpuLabel => Octave < 0 ? $"{Degree}\u0323" : Octave > 0 ? $"{Degree}\u0307" : Degree.ToString();

    /// <summary>如「低音6」「中音1」「高音4」。</summary>
    public string DisplayName => Octave switch
    {
        < 0 => $"低音{Degree}",
        > 0 => $"高音{Degree}",
        _ => $"中音{Degree}",
    };

    /// <summary>如「低音6 · A4 · la」。</summary>
    public string FullName => $"{DisplayName} · {PitchName} · {Solfege}";

    public int ClosedCount => FingeringChart.PopCount(ClosedMask);

    public int OpenCount => FingeringChart.HoleCount - ClosedCount;
}

/// <summary>
/// 12 孔陶笛（中音 C 调）指法表：
/// 音域 A4 ~ F6（简谱低音6 ~ 高音4，共 13 个自然音）。
/// 全部 12 孔按住 = 低音6（A4）；按 <see cref="OpenOrder"/> 的顺序逐个放开音孔，每放一个孔升高一个音级：
/// 先放开左手的大副孔 → 右手的小副孔，再 右小指 → 右无名 → 右中 → 右食 → 右拇指 → 左小指 → 左无名 → 左中 → 左食 → 左拇指，全部放开 = 高音4（F6）。
/// </summary>
public static class FingeringChart
{
    public const int HoleCount = 12;
    public const int NoteCount = 13;
    public const int LowestMidi = 69;  // A4
    public const int HighestMidi = 89; // F6
    public const ulong AllClosedMask = (1UL << HoleCount) - 1;

    /// <summary>放开指孔的顺序（从低音6往上走）：左手大副孔 → 右手小副孔 → 右小指 → … → 左拇指。</summary>
    public static readonly Hole[] OpenOrder =
    {
        Hole.LeftSub, Hole.RightSub,
        Hole.RightPinky, Hole.RightRing, Hole.RightMiddle, Hole.RightIndex, Hole.RightThumb,
        Hole.LeftPinky, Hole.LeftRing, Hole.LeftMiddle, Hole.LeftIndex, Hole.LeftThumb,
    };

    public static readonly IReadOnlyList<HoleInfo> Holes = new HoleInfo[]
    {
        new(Hole.LeftThumb, "左拇指（背面）", "左拇指", "左手", "背面拇指孔：放开它得到高音4（F6）；吹高音3时还要按住", true, true),
        new(Hole.LeftIndex, "左食指", "左食指", "左手", "左手食指主音孔：放开它得到高音3（E6）", false, false),
        new(Hole.LeftMiddle, "左中指", "左中指", "左手", "左手中指主音孔：放开它得到高音2（D6）；中指还要兼管旁边的大副孔", false, false),
        new(Hole.LeftRing, "左无名指", "左无名", "左手", "左手无名指主音孔：放开它得到高音1（C6）", false, false),
        new(Hole.LeftPinky, "左小指", "左小指", "左手", "左手小指主音孔：放开它得到中音7（B5）", false, false),
        new(Hole.RightThumb, "右拇指（背面）", "右拇指", "右手", "背面拇指孔：放开它得到中音6（A5）", true, true),
        new(Hole.RightIndex, "右食指", "右食指", "右手", "右手食指主音孔：放开它得到中音5（G5）", false, false),
        new(Hole.RightMiddle, "右中指", "右中指", "右手", "右手中指主音孔：放开它得到中音4（F5）；中指还要兼管旁边的小副孔", false, false),
        new(Hole.RightRing, "右无名指", "右无名", "右手", "右手无名指主音孔：放开它得到中音3（E5）", false, false),
        new(Hole.RightPinky, "右小指", "右小指", "右手", "右手小指主音孔：放开它从中音1（C5）升到中音2（D5）", false, false),
        new(Hole.LeftSub, "左副孔（大，左手中指兼管）", "大副孔", "左手", "左手中指兼管的大副孔（左中指旁，较大）：12 个指孔全按是低音6（A4），先放开它得到低音7（B4）", true, false),
        new(Hole.RightSub, "右副孔（小，右手中指兼管）", "小副孔", "右手", "右手中指兼管的小副孔（右中指旁，较小）：再放开它得到中音1（C5）", true, false),
    };

    private static readonly int[] Degrees = { 6, 7, 1, 2, 3, 4, 5, 6, 7, 1, 2, 3, 4 };
    private static readonly int[] Octaves = { -1, -1, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1 };
    private static readonly int[] SemitonesFromC = { 0, 2, 4, 5, 7, 9, 11 };
    private static readonly string[] SolfegeNames = { "do", "re", "mi", "fa", "sol", "la", "si" };

    public static readonly IReadOnlyList<OcarinaNote> Notes = BuildNotes();

    private static readonly Dictionary<ulong, OcarinaNote> ByMask =
        Notes.ToDictionary(n => n.ClosedMask);

    private static readonly Dictionary<int, OcarinaNote> ByMidi =
        Notes.ToDictionary(n => n.Midi);

    private static IReadOnlyList<OcarinaNote> BuildNotes()
    {
        var list = new List<OcarinaNote>(NoteCount);
        for (var i = 0; i < NoteCount; i++)
        {
            var degree = Degrees[i];
            var octave = Octaves[i];
            var midi = 72 + SemitonesFromC[degree - 1] + 12 * octave;
            ulong mask = AllClosedMask;
            for (var opened = 0; opened < i; opened++)
                mask &= ~(1UL << (int)OpenOrder[opened]);
            list.Add(new OcarinaNote(
                i,
                midi,
                PitchNameOf(midi),
                degree,
                octave,
                SolfegeNames[degree - 1],
                mask));
        }
        return list;
    }

    public static OcarinaNote Get(int index) => Notes[index];

    public static bool TryGetByIndex(int index, out OcarinaNote note)
    {
        if (index >= 0 && index < Notes.Count) { note = Notes[index]; return true; }
        note = null!;
        return false;
    }

    public static bool TryGetByMidi(int midi, out OcarinaNote note) => ByMidi.TryGetValue(midi, out note!);

    public static bool TryGetByDegree(int degree, int octave, out OcarinaNote note)
    {
        var midi = 72 + SemitonesFromC[degree - 1] + 12 * octave;
        return ByMidi.TryGetValue(midi, out note!);
    }

    /// <summary>根据当前按住的孔位（ClosedMask）识别音符；不是标准指法时返回 false。</summary>
    public static bool TryDetect(ulong closedMask, out OcarinaNote note)
        => ByMask.TryGetValue(closedMask, out note!);

    public static HoleInfo HoleInfoOf(Hole hole) => Holes[(int)hole];

    public static bool IsClosed(ulong closedMask, Hole hole) => (closedMask & (1UL << (int)hole)) != 0;

    public static ulong Toggle(ulong closedMask, Hole hole) => closedMask ^ (1UL << (int)hole);

    public static int ClosedCount(ulong closedMask) => PopCount(closedMask);

    public static int PopCount(ulong value) => BitOperations.PopCount(value);

    public static double MidiToFrequency(int midi) => 440.0 * Math.Pow(2.0, (midi - 69) / 12.0);

    public static string PitchNameOf(int midi)
    {
        string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        var octave = midi / 12 - 1;
        return names[((midi % 12) + 12) % 12] + octave;
    }
}
