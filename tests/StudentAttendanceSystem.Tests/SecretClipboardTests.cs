using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Forms;
using Xunit;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Regression (audit O1): the database recovery key, recovery codes and temporary passwords were
/// copied with Clipboard.SetText, so Windows kept them in the clipboard history (Win+V) and could
/// sync them to the user's other devices. The tests use a fake clipboard and never touch the real one.
/// </summary>
public class SecretClipboardTests : IDisposable
{
    private readonly SecretClipboard _previous = SecretClipboard.Current;
    private readonly FakeClipboard _clipboard = new();
    private readonly List<(TimeSpan Delay, Action Run)> _scheduled = new();

    public SecretClipboardTests() =>
        SecretClipboard.Current = new SecretClipboard(_clipboard, (delay, action) => _scheduled.Add((delay, action)));

    public void Dispose() => SecretClipboard.Current = _previous;

    private sealed class FakeClipboard : IClipboardTarget
    {
        public DataObject? Data { get; private set; }
        public string? Text { get; set; }
        public int Clears { get; private set; }
        public int BusyReads { get; set; }

        public void SetDataObject(DataObject data)
        {
            Data = data;
            Text = data.GetText(TextDataFormat.UnicodeText);
        }

        public string? GetText()
        {
            if (BusyReads > 0)
            {
                BusyReads--;
                throw new ExternalException("Requested Clipboard operation did not succeed.");
            }
            return Text;
        }

        public void Clear()
        {
            Clears++;
            Text = null;
            Data = null;
        }
    }

