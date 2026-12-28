using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace TunePill;

/// <summary>A damped spring: gives the island its bounce.</summary>
sealed class Spring(double value, double stiffness, double damping)
{
    public double Value = value, Target = value, Velocity;
    public bool Settled => Math.Abs(Target - Value) < 0.0008 && Math.Abs(Velocity) < 0.004;

    public void Step(double dt)
    {
        if (Settled || !SystemParameters.ClientAreaAnimation) { Value = Target; Velocity = 0; return; }
        for (double left = dt; left > 0; left -= 0.004)
        {
            double h = Math.Min(left, 0.004);
            Velocity += (stiffness * (Target - Value) - damping * Velocity) * h;
            Value += Velocity * h;
        }
    }
}

/// <summary>Round transport button with hover and press feedback.</summary>
sealed class IconButton : Grid
{
    readonly Ellipse _back = new() { Fill = Brushes.White, Opacity = 0, IsHitTestVisible = false };
    readonly Path[] _icons;
    readonly ScaleTransform _scale = new(1, 1);
    int _shown;
    double _rest;

    public event Action? Click;

    public IconButton(string name, params string[] icons)
    {
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _scale;
        AutomationProperties.SetName(this, name);
        Children.Add(_back);
        _icons = Array.ConvertAll(icons, d => new Path
        {
            Data = Geometry.Parse(d), Fill = Brushes.White, Stretch = Stretch.Uniform, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1), Opacity = 0
        });
        foreach (var icon in _icons) Children.Add(icon);
        _icons[0].Opacity = 1;
        MouseEnter += (_, _) => Fade(_back, _rest + 0.16);
        MouseLeave += (_, _) => { Fade(_back, _rest); Press(1); };
        MouseLeftButtonDown += (_, e) => { e.Handled = true; Press(0.84); };
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Press(1); if (IsEnabled) Click?.Invoke(); };
        IsEnabledChanged += (_, _) => Fade(this, IsEnabled ? 1 : 0.35);
    }

    /// <summary>Resting strength of the round backdrop.</summary>
    public double Rest { set { if (Math.Abs(_rest - value) < 0.002) return; _rest = value; if (!IsMouseOver) { _back.BeginAnimation(OpacityProperty, null); _back.Opacity = value; } } }

    public void Place(double cx, double cy, double size, double icon)
    {
        Width = Height = size;
        Canvas.SetLeft(this, cx - size / 2);
        Canvas.SetTop(this, cy - size / 2);
        foreach (var i in _icons) i.Width = i.Height = icon;
    }

    public void Show(int index)
    {
        if (index == _shown) return;
        _shown = index;
        for (int i = 0; i < _icons.Length; i++)
        {
            Fade(_icons[i], i == index ? 1 : 0);
            var to = new DoubleAnimation(i == index ? 1 : 0.4, TimeSpan.FromMilliseconds(240)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
            _icons[i].RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, to);
            _icons[i].RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, to);
        }
    }

    void Press(double to)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(to < 1 ? 80 : 320)) { EasingFunction = to < 1 ? new QuadraticEase() : new BackEase { Amplitude = 0.9, EasingMode = EasingMode.EaseOut } };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    static void Fade(UIElement e, double to) => e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(160)));
}

/// <summary>Rounded bars that rest as dots.</summary>
sealed class BarsView : FrameworkElement
{
    public readonly double[] Levels = new double[AudioSpectrum.Bands];
    public Brush Fill = Brushes.White;

    protected override void OnRender(DrawingContext dc)
    {
        if (!(ActualWidth > 0)) return;
        double slot = ActualWidth / Levels.Length, bar = slot * 0.56;
        for (int i = 0; i < Levels.Length; i++)
        {
            double h = bar + (ActualHeight - bar) * Math.Clamp(Levels[i], 0, 1);
            dc.DrawRoundedRectangle(Fill, null, new Rect(i * slot + (slot - bar) / 2, (ActualHeight - h) / 2, bar, h), bar / 2, bar / 2);
        }
    }
}

/// <summary>Single text line that fades at the edge and glides when it is too long.</summary>
sealed class MarqueeText : Canvas
{
    readonly TextBlock _a, _b;
    double _time, _textWidth;

    public MarqueeText(double size, FontWeight weight, Brush color)
    {
        TextBlock Make() => new() { FontSize = size, FontWeight = weight, Foreground = color };
        Children.Add(_a = Make());
        Children.Add(_b = Make());
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    public string Text
    {
        set
        {
            if (_a.Text == value) return;
            _a.Text = _b.Text = value;
            _a.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _textWidth = _a.DesiredSize.Width;
            _time = 0;
            Advance(0);
        }
    }

    public void Advance(double dt)
    {
        bool scroll = _textWidth > Width;
        _b.Visibility = scroll ? Visibility.Visible : Visibility.Collapsed;
        double x = 0;
        if (scroll)
        {
            double gap = 40, loop = _textWidth + gap, run = loop / 32, pause = 2.5;
            _time = (_time + dt) % (run + pause);
            x = -Math.Max(0, _time - pause) * 32;
            SetLeft(_b, x + loop);
        }
        SetLeft(_a, x);
        OpacityMask = scroll ? _edge ??= MakeEdge(Width) : null;
    }

    Brush? _edge;

    static Brush MakeEdge(double width)
    {
        var b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(width, 0) };
        b.GradientStops.Add(new GradientStop(Colors.White, 0.88));
        b.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        b.Freeze();
        return b;
    }
}

