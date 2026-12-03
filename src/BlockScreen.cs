using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YandexGamesGuard
{
    /// <summary>
    /// Full screen, always-on-top, loud "close the game" screen — one form per monitor.
    ///
    /// Design decisions that matter:
    ///
    ///  * <b>The child must be able to comply.</b> The overlay covers the screen, so it carries
    ///    its own controls: "Игра закрыта — проверить" re-checks for real, and "Свернуть на
    ///    20 секунд" hides everything so the tab can actually be closed. A screen that only
    ///    traps the child would just teach them to hunt for the kill switch.
    ///  * <b>No focus fights.</b> Earlier versions re-activated the overlay on deactivate, which
    ///    made two monitors bounce focus forever and froze the UI thread. Topmost order is
    ///    re-asserted with SetWindowPos instead, which cannot loop.
    ///  * <b>Sound is generated at runtime</b> so the program stays a single file.
    /// </summary>
    internal sealed class BlockScreen : IDisposable
    {
        private readonly List<AlertOverlay> _overlays = new List<AlertOverlay>();
        private readonly Timer _pulse = new Timer();
        private readonly Timer _topmost = new Timer();
        private readonly Timer _snoozeTimer = new Timer();
        private readonly string _wavPath;
        private int _pulsePhase;
        private bool _disposed;
        private bool _snoozed;

        public event EventHandler VerifyRequested;
        public event EventHandler UnlockRequested;
        public event EventHandler SnoozeRequested;

        public BlockScreen(string message, string hint)
        {
            _wavPath = SoundFactory.EnsureAlarmWav();

            Screen primary = Screen.PrimaryScreen;
            foreach (Screen screen in Screen.AllScreens)
            {
                bool isPrimary = primary != null && screen.DeviceName == primary.DeviceName;
                var overlay = new AlertOverlay(screen, message, hint, isPrimary);
                overlay.Verify += delegate { Raise(VerifyRequested); };
                overlay.Snooze += delegate { Raise(SnoozeRequested); };
                overlay.Unlock += delegate { Raise(UnlockRequested); };
                _overlays.Add(overlay);
            }

            _pulse.Interval = 700;
            _pulse.Tick += delegate { Animate(); };

            _topmost.Interval = 1000;
            _topmost.Tick += delegate { EnforceTopmost(); };

            _snoozeTimer.Interval = 20000;
            _snoozeTimer.Tick += delegate { WakeFromSnooze(); };
        }

        private static void Raise(EventHandler handler)
        {
            if (handler != null)
                handler(null, EventArgs.Empty);
        }

        public void Show()
        {
            foreach (AlertOverlay overlay in _overlays)
            {
                overlay.Show();
            }

            if (_overlays.Count > 0 && !_overlays[0].IsDisposed)
                _overlays[0].Activate();

            EnforceTopmost();
            StartNoise();
            _pulse.Start();
            _topmost.Start();
            SoundFactory.Speak("Закрой игру. Закрой игру немедленно.");
        }

        public void RequestVerify()
        {
            Raise(VerifyRequested);
        }

        public void RequestUnlock()
        {
            Raise(UnlockRequested);
        }

        public void RequestSnooze()
        {
            Raise(SnoozeRequested);
        }

        /// <summary>Hide for 20 seconds so the browser can actually be reached.</summary>
        public void Snooze()
        {
            if (_snoozed)
                return;

            _snoozed = true;
            StopNoise();
            _pulse.Stop();
            _topmost.Stop();

            foreach (AlertOverlay overlay in _overlays)
            {
                if (!overlay.IsDisposed)
                    overlay.Hide();
            }

            _snoozeTimer.Start();
        }

        private void WakeFromSnooze()
        {
            _snoozeTimer.Stop();
            _snoozed = false;

            foreach (AlertOverlay overlay in _overlays)
            {
                if (!overlay.IsDisposed)
                    overlay.Show();
            }

            EnforceTopmost();
            StartNoise();
            _pulse.Start();
            _topmost.Start();
        }

        public void ShowMessage(string text)
        {
            foreach (AlertOverlay overlay in _overlays)
            {
                if (!overlay.IsDisposed)
                    overlay.ShowFeedback(text);
            }
        }

        private void StartNoise()
        {
            try
            {
                if (!string.IsNullOrEmpty(_wavPath))
                    Native.PlayWaveLoop(_wavPath);
            }
            catch
            {
            }
        }

        private void StopNoise()
        {
            try
            {
                Native.StopSound();
            }
            catch
            {
            }
        }

        private void Animate()
        {
            _pulsePhase++;
            bool bright = (_pulsePhase % 2) == 0;
            foreach (AlertOverlay overlay in _overlays)
            {
                if (!overlay.IsDisposed)
                    overlay.SetAlert(bright);
            }
        }

        private void EnforceTopmost()
        {
            foreach (AlertOverlay overlay in _overlays)
            {
                if (overlay.IsDisposed || !overlay.Visible)
                    continue;
                try
                {
                    Native.SetWindowPos(overlay.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
                }
                catch
                {
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _pulse.Stop();
            _topmost.Stop();
            _snoozeTimer.Stop();
            _pulse.Dispose();
            _topmost.Dispose();
            _snoozeTimer.Dispose();
            StopNoise();

            foreach (AlertOverlay overlay in _overlays)
            {
                try
                {
                    overlay.AllowClose = true;
                    overlay.Close();
                    overlay.Dispose();
                }
                catch
                {
                }
            }
            _overlays.Clear();
        }
    }

    /// <summary>One monitor sized overlay. The primary screen also carries the buttons.</summary>
    internal sealed class AlertOverlay : Form
    {
        private readonly string _message;
        private readonly string _hint;
        private readonly bool _primary;
        private bool _bright = true;
        private int _tick;
        private string _feedback = string.Empty;

        public event EventHandler Verify;
        public event EventHandler Snooze;
        public event EventHandler Unlock;

        public bool AllowClose;

        public AlertOverlay(Screen screen, string message, string hint, bool primary)
        {
            _message = message;
            _hint = hint;
            _primary = primary;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = screen.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "Yandex Games Guard";

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            if (primary)
                BuildControls();
        }

        private void BuildControls()
        {
            const int buttonHeight = 56;
            const int gap = 14;

            var verify = MakeButton("Игра закрыта — проверить", 330, buttonHeight,
                Color.White, Color.FromArgb(140, 0, 0));
            verify.Font = new Font("Segoe UI Semibold", 13f);
            verify.Click += delegate { if (Verify != null) Verify(this, EventArgs.Empty); };

            var snooze = MakeButton("Свернуть на 20 с", 210, buttonHeight,
                Color.FromArgb(52, 52, 56), Color.White);
            snooze.Click += delegate { if (Snooze != null) Snooze(this, EventArgs.Empty); };

            var unlock = MakeButton("Это родитель", 180, buttonHeight,
                Color.FromArgb(30, 30, 34), Color.FromArgb(225, 225, 225));
            unlock.Click += delegate { if (Unlock != null) Unlock(this, EventArgs.Empty); };

            Controls.Add(verify);
            Controls.Add(snooze);
            Controls.Add(unlock);

            EventHandler layout = delegate
            {
                int total = verify.Width + snooze.Width + unlock.Width + gap * 2;
                int left = Math.Max(16, (ClientSize.Width - total) / 2);
                int top = Math.Max(16, ClientSize.Height - 44 - buttonHeight);
                verify.Location = new Point(left, top);
                snooze.Location = new Point(left + verify.Width + gap, top);
                unlock.Location = new Point(left + verify.Width + gap + snooze.Width + gap, top);
            };

            Resize += layout;
            layout(this, EventArgs.Empty);
        }

        private static Button MakeButton(string text, int width, int height, Color back, Color fore)
        {
            var button = new Button
            {
                Text = text,
                Size = new Size(width, height),
                BackColor = back,
                ForeColor = fore,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11f),
                TabStop = false
            };
            button.FlatAppearance.BorderColor = Color.FromArgb(120, 120, 125);
            button.FlatAppearance.BorderSize = back == Color.White ? 0 : 1;
            return button;
        }

        public void ShowFeedback(string text)
        {
            _feedback = text ?? string.Empty;
            Invalidate();

            var timer = new Timer { Interval = 5000 };
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                _feedback = string.Empty;
                if (!IsDisposed)
                    Invalidate();
            };
            timer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = Screen.FromControl(this).Bounds;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        }

        public void SetAlert(bool bright)
        {
            _bright = bright;
            _tick++;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle bounds = ClientRectangle;
            Color back = _bright ? Color.FromArgb(160, 0, 0) : Color.FromArgb(16, 0, 0);
            Color accent = _bright ? Color.White : Color.FromArgb(255, 80, 80);

            using (var brush = new SolidBrush(back))
                g.FillRectangle(brush, bounds);

            DrawStripes(g, bounds);

            int centerY = bounds.Height / 2;
            int titleHeight = (int)(bounds.Height * 0.19f);

            using (var titleFont = new Font("Segoe UI", Math.Max(30f, bounds.Height / 7.5f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var subFont = new Font("Segoe UI", Math.Max(15f, bounds.Height / 28f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var hintFont = new Font("Segoe UI", Math.Max(12f, bounds.Height / 46f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var titleBrush = new SolidBrush(accent))
            using (var textBrush = new SolidBrush(Color.White))
            using (var hintBrush = new SolidBrush(Color.FromArgb(215, 215, 215)))
            using (var feedbackBrush = new SolidBrush(Color.FromArgb(255, 235, 100)))
            {
                var titleRect = new Rectangle(0, centerY - titleHeight - 40, bounds.Width, titleHeight);
                var subRect = new Rectangle(0, titleRect.Bottom + 8, bounds.Width, (int)(bounds.Height * 0.09f));
                var feedbackRect = new Rectangle(0, subRect.Bottom, bounds.Width, (int)(bounds.Height * 0.07f));
                var hintRect = new Rectangle(0, bounds.Height - 130, bounds.Width, 36);

                DrawCentered(g, "ЗАКРОЙ ИГРУ!", titleFont, titleBrush, titleRect);
                DrawCentered(g, _message, subFont, textBrush, subRect);

                if (!string.IsNullOrEmpty(_feedback))
                    DrawCentered(g, _feedback, subFont, feedbackBrush, feedbackRect);

                if (_primary)
                    DrawCentered(g, _hint, hintFont, hintBrush, hintRect);
            }
        }

        private void DrawStripes(Graphics g, Rectangle bounds)
        {
            int stripe = 46;
            int offset = (_tick * 12) % (stripe * 2);
            using (var stripeBrush = new SolidBrush(_bright ? Color.FromArgb(255, 215, 0) : Color.FromArgb(85, 66, 0)))
            {
                for (int x = -bounds.Height + offset; x < bounds.Width + bounds.Height; x += stripe * 2)
                {
                    Point[] top =
                    {
                        new Point(x, 0),
                        new Point(x + stripe, 0),
                        new Point(x + stripe + 16, 16),
                        new Point(x + 16, 16)
                    };
                    g.FillPolygon(stripeBrush, top);
                    Point[] bottom =
                    {
                        new Point(x, bounds.Height - 16),
                        new Point(x + stripe, bounds.Height - 16),
                        new Point(x + stripe + 16, bounds.Height),
                        new Point(x + 16, bounds.Height)
                    };
                    g.FillPolygon(stripeBrush, bottom);
                }
            }
        }

        private static void DrawCentered(Graphics g, string text, Font font, Brush brush, Rectangle rect)
        {
            if (string.IsNullOrEmpty(text))
                return;

            using (var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter
            })
            using (var shadowBrush = new SolidBrush(Color.FromArgb(140, 0, 0, 0)))
            {
                var shadowRect = new Rectangle(rect.X + 3, rect.Y + 3, rect.Width, rect.Height);
                g.DrawString(text, font, shadowBrush, shadowRect, format);
                g.DrawString(text, font, brush, rect, format);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
                return true;
            if ((keyData & Keys.Alt) == Keys.Alt && (keyData & Keys.F4) == Keys.F4)
                return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        // No OnDeactivate override: two overlays re-activating each other deadlocks the UI
        // thread. Z-order is maintained by BlockScreen.EnforceTopmost instead.
    }
}
