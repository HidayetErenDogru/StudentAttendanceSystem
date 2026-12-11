using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    public enum WeeklyChartKind
    {
        /// <summary>Line of the weekly attendance rate (0–100 %).</summary>
        AttendanceRate,
        /// <summary>Columns of the weekly absences; excused absences stacked on top in a lighter colour.</summary>
        Absences
    }

    /// <summary>
    /// Small chart of the last weeks, painted with the theme colours (no chart package needed).
    /// Sizes come from the font, so it stays sharp and readable at any DPI. Hovering a week shows
    /// its numbers in a tooltip.
    /// </summary>
    public class WeeklyChart : Control, IThemed
    {
        private readonly ThemedToolTip _tip = new();
        private IReadOnlyList<WeeklyAttendance> _weeks = Array.Empty<WeeklyAttendance>();
        private int _hover = -1;

        public WeeklyChart(WeeklyChartKind kind)
        {
            Kind = kind;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                     | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            Font = Theme.Small;
            AccessibleRole = AccessibleRole.Chart;
            Height = 200;
        }

        public WeeklyChartKind Kind { get; }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string EmptyText { get; set; } = L.T("No attendance recorded yet.");

        public IReadOnlyList<WeeklyAttendance> Weeks => _weeks;

        public void SetWeeks(IReadOnlyList<WeeklyAttendance> weeks)
        {
            _weeks = weeks ?? Array.Empty<WeeklyAttendance>();
            _hover = -1;
            AccessibleName = Describe();
            Invalidate();
        }

        public void ApplyTheme(Palette p) => Invalidate();

        /// <summary>Short label of a week, e.g. "09 Mar" (English, whatever the Windows language).</summary>
        public static string WeekLabel(DateTime weekStart) => weekStart.ToString("dd MMM", L.Culture);

        /// <summary>Text of a week for the tooltip and screen readers.</summary>
        public static string WeekText(WeeklyAttendance w)
        {
            string range = $"{w.WeekStart.ToString("dd MMM", L.Culture)} – {w.WeekStart.AddDays(6).ToString("dd MMM yyyy", L.Culture)}";
            if (w.Total == 0) return L.F("Week of {0}: no lessons recorded", range);
            return L.F("Week of {0}: {1} attendance · {2} present · {3} absent · {4} excused", range, DashboardPage.Percent(w.Rate ?? 0), w.Present, w.Absent, w.Excused);
        }

        private string Describe()
        {
            string what = Kind == WeeklyChartKind.AttendanceRate ? L.T("Weekly attendance rate") : L.T("Weekly absences");
            return _weeks.Count == 0 ? $"{what}: {EmptyText}" : $"{what}. " + string.Join(". ", _weeks.Select(WeekText));
        }

        // ---- geometry ------------------------------------------------------------------------------

        private int Unit => Font.Height;

        private Rectangle PlotArea
        {
            get
            {
                int u = Unit;
                int left = TextRenderer.MeasureText(Kind == WeeklyChartKind.AttendanceRate ? "100%" : "000", Font).Width + u / 2;
                int legend = u + u / 2;
                int bottom = u + u / 2;
                return new Rectangle(left, legend + u / 2, Math.Max(10, Width - left - u / 2), Math.Max(10, Height - legend - u / 2 - bottom - u / 2));
            }
        }

        private float SlotWidth => _weeks.Count == 0 ? 0 : (float)PlotArea.Width / _weeks.Count;

        private int MaxAbsences()
        {
            int max = _weeks.Count == 0 ? 0 : _weeks.Max(w => w.Absent + w.Excused);
            // A round axis maximum: 4, 8, 12 ... so the grid lines get whole numbers.
            return Math.Max(4, (max + 3) / 4 * 4);
        }

        // ---- painting ------------------------------------------------------------------------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.Current;
            var g = e.Graphics;
            g.Clear(Draw.BackOf(this));
            if (_weeks.Count == 0 || _weeks.All(w => w.Total == 0))
            {
                TextRenderer.DrawText(g, EmptyText, Theme.Body, ClientRectangle, p.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            var plot = PlotArea;
            PaintLegend(g, p);
            PaintGrid(g, p, plot);

            if (Kind == WeeklyChartKind.AttendanceRate) PaintRate(g, p, plot);
            else PaintAbsences(g, p, plot);

            // Week labels; on narrow charts every second one, so they never overlap.
            int every = TextRenderer.MeasureText("00 Mmm", Font).Width + Unit / 2 > SlotWidth ? 2 : 1;
            for (int i = 0; i < _weeks.Count; i++)
            {
                if ((_weeks.Count - 1 - i) % every != 0) continue;
                var slot = new Rectangle((int)(plot.X + SlotWidth * i), plot.Bottom + Unit / 3, (int)SlotWidth, Unit + 2);
                TextRenderer.DrawText(g, WeekLabel(_weeks[i].WeekStart), Font, Rectangle.Inflate(slot, Unit, 0),
                    i == _hover ? p.Text : p.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }

        private void PaintLegend(Graphics g, Palette p)
        {
            var items = Kind == WeeklyChartKind.AttendanceRate
                ? new[] { (L.T("Attendance rate"), p.Primary) }
                : new[] { (L.T("Absent"), p.Danger), (L.T("Excused"), ExcusedColor(p)) };
            int x = PlotArea.X;
            int u = Unit;
            foreach (var (text, color) in items)
            {
                var swatch = new Rectangle(x, u / 4 + 1, u - 2, u - 2);
                Draw.RoundedBox(g, swatch, Math.Max(2, u / 5), color);
                var size = TextRenderer.MeasureText(text, Font);
                TextRenderer.DrawText(g, text, Font, new Point(swatch.Right + u / 3, 0), p.TextMuted);
                x = swatch.Right + u / 3 + size.Width + u;
            }
        }

        private static Color ExcusedColor(Palette p) => Palette.Blend(p.Danger, p.Surface, p.Mode == ThemeMode.Dark ? 0.45 : 0.35);

        private void PaintGrid(Graphics g, Palette p, Rectangle plot)
        {
            using var pen = new Pen(Palette.Blend(p.Border, p.Surface, 0.6)) { DashStyle = DashStyle.Dot };
            int max = MaxAbsences();
            for (int i = 0; i <= 4; i++)
            {
                int y = plot.Bottom - plot.Height * i / 4;
                g.DrawLine(pen, plot.X, y, plot.Right, y);
                string label = Kind == WeeklyChartKind.AttendanceRate ? L.Percent(0.25 * i, "0") : (max * i / 4).ToString(CultureInfo.InvariantCulture);
                var size = TextRenderer.MeasureText(label, Font);
                TextRenderer.DrawText(g, label, Font, new Point(plot.X - size.Width - Unit / 4, y - size.Height / 2), p.TextMuted);
            }
            if (_hover >= 0)
            {
                using var hover = new SolidBrush(Palette.Blend(p.Primary, p.Surface, 0.07));
                g.FillRectangle(hover, plot.X + SlotWidth * _hover, plot.Y, SlotWidth, plot.Height);
            }
        }

        private void PaintRate(Graphics g, Palette p, Rectangle plot)
        {
            var points = new List<(int Index, PointF Point)>();
            for (int i = 0; i < _weeks.Count; i++)
                if (_weeks[i].Rate is double rate)
                    points.Add((i, new PointF(plot.X + SlotWidth * (i + 0.5f), plot.Bottom - (float)(plot.Height * rate))));
            if (points.Count == 0) return;

            float thickness = Math.Max(2f, Unit / 7f);
            // Soft area under the line, then the line itself (it skips weeks without lessons).
            if (points.Count > 1)
            {
                using var area = new GraphicsPath();
                area.AddLines(points.Select(x => x.Point).ToArray());
                area.AddLine(points[^1].Point, new PointF(points[^1].Point.X, plot.Bottom));
                area.AddLine(new PointF(points[^1].Point.X, plot.Bottom), new PointF(points[0].Point.X, plot.Bottom));
                area.CloseFigure();
                using var fill = new SolidBrush(Color.FromArgb(p.Mode == ThemeMode.Dark ? 50 : 34, p.Primary));
                g.FillPath(fill, area);
                using var line = new Pen(p.Primary, thickness) { LineJoin = LineJoin.Round };
                g.DrawLines(line, points.Select(x => x.Point).ToArray());
            }

            float r = Math.Max(3.5f, Unit / 3.2f);
            using var dot = new SolidBrush(p.Primary);
            using var ring = new Pen(p.Surface, thickness * 0.8f);
            foreach (var (index, point) in points)
            {
                var circle = new RectangleF(point.X - r, point.Y - r, r * 2, r * 2);
                g.FillEllipse(dot, circle);
                g.DrawEllipse(ring, circle);
                string text = DashboardPage.Percent(_weeks[index].Rate ?? 0);
                var size = TextRenderer.MeasureText(text, Theme.SmallBold);
                // Every value when there is room; otherwise only the hovered and the newest week.
                if (index == _hover || index == points[^1].Index || size.Width + Unit / 2 <= SlotWidth)
                {
                    int y = (int)(point.Y - r - size.Height);
                    if (y < plot.Y - Unit / 2) y = (int)(point.Y + r);
                    TextRenderer.DrawText(g, text, Theme.SmallBold, new Point((int)point.X - size.Width / 2, y), p.Text);
                }
            }
        }

        private void PaintAbsences(Graphics g, Palette p, Rectangle plot)
        {
            int max = MaxAbsences();
            float barWidth = Math.Min(SlotWidth * 0.56f, Unit * 2.6f);
            float radius = Math.Max(2f, Unit / 5f);
            using var absentBrush = new SolidBrush(p.Danger);
            using var excusedBrush = new SolidBrush(ExcusedColor(p));
            for (int i = 0; i < _weeks.Count; i++)
            {
                var w = _weeks[i];
                float x = plot.X + SlotWidth * i + (SlotWidth - barWidth) / 2;
                float absentHeight = plot.Height * w.Absent / (float)max;
                float excusedHeight = plot.Height * w.Excused / (float)max;
                float top = plot.Bottom - absentHeight - excusedHeight;
                if (absentHeight + excusedHeight > 0)
                {
                    using var bar = Rounded(new RectangleF(x, top, barWidth, absentHeight + excusedHeight), radius);
                    var clip = g.Clip;
                    g.SetClip(bar);
                    g.FillRectangle(excusedBrush, x, top, barWidth, excusedHeight);
                    g.FillRectangle(absentBrush, x, top + excusedHeight, barWidth, absentHeight + 1);
                    g.Clip = clip;
                }
                if (w.Total > 0)
                {
                    string text = w.Absent.ToString(CultureInfo.InvariantCulture);
                    var size = TextRenderer.MeasureText(text, Theme.SmallBold);
                    TextRenderer.DrawText(g, text, Theme.SmallBold, new Point((int)(x + barWidth / 2 - size.Width / 2), (int)top - size.Height), p.Text);
                }
            }
        }

        /// <summary>Column with rounded top corners.</summary>
        private static GraphicsPath Rounded(RectangleF r, float radius)
        {
            radius = Math.Min(radius, Math.Min(r.Width / 2, r.Height));
            var path = new GraphicsPath();
            if (radius < 1)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, radius * 2, radius * 2, 180, 90);
            path.AddArc(r.Right - radius * 2, r.Y, radius * 2, radius * 2, 270, 90);
            path.AddLine(r.Right, r.Y + radius, r.Right, r.Bottom);
            path.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            path.CloseFigure();
            return path;
        }

        // ---- hover ---------------------------------------------------------------------------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var plot = PlotArea;
            int index = _weeks.Count == 0 || e.X < plot.X || e.X >= plot.Right ? -1 : (int)((e.X - plot.X) / SlotWidth);
            if (index == _hover) return;
            _hover = index;
            _tip.SetToolTip(this, index >= 0 && index < _weeks.Count ? WeekText(_weeks[index]) : null);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = -1;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }
    }
}
