using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace YandexGamesGuard
{
    internal enum GuardState
    {
        Stopped,
        Watching,
        Alarm,
        Paused
    }

    /// <summary>
    /// The brain. Decides whether a Yandex Game is open and raises / drops the alarm.
    ///
    /// Two independent signals, because neither is enough alone:
    ///
    ///  1. <b>History visit record.</b> Chromium inserts a row into <c>visits</c> with
    ///     <c>visit_duration = 0</c> when a page opens and fills the duration in once the visit
    ///     ends. A Yandex Games visit that still has duration 0 therefore means the game tab is
    ///     still open — this is what tells us the child has not closed it yet.
    ///
    ///  2. <b>Browser window title.</b> Chromium mirrors the active tab title into the top level
    ///     window title ("Три в ряд — Яндекс Игры - Yandex Browser"), readable even when the
    ///     window is hidden behind others. Catches the case where the history row is already
    ///     finalised but the page is still on screen.
    ///
    /// The alarm starts on either signal and stops as soon as neither holds.
    /// </summary>
    internal sealed class GuardEngine : IDisposable
    {
        private readonly object _sync = new object();
        private readonly Control _uiInvoker;
        private readonly ManualResetEvent _stopSignal = new ManualResetEvent(false);

        private volatile GuardSettings _settings;
        private Thread _worker;
        private volatile bool _running;
        private volatile bool _paused;

        private List<BrowserHistoryFile> _historyFiles = new List<BrowserHistoryFile>();
        private DateTime _lastHistoryScan = DateTime.MinValue;
        private DateTime _lastAlarmEndedAt = DateTime.MinValue;
        private DateTime _firstSeenOpenAt = DateTime.MinValue;
        private DateTime _testAlarmUntil = DateTime.MinValue;
        private volatile bool _parentOverrideUntilClosed;
        private volatile bool _alarmActive;
        private BlockScreen _blockScreen;
        private HistoryVisit _currentGame;
        private volatile string _lastError = string.Empty;
        private bool _disposed;

        public event Action<GuardState, string> StateChanged;

        public GuardEngine(Control uiInvoker, GuardSettings settings)
        {
            _uiInvoker = uiInvoker;
            _settings = settings;
        }

        public GuardSettings Settings
        {
            get { return _settings; }
            set
            {
                _settings = value;
                if (value == null || !value.Enabled)
                    Stop();
                else
                    Start();
            }
        }

        public bool IsAlarmActive
        {
            get { return _alarmActive; }
        }

        public bool ShouldCloseTab(string url)
        {
            GuardSettings settings = _settings;
            return _running && !_paused && !_parentOverrideUntilClosed &&
                   settings != null && settings.CloseGameTab && GameDetector.IsGameUrl(url);
        }

        public HistoryVisit CurrentGame
        {
            get { return _currentGame; }
        }

        public string LastError
        {
            get { return _lastError; }
        }

        // ---------------------------------------------------------------- lifecycle

        public void Start()
        {
            if (_disposed || _settings == null || !_settings.Enabled)
                return;

            lock (_sync)
            {
                if (_running)
                    return;
                _running = true;
                _paused = false;
                _stopSignal.Reset();
                _lastHistoryScan = DateTime.MinValue;
                _worker = new Thread(WorkerLoop);
                _worker.IsBackground = true;
                _worker.Name = "GuardPoller";
                _worker.Start();
            }

            Log.Write("Сторож запущен. Проверка каждые " + Math.Max(1, _settings.PollSeconds) + " с.");
            RaiseState(GuardState.Watching, "Наблюдаю за браузерами");
        }

        public void Stop()
        {
            lock (_sync)
            {
                _running = false;
                _stopSignal.Set();
            }
            EndAlarm("сторож остановлен");
            RaiseState(GuardState.Stopped, "Остановлен");
        }

        public void Pause()
        {
            _paused = true;
            EndAlarm("пауза");
            RaiseState(GuardState.Paused, "Пауза");
            Log.Write("Пауза: проверки приостановлены.");
        }

        public void Resume()
        {
            _paused = false;
            if (!_running)
            {
                Start();
                return;
            }
            _lastHistoryScan = DateTime.MinValue;
            RaiseState(GuardState.Watching, "Наблюдаю за браузерами");
            Log.Write("Продолжаю наблюдение.");
        }

        /// <summary>Runs a single check immediately.</summary>
        public void PollNow()
        {
            try
            {
                Poll();
            }
            catch (Exception ex)
            {
                Log.Write("Ошибка проверки: " + ex.Message);
            }
        }

        public void TriggerTestAlarm()
        {
            _testAlarmUntil = DateTime.Now.AddSeconds(8);
            RaiseAlarm(new HistoryVisit
            {
                Url = "проверка кнопкой «Проверить блокировку»",
                Title = "Проверка",
                Browser = "тест",
                LocalTimeOverride = DateTime.Now
            }, true);
        }

        // ---------------------------------------------------------------- worker

        private void WorkerLoop()
        {
            if (_stopSignal.WaitOne(1200))
                return;

            while (_running)
            {
                if (!_paused)
                    PollNow();

                if (_stopSignal.WaitOne(Math.Max(1, _settings.PollSeconds) * 1000))
                    break;
            }
        }

        // ---------------------------------------------------------------- the decision

        private sealed class GameState
        {
            public bool GameOpen;
            public HistoryVisit Visit;
            public string Reason = "игра закрыта";
            public string Detail = string.Empty;
        }

        private void Poll()
        {
            if (_disposed || _settings == null)
                return;

            EnsureHistoryScanned();

            GameState state = ReadState();

            // A test alarm runs for a fixed stretch so the parent can actually see and hear it;
            // otherwise the very next poll would notice there is no real game and cut it short.
            if (_testAlarmUntil != DateTime.MinValue)
            {
                if (DateTime.Now < _testAlarmUntil)
                    return;

                _testAlarmUntil = DateTime.MinValue;
                EndAlarm("проверка завершена");
                return;
            }

            if (state.GameOpen)
            {
                if (_parentOverrideUntilClosed)
                {
                    RaiseState(GuardState.Watching, "Родитель разрешил: тревога выключена до закрытия игры");
                    return;
                }

                if (_firstSeenOpenAt == DateTime.MinValue)
                    _firstSeenOpenAt = DateTime.Now;

                if (_alarmActive)
                    return;

                // Grace period: give the child a few seconds to close it themselves.
                // In tab-closing mode the extension also needs time to try before the fallback.
                int graceSeconds = _settings.CloseGameTab ? Math.Max(3, _settings.GraceSeconds) : _settings.GraceSeconds;
                double openFor = (DateTime.Now - _firstSeenOpenAt).TotalSeconds;
                if (openFor < graceSeconds)
                {
                    RaiseState(GuardState.Watching, "Игра открыта, ждём " + graceSeconds + " с");
                    return;
                }

                if (IsWithinCooldown())
                {
                    RaiseState(GuardState.Watching, "Игра открыта (пауза после прошлой тревоги)");
                    return;
                }

                RaiseAlarm(state.Visit, false);
                return;
            }

            _firstSeenOpenAt = DateTime.MinValue;
            _parentOverrideUntilClosed = false;

            if (_alarmActive)
            {
                EndAlarm(state.Reason);
                return;
            }

            RaiseState(GuardState.Watching, state.Detail);
        }

        /// <summary>Decides whether a Yandex Game is open right now.</summary>
        private GameState ReadState()
        {
            var state = new GameState();

            // Documented test seam: a file containing 1 / 0 forces the "game open" answer so the
            // alarm can be exercised without a real game.
            string simulate = _settings.SimulateGameFile;
            if (!string.IsNullOrEmpty(simulate))
            {
                try
                {
                    if (File.Exists(simulate))
                    {
                        string content = File.ReadAllText(simulate).Trim();
                        bool forced = content == "1" || content.Equals("true", StringComparison.OrdinalIgnoreCase);
                        state.GameOpen = forced;
                        state.Reason = "игра закрыта (тестовый режим)";
                        state.Detail = forced ? "ТЕСТ: имитация открытой игры" : "Игр нет — всё спокойно";
                        if (forced)
                        {
                            state.Visit = new HistoryVisit
                            {
                                Url = "тест: имитация открытой игры",
                                Title = "тест",
                                Browser = "тест",
                                LocalTimeOverride = DateTime.Now
                            };
                        }
                        return state;
                    }
                }
                catch
                {
                }
            }

            bool browserRunning = WindowWatcher.AnyBrowserRunning();

            // A history row can only prove that the page is open *now* if it was written by the
            // browser instance that is currently running. Chromium leaves visit_duration = 0 on
            // many old rows (crash, forced power off, unfinished flush), so a zero duration on
            // its own proves nothing and used to keep the alarm up with no game on screen.
            DateTime sessionStart = WindowWatcher.GetBrowserSessionStart();

            GameVisitState visitState = null;
            try
            {
                visitState = HistoryReader.ReadGameState(_historyFiles, 40);
            }
            catch
            {
            }

            bool historySaysOpen = false;
            if (visitState != null && visitState.Visit != null && visitState.PageStillOpen && browserRunning)
            {
                // Allow a couple of seconds of slack for clock rounding between the process
                // start time and the visit timestamp.
                DateTime cutoff = sessionStart == DateTime.MinValue
                    ? DateTime.Now.AddMinutes(-2)
                    : sessionStart.AddSeconds(-5);

                historySaysOpen = visitState.Visit.LocalTime >= cutoff;
            }

            // Signal 2: an active browser tab title mirrors a Yandex Games page.
            List<string> titles;
            bool titleSaysOpen = WindowWatcher.IsGameWindowOpen(out titles);
            bool titlesReadable = WindowWatcher.HasReadableBrowserWindows();

            state.GameOpen = titleSaysOpen || historySaysOpen;
            if (state.GameOpen)
            {
                if (titleSaysOpen && titles.Count > 0)
                {
                    state.Visit = new HistoryVisit
                    {
                        Url = "открыта вкладка Яндекс Игр",
                        Title = titles[0],
                        Browser = "окно браузера",
                        LocalTimeOverride = DateTime.Now
                    };
                }
                else if (visitState != null)
                {
                    state.Visit = visitState.Visit;
                }
                state.Detail = titleSaysOpen
                    ? "Игра открыта (активная вкладка)"
                    : "Игра открыта (вкладка может быть в фоне)";
                return state;
            }

            if (titlesReadable)
            {
                state.Detail = "Игр нет — всё спокойно";
                return state;
            }

            // No readable browser windows (minimal session, unusual shell). With no live
            // title and no recent unfinalized visit, the game is considered closed.
            if (!browserRunning)
            {
                state.Reason = "браузер закрыт";
                state.Detail = "Браузер не запущен";
            }
            else if (visitState != null && visitState.Visit != null)
            {
                state.Reason = "игра закрыта";
                state.Detail = "Последняя игра: " + visitState.Visit.LocalTime.ToString("HH:mm") + " (вкладка закрыта)";
            }
            else
            {
                state.Reason = "игра закрыта";
                state.Detail = _historyFiles.Count == 0
                    ? "История браузера не найдена"
                    : "Игр нет — всё спокойно";
            }

            return state;
        }

        private bool IsWithinCooldown()
        {
            return (DateTime.Now - _lastAlarmEndedAt).TotalSeconds < _settings.CooldownSeconds;
        }

        private void EnsureHistoryScanned()
        {
            if ((DateTime.UtcNow - _lastHistoryScan).TotalSeconds > 30 || _historyFiles.Count == 0)
            {
                _historyFiles = HistoryLocator.Discover(_settings.ExtraProfileRoots);
                _lastHistoryScan = DateTime.UtcNow;
                _lastError = _historyFiles.Count == 0 ? "История браузера не найдена" : string.Empty;
            }
        }

        // ---------------------------------------------------------------- alarm

        private void RaiseAlarm(HistoryVisit game, bool test)
        {
            if (_alarmActive)
                return;

            _alarmActive = true;
            _currentGame = game;

            Log.Write((test ? "ТЕСТ: " : "ИГРА ЗАПУЩЕНА: ") + game.Url +
                      (string.IsNullOrEmpty(game.Title) ? "" : " (" + game.Title + ")") +
                      (string.IsNullOrEmpty(game.Browser) ? "" : " [" + game.Browser + "]"));

            string message = _settings.Message;
            string hint = _settings.UnlockHint;
            bool speak = _settings.Speak;

            RunOnUi(delegate
            {
                try
                {
                    if (_blockScreen != null)
                        return;

                    _blockScreen = new BlockScreen(message, hint);
                    _blockScreen.VerifyRequested += delegate { VerifyGameClosed(); };
                    _blockScreen.UnlockRequested += delegate { RequestUnlock(); };
                    _blockScreen.SnoozeRequested += delegate { SnoozeAlarm(); };
                    _blockScreen.Show();

                    if (speak)
                        SoundFactory.Speak("Игры запрещены. Закрой игру.");
                }
                catch (Exception ex)
                {
                    Log.Write("Не удалось показать блокировку: " + ex.Message);
                }
            });

            RaiseState(GuardState.Alarm, test ? "ТЕСТ блокировки" : "Игра запущена!");

            if (!test)
                NotifyTelegramAsync("Ребёнок запустил Яндекс Игры: " + game.Url);
        }

        private void EndAlarm(string reason)
        {
            if (!_alarmActive)
                return;

            _testAlarmUntil = DateTime.MinValue;
            _alarmActive = false;
            _lastAlarmEndedAt = DateTime.Now;
            Log.Write("Блокировка снята: " + reason);
            BlockScreen screen = _blockScreen;
            _blockScreen = null;
            if (screen != null)
            {
                RunOnUi(delegate
                {
                    try
                    {
                        screen.Dispose();
                    }
                    catch
                    {
                    }
                });
            }

            _currentGame = null;
            if (!_paused && _running)
                RaiseState(GuardState.Watching, "Наблюдаю за браузерами");
        }

        /// <summary>Child pressed "Игра закрыта — проверить": re-check for real.</summary>
        private void VerifyGameClosed()
        {
            // During a test alarm there is no real game to verify; just end the demonstration.
            if (_testAlarmUntil != DateTime.MinValue)
            {
                _testAlarmUntil = DateTime.MinValue;
                EndAlarm("проверка завершена вручную");
                return;
            }

            EnsureHistoryScanned();
            GameState state = ReadState();

            if (!state.GameOpen)
            {
                EndAlarm("ребёнок закрыл игру");
                return;
            }

            Log.Write("Проверка по кнопке: игра всё ещё открыта, блокировка остаётся.");
            BlockScreen screen = _blockScreen;
            if (screen != null)
                screen.ShowMessage("Игра всё ещё открыта. Закрой вкладку с игрой.");
        }

        private void SnoozeAlarm()
        {
            Log.Write("Блокировка свёрнута на 20 секунд, чтобы можно было закрыть игру.");
            BlockScreen screen = _blockScreen;
            if (screen != null)
                screen.Snooze();
        }

        /// <summary>Parent pressed the unlock hotkey: ask for the PIN, then drop the alarm.</summary>
        public void RequestUnlock()
        {
            RunOnUi(delegate
            {
                using (var prompt = new PinPrompt(_settings.Pin))
                {
                    if (prompt.ShowDialog() == DialogResult.OK)
                    {
                        Log.Write("Родитель снял блокировку (PIN).");
                        _parentOverrideUntilClosed = true;
                        _lastAlarmEndedAt = DateTime.Now;
                        EndAlarm("разблокировано родителем");
                    }
                    else
                    {
                        Log.Write("PIN неверный: блокировка остаётся.");
                    }
                }
            });
        }

        // ---------------------------------------------------------------- helpers

        private void RaiseState(GuardState state, string detail)
        {
            Action<GuardState, string> handler = StateChanged;
            if (handler == null)
                return;
            try
            {
                if (_uiInvoker != null && _uiInvoker.IsHandleCreated)
                    _uiInvoker.BeginInvoke(new Action(delegate { handler(state, detail); }));
                else
                    handler(state, detail);
            }
            catch
            {
            }
        }

        private void RunOnUi(Action action)
        {
            try
            {
                if (_uiInvoker != null && _uiInvoker.IsHandleCreated)
                    _uiInvoker.BeginInvoke(action);
                else
                    action();
            }
            catch (Exception ex)
            {
                Log.Write("UI error: " + ex.Message);
            }
        }

        private void NotifyTelegramAsync(string text)
        {
            if (!_settings.TelegramNotify ||
                string.IsNullOrEmpty(_settings.TelegramToken) ||
                string.IsNullOrEmpty(_settings.TelegramChatId))
                return;

            string token = _settings.TelegramToken;
            string chat = _settings.TelegramChatId;

            var thread = new Thread(delegate()
            {
                try
                {
                    string url = "https://api.telegram.org/bot" + token + "/sendMessage";
                    string body = "chat_id=" + Uri.EscapeDataString(chat) +
                                  "&text=" + Uri.EscapeDataString(text);
                    var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                    request.Method = "POST";
                    request.ContentType = "application/x-www-form-urlencoded";
                    byte[] payload = Encoding.UTF8.GetBytes(body);
                    request.ContentLength = payload.Length;
                    using (Stream stream = request.GetRequestStream())
                        stream.Write(payload, 0, payload.Length);
                    using (request.GetResponse())
                    {
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("Telegram: " + ex.Message);
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        public void Dispose()
        {
            _disposed = true;
            try
            {
                Stop();
            }
            catch
            {
            }
            EndAlarm("завершение работы");
        }
    }
}
