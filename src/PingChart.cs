using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

class Sample
{
    public const int Pending = -2, Lost = -1;
    public DateTime Time;
    public int Ms = Pending;
}

class PingStats
{
    public int Count, Current = Sample.Pending, Average, Max, Jitter, Spread;
    public double LossPercent;

    public PingStats(List<Sample> samples)
    {
        var done = samples.Where(s => s.Ms != Sample.Pending).ToList();
        Count = done.Count;
        if (Count == 0) return;
        Current = done[done.Count - 1].Ms;
        LossPercent = 100.0 * done.Count(s => s.Ms == Sample.Lost) / Count;
        var ok = done.Where(s => s.Ms >= 0).Select(s => s.Ms).ToList();
        if (ok.Count == 0) return;
        Average = (int)Math.Round(ok.Average());
        Max = ok.Max();
        // Jitter: average change between two neighbouring pings.
        if (ok.Count > 1) Jitter = (int)Math.Round(ok.Skip(1).Zip(ok, (b, a) => (double)Math.Abs(b - a)).Average());
        ok.Sort();
        Spread = ok[(int)((ok.Count - 1) * 0.95)] - ok[ok.Count / 2]; // 95th percentile minus median
    }

    // 0 = collecting, 1 = stable, 2 = fair, 3 = unstable
    public int Level
    {
        get
        {
            if (Count < 10) return 0;
            if (LossPercent >= 2 || Jitter >= 15 || Spread >= 30) return 3;
            if (LossPercent > 0 || Jitter >= 5 || Spread >= 12) return 2;
            return 1;
        }
    }
}

class PingChart : Control
{
    static readonly Color Line = Color.FromArgb(0x25, 0x7d, 0xe0), Critical = Color.FromArgb(0xdc, 0x3c, 0x3d),
        Ink = Color.FromArgb(0x19, 0x19, 0x19), Ink2 = Color.FromArgb(0x66, 0x66, 0x66),
        Grid = Color.FromArgb(0xe7, 0xe7, 0xe7), Axis = Color.FromArgb(0xc2, 0xc2, 0xc2);

    public List<Sample> Samples = new List<Sample>();
    public int Minutes = 5;
    int mouseX = -1;

    public PingChart()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
    }

    protected override void OnMouseMove(MouseEventArgs e) { mouseX = e.X; Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { mouseX = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        float k = g.DpiX / 96f;
        float lineH = Font.GetHeight(g);
        var plot = RectangleF.FromLTRB(40 * k, lineH / 2 + 2, Width - 8 * k, Height - lineH - 8 * k);
        DateTime now = DateTime.Now, from = now.AddMinutes(-Minutes);
        var seen = Samples.Where(s => s.Time >= from && s.Ms != Sample.Pending).ToList();
        var ok = seen.Where(s => s.Ms >= 0).Select(s => s.Ms).ToList();

        // At least 40 ms tall, so a 1-2 ms wobble does not look like a big spike.
        int lo = ok.Count == 0 ? 0 : ok.Min(), hi = ok.Count == 0 ? 100 : ok.Max();
        if (hi - lo < 40) { int mid = (hi + lo) / 2; lo = Math.Max(0, mid - 20); hi = lo + 40; }
        int step = new[] { 10, 20, 50, 100, 200, 500 }.First(s => (hi - lo) / s <= 5 || s == 500);
        int min = lo;
        lo = lo / step * step;
        if (min - lo < step / 2 && lo >= step) lo -= step; // room for the loss marks below the line
        hi = (hi + step - 1) / step * step;

        Func<DateTime, float> X = t => plot.Left + (float)((t - from).TotalSeconds / (Minutes * 60.0)) * plot.Width;
        Func<int, float> Y = ms => plot.Bottom - (float)(ms - lo) / (hi - lo) * plot.Height;

        using (var grid = new Pen(Grid)) using (var axis = new Pen(Axis)) using (var ink2 = new SolidBrush(Ink2))
        using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
        using (var center = new StringFormat { Alignment = StringAlignment.Center })
        {
            g.SmoothingMode = SmoothingMode.None;
            for (int v = lo; v <= hi; v += step)
            {
                g.DrawLine(v == lo ? axis : grid, plot.Left, Y(v), plot.Right, Y(v));
                g.DrawString(v.ToString(), Font, ink2, new RectangleF(0, Y(v) - lineH, plot.Left - 5 * k, lineH * 2), right);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawString(Minutes + " 分钟前", Font, ink2, plot.Left, plot.Bottom + 4 * k);
            g.DrawString(Minutes / 2.0 + " 分钟前", Font, ink2, plot.Left + plot.Width / 2, plot.Bottom + 4 * k, center);
            using (var far = new StringFormat { Alignment = StringAlignment.Far })
                g.DrawString("现在", Font, ink2, plot.Right, plot.Bottom + 4 * k, far);
        }

        // The line breaks where a ping was lost; a red bar on the axis marks the loss.
        using (var pen = new Pen(Line, 2 * k) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var dot = new SolidBrush(Line)) using (var lost = new SolidBrush(Critical))
        {
            var run = new List<PointF>();
            Action flush = delegate
            {
                if (run.Count > 1) g.DrawLines(pen, run.ToArray());
                else if (run.Count == 1) g.FillEllipse(dot, run[0].X - 2 * k, run[0].Y - 2 * k, 4 * k, 4 * k);
                run.Clear();
            };
            DateTime last = DateTime.MinValue;
            foreach (Sample s in seen)
            {
                if ((s.Time - last).TotalSeconds > 5) flush();
                last = s.Time;
                if (s.Ms >= 0) run.Add(new PointF(X(s.Time), Y(s.Ms)));
                else flush();
            }
            flush();
            foreach (Sample s in seen.Where(s => s.Ms == Sample.Lost))
                g.FillRectangle(lost, X(s.Time) - k, plot.Bottom - 10 * k, 2 * k, 10 * k);
        }

        if (seen.Count == 0)
        {
            TextRenderer.DrawText(g, "正在测量…", Font, Rectangle.Round(plot), Ink2, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        if (mouseX < plot.Left || mouseX > plot.Right) return;

        Sample near = seen.OrderBy(s => Math.Abs(X(s.Time) - mouseX)).First();
        float nx = X(near.Time);
        using (var axis = new Pen(Axis)) g.DrawLine(axis, nx, plot.Top, nx, plot.Bottom);
        if (near.Ms >= 0)
            using (var dot = new SolidBrush(Line)) using (var ring = new SolidBrush(BackColor))
            {
                float ny = Y(near.Ms);
                g.FillEllipse(ring, nx - 6 * k, ny - 6 * k, 12 * k, 12 * k);
                g.FillEllipse(dot, nx - 4 * k, ny - 4 * k, 8 * k, 8 * k);
            }
        string tip = (near.Ms >= 0 ? near.Ms + " ms" : "丢包") + "    " + near.Time.ToString("HH:mm:ss");
        SizeF size = g.MeasureString(tip, Font);
        float w = size.Width + 10 * k, h = size.Height + 6 * k;
        float tx = nx + 10 * k + w > plot.Right ? nx - 10 * k - w : nx + 10 * k;
        var box = new RectangleF(tx, plot.Top + 2 * k, w, h);
        using (var bg = new SolidBrush(Color.White)) using (var border = new Pen(Axis)) using (var ink = new SolidBrush(Ink))
        {
            g.FillRectangle(bg, box);
            g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
            g.DrawString(tip, Font, ink, box.X + 5 * k, box.Y + 3 * k);
        }
    }
}
