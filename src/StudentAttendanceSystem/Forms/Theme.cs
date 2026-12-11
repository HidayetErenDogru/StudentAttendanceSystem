using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>The colours of one theme. Every screen takes its colours from here.</summary>
    public sealed class Palette
    {
        public required ThemeMode Mode { get; init; }
        public required Color Window { get; init; }
        public required Color Surface { get; init; }
        public required Color SurfaceAlt { get; init; }
        public required Color Border { get; init; }
        public required Color Text { get; init; }
        public required Color TextMuted { get; init; }
        public required Color Primary { get; init; }
        public required Color PrimaryHover { get; init; }
        public required Color OnPrimary { get; init; }
        public required Color AccentText { get; init; }
        public required Color AccentSoft { get; init; }
        public required Color Danger { get; init; }
        public required Color DangerHover { get; init; }
        public required Color Success { get; init; }
        public required Color Warning { get; init; }
        public required Color Info { get; init; }
        public required Color Sidebar { get; init; }
        public required Color SidebarHover { get; init; }
        public required Color Input { get; init; }
        public required Color Selection { get; init; }
        public required Color PresentBack { get; init; }
        public required Color PresentFore { get; init; }
        public required Color AbsentBack { get; init; }
        public required Color AbsentFore { get; init; }
        public required Color ExcusedBack { get; init; }
        public required Color ExcusedFore { get; init; }

        /// <summary>Soft background for a message of the given kind (toasts, banners).</summary>
        public Color SoftFor(MessageKind kind) => Blend(ColorFor(kind), Surface, Mode == ThemeMode.Dark ? 0.18 : 0.10);

        public Color ColorFor(MessageKind kind) => kind switch
        {
            MessageKind.Success => Success,
            MessageKind.Warning => Warning,
            MessageKind.Error => Danger,
            _ => Info
        };

        public static Color Blend(Color top, Color bottom, double amount) => Color.FromArgb(
            (int)Math.Round(top.R * amount + bottom.R * (1 - amount)),
            (int)Math.Round(top.G * amount + bottom.G * (1 - amount)),
            (int)Math.Round(top.B * amount + bottom.B * (1 - amount)));
    }

    public enum MessageKind
    {
        Info,
        Success,
        Warning,
        Error
    }

    /// <summary>A control that paints itself from the current palette.</summary>
    public interface IThemed
    {
        void ApplyTheme(Palette palette);
    }

    /// <summary>Light and dark palettes, fonts and helpers that apply them to a window.</summary>
    public static class Theme
    {
        public static readonly Palette Light = new()
        {
            Mode = ThemeMode.Light,
            Window = Color.FromArgb(244, 246, 250),
            Surface = Color.White,
            SurfaceAlt = Color.FromArgb(248, 250, 252),
            Border = Color.FromArgb(226, 232, 240),
            Text = Color.FromArgb(15, 23, 42),
            TextMuted = Color.FromArgb(91, 104, 124),
            Primary = Color.FromArgb(79, 70, 229),
            PrimaryHover = Color.FromArgb(67, 56, 202),
            OnPrimary = Color.White,
            AccentText = Color.FromArgb(67, 56, 202),
            AccentSoft = Color.FromArgb(238, 242, 255),
            Danger = Color.FromArgb(220, 38, 38),
            DangerHover = Color.FromArgb(185, 28, 28),
            Success = Color.FromArgb(22, 163, 74),
            Warning = Color.FromArgb(217, 119, 6),
            Info = Color.FromArgb(37, 99, 235),
            Sidebar = Color.White,
            SidebarHover = Color.FromArgb(241, 245, 249),
            Input = Color.White,
            Selection = Color.FromArgb(224, 231, 255),
            PresentBack = Color.FromArgb(220, 252, 231),
            PresentFore = Color.FromArgb(22, 101, 52),
            AbsentBack = StatusColors.AbsentBack,
            AbsentFore = StatusColors.AbsentFore,
            ExcusedBack = StatusColors.ExcusedBack,
            ExcusedFore = StatusColors.ExcusedFore,
        };

        public static readonly Palette Dark = new()
        {
            Mode = ThemeMode.Dark,
            Window = Color.FromArgb(11, 17, 32),
            Surface = Color.FromArgb(17, 24, 39),
            SurfaceAlt = Color.FromArgb(24, 32, 50),
            Border = Color.FromArgb(39, 50, 68),
            Text = Color.FromArgb(229, 231, 235),
            TextMuted = Color.FromArgb(148, 163, 184),
            Primary = Color.FromArgb(79, 70, 229),
            PrimaryHover = Color.FromArgb(67, 56, 202),
            OnPrimary = Color.White,
            AccentText = Color.FromArgb(165, 180, 252),
            AccentSoft = Color.FromArgb(30, 32, 72),
            Danger = Color.FromArgb(239, 68, 68),
            DangerHover = Color.FromArgb(220, 38, 38),
            Success = Color.FromArgb(74, 222, 128),
            Warning = Color.FromArgb(251, 191, 36),
            Info = Color.FromArgb(96, 165, 250),
            Sidebar = Color.FromArgb(15, 21, 36),
            SidebarHover = Color.FromArgb(30, 38, 56),
            Input = Color.FromArgb(24, 32, 50),
            Selection = Color.FromArgb(40, 44, 92),
            PresentBack = Color.FromArgb(16, 50, 32),
            PresentFore = Color.FromArgb(134, 239, 172),
            AbsentBack = Color.FromArgb(69, 20, 28),
            AbsentFore = Color.FromArgb(252, 165, 165),
            ExcusedBack = Color.FromArgb(66, 48, 12),
            ExcusedFore = Color.FromArgb(253, 211, 77),
        };

        public static Palette Current { get; private set; } = Light;

        /// <summary>Raised after the theme changed; open windows repaint themselves.</summary>
        public static event EventHandler? Changed;

        public static void Set(ThemeMode mode)
        {
            var next = mode == ThemeMode.Dark ? Dark : Light;
            if (ReferenceEquals(next, Current)) return;
            Current = next;
            Changed?.Invoke(null, EventArgs.Empty);
        }

        // ---- fonts (points, so they follow the screen's DPI) -----------------------------------

        public static readonly Font Body = new("Segoe UI", 9.75f);
        public static readonly Font BodyBold = new("Segoe UI Semibold", 9.75f);
        public static readonly Font Small = new("Segoe UI", 8.75f);
        public static readonly Font SmallBold = new("Segoe UI Semibold", 8.75f);
        public static readonly Font Heading = new("Segoe UI Semibold", 12f);
        public static readonly Font Title = new("Segoe UI Semibold", 18f);
        public static readonly Font StatValue = new("Segoe UI Semibold", 20f);

        /// <summary>Windows icon font (Segoe Fluent Icons on Windows 11, MDL2 Assets on Windows 10).</summary>
        public static readonly Font? Icons = CreateIconFont(11f);
        public static readonly Font? IconsLarge = CreateIconFont(14f);

        private static Font? CreateIconFont(float size)
        {
            using var installed = new System.Drawing.Text.InstalledFontCollection();
            var name = new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }
                .FirstOrDefault(n => installed.Families.Any(f => f.Name == n));
            return name == null ? null : new Font(name, size);
        }

        /// <summary>The theme Windows uses for apps (read only; nothing is changed).</summary>
        public static ThemeMode SystemTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int light && light == 0 ? ThemeMode.Dark : ThemeMode.Light;
            }
            catch (Exception)
            {
                return ThemeMode.Light;
            }
        }

        // ---- applying ---------------------------------------------------------------------------

        /// <summary>Colours a window and everything in it. Labels and panels inherit the form colours.</summary>
        public static void Apply(Control root)
        {
            var p = Current;
            if (root is Form form)
            {
                form.BackColor = p.Window;
                form.ForeColor = p.Text;
                ApplyTitleBar(form);
            }
            ApplyTree(root, p);
            root.Invalidate(true);
        }

        private static void ApplyTree(Control control, Palette p)
        {
            switch (control)
            {
                case IThemed themed:
                    themed.ApplyTheme(p);
                    break;
                case TextBox box:
                    box.BackColor = p.Input;
                    box.ForeColor = p.Text;
                    break;
                case DateTimePicker picker:
                    picker.CalendarMonthBackground = p.Surface;
                    picker.CalendarForeColor = p.Text;
                    picker.CalendarTitleBackColor = p.Primary;
                    picker.CalendarTitleForeColor = p.OnPrimary;
                    break;
            }

            if (HasScrollBars(control))
            {
                // Also when the window is created later (pages, grids and drop-downs create their handles lazily).
                control.HandleCreated -= ScrollOwner_HandleCreated;
                control.HandleCreated += ScrollOwner_HandleCreated;
                ApplyScrollBars(control);
            }

            foreach (Control child in control.Controls)
                ApplyTree(child, p);
        }

        private static bool HasScrollBars(Control control) =>
            control is ScrollBar or DataGridView or ComboBox or ListBox or TextBoxBase
            || control is ScrollableControl { AutoScroll: true };

        private static void ScrollOwner_HandleCreated(object? sender, EventArgs e)
        {
            if (sender is Control control) ApplyScrollBars(control);
        }

        /// <summary>
        /// Dark or light scroll bars: uses the window theme Windows itself uses for dark Explorer
        /// windows, for this window only (no system setting is changed). Ignored where unsupported.
        /// </summary>
        private static void ApplyScrollBars(Control control)
        {
            if (!control.IsHandleCreated) return;
            try
            {
                _ = SetWindowTheme(control.Handle, Current.Mode == ThemeMode.Dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Classic theme: keep the default scroll bars.
            }
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

        /// <summary>Dark or light window title bar (Windows 10 2004+ / Windows 11; ignored elsewhere).</summary>
        public static void ApplyTitleBar(Form form)
        {
            if (!form.IsHandleCreated) return;
            int dark = Current.Mode == ThemeMode.Dark ? 1 : 0;
            try
            {
                _ = DwmSetWindowAttribute(form.Handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Older Windows: keep the default title bar.
            }
        }

        private const int DwmUseImmersiveDarkMode = 20;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }

    /// <summary>Glyphs of the Windows icon font used in the interface.</summary>
    public static class Glyphs
    {
        public const string Dashboard = "";
        public const string Students = "";
        public const string Courses = "";
        public const string Enrollments = "";
        public const string Attendance = "";
        public const string History = "";
        public const string Sun = "";
        public const string Moon = "";
        public const string Globe = "\uE774";
        public const string Search = "";
        public const string Add = "";
        public const string Save = "";
        public const string Delete = "";
        public const string Refresh = "";
        public const string Close = "";
        public const string Info = "";
        public const string Warning = "";
        public const string Error = "";
        public const string Success = "";
        public const string Message = "";
        public const string Alert = "";
        public const string Calendar = "";
        public const string Chart = "";
        public const string ChevronDown = "";
        public const string User = "\uE77B";
        public const string Lock = "\uE72E";
        public const string Key = "\uE8D7";
        public const string Backup = "\uE777";
        public const string Notifications = "\uE715";
        public const string Reports = "\uE9F9";
        public const string SignOut = "\uE7E8";
        public const string Users = "\uE716";
        public const string AuditLog = "\uE9D9";

        public static string For(MessageKind kind) => kind switch
        {
            MessageKind.Success => Success,
            MessageKind.Warning => Warning,
            MessageKind.Error => Error,
            _ => Info
        };
    }
}
