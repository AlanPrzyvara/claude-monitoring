using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Foundation;
using Windows.UI;

namespace ClaudeMonitoring.App.Controls;

/// <summary>
/// Progress ring: soft track, rounded two-tone arc from 12 o'clock in the threshold colour, faint halo,
/// large percentage in the centre. Value changes animate (ease-out).
/// </summary>
public sealed partial class UsageRing : UserControl
{
    public const double DefaultSize = 62;
    private const double Stroke = 6;
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(650);

    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent), typeof(int), typeof(UsageRing), new PropertyMetadata(0, OnPercentChanged));

    public static readonly DependencyProperty DimmedProperty = DependencyProperty.Register(
        nameof(Dimmed), typeof(bool), typeof(UsageRing), new PropertyMetadata(false, OnDimmedChanged));

    private readonly Path _arc;
    private readonly Path _halo;
    private readonly Ellipse _full;
    private readonly Ellipse _fullHalo;
    private readonly TextBlock _number;
    private readonly TextBlock _unit;
    private readonly Grid _root;
    private readonly double _size;
    // created once and updated in place: Draw runs every frame of the animation
    private readonly ArcSegment _arcSegment;
    private readonly ArcSegment _haloSegment;
    private Color? _color;

    private double _shown;      // percent currently drawn (animated)
    private double _from;
    private double _to;
    private DateTime _animStart;
    private bool _animating;

    public UsageRing() : this(DefaultSize) { }

    public UsageRing(double size)
    {
        _size = size;
        Width = size;
        Height = size;
        IsTabStop = false;
        _root = new Grid { Width = size, Height = size };
        var d = size - Stroke;
        _root.Children.Add(new Ellipse
        {
            Width = d,
            Height = d,
            Stroke = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            StrokeThickness = Stroke,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        _fullHalo = new Ellipse
        {
            Width = d,
            Height = d,
            StrokeThickness = Stroke + 5,
            Opacity = 0.16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _full = new Ellipse
        {
            Width = d,
            Height = d,
            StrokeThickness = Stroke,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _halo = new Path
        {
            StrokeThickness = Stroke + 5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Opacity = 0.16,
            Data = ArcGeometry(size, out _haloSegment),
        };
        _arc = new Path
        {
            StrokeThickness = Stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = ArcGeometry(size, out _arcSegment),
        };

        var label = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 1),
        };
        _number = new TextBlock
        {
            FontFamily = Theme.DisplayFont,
            FontSize = Math.Round(size * 0.3),
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            TextLineBounds = TextLineBounds.Tight,
        };
        _unit = new TextBlock
        {
            Text = "%",
            FontFamily = Theme.TextFont,
            FontSize = Math.Round(size * 0.16),
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.TextTertiary,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(1, 0, 0, 0),
            TextLineBounds = TextLineBounds.Tight,
        };
        label.Children.Add(_number);
        label.Children.Add(_unit);

        _root.Children.Add(_fullHalo);
        _root.Children.Add(_halo);
        _root.Children.Add(_full);
        _root.Children.Add(_arc);
        _root.Children.Add(label);
        Content = _root;
        Unloaded += (_, _) => StopAnimation();
        Draw(0);
    }

    public int Percent
    {
        get => (int)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public bool Dimmed
    {
        get => (bool)GetValue(DimmedProperty);
        set => SetValue(DimmedProperty, value);
    }

    private static void OnPercentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((UsageRing)d).AnimateTo(Math.Max(0, (int)e.NewValue));

    private static void OnDimmedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ring = (UsageRing)d;
        ring._root.Opacity = ring.Dimmed ? 0.42 : 1.0;
    }

    private void AnimateTo(int target)
    {
        _from = _shown;
        _to = target;
        _animStart = DateTime.UtcNow;
        if (Math.Abs(_to - _from) < 0.5)
        {
            Draw(_to);
            return;
        }
        if (_animating) return;
        _animating = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnRendering;
        Draw(_to);
    }

    private void OnRendering(object? sender, object e)
    {
        var t = (DateTime.UtcNow - _animStart) / AnimationDuration;
        if (t >= 1)
        {
            StopAnimation();
            return;
        }
        var eased = 1 - Math.Pow(1 - t, 3);
        Draw(_from + (_to - _from) * eased);
    }

    /// <summary>Arc from 12 o'clock; Draw moves its end point.</summary>
    private static PathGeometry ArcGeometry(double size, out ArcSegment segment)
    {
        var radius = (size - Stroke) / 2;
        segment = new ArcSegment { Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise };
        var figure = new PathFigure { StartPoint = new Point(size / 2, size / 2 - radius), IsClosed = false, IsFilled = false };
        figure.Segments.Add(segment);
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private void Draw(double value)
    {
        _shown = value;
        var target = (int)Math.Round(_to);
        var color = Theme.LevelColor(target);
        if (_color != color)
        {
            _color = color;
            var stroke = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Theme.Mix(color, Color.FromArgb(255, 255, 255, 255), 0.35), Offset = 0 },
                    new GradientStop { Color = color, Offset = 0.6 },
                    new GradientStop { Color = Theme.Mix(color, Color.FromArgb(255, 0, 0, 0), 0.12), Offset = 1 },
                },
            };
            var haloBrush = new SolidColorBrush(color);
            _arc.Stroke = stroke;
            _full.Stroke = stroke;
            _halo.Stroke = haloBrush;
            _fullHalo.Stroke = haloBrush;
        }
        _number.Text = ((int)Math.Round(value)).ToString();

        var fraction = Math.Clamp(value, 0, 100) / 100.0;
        var full = fraction >= 0.999;
        _full.Visibility = _fullHalo.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        var showArc = !full && fraction > 0.004;
        _arc.Visibility = _halo.Visibility = showArc ? Visibility.Visible : Visibility.Collapsed;
        if (!showArc) return;

        var radius = (_size - Stroke) / 2;
        var center = _size / 2;
        var angle = fraction * 2 * Math.PI;
        var end = new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle));
        _arcSegment.Point = _haloSegment.Point = end;
        _arcSegment.IsLargeArc = _haloSegment.IsLargeArc = fraction > 0.5;
    }
}
