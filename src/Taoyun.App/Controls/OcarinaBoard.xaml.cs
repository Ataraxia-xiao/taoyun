using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Taoyun.Domain;

namespace Taoyun.App.Controls;

/// <summary>
/// 12 孔 AC 陶笛指法图：按真实 12 孔陶笛（风雅 AC 实拍）轮廓绘制——正面宽头在右、吹嘴朝右上、笛尾收尖在左；
/// 背面略小、吹嘴朝左上，标有 2 个拇指孔以及出音孔、挂绳孔（后两者不参与按孔）。
/// 正面 10 个指孔 = 左右手各 4 个主音孔 + 左右手中指各兼管 1 个副孔（一大一小）；共 12 个指孔。
/// 浅色填充 = 按住（盖孔），深色 = 放开（开孔）；可设置为可点击以切换每个指孔的开合。
/// PulseClosed = true 时，需要按住的孔外圈有金色呼吸高亮；ActiveHoleIndex 指定的孔有更大的亮白圈（用于逐步演示）。
/// </summary>
public partial class OcarinaBoard : UserControl
{
    public static readonly DependencyProperty ClosedMaskProperty = DependencyProperty.Register(
        nameof(ClosedMask), typeof(ulong), typeof(OcarinaBoard), new PropertyMetadata(0UL, OnMaskChanged));

    public static readonly DependencyProperty IsInteractiveProperty = DependencyProperty.Register(
        nameof(IsInteractive), typeof(bool), typeof(OcarinaBoard), new PropertyMetadata(false, OnInteractiveChanged));

    public static readonly DependencyProperty ShowLabelsProperty = DependencyProperty.Register(
        nameof(ShowLabels), typeof(bool), typeof(OcarinaBoard), new PropertyMetadata(true, OnLabelsChanged));

    /// <summary>是否为“需要按住”的孔显示金色呼吸高亮圈。</summary>
    public static readonly DependencyProperty PulseClosedProperty = DependencyProperty.Register(
        nameof(PulseClosed), typeof(bool), typeof(OcarinaBoard), new PropertyMetadata(false, OnHighlightChanged));

    /// <summary>逐步演示时当前正在“盖住”的孔（-1 表示无）。</summary>
    public static readonly DependencyProperty ActiveHoleIndexProperty = DependencyProperty.Register(
        nameof(ActiveHoleIndex), typeof(int), typeof(OcarinaBoard), new PropertyMetadata(-1, OnHighlightChanged));

    /// <summary>用户点击某个指孔（仅在 IsInteractive=true 时触发）。</summary>
    public event EventHandler<Hole>? HoleClicked;

    private sealed record HoleSpec(Hole Hole, double X, double Y, double Diameter);
    private sealed record LabelSpec(string Text, double X, double Y, Hole? Hole, double TargetX = 0, double TargetY = 0, double TargetRadius = 0);

    // 画布坐标：正面轮廓取实拍图 (56..420, 42..253) 按 0.90 缩放后放在 (14,44) 起；
    // 背面轮廓取实拍图 (89..471, 286..515) 按 0.66 缩放后放在 (372,120) 起。
    // 孔位同样由实拍图换算：正面 4+4 主音孔沿笛身两条弧线排布，大副孔靠在左中指上侧、小副孔靠在右中指下侧；
    // 背面 2 个拇指孔分居左右，出音孔在中间偏上，挂绳孔在吹嘴根部附近。
    private static readonly Dictionary<Hole, HoleSpec> HoleSpecs = new()
    {
        [Hole.RightPinky] = new(Hole.RightPinky, 76, 200, 22),
        [Hole.RightRing] = new(Hole.RightRing, 126, 193, 22),
        [Hole.RightMiddle] = new(Hole.RightMiddle, 166, 180, 22),
        [Hole.RightIndex] = new(Hole.RightIndex, 196, 159, 22),
        [Hole.RightSub] = new(Hole.RightSub, 171, 203, 9),
        [Hole.LeftPinky] = new(Hole.LeftPinky, 216, 211, 22),
        [Hole.LeftRing] = new(Hole.LeftRing, 253, 197, 22),
        [Hole.LeftMiddle] = new(Hole.LeftMiddle, 279, 182, 22),
        [Hole.LeftSub] = new(Hole.LeftSub, 265, 162, 12),
        [Hole.LeftIndex] = new(Hole.LeftIndex, 324, 195, 22),
        [Hole.LeftThumb] = new(Hole.LeftThumb, 398, 233, 21),
        [Hole.RightThumb] = new(Hole.RightThumb, 510, 229, 21),
    };

