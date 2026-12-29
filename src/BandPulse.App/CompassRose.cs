using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BandPulse.Ranking;

namespace BandPulse;

/// <summary>
/// Compact compass rose. Spoke length follows how many selected-band spots
/// arrived from that direction.
/// </summary>
public sealed class CompassRose : Control
{
    public static readonly StyledProperty<IReadOnlyList<BreakdownCount>?> DirectionsProperty =
        AvaloniaProperty.Register<CompassRose, IReadOnlyList<BreakdownCount>?>(nameof(Directions));

    static readonly IBrush RingBrush = new SolidColorBrush(Color.Parse("#1E2C44"));
    static readonly IBrush SpokeBrush = new SolidColorBrush(Color.Parse("#3FC0E0"));
    static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#E7EEF8"));
    static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#8FA3BF"));
    static readonly Typeface LabelFace = new("Cascadia Mono, Consolas, Courier New");

    static CompassRose()
    {
        AffectsRender<CompassRose>(DirectionsProperty);
        AffectsMeasure<CompassRose>(DirectionsProperty);
    }

    public IReadOnlyList<BreakdownCount>? Directions
    {
        get => GetValue(DirectionsProperty);
        set => SetValue(DirectionsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double side = 112;
        if (!double.IsInfinity(availableSize.Width))
            side = Math.Min(side, Math.Max(96, availableSize.Width));
        return new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = Bounds;
        double size = Math.Min(bounds.Width, bounds.Height);
        if (size < 40) return;

        var center = new Point(bounds.Width / 2, bounds.Height / 2);
        double radius = size / 2 - 16;
        context.DrawEllipse(null, new Pen(RingBrush, 1.5), center, radius, radius);
        context.DrawEllipse(null, new Pen(RingBrush, 1), center, radius * 0.55, radius * 0.55);

        var counts = Directions ?? [];
        int max = Math.Max(1, counts.Count == 0 ? 1 : counts.Max(c => c.Count));

        for (int i = 0; i < BandBreakdown.CompassOrder.Length; i++)
        {
            string point = BandBreakdown.CompassOrder[i];
            int count = counts.FirstOrDefault(c => c.Name == point)?.Count ?? 0;
            double angle = (i * 45 - 90) * Math.PI / 180.0;
            double spoke = 10 + (radius - 14) * (count / (double)max);
            var tip = new Point(center.X + Math.Cos(angle) * spoke, center.Y + Math.Sin(angle) * spoke);
            var pen = new Pen(count > 0 ? SpokeBrush : RingBrush, count > 0 ? 3 : 1);
            context.DrawLine(pen, center, tip);

            var label = new FormattedText(
                count > 0 ? $"{point} {count}" : point,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelFace,
                10,
                count > 0 ? LabelBrush : MutedBrush);
            double lx = center.X + Math.Cos(angle) * (radius + 2) - label.Width / 2;
            double ly = center.Y + Math.Sin(angle) * (radius + 2) - label.Height / 2;
            context.DrawText(label, new Point(lx, ly));
        }
    }
}
