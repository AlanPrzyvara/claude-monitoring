using ClaudeMonitoring.Core.Usage;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Foundation;
using Windows.UI;

namespace ClaudeMonitoring.App.Controls;

/// <summary>54 px progress ring: white 22% track, rounded arc from 12 o'clock, "NN%" in the centre.</summary>
public sealed partial class UsageRing : UserControl
{
    public const double RingSize = 54;
    public const double Stroke = 6;

    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent), typeof(int), typeof(UsageRing), new PropertyMetadata(0, OnChanged));

    public static readonly DependencyProperty DimmedProperty = DependencyProperty.Register(
        nameof(Dimmed), typeof(bool), typeof(UsageRing), new PropertyMetadata(false, OnChanged));

    private readonly Path _arc;
    private readonly Ellipse _full;
    private readonly TextBlock _label;
    private readonly Grid _root;

    public UsageRing()
    {
        Width = RingSize;
        Height = RingSize;
        _root = new Grid { Width = RingSize, Height = RingSize };
        var track = new Ellipse
        {
            Width = RingSize - Stroke,
            Height = RingSize - Stroke,
            Stroke = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)),
            StrokeThickness = Stroke,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _full = new Ellipse
        {
            Width = RingSize - Stroke,
            Height = RingSize - Stroke,
            StrokeThickness = Stroke,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _arc = new Path
        {
            StrokeThickness = Stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        _label = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _root.Children.Add(track);
        _root.Children.Add(_full);
        _root.Children.Add(_arc);
        _root.Children.Add(_label);
        Content = _root;
        Update();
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

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((UsageRing)d).Update();

    private void Update()
    {
        var pct = Math.Max(0, Percent);
        var (r, g, b) = UsageMath.ColorFor(UsageMath.LevelFor(pct));
        var brush = new SolidColorBrush(Color.FromArgb(255, r, g, b));
        _arc.Stroke = brush;
        _full.Stroke = brush;
        _label.Text = $"{pct}%";
        _root.Opacity = Dimmed ? 0.5 : 1.0;

        var fraction = Math.Min(pct, 100) / 100.0;
        if (fraction >= 0.999)
        {
            _full.Visibility = Visibility.Visible;
            _arc.Visibility = Visibility.Collapsed;
            return;
        }
        _full.Visibility = Visibility.Collapsed;
        if (fraction <= 0)
        {
            _arc.Visibility = Visibility.Collapsed;
            return;
        }
        _arc.Visibility = Visibility.Visible;
        var radius = (RingSize - Stroke) / 2;
        var center = RingSize / 2;
        var angle = fraction * 2 * Math.PI;
        var start = new Point(center, center - radius);
        var end = new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            IsLargeArc = fraction > 0.5,
            SweepDirection = SweepDirection.Clockwise,
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        _arc.Data = geometry;
    }
}