    private static readonly LabelSpec[] Labels =
    {
        // 右手（笛尾侧 4 个主音孔 + 小副孔），标签排在笛身左上方空白处
        new("右小指", 36, 169, Hole.RightPinky),
        new("右无名指", 74, 126, Hole.RightRing),
        new("右中指", 130, 88, Hole.RightMiddle),
        new("右食指", 190, 48, Hole.RightIndex),
        new("小副孔", 118, 252, Hole.RightSub),
        // 左手（宽头侧 4 个主音孔 + 大副孔），标签排在笛身下方空白处
        new("左小指", 205, 254, Hole.LeftPinky),
        new("左无名指", 262, 254, Hole.LeftRing),
        new("左中指", 322, 254, Hole.LeftMiddle),
        new("左食指", 346, 268, Hole.LeftIndex),
        new("大副孔", 318, 122, Hole.LeftSub),
        // 背面：两个拇指孔 + 出音孔 / 挂绳孔（不按）
        new("左拇指", 388, 290, Hole.LeftThumb),
        new("右拇指", 518, 286, Hole.RightThumb),
        new("出音孔", 548, 190, null, 452, 201, 12),
        new("挂绳孔", 376, 170, null, 420, 186, 5),
    };

    private readonly Dictionary<Hole, Ellipse> _holes = new();
    private readonly Dictionary<Hole, Ellipse> _hits = new();
    private readonly Dictionary<Hole, Ellipse> _rings = new();
    private Ellipse? _activeRing;

    public OcarinaBoard()
    {
        InitializeComponent();
        BuildHoles();
        BuildLabels();
        Loaded += (_, _) =>
        {
            UpdateVisuals();
            UpdateInteractive();
        };
    }

    public ulong ClosedMask
    {
        get => (ulong)GetValue(ClosedMaskProperty);
        set => SetValue(ClosedMaskProperty, value);
    }

    public bool IsInteractive
    {
        get => (bool)GetValue(IsInteractiveProperty);
        set => SetValue(IsInteractiveProperty, value);
    }

    public bool ShowLabels
    {
        get => (bool)GetValue(ShowLabelsProperty);
        set => SetValue(ShowLabelsProperty, value);
    }

    public bool PulseClosed
    {
        get => (bool)GetValue(PulseClosedProperty);
        set => SetValue(PulseClosedProperty, value);
    }

    public int ActiveHoleIndex
    {
        get => (int)GetValue(ActiveHoleIndexProperty);
        set => SetValue(ActiveHoleIndexProperty, value);
    }