    // ---- what reaches Windows --------------------------------------------------------------------

    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr hMem);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref ComTypes.STGMEDIUM medium);

    /// <summary>
    /// The bytes Windows receives for a format: the data object is asked through its COM interface,
    /// exactly as the clipboard asks it, so this checks the conversion and not only what was stored.
    /// </summary>
    private static byte[] NativeBytes(DataObject data, string format)
    {
        var request = new ComTypes.FORMATETC
        {
            cfFormat = unchecked((short)DataFormats.GetFormat(format).Id),
            dwAspect = ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            tymed = ComTypes.TYMED.TYMED_HGLOBAL
        };
        ((ComTypes.IDataObject)data).GetData(ref request, out var medium);
        try
        {
            IntPtr pointer = GlobalLock(medium.unionmember);
            try
            {
                var bytes = new byte[(int)GlobalSize(medium.unionmember)];
                Marshal.Copy(pointer, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { GlobalUnlock(medium.unionmember); }
        }
        finally { ReleaseStgMedium(ref medium); }
    }

    /// <summary>A DWORD 0 (Windows may round the block up; a serialized object would be far longer and not zero).</summary>
    private static void AssertDwordZero(DataObject data, string format)
    {
        byte[] bytes = NativeBytes(data, format);
        Assert.InRange(bytes.Length, 4, 16);
        Assert.All(bytes.Take(4), b => Assert.Equal(0, b));
    }

    [Fact]
    public void A_copied_secret_is_kept_out_of_the_clipboard_history_and_the_cloud_clipboard()
    {
        Sta.Run(() =>
        {
            var data = SecretClipboard.CreateData("ABCDE-FGHJK-MNPQR");

            Assert.Equal("ABCDE-FGHJK-MNPQR", data.GetText(TextDataFormat.UnicodeText));
            AssertDwordZero(data, SecretClipboard.HistoryFormat);
            AssertDwordZero(data, SecretClipboard.CloudFormat);
            AssertDwordZero(data, SecretClipboard.ExcludeFromMonitorFormat);
        });
    }

    // ---- clearing ----------------------------------------------------------------------------------

    [Fact]
    public void The_clipboard_is_cleared_after_a_minute_unless_something_else_was_copied()
    {
        SecretClipboard.Current.Copy("FIRST-SECRET");
        var first = Assert.Single(_scheduled);
        Assert.Equal(TimeSpan.FromSeconds(60), first.Delay);
        first.Run();
        Assert.Null(_clipboard.Text);
        Assert.Equal(1, _clipboard.Clears);

        _scheduled.Clear();
        SecretClipboard.Current.Copy("SECOND-SECRET");
        _clipboard.Text = "copied by the user later";
        Assert.Single(_scheduled).Run();
        Assert.Equal("copied by the user later", _clipboard.Text);
        Assert.Equal(1, _clipboard.Clears);
    }

    [Fact]
    public void A_clipboard_held_by_another_program_is_tried_again_and_never_ends_in_an_error()
    {
        SecretClipboard.Current.Copy("BUSY-SECRET");
        _clipboard.BusyReads = 1;
        _scheduled[0].Run();
        Assert.Equal(2, _scheduled.Count);
        Assert.Equal(SecretClipboard.RetryAfter, _scheduled[1].Delay);
        _scheduled[1].Run();
        Assert.Null(_clipboard.Text);

        _scheduled.Clear();
        SecretClipboard.Current.Copy("ALWAYS-BUSY");
        _clipboard.BusyReads = SecretClipboard.MaxClearAttempts;
        for (int i = 0; i < _scheduled.Count; i++) _scheduled[i].Run();     // runs the retries as they are added
        Assert.Equal(SecretClipboard.MaxClearAttempts, _scheduled.Count);
        Assert.Equal("ALWAYS-BUSY", _clipboard.Text);                        // given up quietly
    }

    [Fact]
    public void The_last_secret_is_cleared_when_the_program_exits()
    {
        SecretClipboard.Current.Copy("EXIT-SECRET");
        SecretClipboard.Current.ClearLastCopy();
        Assert.Null(_clipboard.Text);

        _clipboard.Text = "the user's own text";
        SecretClipboard.Current.ClearLastCopy();
        Assert.Equal("the user's own text", _clipboard.Text);
    }

    // ---- the windows that show secrets ---------------------------------------------------------------

    private static T Shown<T>(T form) where T : Form
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new System.Drawing.Point(-30000, -30000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        return form;
    }

    private static void PressCtrlC(TextBox box) =>
        typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(box, [new KeyEventArgs(Keys.Control | Keys.C)]);

    [Fact]
    public void Recovery_key_and_recovery_code_windows_copy_only_privately()
    {
        Sta.Run(() =>
        {
            string key = DatabaseKey.ToRecoveryKey(DatabaseKey.Generate());
            using (var form = Shown(new DatabaseRecoveryKeyForm(key, firstTime: true)))
            {
                form.CopyButton.PerformClick();
                Assert.Equal(key, _clipboard.Text);
                AssertDwordZero(_clipboard.Data!, SecretClipboard.HistoryFormat);

                // The box shows the key on two lines; Ctrl+C copies the key itself, privately, and the
                // standard edit menu (which would copy it unprotected) is off.
                Assert.False(form.KeyBox.ShortcutsEnabled);
                _clipboard.Clear();
                PressCtrlC(form.KeyBox);
                Assert.Equal(key, _clipboard.Text);
            }

            using (var form = Shown(new RecoveryCodeForm("ABCDE-FGHJK-MNPQR-STUVW")))
            {
                _clipboard.Clear();
                form.CopyButton.PerformClick();
                Assert.Equal("ABCDE-FGHJK-MNPQR-STUVW", _clipboard.Text);
                AssertDwordZero(_clipboard.Data!, SecretClipboard.CloudFormat);
                Assert.False(form.CodeBox.ShortcutsEnabled);
                _clipboard.Clear();
                PressCtrlC(form.CodeBox);
                Assert.Equal("ABCDE-FGHJK-MNPQR-STUVW", _clipboard.Text);
                form.Stored.Checked = true;
                form.ContinueButton.PerformClick();
            }
        });
    }
}
