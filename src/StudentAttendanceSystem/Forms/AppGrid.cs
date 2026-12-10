using System;
using System.Drawing;
using System.Windows.Forms;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Read-only table in the theme colours: DPI-aware row height, status badges, progress bars
    /// and a message when the table is empty.
    /// </summary>
    public class AppGrid : DataGridView, IThemed
    {
        public AppGrid()
        {
            DoubleBuffered = true;
            AutoGenerateColumns = false;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            AllowUserToOrderColumns = false;
            RowHeadersVisible = false;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            MultiSelect = false;
            ReadOnly = true;
            BorderStyle = BorderStyle.None;
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            EnableHeadersVisualStyles = false;
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            StandardTab = true;
            Dock = DockStyle.Fill;
            Font = Theme.Body;
            ApplyTheme(Theme.Current);
        }

        /// <summary>Shown in the middle of the table when it has no rows.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string EmptyText { get; set; } = "Nothing to show.";

        /// <summary>Name of the column whose values are drawn as coloured status badges.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string? StatusColumn { get; set; }

        /// <summary>Name of a column holding a rate (0..1, or null) drawn as a progress bar.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string? RateColumn { get; set; }

        public DataGridViewTextBoxColumn AddText(string name, string header, string property, float fill = 100, int minWidth = 60,
            DataGridViewContentAlignment align = DataGridViewContentAlignment.MiddleLeft)
        {
            var column = new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                DataPropertyName = property,
                FillWeight = fill,
                MinimumWidth = minWidth,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            column.DefaultCellStyle.Alignment = align;
            column.HeaderCell.Style.Alignment = align;
            Columns.Add(column);
            return column;
        }

        public void ApplyTheme(Palette p)
        {
            BackgroundColor = p.Surface;
            GridColor = p.Border;
            DefaultCellStyle.BackColor = p.Surface;
            DefaultCellStyle.ForeColor = p.Text;
            DefaultCellStyle.SelectionBackColor = p.Selection;
            DefaultCellStyle.SelectionForeColor = p.Text;
            DefaultCellStyle.Font = Theme.Body;
            DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
            AlternatingRowsDefaultCellStyle.BackColor = p.Mode == Services.ThemeMode.Dark ? Palette.Blend(p.SurfaceAlt, p.Surface, 0.5) : p.SurfaceAlt;
            AlternatingRowsDefaultCellStyle.SelectionBackColor = p.Selection;
            ColumnHeadersDefaultCellStyle.BackColor = p.Surface;
            ColumnHeadersDefaultCellStyle.ForeColor = p.TextMuted;
            ColumnHeadersDefaultCellStyle.SelectionBackColor = p.Surface;
            ColumnHeadersDefaultCellStyle.SelectionForeColor = p.TextMuted;
            ColumnHeadersDefaultCellStyle.Font = Theme.SmallBold;
            ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateRowHeights();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            UpdateRowHeights();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            UpdateRowHeights();
        }

        /// <summary>Rows and header grow with the font, so text is never clipped at high DPI.</summary>
        private void UpdateRowHeights()
        {
            int row = Math.Max(LogicalToDeviceUnits(34), Font.Height * 2);
            RowTemplate.Height = row;
            ColumnHeadersHeight = Math.Max(LogicalToDeviceUnits(36), Font.Height * 2 + 2);
            foreach (DataGridViewRow r in Rows) r.Height = row;
        }

        protected override void OnRowsAdded(DataGridViewRowsAddedEventArgs e)
        {
            base.OnRowsAdded(e);
            for (int i = e.RowIndex; i < e.RowIndex + e.RowCount && i < Rows.Count; i++)
                Rows[i].Height = RowTemplate.Height;
        }

        protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
        {
            base.OnCellPainting(e);
            if (e.Handled || e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics == null || e.CellStyle == null) return;

            string name = Columns[e.ColumnIndex].Name;
            if (name == StatusColumn)
            {
                PaintBackground(e);
                PaintBadge(e.Graphics, e.CellBounds, e.FormattedValue?.ToString() ?? "");
                e.Handled = true;
            }
            else if (name == RateColumn)
            {
                PaintBackground(e);
                PaintRate(e.Graphics, e.CellBounds, e.Value as double?);
                e.Handled = true;
            }
        }

        private static void PaintBackground(DataGridViewCellPaintingEventArgs e) =>
            e.Paint(e.ClipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border | DataGridViewPaintParts.SelectionBackground);

        private void PaintBadge(Graphics g, Rectangle cell, string status)
        {
            if (status.Length == 0) return;
            var (back, fore) = StatusColors.Badge(status, Theme.Current);
            var font = Theme.SmallBold;
            var size = TextRenderer.MeasureText(status, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            int h = font.Height;
            var badge = new Rectangle(cell.X + 8, cell.Y + (cell.Height - h - h / 2) / 2, size.Width + h, h + h / 2);
            Draw.RoundedBox(g, badge, badge.Height / 2, back);
            TextRenderer.DrawText(g, status, font, badge, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        private void PaintRate(Graphics g, Rectangle cell, double? rate)
        {
            var p = Theme.Current;
            string text = rate is double r ? (r * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%" : "No lessons yet";
            var font = Theme.Small;
            int textWidth = TextRenderer.MeasureText("100%", font).Width + 4;
            if (rate is double value)
            {
                int barHeight = Math.Max(6, font.Height / 2);
                var track = new Rectangle(cell.X + 8, cell.Y + (cell.Height - barHeight) / 2, Math.Max(10, cell.Width - textWidth - 24), barHeight);
                Draw.RoundedBox(g, track, barHeight / 2, p.Mode == Services.ThemeMode.Dark ? p.Border : p.SurfaceAlt, p.Border);
                var fill = new Rectangle(track.X, track.Y, (int)Math.Round(track.Width * Math.Clamp(value, 0, 1)), track.Height);
                if (fill.Width > 1)
                    Draw.RoundedBox(g, fill, barHeight / 2, value >= 0.8 ? p.Success : value >= 0.6 ? p.Warning : p.Danger);
                TextRenderer.DrawText(g, text, font, new Rectangle(track.Right + 8, cell.Y, textWidth + 8, cell.Height), p.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(g, text, font, Rectangle.Inflate(cell, -8, 0), p.TextMuted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Rows.Count > 0 || string.IsNullOrEmpty(EmptyText)) return;

            var area = new Rectangle(0, ColumnHeadersVisible ? ColumnHeadersHeight : 0, Width,
                Math.Max(Font.Height * 4, Height - (ColumnHeadersVisible ? ColumnHeadersHeight : 0)));
            TextRenderer.DrawText(e.Graphics, EmptyText, Font, Rectangle.Inflate(area, -Font.Height, -Font.Height), Theme.Current.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        protected override void OnRowsRemoved(DataGridViewRowsRemovedEventArgs e)
        {
            base.OnRowsRemoved(e);
            Invalidate();
        }

        protected override void OnDataBindingComplete(DataGridViewBindingCompleteEventArgs e)
        {
            base.OnDataBindingComplete(e);
            Invalidate();
        }
    }
}