    private void BuildHoles()
    {
        var ringIndex = 0;
        foreach (var info in FingeringChart.Holes)
        {
            var spec = HoleSpecs[info.Hole];

            var ellipse = new Ellipse
            {
                Width = spec.Diameter,
                Height = spec.Diameter,
                StrokeThickness = 2,
                IsHitTestVisible = false,
            };
            ellipse.SetResourceReference(Shape.StrokeProperty, "HoleStrokeBrush");
            Canvas.SetLeft(ellipse, spec.X - spec.Diameter / 2);
            Canvas.SetTop(ellipse, spec.Y - spec.Diameter / 2);
            HoleLayer.Children.Add(ellipse);
            _holes[info.Hole] = ellipse;

            // 呼吸高亮圈（需要按住的孔）
            var ringSize = spec.Diameter + 10;
            var ring = new Ellipse
            {
                Width = ringSize,
                Height = ringSize,
                StrokeThickness = 2.8,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(0xFF, 0xC8, 0x4D),
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.85,
                },
            };
            ring.SetResourceReference(Shape.StrokeProperty, "HoleHighlightBrush");
            var scale = new ScaleTransform(1, 1);
            ring.RenderTransform = scale;
            Canvas.SetLeft(ring, spec.X - ringSize / 2);
            Canvas.SetTop(ring, spec.Y - ringSize / 2);
            var phase = TimeSpan.FromMilliseconds(ringIndex * 70);
            var duration = TimeSpan.FromMilliseconds(720);
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1.0, duration)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = phase,
            });
            var scaleAnimX = new DoubleAnimation(0.90, 1.14, duration)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = phase,
            };
            var scaleAnimY = new DoubleAnimation(0.90, 1.14, duration)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = phase,
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnimX);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnimY);
            HighlightLayer.Children.Add(ring);
            _rings[info.Hole] = ring;
            ringIndex++;

            // 透明点击区比孔本身略大（小副孔也容易点中）
            var hitSize = Math.Max(spec.Diameter + 10, 26);
            var hit = new Ellipse
            {
                Width = hitSize,
                Height = hitSize,
                Fill = Brushes.Transparent,
                Tag = info.Hole,
            };
            Canvas.SetLeft(hit, spec.X - hitSize / 2);
            Canvas.SetTop(hit, spec.Y - hitSize / 2);
            hit.MouseLeftButtonDown += OnHoleMouseDown;
            hit.MouseEnter += (_, _) => ellipse.StrokeThickness = IsInteractive ? 3.2 : 2;
            hit.MouseLeave += (_, _) => ellipse.StrokeThickness = 2;
            HoleLayer.Children.Add(hit);
            _hits[info.Hole] = hit;
        }

        // 逐步演示时的当前孔：更大的亮白呼吸圈
        _activeRing = new Ellipse
        {
            StrokeThickness = 3.4,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Effect = new DropShadowEffect
            {
                Color = Color.FromRgb(0xFF, 0xE9, 0xA8),
                BlurRadius = 14,
                ShadowDepth = 0,
                Opacity = 0.95,
            },
        };
        _activeRing.SetResourceReference(Shape.StrokeProperty, "HoleActiveBrush");
        var activeScale = new ScaleTransform(1, 1);
        _activeRing.RenderTransform = activeScale;
        var activeDuration = TimeSpan.FromMilliseconds(460);
        _activeRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1.0, activeDuration)
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        });
        activeScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.88, 1.22, activeDuration)
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        });
        activeScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.88, 1.22, activeDuration)
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        });
        HighlightLayer.Children.Add(_activeRing);
    }

    private void BuildLabels()
    {
        // 先画引线，再画文字，避免线压字
        foreach (var label in Labels)
        {
            double tx, ty, tr;
            if (label.Hole is Hole hole)
            {
                var spec = HoleSpecs[hole];
                tx = spec.X;
                ty = spec.Y;
                tr = spec.Diameter / 2;
            }
            else
            {
                tx = label.TargetX;
                ty = label.TargetY;
                tr = label.TargetRadius;
            }

            var dx = tx - label.X;
            var dy = ty - label.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1) continue;
            var ux = dx / len;
            var uy = dy / len;

            var halfW = label.Text.Length * 5.7 + 2;
            var halfH = 8.5;
            var tEdge = Math.Min(AbsSafe(ux) > 1e-6 ? halfW / Math.Abs(ux) : double.MaxValue,
                                 AbsSafe(uy) > 1e-6 ? halfH / Math.Abs(uy) : double.MaxValue);
            var sx = label.X + ux * tEdge;
            var sy = label.Y + uy * tEdge;
            var ex = tx - ux * (tr + 2.5);
            var ey = ty - uy * (tr + 2.5);
            if ((ex - sx) * ux + (ey - sy) * uy <= 0) continue;

            var line = new Line
            {
                X1 = sx,
                Y1 = sy,
                X2 = ex,
                Y2 = ey,
                StrokeThickness = 1,
                Opacity = 0.8,
                IsHitTestVisible = false,
            };
            line.SetResourceReference(Shape.StrokeProperty, "MutedBrush");
            LabelLayer.Children.Add(line);
        }

        foreach (var label in Labels)
        {
            var width = label.Text.Length * 11.5 + 4;
            var text = new TextBlock
            {
                Text = label.Text,
                FontSize = 11,
                Width = width,
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false,
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Canvas.SetLeft(text, label.X - width / 2);
            Canvas.SetTop(text, label.Y - 8);
            LabelLayer.Children.Add(text);
        }
    }

    private static double AbsSafe(double value) => Math.Abs(value);

    private void OnHoleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsInteractive) return;
        if (sender is Ellipse { Tag: Hole hole })
        {
            e.Handled = true;
            HoleClicked?.Invoke(this, hole);
        }
    }

    private void UpdateVisuals()
    {
        var mask = ClosedMask;
        var pulse = PulseClosed;
        foreach (var (hole, ellipse) in _holes)
        {
            var closed = FingeringChart.IsClosed(mask, hole);
            ellipse.SetResourceReference(Shape.FillProperty, closed ? "HoleClosedBrush" : "HoleOpenBrush");
            if (_rings.TryGetValue(hole, out var ring))
                ring.Visibility = pulse && closed ? Visibility.Visible : Visibility.Collapsed;
            if (_hits.TryGetValue(hole, out var hit))
            {
                var info = FingeringChart.HoleInfoOf(hole);
                hit.ToolTip = $"{info.Name}\n{info.Tip}\n当前：{(closed ? "按住（盖孔）" : "放开（开孔）")}";
            }
        }

        UpdateActiveRing();
        LabelLayer.Visibility = ShowLabels ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateActiveRing()
    {
        if (_activeRing is null) return;
        if (ActiveHoleIndex is < 0 or > 11 || !Enum.IsDefined(typeof(Hole), ActiveHoleIndex))
        {
            _activeRing.Visibility = Visibility.Collapsed;
            return;
        }

        var hole = (Hole)ActiveHoleIndex;
        var spec = HoleSpecs[hole];
        var size = spec.Diameter + 20;
        _activeRing.Width = size;
        _activeRing.Height = size;
        Canvas.SetLeft(_activeRing, spec.X - size / 2);
        Canvas.SetTop(_activeRing, spec.Y - size / 2);
        _activeRing.Visibility = Visibility.Visible;
    }

    private void UpdateInteractive()
    {
        Cursor = IsInteractive ? Cursors.Hand : Cursors.Arrow;
        foreach (var hit in _hits.Values)
            hit.Cursor = IsInteractive ? Cursors.Hand : Cursors.Arrow;
    }

    private static void OnMaskChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is OcarinaBoard board && board._holes.Count > 0) board.UpdateVisuals();
    }

    private static void OnInteractiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is OcarinaBoard board) board.UpdateInteractive();
    }

    private static void OnLabelsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is OcarinaBoard board && board._holes.Count > 0) board.UpdateVisuals();
    }

    private static void OnHighlightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is OcarinaBoard board && board._holes.Count > 0) board.UpdateVisuals();
    }
}
