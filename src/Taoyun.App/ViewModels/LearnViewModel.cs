using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taoyun.App.Infrastructure;
using Taoyun.Domain;

namespace Taoyun.App.ViewModels;

/// <summary>可展开的知识卡片。</summary>
public sealed partial class LearnLessonVm : ObservableObject
{
    public string Title { get; init; } = "";
    public string Tag { get; init; } = "";
    public string Body { get; init; } = "";
    public string Example { get; init; } = "";

    [ObservableProperty] private bool isExpanded;
}

/// <summary>音域对照表的一行。</summary>
public sealed class NoteRowVm
{
    public string Jianpu { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Solfege { get; init; } = "";
    public string PitchName { get; init; } = "";
    public string FrequencyText { get; init; } = "";
    public string ClosedText { get; init; } = "";
}

/// <summary>认音小测的选项。</summary>
public sealed partial class QuizOptionVm : ObservableObject
{
    public int NoteIndex { get; init; }
    public string Text { get; init; } = "";
    [ObservableProperty] private bool isRight;
    [ObservableProperty] private bool isWrong;
}

/// <summary>乐理与指法知识学习页。</summary>
public sealed partial class LearnViewModel : ObservableObject, IPageViewModel
{
    private readonly AppNavigation _nav;
    private readonly Random _random = new();

    [ObservableProperty] private int selectedTab;
    [ObservableProperty] private string quizQuestionJianpu = "1";
    [ObservableProperty] private bool quizHasHighDot;
    [ObservableProperty] private bool quizHasLowDot;
    [ObservableProperty] private string quizQuestionSub = "";
    [ObservableProperty] private string quizFeedback = "";
    [ObservableProperty] private string quizScoreText = "答对 0 / 0";
    [ObservableProperty] private bool quizAnswered;
    [ObservableProperty] private int quizScore;
    [ObservableProperty] private int quizTotal;

    public ObservableCollection<LearnLessonVm> BasicsLessons { get; } = new();
    public ObservableCollection<LearnLessonVm> TheoryLessons { get; } = new();
    public ObservableCollection<LearnLessonVm> PracticeLessons { get; } = new();
    public ObservableCollection<NoteRowVm> NoteRows { get; } = new();
    public ObservableCollection<QuizOptionVm> QuizOptions { get; } = new();

    private OcarinaNote? _quizTarget;

    public LearnViewModel(AppNavigation nav)
    {
        _nav = nav;
        BuildLessons();
        BuildNoteRows();
        NewQuestion();
    }

    public Task InitializeAsync(object? arg) => Task.CompletedTask;

    public Task OnNavigatedFromAsync() => Task.CompletedTask;

    [RelayCommand]
    private void SelectTab(object? parameter)
    {
        if (parameter is null) return;
        if (int.TryParse(parameter.ToString(), out var tab))
            SelectedTab = Math.Clamp(tab, 0, 3);
    }

    [RelayCommand]
    private void GoFingering() => _nav.Navigate("fingering");

    [RelayCommand]
    private void GoSongs() => _nav.Navigate("songs");

    [RelayCommand]
    private void ToggleLesson(object? parameter)
    {
        if (parameter is LearnLessonVm lesson)
            lesson.IsExpanded = !lesson.IsExpanded;
    }

