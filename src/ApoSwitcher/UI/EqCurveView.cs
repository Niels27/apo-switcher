using System.Drawing.Drawing2D;
using ApoSwitcher.Presets;

namespace ApoSwitcher.UI;

/// <summary>
/// Draws a preset's frequency response from 20 Hz to 20 kHz on a log axis (filters only; the preamp just
/// shifts everything down and is shown as text instead). Hovering shows the gain at the pointer.
/// </summary>
internal class EqCurveView : Control
{
    protected const double MinHz = 20, MaxHz = 20_000;
    private const int Points = 240;
    private static readonly double[] GridHz = { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10_000, 20_000 };

    private EqPreset? _preset;
    private double[] _gains = Array.Empty<double>();
    private bool _dimmed;
    private Point? _hover;

    public EqCurveView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = SystemColors.Window;
        MinimumSize = new Size(200, 110);
    }

    /// <summary>Text drawn when there is no preset.</summary>
    public string EmptyText { get; set; } = "No preset selected";

    public EqPreset? Preset
    {
        get => _preset;
        set
        {
            _preset = value;
            _gains = value is null ? Array.Empty<double>() : GainsOf(value);
            Range = RangeFor(_gains.Length == 0 ? 0 : _gains.Max(Math.Abs));
            Invalidate();
        }
    }

    /// <summary>Draws the curve in gray, e.g. while the EQ is switched off.</summary>
    public bool Dimmed
    {
        get => _dimmed;
        set { _dimmed = value; Invalidate(); }
    }

    /// <summary>The scale runs from minus to plus this many dB.</summary>
    protected double Range { get; private set; } = 12;

    private float Dpi => DeviceDpi / 96f;

    protected Rectangle Plot => Rectangle.FromLTRB((int)(40 * Dpi), (int)(10 * Dpi), Width - (int)(12 * Dpi), Height - (int)(22 * Dpi));

    private static double FrequencyAt(double t) => MinHz * Math.Pow(MaxHz / MinHz, t);

    private static double PositionOf(double hz) => Math.Log(hz / MinHz) / Math.Log(MaxHz / MinHz);

    protected float X(double hz) => Plot.Left + (float)(PositionOf(hz) * Plot.Width);

    protected float Y(double db) => Plot.Top + (float)((Range - db) / (2 * Range) * Plot.Height);

    protected double FrequencyAtX(float x) => FrequencyAt((x - Plot.Left) / (double)Plot.Width);

    protected double DbAtY(float y) => Range - (y - Plot.Top) / Plot.Height * 2 * Range;

    /// <summary>The scale for a curve reaching <paramref name="peak"/> dB: whole 6 dB steps, at least ±12 dB, so small corrections are not blown up.</summary>
    protected virtual double RangeFor(double peak) => Math.Max(12, Math.Ceiling(peak / 6) * 6);

    private static double[] GainsOf(EqPreset preset) =>
        Enumerable.Range(0, Points).Select(i => EqResponse.GainDb(preset, FrequencyAt(i / (Points - 1.0)))).ToArray();

    protected PointF[] CurveOf(EqPreset preset) => CurveOf(GainsOf(preset));

    private PointF[] CurveOf(double[] gains) =>
        gains.Select((db, i) => new PointF(Plot.Left + i * Plot.Width / (float)(Points - 1), Math.Clamp(Y(db), Plot.Top, Plot.Bottom))).ToArray();

    /// <summary>Called before the curve is drawn, with smoothing on.</summary>
    protected virtual void DrawBehindCurve(Graphics g) { }

    /// <summary>Called after the curve is drawn, with smoothing on.</summary>
    protected virtual void DrawOnCurve(Graphics g) { }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _hover = Plot.Contains(e.Location) && _preset is not null ? e.Location : null;
        Invalidate();
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = null;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var plot = Plot;
        if (plot.Width < 20 || plot.Height < 20) return;

        DrawGrid(g, plot);
        if (_preset is null)
        {
            TextRenderer.DrawText(g, EmptyText, Font, plot, SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        DrawCurve(g);
        if (_hover is { } p) DrawHover(g, plot, p);
    }

    private void DrawGrid(Graphics g, Rectangle plot)
    {
        using var grid = new Pen(Theme.Blend(BackColor, ForeColor, 0.1));
        using var zero = new Pen(Theme.Blend(BackColor, ForeColor, 0.3));
        using var small = new Font(Font.FontFamily, Font.Size * 0.85f);
        var step = Range > 18 ? 12 : 6;

        for (double db = -Range; db <= Range; db += step)
        {
            var y = Y(db);
            g.DrawLine(db == 0 ? zero : grid, plot.Left, y, plot.Right, y);
            var label = new Rectangle(0, (int)y - 8, plot.Left - (int)(4 * Dpi), 16);
            TextRenderer.DrawText(g, (db > 0 ? "+" : "") + db.ToString("0"), small, label, SystemColors.GrayText,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
        foreach (var hz in GridHz)
        {
            var x = X(hz);
            g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
            var text = hz >= 1000 ? $"{hz / 1000:0}k" : $"{hz:0}";
            var size = TextRenderer.MeasureText(text, small);
            var left = Math.Clamp((int)x - size.Width / 2, plot.Left - size.Width / 2, Width - size.Width);
            TextRenderer.DrawText(g, text, small, new Point(left, plot.Bottom + (int)(3 * Dpi)), SystemColors.GrayText);
        }
    }

    private void DrawCurve(Graphics g)
    {
        var color = _dimmed ? SystemColors.GrayText : Theme.Accent;
        var points = CurveOf(_gains);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawBehindCurve(g);
        using (var area = new GraphicsPath())
        {
            area.AddLine(points[0].X, Y(0), points[0].X, points[0].Y);
            area.AddLines(points);
            area.AddLine(points[^1].X, points[^1].Y, points[^1].X, Y(0));
            area.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(28, color));
            g.FillPath(fill, area);
        }
        using var pen = new Pen(color, 2f * Dpi) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, points);
        DrawOnCurve(g);
        g.SmoothingMode = SmoothingMode.Default;
    }

    private void DrawHover(Graphics g, Rectangle plot, Point p)
    {
        var hz = FrequencyAt((p.X - plot.Left) / (double)plot.Width);
        var db = EqResponse.GainDb(_preset!, hz);
        using var line = new Pen(Theme.Blend(BackColor, ForeColor, 0.4)) { DashStyle = DashStyle.Dot };
        g.DrawLine(line, p.X, plot.Top, p.X, plot.Bottom);

        var text = $"{Theme.Hz(hz)}   {Theme.Db(db)}";
        var size = TextRenderer.MeasureText(text, Font);
        var box = new Rectangle(plot.Right - size.Width - (int)(10 * Dpi), plot.Top + (int)(4 * Dpi), size.Width + (int)(8 * Dpi), size.Height + (int)(4 * Dpi));
        using var back = new SolidBrush(Color.FromArgb(235, BackColor));
        g.FillRectangle(back, box);
        TextRenderer.DrawText(g, text, Font, box, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