/// <summary>Current lyric line with the next one waiting below; a new line rolls up into place.</summary>
sealed class LyricsView : Canvas
{
    public const double Room = 344;
    const double NextY = 25, NextScale = 0.86, NextOpacity = 0.42;
    readonly Row _old = new(), _now = new(), _next = new();
    public readonly Spring Roll = new(1, 190, 24);

    sealed class Row
    {
        public readonly TextBlock Block = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly ScaleTransform _scale = new(1, 1);
        double _fit = 1;
        public Row() => Block.RenderTransform = _scale;

        public string Text
        {
            get => Block.Text;
            set
            {
                Block.Text = value;
                Block.MaxWidth = double.PositiveInfinity;
                Block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                // Long lines shrink a little before they get cut off.
                _fit = Math.Clamp(Room / Math.Max(1, Block.DesiredSize.Width), 0.66, 1);
                Block.MaxWidth = Room / _fit;
            }
        }

        public void Place(double y, double scale, double opacity)
        {
            _scale.ScaleX = _scale.ScaleY = scale * _fit;
            SetTop(Block, y + (1 - _fit) * 10 * scale);
            Block.Opacity = Math.Clamp(opacity, 0, 1);
        }
    }

    public LyricsView()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        foreach (var r in new[] { _old, _now, _next }) Children.Add(r.Block);
    }

    public void Show(string now, string next, bool animate)
    {
        _old.Text = _now.Text;
        _now.Text = now;
        _next.Text = next;
        (Roll.Value, Roll.Velocity) = (animate ? 0 : 1, 0);
        Arrange();
    }

    public void Arrange()
    {
        double t = Roll.Value;
        _old.Place(-20 * t, 1 - 0.08 * t, 1 - 1.8 * t);
        _now.Place(NextY * (1 - t), NextScale + (1 - NextScale) * t, NextOpacity + (1 - NextOpacity) * t);
        _next.Place(NextY + 14 * (1 - t), NextScale, NextOpacity * t);
    }
}

/// <summary>Colours taken from the cover.</summary>
sealed record Palette(Color Accent, Color Second, BitmapSource? Ambient)
{
    public static readonly Palette Default = new(Colors.White, Color.FromRgb(0xB8, 0xC4, 0xD8), null);

    public static Palette From(BitmapSource? art)
    {
        if (art is null) return Default;
        const int n = 16;
        var small = new FormatConvertedBitmap(new TransformedBitmap(art, new ScaleTransform((double)n / art.PixelWidth, (double)n / art.PixelHeight)), PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        var ambient = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, Blur(px, w, h), w * 4);
        ambient.Freeze();

        var weight = new double[12];
        var hue = new double[12];
        var sat = new double[12];
        for (int i = 0; i < px.Length; i += 4)
        {
            var (ph, ps, pv) = ToHsv(px[i + 2], px[i + 1], px[i]);
            double score = ps * ps * pv;
            int k = (int)(ph / 30) % 12;
            weight[k] += score; hue[k] += ph * score; sat[k] += ps * score;
        }
        int best = Array.IndexOf(weight, Max(weight));
        if (weight[best] < 1.2) return Default with { Ambient = ambient }; // black-and-white cover
        double bh = hue[best] / weight[best], bs = Math.Clamp(sat[best] / weight[best], 0.35, 0.72);
        return new Palette(FromHsv(bh, bs, 1), FromHsv((bh + 34) % 360, bs * 0.7, 1), ambient);
    }

    /// <summary>Repeated box blur, so the cover becomes a soft glow without recognisable shapes.</summary>
    static byte[] Blur(byte[] source, int w, int h)
    {
        var from = (byte[])source.Clone();
        for (int pass = 0; pass < 4; pass++)
        {
            var to = new byte[from.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = 0;
                        for (int dy = -2; dy <= 2; dy++)
                            for (int dx = -2; dx <= 2; dx++)
                                sum += from[(Math.Clamp(y + dy, 0, h - 1) * w + Math.Clamp(x + dx, 0, w - 1)) * 4 + c];
                        to[(y * w + x) * 4 + c] = (byte)(sum / 25);
                    }
            from = to;
        }
        return from;
    }

    static double Max(double[] a) { double m = a[0]; foreach (var v in a) m = Math.Max(m, v); return m; }

    static (double H, double S, double V) ToHsv(byte r8, byte g8, byte b8)
    {
        double r = r8 / 255.0, g = g8 / 255.0, b = b8 / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        double h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max, max);
    }

    static Color FromHsv(double h, double s, double v)
    {
        byte F(double n) { double k = (n + h / 60) % 6; return (byte)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)))); }
        return Color.FromRgb(F(5), F(3), F(1));
    }
}
