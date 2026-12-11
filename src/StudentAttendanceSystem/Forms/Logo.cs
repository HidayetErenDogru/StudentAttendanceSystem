using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// The application's logo: a calendar page with a check mark on an indigo tile. It is drawn
    /// as vector shapes, so the same code gives the sidebar logo at any DPI and the Windows icon
    /// (Resources/app.ico is generated from it).
    /// </summary>
    public static class Logo
    {
        public static readonly Color Top = Color.FromArgb(99, 102, 241);
        public static readonly Color Bottom = Color.FromArgb(67, 56, 202);
        public static readonly Color Accent = Color.FromArgb(16, 185, 129);

        /// <summary>Draws the logo in a square of <paramref name="size"/> pixels at <paramref name="x"/>, <paramref name="y"/>.</summary>
        public static void Paint(Graphics g, float x, float y, float size)
        {
            var oldMode = g.SmoothingMode;
            var oldOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float s = size / 64f; // designed on a 64 x 64 grid

            // Tile
            var tile = new RectangleF(x, y, size, size);
            using (var path = RoundedRect(tile, 14 * s))
            using (var brush = new LinearGradientBrush(new PointF(x, y), new PointF(x + size, y + size), Top, Bottom))
                g.FillPath(brush, path);

            // Calendar page
            var page = new RectangleF(x + 14 * s, y + 17 * s, 36 * s, 33 * s);
            using (var path = RoundedRect(page, 5 * s))
            using (var white = new SolidBrush(Color.White))
                g.FillPath(white, path);
            // Header band of the page
            using (var band = new SolidBrush(Color.FromArgb(224, 231, 255)))
            using (var clip = RoundedRect(page, 5 * s))
            {
                var state = g.Save();
                g.SetClip(clip);
                g.FillRectangle(band, page.X, page.Y, page.Width, 8 * s);
                g.Restore(state);
            }
            // Binder rings
            using (var ring = new Pen(Color.White, Math.Max(1f, 3.4f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(ring, x + 23 * s, y + 12 * s, x + 23 * s, y + 20 * s);
                g.DrawLine(ring, x + 41 * s, y + 12 * s, x + 41 * s, y + 20 * s);
            }
            // Check mark
            using (var check = new Pen(Accent, Math.Max(1.4f, 5f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(check, new[]
                {
                    new PointF(x + 23 * s, y + 35.5f * s),
                    new PointF(x + 29.5f * s, y + 42 * s),
                    new PointF(x + 41.5f * s, y + 29.5f * s)
                });

            g.SmoothingMode = oldMode;
            g.PixelOffsetMode = oldOffset;
        }

        public static Bitmap Render(int size)
        {
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.Transparent);
            Paint(g, 0, 0, size);
            return bmp;
        }

        /// <summary>The icon embedded in the program (the same as the .exe icon); null if it is missing.</summary>
        public static Icon? LoadIcon()
        {
            using var stream = typeof(Logo).Assembly.GetManifestResourceStream("StudentAttendanceSystem.app.ico");
            return stream == null ? null : new Icon(stream);
        }

        /// <summary>Writes a Windows .ico file with PNG images of the given sizes (used to create Resources/app.ico).</summary>
        public static void WriteIcon(Stream output, params int[] sizes)
        {
            var images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                using var bmp = Render(sizes[i]);
                using var png = new MemoryStream();
                bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                images[i] = png.ToArray();
            }

            using var w = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
            w.Write((short)0);            // reserved
            w.Write((short)1);            // type: icon
            w.Write((short)sizes.Length); // number of images
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); // width (0 means 256)
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); // height
                w.Write((byte)0);   // colours in palette
                w.Write((byte)0);   // reserved
                w.Write((short)1);  // colour planes
                w.Write((short)32); // bits per pixel
                w.Write(images[i].Length);
                w.Write(offset);
                offset += images[i].Length;
            }
            foreach (var image in images) w.Write(image);
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Shows the logo at the control's size (it scales with the DPI like any control).</summary>
    public class LogoBox : System.Windows.Forms.Control
    {
        public LogoBox()
        {
            SetStyle(System.Windows.Forms.ControlStyles.AllPaintingInWmPaint | System.Windows.Forms.ControlStyles.OptimizedDoubleBuffer
                     | System.Windows.Forms.ControlStyles.ResizeRedraw | System.Windows.Forms.ControlStyles.UserPaint
                     | System.Windows.Forms.ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            AccessibleName = L.T("Student Attendance Management System logo");
            AccessibleRole = System.Windows.Forms.AccessibleRole.Graphic;
        }

        protected override void OnPaint(System.Windows.Forms.PaintEventArgs e)
        {
            base.OnPaint(e);
            int size = Math.Min(Width, Height);
            Logo.Paint(e.Graphics, (Width - size) / 2f, (Height - size) / 2f, size);
        }
    }
}
