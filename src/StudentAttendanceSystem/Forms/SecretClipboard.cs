using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Where copied data goes: the Windows clipboard, or a fake in tests.</summary>
    public interface IClipboardTarget
    {
        void SetDataObject(DataObject data);

        /// <summary>The text on the clipboard, or null when it holds no text.</summary>
        string? GetText();

        void Clear();
    }

    /// <summary>The Windows clipboard. A copy stays after the program exits, so it can still be pasted.</summary>
    public sealed class WindowsClipboard : IClipboardTarget
    {
        public void SetDataObject(DataObject data) => Clipboard.SetDataObject(data, copy: true, retryTimes: 5, retryDelay: 100);

        public string? GetText() =>
            Clipboard.ContainsText(TextDataFormat.UnicodeText) ? Clipboard.GetText(TextDataFormat.UnicodeText) : null;

        public void Clear() => Clipboard.Clear();
    }

    /// <summary>
    /// Copies secrets: the database recovery key, recovery codes and temporary passwords. Windows is
    /// told to keep them out of the clipboard history (Win+V) and not to sync them to the user's
    /// other devices, and the clipboard is cleared after <see cref="ClearAfter"/> unless something
    /// else was copied in the meantime.
    /// </summary>
    public sealed class SecretClipboard
    {
        /// <summary>Any data in this format keeps the whole copy out of clipboard history and cloud clipboard.</summary>
        public const string ExcludeFromMonitorFormat = "ExcludeClipboardContentFromMonitorProcessing";

        /// <summary>A DWORD 0 in this format: not stored in the clipboard history.</summary>
        public const string HistoryFormat = "CanIncludeInClipboardHistory";

        /// <summary>A DWORD 0 in this format: not uploaded to the cloud clipboard.</summary>
        public const string CloudFormat = "CanUploadToCloudClipboard";

        public static readonly TimeSpan ClearAfter = TimeSpan.FromSeconds(60);

        /// <summary>A clipboard held by another program is tried again this often, this many times.</summary>
        public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(5);
        public const int MaxClearAttempts = 3;

        private readonly IClipboardTarget _target;
        private readonly Action<TimeSpan, Action> _schedule;
        private string? _lastCopied;

        public SecretClipboard(IClipboardTarget target, Action<TimeSpan, Action> schedule)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        }

        /// <summary>The one the windows use. Tests replace it, so they never touch the real clipboard.</summary>
        public static SecretClipboard Current { get; set; } = CreateDefault();

        private static SecretClipboard CreateDefault()
        {
            var clipboard = new SecretClipboard(new WindowsClipboard(), ScheduleOnUiThread);
            // A secret that is still on the clipboard does not outlive the program.
            Application.ApplicationExit += (s, e) => clipboard.ClearLastCopy();
            return clipboard;
        }

        /// <summary>Runs the action once after the delay, on the thread that asked (the UI thread).</summary>
        private static void ScheduleOnUiThread(TimeSpan delay, Action action)
        {
            var timer = new System.Windows.Forms.Timer { Interval = (int)delay.TotalMilliseconds };
            timer.Tick += (s, e) =>
            {
                timer.Dispose();
                action();
            };
            timer.Start();
        }

        /// <summary>The text and the formats that keep it private.</summary>
        public static DataObject CreateData(string secret)
        {
            ArgumentException.ThrowIfNullOrEmpty(secret);
            var data = new DataObject();
            data.SetText(secret, TextDataFormat.UnicodeText);
            // A stream reaches the clipboard as its raw bytes: here a DWORD 0.
            data.SetData(ExcludeFromMonitorFormat, false, Dword(0));
            data.SetData(HistoryFormat, false, Dword(0));
            data.SetData(CloudFormat, false, Dword(0));
            return data;
        }

        private static MemoryStream Dword(int value) => new(BitConverter.GetBytes(value));

        public void Copy(string secret)
        {
            _target.SetDataObject(CreateData(secret));
            _lastCopied = secret;
            _schedule(ClearAfter, () => ClearIfStill(secret, attempt: 1));
        }

        /// <summary>Clears the clipboard now if it still holds the last secret copied.</summary>
        public void ClearLastCopy()
        {
            if (_lastCopied is string secret) ClearIfStill(secret, attempt: MaxClearAttempts);
        }

        private void ClearIfStill(string secret, int attempt)
        {
            try
            {
                if (_target.GetText() == secret) _target.Clear();
                if (_lastCopied == secret) _lastCopied = null;
            }
            catch (ExternalException)
            {
                // Another program has the clipboard open right now: try again shortly. After the last
                // attempt the copy stays (it is still kept out of the history and the cloud); the timer
                // must not end in an error window.
                if (attempt < MaxClearAttempts)
                    _schedule(RetryAfter, () => ClearIfStill(secret, attempt + 1));
            }
        }

        /// <summary>
        /// Makes a box that shows a secret copy it only through <see cref="Current"/>: Ctrl+C and
        /// Ctrl+Insert copy the whole secret privately, and the standard edit menu (which would copy
        /// it without protection) is turned off.
        /// </summary>
        public static void Protect(TextBox box, Func<string> secret)
        {
            ArgumentNullException.ThrowIfNull(box);
            ArgumentNullException.ThrowIfNull(secret);
            box.ShortcutsEnabled = false;
            box.KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode is Keys.C or Keys.Insert)
                {
                    Current.Copy(secret());
                    e.Handled = e.SuppressKeyPress = true;
                }
            };
        }
    }
}
