using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace YandexGamesGuard
{
    /// <summary>
    /// The parent's window: current state, settings, history snapshot and manual controls.
    /// Deliberately plain WinForms so it starts fast and needs no runtime beyond .NET Framework.
    /// </summary>
    internal sealed class ControlPanel : Form
    {
        private readonly GuardEngine _engine;
        private GuardSettings _settings;
        private Action _quitAction;

        private Label _stateLabel;
        private Label _detailLabel;
        private Label _browsersLabel;
        private ListBox _browsersList;
        private ListView _logView;
        private CheckBox _enabledBox;
        private CheckBox _speakBox;
        private CheckBox _startupBox;
        private ComboBox _gameActionBox;
        private NumericUpDown _pollBox;
        private NumericUpDown _graceBox;
        private TextBox _messageBox;
        private TextBox _pinBox;
        private Button _testButton;
        private Button _pauseButton;
        private Button _openLogButton;
        private NotifyIcon _tray;
        private bool _allowClose;

        public ControlPanel(GuardEngine engine, GuardSettings settings, Action quitAction)
        {
            _engine = engine;
            _settings = settings;
            _quitAction = quitAction;

            Text = "Yandex Games Guard — сторож Яндекс Игр";
            ClientSize = new Size(720, 640);
            MinimumSize = new Size(720, 640);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 248);

            BuildUi();
            WireEvents();
            LoadSettingsIntoUi();
            BuildTray();

            Log.Written += OnLogWritten;
        }

        private void BuildUi()
        {
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 92,
                BackColor = Color.FromArgb(24, 26, 32)
            };

            _stateLabel = new Label
            {
                Text = "Ожидание",
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 16f),
                AutoSize = true,
                Location = new Point(18, 14)
            };

            _detailLabel = new Label
            {
                Text = "Сторож ещё не запущен",
                ForeColor = Color.FromArgb(190, 195, 205),
                AutoSize = true,
                Location = new Point(20, 50)
            };

            _browsersLabel = new Label
            {
                Text = "История браузеров: поиск...",
                ForeColor = Color.FromArgb(150, 156, 168),
                AutoSize = true,
                Location = new Point(20, 70)
            };

            header.Controls.Add(_stateLabel);
            header.Controls.Add(_detailLabel);
            header.Controls.Add(_browsersLabel);

            var tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(14, 6)
            };

            tabs.TabPages.Add(BuildMainTab());
            tabs.TabPages.Add(BuildSettingsTab());
            tabs.TabPages.Add(BuildLogTab());

            Controls.Add(tabs);
            Controls.Add(header);
        }

        private TabPage BuildMainTab()
        {
            var page = new TabPage("Главное") { BackColor = Color.White };

            var info = new Label
            {
                Text = "Сторож смотрит на открытые окна Yandex Browser и на историю посещений.\n" +
                       "Как только открывается страница Яндекс Игр — на всех экранах поднимается\n" +
                       "громкое сообщение. Оно исчезает, когда вкладка с игрой закрыта.",
                Location = new Point(18, 18),
                Size = new Size(660, 70)
            };

            _testButton = new Button
            {
                Text = "Проверить блокировку (8 секунд)",
                Location = new Point(18, 96),
                Size = new Size(280, 38)
            };

            _pauseButton = new Button
            {
                Text = "Пауза на 15 минут",
                Location = new Point(310, 96),
                Size = new Size(200, 38)
            };

            _openLogButton = new Button
            {
                Text = "Открыть журнал",
                Location = new Point(522, 96),
                Size = new Size(160, 38)
            };

            var browsersTitle = new Label
            {
                Text = "Найденные профили браузеров:",
                Location = new Point(18, 152),
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 10f)
            };

            _browsersList = new ListBox
            {
                Location = new Point(18, 178),
                Size = new Size(664, 140),
                Font = new Font("Consolas", 9f),
                IntegralHeight = false
            };

            RefreshBrowserList();

            var diagnostics = new Button
            {
                Text = "Диагностика",
                Location = new Point(18, 328),
                Size = new Size(160, 32)
            };
            diagnostics.Click += delegate { RunDiagnostics(); };

            var hint = new Label
            {
                Text = "Подсказка: чтобы сторож работал без окна, поставьте галочку «Запускать при входе»\n" +
                       "и закройте это окно — он останется в трее.",
                Location = new Point(18, 372),
                Size = new Size(664, 44),
                ForeColor = Color.FromArgb(90, 96, 108)
            };

            page.Controls.Add(info);
            page.Controls.Add(_testButton);
            page.Controls.Add(_pauseButton);
            page.Controls.Add(_openLogButton);
            page.Controls.Add(browsersTitle);
            page.Controls.Add(_browsersList);
            page.Controls.Add(diagnostics);
            page.Controls.Add(hint);
            return page;
        }

        /// <summary>Shows what the guard currently sees, so a parent can troubleshoot alone.</summary>
        private void RunDiagnostics()
        {
            var report = new System.Text.StringBuilder();
            report.AppendLine("Открытые окна браузеров:");
            List<string> titles = WindowWatcher.GetBrowserWindowTitles();
            if (titles.Count == 0)
                report.AppendLine("  (ни одного окна не найдено)");
            foreach (string title in titles)
                report.AppendLine("  • " + title);

            report.AppendLine();
            report.AppendLine("Заголовки читаются: " + (WindowWatcher.HasReadableBrowserWindows() ? "да" : "нет"));
            report.AppendLine("Браузер запущен: " + (WindowWatcher.AnyBrowserRunning() ? "да" : "нет"));

            List<string> games;
            bool open = WindowWatcher.IsGameWindowOpen(out games);
            report.AppendLine("Яндекс Игры открыты сейчас: " + (open ? "ДА" : "нет"));

            report.AppendLine();
            report.AppendLine("Профили браузеров:");
            foreach (BrowserHistoryFile file in HistoryLocator.Discover(_settings.ExtraProfileRoots))
                report.AppendLine("  • " + file.Browser + " / " + file.Profile + " (" + file.SessionUser + ")");

            report.AppendLine();
            report.AppendLine("Состояние сторожа: " + _engine.LastError);

            MessageBox.Show(this, report.ToString(), "Диагностика",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private TabPage BuildSettingsTab()
        {
            var page = new TabPage("Настройки") { BackColor = Color.White, AutoScroll = true };

            _enabledBox = new CheckBox
            {
                Text = "Сторож включён",
                Location = new Point(18, 18),
                AutoSize = true,
                Checked = true
            };

            _speakBox = new CheckBox
            {
                Text = "Говорить голосом вместе с сиреной",
                Location = new Point(18, 44),
                AutoSize = true
            };

            _startupBox = new CheckBox
            {
                Text = "Запускать при входе в Windows",
                Location = new Point(18, 70),
                AutoSize = true
            };

            var gameActionLabel = new Label { Text = "При открытии игры:", Location = new Point(18, 106), AutoSize = true };
            _gameActionBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(210, 103),
                Width = 330
            };
            _gameActionBox.Items.Add("Показывать предупреждение");
            _gameActionBox.Items.Add("Закрывать вкладку (нужно расширение)");

            var pollLabel = new Label { Text = "Проверять каждые, сек:", Location = new Point(18, 138), AutoSize = true };
            _pollBox = new NumericUpDown
            {
                Location = new Point(210, 135),
                Width = 80,
                Minimum = 1,
                Maximum = 60,
                Value = 2
            };

            var graceLabel = new Label { Text = "Дать шанс закрыть, сек:", Location = new Point(18, 168), AutoSize = true };
            _graceBox = new NumericUpDown
            {
                Location = new Point(210, 165),
                Width = 80,
                Minimum = 0,
                Maximum = 120,
                Value = 3
            };

            var messageLabel = new Label { Text = "Текст на экране:", Location = new Point(18, 202), AutoSize = true };
            _messageBox = new TextBox
            {
                Location = new Point(18, 224),
                Width = 660,
                Text = "Игры в Яндекс Играх на этом ноутбуке запрещены."
            };

            var pinLabel = new Label { Text = "PIN родителя:", Location = new Point(18, 262), AutoSize = true };
            _pinBox = new TextBox
            {
                Location = new Point(210, 259),
                Width = 120,
                UseSystemPasswordChar = true
            };

            var saveButton = new Button
            {
                Text = "Сохранить настройки",
                Location = new Point(18, 300),
                Size = new Size(200, 36)
            };
            saveButton.Click += delegate { SaveSettingsFromUi(); };

            var resetButton = new Button
            {
                Text = "Сбросить PIN на 1234",
                Location = new Point(230, 300),
                Size = new Size(200, 36)
            };
            resetButton.Click += delegate
            {
                _pinBox.Text = "1234";
                SaveSettingsFromUi();
                MessageBox.Show(this, "PIN сброшен на 1234.", "Готово", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            page.Controls.Add(_enabledBox);
            page.Controls.Add(_speakBox);
            page.Controls.Add(_startupBox);
            page.Controls.Add(gameActionLabel);
            page.Controls.Add(_gameActionBox);
            page.Controls.Add(pollLabel);
            page.Controls.Add(_pollBox);
            page.Controls.Add(graceLabel);
            page.Controls.Add(_graceBox);
            page.Controls.Add(messageLabel);
            page.Controls.Add(_messageBox);
            page.Controls.Add(pinLabel);
            page.Controls.Add(_pinBox);
            page.Controls.Add(saveButton);
            page.Controls.Add(resetButton);
            return page;
        }

        private TabPage BuildLogTab()
        {
            var page = new TabPage("Журнал") { BackColor = Color.White };

            _logView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                Font = new Font("Consolas", 9f),
                HeaderStyle = ColumnHeaderStyle.Nonclickable
            };
            _logView.Columns.Add("Время", 150);
            _logView.Columns.Add("Событие", 540);

            page.Controls.Add(_logView);
            return page;
        }

        private void BuildTray()
        {
            _tray = new NotifyIcon
            {
                Text = "Yandex Games Guard",
                Visible = true,
                Icon = SystemIcons.Shield
            };
            _tray.DoubleClick += delegate
            {
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
            };

            var menu = new ContextMenuStrip();
            menu.Items.Add("Открыть настройки", null, delegate { Show(); Activate(); });
            menu.Items.Add("Проверить блокировку", null, delegate { _engine.TriggerTestAlarm(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Выход", null, delegate
            {
                if (MessageBox.Show(this,
                        "Полностью закрыть сторож?\nПока он не запущен, игры никто не отслеживает.",
                        "Yandex Games Guard", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;

                _allowClose = true;
                _tray.Visible = false;
                if (_quitAction != null)
                    _quitAction();
            });
            _tray.ContextMenuStrip = menu;
        }

        private void WireEvents()
        {
            _testButton.Click += delegate { _engine.TriggerTestAlarm(); };

            _pauseButton.Click += delegate
            {
                _engine.Pause();
                var timer = new Timer { Interval = 15 * 60 * 1000 };
                timer.Tick += delegate
                {
                    timer.Stop();
                    timer.Dispose();
                    _engine.Resume();
                };
                timer.Start();
                MessageBox.Show(this, "Пауза на 15 минут включена.", "Пауза", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            _openLogButton.Click += delegate
            {
                try
                {
                    if (File.Exists(AppPaths.LogFile))
                        System.Diagnostics.Process.Start("notepad.exe", AppPaths.LogFile);
                    else
                        MessageBox.Show(this, "Журнал пока пуст.", "Журнал", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            _engine.StateChanged += OnEngineStateChanged;

            Resize += delegate
            {
                if (WindowState == FormWindowState.Minimized)
                    Hide();
            };
        }

        private void OnEngineStateChanged(GuardState state, string detail)
        {
            Color color = Color.White;
            switch (state)
            {
                case GuardState.Watching: color = Color.FromArgb(120, 220, 140); break;
                case GuardState.Alarm: color = Color.FromArgb(255, 90, 90); break;
                case GuardState.Paused: color = Color.FromArgb(255, 190, 90); break;
                case GuardState.Stopped: color = Color.FromArgb(170, 175, 185); break;
            }

            _stateLabel.Text = StateTitle(state);
            _stateLabel.ForeColor = color;
            _detailLabel.Text = detail ?? string.Empty;

            RefreshBrowserList();

            if (_tray != null)
                _tray.Text = "Yandex Games Guard — " + StateTitle(state);
        }

        /// <summary>Re-reads the browser profile layout; a new profile appears on first login.</summary>
        private void RefreshBrowserList()
        {
            if (_browsersList == null || _browsersList.IsDisposed)
                return;

            List<BrowserHistoryFile> files;
            try
            {
                files = HistoryLocator.Discover(_settings.ExtraProfileRoots);
            }
            catch
            {
                return;
            }

            var entries = new List<string>();
            foreach (BrowserHistoryFile file in files)
            {
                string status = File.Exists(file.Path) ? "" : "  (нет файла истории)";
                entries.Add(file.Browser + "  |  " + file.Profile + "  |  " + file.SessionUser + status);
            }

            if (entries.Count == 0)
                entries.Add("Профили не найдены — Yandex Browser ещё не запускался под этим пользователем.");

            // Only rebuild when something actually changed, to avoid flicker every poll.
            bool same = entries.Count == _browsersList.Items.Count;
            if (same)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (!string.Equals(entries[i], _browsersList.Items[i] as string, StringComparison.Ordinal))
                    {
                        same = false;
                        break;
                    }
                }
            }
            if (same)
                return;

            _browsersList.BeginUpdate();
            try
            {
                _browsersList.Items.Clear();
                foreach (string entry in entries)
                    _browsersList.Items.Add(entry);
            }
            finally
            {
                _browsersList.EndUpdate();
            }

            if (_browsersLabel != null)
                _browsersLabel.Text = "История браузеров: профилей найдено " + files.Count;
        }

        private static string StateTitle(GuardState state)
        {
            switch (state)
            {
                case GuardState.Watching: return "Наблюдаю";
                case GuardState.Alarm: return "ИГРА ЗАПУЩЕНА";
                case GuardState.Paused: return "Пауза";
                default: return "Остановлен";
            }
        }

        private void OnLogWritten(string line)
        {
            if (!IsHandleCreated || IsDisposed)
                return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (_logView == null || _logView.IsDisposed)
                        return;
                    int space = line.IndexOf("  ", StringComparison.Ordinal);
                    string time = space > 0 ? line.Substring(0, space) : line;
                    string text = space > 0 ? line.Substring(space + 2) : string.Empty;
                    var item = new ListViewItem(time);
                    item.SubItems.Add(text);
                    _logView.Items.Insert(0, item);
                    while (_logView.Items.Count > 500)
                        _logView.Items.RemoveAt(_logView.Items.Count - 1);
                }));
            }
            catch
            {
            }
        }

        private void LoadSettingsIntoUi()
        {
            _enabledBox.Checked = _settings.Enabled;
            _speakBox.Checked = _settings.Speak;
            _startupBox.Checked = _settings.StartWithWindows;
            _gameActionBox.SelectedIndex = _settings.CloseGameTab ? 1 : 0;
            _pollBox.Value = Math.Max(_pollBox.Minimum, Math.Min(_pollBox.Maximum, _settings.PollSeconds));
            _graceBox.Value = Math.Max(_graceBox.Minimum, Math.Min(_graceBox.Maximum, _settings.GraceSeconds));
            _messageBox.Text = _settings.Message;
            _pinBox.Text = _settings.Pin;
        }

        private void SaveSettingsFromUi()
        {
            _settings.Enabled = _enabledBox.Checked;
            _settings.Speak = _speakBox.Checked;
            _settings.StartWithWindows = _startupBox.Checked;
            _settings.CloseGameTab = _gameActionBox.SelectedIndex == 1;
            _settings.PollSeconds = (int)_pollBox.Value;
            _settings.GraceSeconds = (int)_graceBox.Value;
            _settings.Message = _messageBox.Text;
            _settings.Pin = string.IsNullOrEmpty(_pinBox.Text) ? "1234" : _pinBox.Text;
            _settings.Save();

            _engine.Settings = _settings;
            StartupInstaller.Apply(_settings.StartWithWindows);
            Log.Write("Настройки сохранены.");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !_allowClose)
            {
                e.Cancel = true;
                Hide();
                _tray.ShowBalloonTip(3000, "Yandex Games Guard", "Сторож продолжает работать в трее.", ToolTipIcon.Info);
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Log.Written -= OnLogWritten;
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