    private void BuildLessons()
    {
        var basics = new[]
        {
            new LearnLessonVm
            {
                Title = "认识 12 孔陶笛",
                Tag = "入门",
                IsExpanded = true,
                Body = "12 孔中音 C 调陶笛（AC 陶笛）是一件固定音高的吹奏乐器：正面 10 个指孔 + 背面 2 个拇指孔，共 12 个按孔。它的自然音域是 A4 ~ F6，一共 13 个自然音（从简谱低音 6 到高音 4），不按半孔时只能吹 C 大调的自然音阶。\n\n正面通常分为上下两排：上排 6 个孔、下排 4 个孔（左右手各负责一部分）；背面两个孔由左右大拇指按住。吹口与发音孔之间的气流在腔内形成驻波，按孔的开闭改变有效管长，于是产生不同音高。",
                Example = "音域：低音 6（A4）→ 中音 1 2 3 4 5 6 7 → 高音 1' 2' 3' 4'（F6）",
            },
            new LearnLessonVm
            {
                Title = "持笛姿势与口型",
                Tag = "入门",
                Body = "1）双手自然托住陶笛，左右手分工按孔，手腕放松不要塌；指腹覆盖指孔，不要用指尖戳，也不要用指甲盖孔。\n2）吹口轻含在双唇之间（约 45°），嘴角自然闭合，不要鼓腮，不要用牙齿咬吹口。\n3）肩膀放松、挺胸，吸气用腹式呼吸：感觉肚子向外鼓，呼气时像轻轻吹灭一根远处的蜡烛。\n4）按孔要严实：漏气会让音吹不响或听起来发虚；尤其低音 6/7 需要所有孔都盖严。",
                Example = "口诀：手腕放松、指腹盖严、双唇轻含、肩膀下沉。",
            },
            new LearnLessonVm
            {
                Title = "指法顺序记忆口诀",
                Tag = "指法",
                Body = "12 孔陶笛的指法是有规律的：从低音 6 开始「全部按住」，然后按顺序把手指逐个放开（抬指），音就一路升高。\n\n• 低音 6：12 个孔全按（包括背面两个拇指孔）\n• 低音 7：右手小指/副孔附近先放开\n• 中音 1 ~ 7：逐渐松开上排手指\n• 高音 1' ~ 4'：主要放开左手手指，同时保持气息集中\n\n不要死记 13 张图：先记住「全按是低音 6」，再观察每一级放开了哪些孔。遇到不确定的音，随时去「指法」页点孔验证或看高亮。",
                Example = "低音 6 → 低音 7 → 1 → 2 → 3 → 4 → 5 → 6 → 7 → 1' → 2' → 3' → 4'",
            },
        };

        var theory = new[]
        {
            new LearnLessonVm
            {
                Title = "简谱数字怎么读",
                Tag = "乐理",
                IsExpanded = true,
                Body = "简谱用 1 2 3 4 5 6 7 表示七个音级，读作 do re mi fa sol la si（首调唱名）。没有上下点的数字是中音区；数字下面加点是低音区，上面加点是高音区。\n\n0 是休止符，表示这段时间不吹；小节线 | 用来分隔小节。看简谱先认数字，再看高低音点，最后看节奏线和延长线。",
                Example = "1 2 3 4 5 6 7 = do re mi fa sol la si\n低音 6, 7, · 中音 1~7 · 高音 1' 2' 3' 4'\n0 = 休止（停一下）",
            },
            new LearnLessonVm
            {
                Title = "时值、拍号与速度",
                Tag = "乐理",
                Body = "常见的一拍以四分音符为单位：普通数字是一拍；数字下有一条减时线（八分音符）是半拍；数字后面加一条延长线「-」表示再延长一拍。数字右侧的点是附点，延长前面音符时值的一半。\n\n4/4 拍表示以四分音符为一拍、每小节四拍：常见节奏感是「强、弱、次强、弱」。BPM（拍/分钟）表示速度：60 BPM = 每秒一拍，120 BPM = 每秒两拍。\n\n本软件里的曲目都按自己的默认 BPM 播放和打节拍；练习时可以微调 BPM，但建议先按默认速度吹稳。",
                Example = "1 2 3 4 = 四个一拍\n1:0.5 2:0.5 3 4 = 两个半拍 + 两个一拍\n5 - = sol 吹两拍",
            },
            new LearnLessonVm
            {
                Title = "音名、唱名与十二平均律",
                Tag = "乐理",
                Body = "国际通用的音名是 C D E F G A B（固定唱名 do re mi fa sol la si）；在 C 大调里它们恰好对应简谱的 1 2 3 4 5 6 7（首调唱名）。本软件的 12 孔陶笛就是 C 调：中音 1 = C5，中音 6 = A5。\n\n十二平均律把一个八度平均分成 12 个半音。C 大调音阶的音程关系是：全、全、半、全、全、全、半（3→4、7→1 之间是半音，其余相邻音之间是全音）。标准音 A4 = 440 Hz，本软件里的频率表就是按这个标准计算的。\n\n陶笛不能吹出升降音时，可以用首调思维把曲子移到 C 调来吹——这也是很多陶笛简谱直接用 1=C 记谱的原因。",
                Example = "A4 = 440 Hz\n中音 1 (C5) ≈ 523 Hz · 中音 5 (G5) ≈ 784 Hz\n高音 1' (C6) ≈ 1047 Hz",
            },
            new LearnLessonVm
            {
                Title = "本软件的自定义简谱语法",
                Tag = "进阶",
                Body = "曲目使用一套简单的文字简谱：\n• 1~7：中音区音级；0：休止\n• 后缀 , 降八度：6, = 低音 6；后缀 ' 升八度：1' = 高音 1\n• 后缀 :数值 指定拍数：5:0.5 表示半拍；不写默认 1 拍\n• - 把前一个音延长 1 拍\n• | 小节线（只影响排版）\n\n例：6, 7, 1 2 3 5 6 表示从低音 6 上行到中音 6。所有音符会被限制在 12 孔陶笛音域（低音 6 ~ 高音 4）内。",
                Example = "小星星片段：1 1 5 5 | 6 6 5:2 | 4 4 3 3 | 2 2 1:2",
            },
            new LearnLessonVm
            {
                Title = "调号、移调与陶笛音域",
                Tag = "进阶",
                Body = "网上找简谱时经常看到 1=F、1=G 等「调号」。它表示简谱的 1 对应哪个实际音名。12 孔陶笛是 C 调固定音高乐器，吹自然音时最适合 C 大调 / A 小调旋律。\n\n遇到 1=F 的曲谱（比如《未白镇》的原始简谱），可以把简谱当成首调来吹：直接按 1 2 3 4 5 6 7 的音级关系演奏，整体音高会移到 C 调上，旋律听起来依然正确，只是调比原曲高一些。需要完全按原调演奏时，就要换相应调性的陶笛。\n\n选曲时注意：最低音不能低于低音 6，最高音不能高于高音 4。超出音域的音要移高/移低八度改写。",
                Example = "1=F 的曲子 → 用 C 调陶笛按首调吹 → 实际音高整体上移纯五度\n选曲检查：范围内有低音 6 ~ 高音 4 吗？",
            },
        };

        var practice = new[]
        {
            new LearnLessonVm
            {
                Title = "长音与气息练习",
                Tag = "气息",
                IsExpanded = true,
                Body = "长音是所有吹奏的基础。每天花 2~3 分钟：吸一口气，吹一个中音 1 或 5，保持音量平稳、音高不抖，尽量持续 8 秒以上。吹的时候肚子保持支撑感，不要一开始猛吹、后面没气。\n\n练习步骤：先吹中音 5 长音 → 换中音 1 → 再练低音 6 完整全按。注意音头不要爆、音尾不要突然掉音高。\n\n刚开始可以在「演奏」页打开麦克风，观察实时音高：如果音高一直往下掉，说明气息变弱了；如果偏高，说明吹太猛，要学会稳住。",
                Example = "每日：中音 5 长音 8 秒 × 4 次 → 中音 1 长音 × 4 次 → 低音 6 长音 × 3 次",
            },
            new LearnLessonVm
            {
                Title = "吐音与连音",
                Tag = "技巧",
                Body = "吐音是用舌头轻轻发出「tu」或「du」的起音，让每个音有清楚的边界；连音是气息不断、只换指孔，让旋律连贯。\n\n同音重复（如 1 1）必须靠舌头重新吐一下，麦克风才会把两个音分辨成两次；不同音之间换孔时手指要同步落下/抬起，避免中间漏出杂音。\n\n练习方法：先慢速吐音吹 1 1 1 1，每个音短促干净；再练连音 1 2 3 4 5 6 7 1'，一口气吹完，感受气流的连续性。",
                Example = "吐音：tu tu tu tu（像轻声说「突突突突」）\n连音：一口气 1→2→3→4→5 手指更换",
            },
            new LearnLessonVm
            {
                Title = "高音与低音吹不好怎么办",
                Tag = "技巧",
                Body = "高音（1'~4'）需要更快的流速和更集中的气流：嘴角稍微收紧，像吹口哨一样把气「聚」起来；不要用更大的蛮力猛吹，那样反而会破音或尖锐。指孔一定要盖严，尤其高音时左手小指、无名指等要放开到位。\n\n低音（低音 6、7）需要把所有孔（包括背面拇指孔）盖严，气流要缓、要稳，不要用力吹。如果低音只发出气声，先检查手指是否漏气、右手小副孔是否按好。\n\n音不准时看实时音高提示：偏低就把气稍加快、嘴形收一点；偏高就放松气流。",
                Example = "高音：气息集中 + 速度稍快 + 不猛吹\n低音：所有孔盖严 + 气息放缓",
            },
            new LearnLessonVm
            {
                Title = "怎样用本软件高效练习一首曲子",
                Tag = "方法",
                Body = "推荐 5 步法：\n1）在「曲目」页点「示范演奏」听一遍，心里跟着哼旋律；\n2）看指法图，慢慢按顺序吹每个音（可以先只用「指法」页确认不熟那几个音）；\n3）进「🎭 演奏模式」用「严格判定」跟吹，吹对自动跳到下一个音，像音游一样通关；\n4）如果某个高音/低音总是识别不准，切到「💨 宽松：吹一声就过」先把整首旋律顺下来，同时看屏幕指法，别让卡顿打断乐感；\n5）熟悉后按曲目默认 BPM 跟着节拍器练习，最后关闭节拍器完整吹一遍。\n\n每天练 10~15 分钟，比一次练一小时更有效。",
                Example = "听示范 → 指法确认 → 严格/宽松演奏模式通关 → 开节拍器按默认 BPM 吹 → 完整录音回听",
            },
            new LearnLessonVm
            {
                Title = "麦克风与识别常见问题",
                Tag = "排查",
                Body = "• 输入音量一直是 0%：检查笔记本键盘上的麦克风静音键（指示灯亮=静音）、系统「设置→系统→声音→输入」的音量和静音、隐私权限是否允许桌面应用访问麦克风；也可在「演奏」页换一个麦克风设备。\n• 能听到声音但识别不到音：靠近麦克风一点、气息吹稳吹饱满；环境噪音大时用小音量吹容易识别失败。\n• 高音识别成别的音：高音区对气息很敏感，先按指法吹稳，看实时音准提示调整；实在不熟可用宽松模式。\n• 同音重复不触发：同音之间要有明显吐音/断气，让音量回落一下，软件才能分辨出是两个音。",
                Example = "先看「输入音量」是否会随吹气跳动；不会跳 → 先解决麦克风硬件/权限",
            },
            new LearnLessonVm
            {
                Title = "陶笛保养小常识",
                Tag = "保养",
                Body = "陶笛是陶土制品，怕摔、怕冷热骤变。吹完后把笛内水汽轻轻甩出，放在通风处自然晾干，不要用热水洗或暴晒。\n\n吹口里的水汽会影响音准和高音，演奏前可以先把水汽甩掉。长期不用时放在软包里，避免挤压。\n\n如果某个音突然变闷，先检查指孔是否有水或污渍、发音孔是否被堵住；不要用尖锐物品掏发音孔。",
                Example = "吹后甩干水汽 → 通风晾干 → 放软包；忌摔、忌热水、忌暴晒",
            },
        };

        foreach (var l in basics) BasicsLessons.Add(l);
        foreach (var l in theory) TheoryLessons.Add(l);
        foreach (var l in practice) PracticeLessons.Add(l);
    }

