using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Forms
{
    internal static class Draw
    {
        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void RoundedBox(Graphics g, Rectangle r, int radius, Color fill, Color? border = null, float borderWidth = 1f)
        {
            // The smoothing is put back afterwards: a table cell drawn after a badge would otherwise get
            // soft edges, which showed as grey lines between the columns.
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using var path = Rounded(r, radius);
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                if (border is Color b)
                {
                    using var pen = new Pen(b, borderWidth);
                    g.DrawPath(pen, path);
                }
            }
            finally
            {
                g.SmoothingMode = smoothing;
            }
        }

        public static void Glyph(Graphics g, string glyph, Font? font, Color color, Rectangle bounds)
        {
            if (font == null || string.IsNullOrEmpty(glyph)) return;
            TextRenderer.DrawText(g, glyph, font, bounds, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        /// <summary>The colour behind a control: its parent's background.</summary>
        public static Color BackOf(Control c) => c.Parent?.BackColor ?? Theme.Current.Window;
    }

    public enum ButtonKind
    {
        Primary,
        Secondary,
        Danger,
        Ghost,
        /// <summary>Text-only button for a destructive action that should not dominate the layout.</summary>
        DangerGhost
    }

    /// <summary>Flat, rounded button that sizes itself to its text, so labels are never cut off.</summary>
    public class AppButton : Button, IThemed
    {
        private bool _hover;
        private bool _pressed;
        private ButtonKind _kind;

        public AppButton(string text, ButtonKind kind = ButtonKind.Secondary, string? glyph = null)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text;
            _kind = kind;
            Glyph = glyph;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Font = Theme.BodyBold;
            Cursor = Cursors.Hand;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(0, 0, 8, 0);
            AccessibleName = text;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public ButtonKind Kind
        {
            get => _kind;
            set { _kind = value; Invalidate(); }
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string? Glyph { get; set; }

        private bool HasGlyph => Glyph != null && Theme.Icons != null;

        public override Size GetPreferredSize(Size proposedSize)
        {
            int h = Font.Height;
            var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            int icon = HasGlyph ? h + h / 2 : 0;
            return new Size(text.Width + icon + h * 2, (int)Math.Round(h * 2.2));
        }

        public void ApplyTheme(Palette palette) => Invalidate();

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.Current;
            var g = e.Graphics;
            g.Clear(Draw.BackOf(this));

            Color back, fore;
            Color? border = null;
            bool active = _hover || _pressed;
            if (!Enabled)
            {
                back = p.SurfaceAlt;
                fore = Palette.Blend(p.TextMuted, p.SurfaceAlt, 0.75);
                border = p.Border;
            }
            else switch (_kind)
            {
                case ButtonKind.Primary:
                    back = active ? p.PrimaryHover : p.Primary; fore = p.OnPrimary; break;
                case ButtonKind.Danger:
                    back = active ? p.DangerHover : p.Danger; fore = Color.White; break;
                case ButtonKind.DangerGhost:
                    back = active ? Palette.Blend(p.Danger, p.Surface, 0.12) : Draw.BackOf(this); fore = p.Danger; break;
                case ButtonKind.Ghost:
                    back = active ? p.SidebarHover : Draw.BackOf(this); fore = p.AccentText; break;
                default:
                    back = active ? p.SidebarHover : p.Surface; fore = p.Text; border = p.Border; break;
            }

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            int radius = Math.Max(4, Font.Height / 3);
            Draw.RoundedBox(g, rect, radius, back, border);

            if (Focused && ShowFocusCues)
            {
                using var pen = new Pen(_kind is ButtonKind.Primary or ButtonKind.Danger ? p.OnPrimary : p.Primary, 1.5f) { DashStyle = DashStyle.Solid };
                using var path = Draw.Rounded(Rectangle.Inflate(rect, -3, -3), Math.Max(2, radius - 2));
                g.DrawPath(pen, path);
            }

            int h = Font.Height;
            var textSize = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            int icon = HasGlyph ? h + h / 2 : 0;
            int x = (Width - textSize.Width - icon) / 2;
            if (HasGlyph)
                Draw.Glyph(g, Glyph!, Theme.Icons, fore, new Rectangle(x, 0, h, Height));
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + icon, 0, textSize.Width + 2, Height), fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>Rounded white (or dark) panel that groups related content.</summary>
    public class Card : Panel, IThemed
    {
        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Padding = new Padding(16);
            Margin = new Padding(0);
            BackColor = Theme.Current.Surface;
        }

        public virtual void ApplyTheme(Palette palette)
        {
            BackColor = palette.Surface;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var p = Theme.Current;
            e.Graphics.Clear(Draw.BackOf(this));
            Draw.RoundedBox(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), Math.Max(6, Font.Height / 2), p.Surface, p.Border);
        }
    }

    /// <summary>Text box with a rounded border, optional icon and placeholder text.</summary>
    public class InputBox : Panel, IThemed
    {
        private readonly string? _glyph;

        public InputBox(string placeholder = "", string? glyph = null)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            _glyph = glyph;
            Box = new TextBox { BorderStyle = BorderStyle.None, PlaceholderText = placeholder, Font = Theme.Body };
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Controls.Add(Box);
            Height = 34;
            Margin = new Padding(0, 0, 0, 12);
            Cursor = Cursors.IBeam;
            BackColor = Theme.Current.Input;
        }

        public TextBox Box { get; }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string Value
        {
            get => Box.Text;
            set => Box.Text = value ?? "";
        }

        protected override void OnClick(EventArgs e)
        {
            Box.Focus();
            base.OnClick(e);
        }

        public void ApplyTheme(Palette palette)
        {
            BackColor = palette.Input;
            Box.BackColor = palette.Input;
            Box.ForeColor = palette.Text;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            int pad = Math.Max(6, Font.Height / 2);
            int icon = _glyph != null && Theme.Icons != null ? Font.Height + pad / 2 : 0;
            int h = Box.PreferredHeight;
            Box.SetBounds(pad + icon, Math.Max(0, (Height - h) / 2), Math.Max(10, Width - pad * 2 - icon), h);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var p = Theme.Current;
            e.Graphics.Clear(Draw.BackOf(this));
            bool focused = Box.Focused;
            Draw.RoundedBox(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), Math.Max(4, Font.Height / 3),
                p.Input, focused ? p.Primary : p.Border, focused ? 1.6f : 1f);
            if (_glyph != null)
            {
                int pad = Math.Max(6, Font.Height / 2);
                Draw.Glyph(e.Graphics, _glyph, Theme.Icons, p.TextMuted, new Rectangle(pad, 0, Font.Height, Height));
            }
        }
    }

    /// <summary>Drop-down list drawn in the theme colours.</summary>
    public class AppComboBox : ComboBox, IThemed
    {
        /// <summary>The value of the selected item: a <see cref="Choice"/>'s value, or the item itself.</summary>
        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public object? Selected => SelectedItem is Choice choice ? choice.Value : SelectedItem;

        /// <summary>Selects the item with this value (see <see cref="Selected"/>). False when there is none.</summary>
        public bool SelectValue(object? value)
        {
            for (int i = 0; i < Items.Count; i++)
                if (Equals(Items[i] is Choice choice ? choice.Value : Items[i], value))
                {
                    SelectedIndex = i;
                    return true;
                }
            return false;
        }

        public AppComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            DrawMode = DrawMode.OwnerDrawFixed;
            IntegralHeight = false;
            MaxDropDownItems = 12;
            Font = Theme.Body;
            Margin = new Padding(0, 0, 0, 12);
            UpdateItemHeight();
        }

        public void ApplyTheme(Palette palette)
        {
            BackColor = palette.Input;
            ForeColor = palette.Text;
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            UpdateItemHeight();
        }

        private void UpdateItemHeight() => ItemHeight = Font.Height + Math.Max(8, Font.Height / 2);

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private const int WmPaint = 0x000F;

        /// <summary>After Windows paints the box, draw the theme's rounded border and arrow over its frame.</summary>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != WmPaint) return;

            var p = Theme.Current;
            using var g = Graphics.FromHwnd(Handle);
            var outer = new Rectangle(0, 0, Width - 1, Height - 1);
            int arrow = Math.Max(SystemInformation.VerticalScrollBarWidth, Font.Height + Font.Height / 2);
            using (var pen = new Pen(Draw.BackOf(this), 3))
                g.DrawRectangle(pen, new Rectangle(1, 1, Width - 3, Height - 3));
            using (var brush = new SolidBrush(p.Input))
                g.FillRectangle(brush, new Rectangle(Width - arrow - 2, 2, arrow, Height - 4));
            using (var corner = new Pen(Draw.BackOf(this)))
                g.DrawRectangle(corner, outer);
            Draw.RoundedBox(g, outer, Math.Max(4, Font.Height / 3), Color.Transparent, Focused ? p.Primary : p.Border, Focused ? 1.6f : 1f);
            Draw.Glyph(g, Glyphs.ChevronDown, Theme.Icons, Enabled ? p.TextMuted : p.Border, new Rectangle(Width - arrow - 2, 0, arrow, Height));
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var p = Theme.Current;
            bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool selected = !edit && (e.State & DrawItemState.Selected) != 0;
            using (var brush = new SolidBrush(selected ? p.Selection : p.Input))
                e.Graphics.FillRectangle(brush, e.Bounds);

            if (e.Index >= 0)
            {
                var r = Rectangle.Inflate(e.Bounds, -Font.Height / 3, 0);
                TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, r, Enabled ? p.Text : p.TextMuted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    public enum TextStyle
    {
        Body,
        Strong,
        Muted,
        Small,
        Heading,
        Title
    }

    /// <summary>Label with a text style from the theme. Wrapping labels follow the width of their parent.</summary>
    public class TextLabel : Label, IThemed
    {
        private readonly TextStyle _style;
        private readonly bool _wrap;

        public TextLabel(string text = "", TextStyle style = TextStyle.Body, bool wrap = false)
        {
            _style = style;
            _wrap = wrap;
            Text = text;
            AutoSize = true;
            UseMnemonic = false;
            Margin = new Padding(0, 0, 0, 4);
            Font = style switch
            {
                TextStyle.Strong => Theme.BodyBold,
                TextStyle.Small => Theme.Small,
                TextStyle.Muted => Theme.Body,
                TextStyle.Heading => Theme.Heading,
                TextStyle.Title => Theme.Title,
                _ => Theme.Body
            };
        }

        /// <summary>Fixed colour (for example for an error message) instead of the style colour.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<Palette, Color>? Colour { get; set; }

        public void ApplyTheme(Palette palette)
        {
            ForeColor = Colour?.Invoke(palette) ?? (_style is TextStyle.Muted or TextStyle.Small ? palette.TextMuted : palette.Text);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (_wrap && Parent != null)
            {
                // Measured in each layout pass of the parent (not only on resize), so the height
                // is right even when the label was laid out while hidden.
                Parent.Layout += (s, a) => FitWidth();
                FitWidth();
            }
            ApplyTheme(Theme.Current);
        }

        private void FitWidth()
        {
            if (Parent == null) return;
            int width = Parent.ClientSize.Width - Parent.Padding.Horizontal - Margin.Horizontal;
            if (Parent is ScrollableControl { VerticalScroll.Visible: true }) width -= SystemInformation.VerticalScrollBarWidth;
            var size = new Size(Math.Max(20, width), 0);
            if (MaximumSize != size) MaximumSize = size;
        }
    }

    /// <summary>Item of the navigation menu on the left.</summary>
    public class NavButton : Control, IThemed
    {
        private bool _hover;
        private bool _selected;

        public NavButton(string text, string glyph)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
            Text = text;
            Glyph = glyph;
            Font = Theme.Body;
            Height = 42;
            Dock = DockStyle.Top;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = text;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string Glyph { get; set; }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            get => _selected;
            set { _selected = value; UpdateDescription(); Invalidate(); }
        }

        /// <summary>Keyboard shortcut announced by screen readers, e.g. "Ctrl+3".</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string? Shortcut
        {
            get => _shortcut;
            set { _shortcut = value; UpdateDescription(); }
        }

        private string? _shortcut;

        private void UpdateDescription()
        {
            var parts = new[] { _selected ? L.T("Current page") : null, _shortcut }.Where(p => p != null);
            string text = string.Join(", ", parts);
            AccessibleDescription = text.Length == 0 ? null : text;
        }

        /// <summary>Shows only the icon, centred (the text stays the accessible name and tooltip).</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool IconOnly { get; set; }

        /// <summary>True when the text is drawn whole, without "…" (measured in bold, as when selected).</summary>
        public bool TextFits
        {
            get
            {
                if (IconOnly || Text.Length == 0) return true;
                int h = Font.Height;
                int left = h / 2 + h + h * 2;
                return TextRenderer.MeasureText(Text, Theme.BodyBold, Size.Empty, TextFormatFlags.NoPrefix).Width <= Width - left;
            }
        }

        /// <summary>Clicks the item from code (keyboard handling and tests), like Button.PerformClick.</summary>
        public void PerformClick() => OnClick(EventArgs.Empty);

        public void ApplyTheme(Palette palette) => Invalidate();

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Enter or Keys.Space)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.Current;
            var g = e.Graphics;
            g.Clear(Draw.BackOf(this));

            int h = Font.Height;
            var box = IconOnly ? new Rectangle(1, 2, Width - 2, Height - 4) : new Rectangle(h / 2, 2, Width - h, Height - 4);
            if (_selected || _hover)
                Draw.RoundedBox(g, box, Math.Max(4, h / 3), _selected ? p.AccentSoft : p.SidebarHover);
            if (_selected)
            {
                using var brush = new SolidBrush(p.Primary);
                g.FillRectangle(brush, new Rectangle(box.X, box.Y + box.Height / 4, Math.Max(3, h / 6), box.Height / 2));
            }
            if (Focused && ShowFocusCues)
            {
                using var pen = new Pen(p.Primary, 1.5f);
                using var path = Draw.Rounded(Rectangle.Inflate(box, -1, -1), Math.Max(4, h / 3));
                g.DrawPath(pen, path);
            }

            var fore = _selected ? p.AccentText : p.Text;
            if (IconOnly)
            {
                Draw.Glyph(g, Glyph, Theme.Icons, fore, box);
                return;
            }
            int x = box.X + h;
            Draw.Glyph(g, Glyph, Theme.Icons, fore, new Rectangle(x, 0, h + 2, Height));
            TextRenderer.DrawText(g, Text, _selected ? Theme.BodyBold : Font, new Rectangle(x + h * 2, 0, Width - x - h * 2, Height), fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Message strip at the top of a page (success, information, warning or error).</summary>
    public class Toast : Control, IThemed
    {
        private readonly System.Windows.Forms.Timer _timer = new();
        private Rectangle _closeBox;

        public Toast()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Body;
            Dock = DockStyle.Top;
            Visible = false;
            AccessibleRole = AccessibleRole.Alert;
            _timer.Tick += (s, e) => Dismiss();
        }

        public MessageKind Kind { get; private set; }
        public string Message { get; private set; } = "";

        /// <summary>Shows a message. Success and information hide themselves; warnings and errors stay until closed.</summary>
        public void Show(MessageKind kind, string message)
        {
            Kind = kind;
            Message = message;
            AccessibleName = message;
            Visible = true;
            UpdateHeight();
            Invalidate();
            _timer.Stop();
            if (kind is MessageKind.Success or MessageKind.Info)
            {
                _timer.Interval = 6000;
                _timer.Start();
            }
        }

        public void Dismiss()
        {
            _timer.Stop();
            Visible = false;
        }

        public void ApplyTheme(Palette palette) => Invalidate();

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateHeight();
        }

        private int TextWidth => Math.Max(40, Width - Font.Height * 6);

        private void UpdateHeight()
        {
            var size = TextRenderer.MeasureText(Message, Font, new Size(TextWidth, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int height = Math.Max(Font.Height * 3, size.Height + Font.Height * 2);
            if (Height != height) Height = height;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (_closeBox.Contains(e.Location)) Dismiss();
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.Current;
            var g = e.Graphics;
            g.Clear(Draw.BackOf(this));
            int h = Font.Height;
            var box = new Rectangle(0, 0, Width - 1, Height - h / 2 - 1);
            var accent = p.ColorFor(Kind);
            Draw.RoundedBox(g, box, Math.Max(4, h / 3), p.SoftFor(Kind), Palette.Blend(accent, p.Surface, 0.45));
            Draw.Glyph(g, Glyphs.For(Kind), Theme.IconsLarge, accent, new Rectangle(h / 2, 0, h * 2, box.Height));
            TextRenderer.DrawText(g, Message, Font, new Rectangle(h * 3, 0, TextWidth, box.Height), p.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            _closeBox = new Rectangle(Width - h * 2 - h / 2, 0, h * 2, box.Height);
            Draw.Glyph(g, Glyphs.Close, Theme.Icons, p.TextMuted, _closeBox);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Dashboard tile. Large: caption, big number, icon and a short explanation.
    /// Compact: icon, caption and number on two lines (the explanation is in the tooltip).
    /// </summary>
    public class StatCard : Card
    {
        private readonly ThemedToolTip _tip = new();

        public StatCard(string caption, string glyph, Func<Palette, Color> accent, bool compact = false)
        {
            Caption = caption;
            Glyph = glyph;
            Accent = accent;
            Compact = compact;
            Height = compact ? 72 : 124;
            Padding = compact ? new Padding(14, 12, 14, 12) : new Padding(16);
        }

        public string Caption { get; }
        public string Glyph { get; }
        public Func<Palette, Color> Accent { get; }
        public bool Compact { get; }
        public string Value { get; private set; } = "–";
        public string Detail { get; private set; } = "";

        public void SetValue(string value, string detail)
        {
            Value = value;
            Detail = detail;
            AccessibleName = $"{Caption}: {value}. {detail}";
            _tip.SetToolTip(this, detail);
            Invalidate();
        }

        private int IconSize => Theme.Body.Height * 2;

        /// <summary>Width available for the caption; it is never shortened with "...".</summary>
        public int CaptionWidth => Compact && ShowsIcon ? Width - Padding.Horizontal - IconSize - Theme.Body.Height / 2 : Width - Padding.Horizontal;

        private int CaptionTextWidth => TextRenderer.MeasureText(Caption, Theme.SmallBold, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;

        /// <summary>A compact card leaves out its icon when the caption would not fit next to it.</summary>
        public bool ShowsIcon => !Compact || CaptionTextWidth <= Width - Padding.Horizontal - IconSize - Theme.Body.Height / 2;

        public bool CaptionFits => CaptionTextWidth <= CaptionWidth;

        private void PaintIcon(Graphics g, Rectangle circle, Palette p, Color accent)
        {
            using (var brush = new SolidBrush(Palette.Blend(accent, p.Surface, p.Mode == Services.ThemeMode.Dark ? 0.22 : 0.12)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillEllipse(brush, circle);
            }
            Draw.Glyph(g, Glyph, Theme.Icons, accent, circle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.Current;
            var g = e.Graphics;
            int h = Theme.Body.Height;
            var accent = Accent(p);
            var flags = TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

            if (Compact)
            {
                int x = Padding.Left;
                if (ShowsIcon)
                {
                    var circle = new Rectangle(Padding.Left, (Height - IconSize) / 2, IconSize, IconSize);
                    PaintIcon(g, circle, p, accent);
                    x = circle.Right + h / 2;
                }
                int captionHeight = Theme.SmallBold.Height;
                int valueHeight = Theme.Heading.Height;
                int top = (Height - captionHeight - valueHeight) / 2;
                TextRenderer.DrawText(g, Caption, Theme.SmallBold, new Rectangle(x, top, CaptionWidth, captionHeight), p.TextMuted, flags);
                TextRenderer.DrawText(g, Value, Theme.Heading, new Rectangle(x, top + captionHeight, CaptionWidth, valueHeight), p.Text, flags);
                return;
            }

            int pad = Padding.Left;
            TextRenderer.DrawText(g, Caption, Theme.SmallBold, new Rectangle(pad, pad, CaptionWidth, h + 2), p.TextMuted, flags);
            int valueTop = pad + h + h / 3;
            int valueHeight2 = Theme.StatValue.Height;
            PaintIcon(g, new Rectangle(Width - pad - IconSize, valueTop + (valueHeight2 - IconSize) / 2, IconSize, IconSize), p, accent);
            TextRenderer.DrawText(g, Value, Theme.StatValue, new Rectangle(pad, valueTop, Width - pad * 3 - IconSize, valueHeight2), p.Text, flags);
            int detailTop = valueTop + valueHeight2 + h / 4;
            TextRenderer.DrawText(g, Detail, Theme.Small, new Rectangle(pad, detailTop, Width - pad * 2, Math.Max(0, Height - detailTop - pad / 2)), p.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Tooltip drawn in the theme colours (the standard one is always white).</summary>
    public class ThemedToolTip : ToolTip
    {
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left;

        public ThemedToolTip()
        {
            OwnerDraw = true;
            Popup += OnPopup;
            Draw += OnDraw;
        }

        private static int Pad => Theme.Small.Height / 2;

        private static void OnPopup(object? sender, PopupEventArgs e)
        {
            if (sender is not ToolTip tip || e.AssociatedControl == null) return;
            string text = tip.GetToolTip(e.AssociatedControl) ?? "";
            int maxWidth = e.AssociatedControl.LogicalToDeviceUnits(320);
            var size = TextRenderer.MeasureText(text, Theme.Small, new Size(maxWidth, int.MaxValue), Flags);
            e.ToolTipSize = new Size(size.Width + Pad * 2 + 2, size.Height + Pad * 2);
        }

        private static void OnDraw(object? sender, DrawToolTipEventArgs e)
        {
            var p = Theme.Current;
            var back = p.Mode == Services.ThemeMode.Dark ? p.SurfaceAlt : p.Surface;
            using (var brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);
            using (var pen = new Pen(p.Border))
                e.Graphics.DrawRectangle(pen, new Rectangle(0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1));
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, Theme.Small, Rectangle.Inflate(e.Bounds, -Pad, -Pad), p.Text, Flags);
        }
    }
}

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// An item of a drop-down list: the code works with <see cref="Value"/>, the user reads
    /// <see cref="Text"/> (translated). Null as value means "all".
    /// </summary>
    public sealed record Choice(object? Value, string Text)
    {
        public override string ToString() => Text;
    }
}