    private void BuildNoteRows()
    {
        foreach (var note in FingeringChart.Notes)
        {
            NoteRows.Add(new NoteRowVm
            {
                Jianpu = note.Degree.ToString(),
                DisplayName = note.DisplayName,
                Solfege = note.Solfege,
                PitchName = note.PitchName,
                FrequencyText = $"{note.Frequency:0} Hz",
                ClosedText = $"{note.ClosedCount} 孔",
            });
        }
    }

    // ---------------- 认音小测 ----------------

    [RelayCommand]
    private void NextQuiz() => NewQuestion();

    [RelayCommand]
    private void AnswerQuiz(object? parameter)
    {
        if (QuizAnswered || parameter is not QuizOptionVm option || _quizTarget is null) return;

        QuizAnswered = true;
        QuizTotal++;
        if (option.NoteIndex == _quizTarget.Index)
        {
            QuizScore++;
            option.IsRight = true;
            QuizFeedback = $"✓ 答对了！{QuizQuestionJianpu} 就是「{_quizTarget.DisplayName}」（{_quizTarget.PitchName} · {_quizTarget.Solfege}），对应 {_quizTarget.Frequency:0} Hz。";
        }
        else
        {
            option.IsWrong = true;
            foreach (var o in QuizOptions)
            {
                if (o.NoteIndex == _quizTarget.Index) o.IsRight = true;
            }
            QuizFeedback = $"✗ 再想想：{QuizQuestionJianpu} 是「{_quizTarget.DisplayName}」（{_quizTarget.PitchName} · {_quizTarget.Solfege}），对应 {_quizTarget.Frequency:0} Hz。";
        }
        QuizScoreText = $"答对 {QuizScore} / {QuizTotal}";
    }

    private void NewQuestion()
    {
        var notes = FingeringChart.Notes;
        _quizTarget = notes[_random.Next(notes.Count)];
        QuizQuestionJianpu = _quizTarget.Degree.ToString();
        QuizHasHighDot = _quizTarget.OctaveOffset > 0;
        QuizHasLowDot = _quizTarget.OctaveOffset < 0;
        QuizQuestionSub = "这个简谱记号对应下面哪个音？（带上/下圆点表示高/低音）";
        QuizFeedback = "";
        QuizAnswered = false;

        var pool = notes.Where(n => n.Index != _quizTarget.Index).OrderBy(_ => _random.Next()).Take(3).ToList();
        pool.Add(_quizTarget);
        QuizOptions.Clear();
        foreach (var n in pool.OrderBy(_ => _random.Next()))
        {
            QuizOptions.Add(new QuizOptionVm
            {
                NoteIndex = n.Index,
                Text = $"{n.DisplayName}  {n.PitchName}（{n.Solfege}）",
            });
        }
    }
}
