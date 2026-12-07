using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace YandexGamesGuard
{
    internal static class Program
    {
        private const string MutexName = "Global\\YandexGamesGuard.SingleInstance";

        private static GuardEngine _engine;
        private static ControlPanel _panel;
        private static HotkeyWindow _hotkeyWindow;
        private static Mutex _mutex;

        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                MessageBox.Show(
                    "Yandex Games Guard уже запущен.\nНайдите иконку в трее рядом с часами.",
                    "Yandex Games Guard",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    Log.Write("Ошибка UI: " + e.Exception.Message);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    var ex = e.ExceptionObject as Exception;
                    Log.Write("Ошибка: " + (ex == null ? "неизвестно" : ex.Message));
                };
            }
            catch
            {
            }

            if (HasFlag(args, "--selftest"))
            {
                RunSelfTest();
                return;
            }

            bool startHidden = HasFlag(args, "--tray") || HasFlag(args, "--headless");

            GuardSettings settings = GuardSettings.Load();
            Log.Write("=== Запуск Yandex Games Guard ===");
            Log.Write("Папка данных: " + AppPaths.DataDir);

            try
            {
                // The hotkey window must exist before the engine so its handle can be used as
                // the UI invoker for marshalling calls onto the message loop thread.
                _hotkeyWindow = new HotkeyWindow();
                _hotkeyWindow.Register();
                Log.Write("Горячая клавиша готова.");

                _engine = new GuardEngine(_hotkeyWindow, settings);
                _hotkeyWindow.UnlockRequested += delegate { _engine.RequestUnlock(); };

                TrayContext context = null;
                _panel = new ControlPanel(_engine, settings, delegate
                {
                    if (context != null)
                        context.Quit();
                });
                Log.Write("Панель управления создана.");

                context = new TrayContext(_panel, _engine, _hotkeyWindow, settings);
                if (!startHidden)
                {
                    _panel.Show();
                    _panel.Activate();
                    Log.Write("Панель управления показана.");
                }

                _engine.Start();
                using (var tabBridge = new BrowserTabBridge(_engine.ShouldCloseTab))
                    Application.Run(context);
            }
            catch (Exception ex)
            {
                Log.Write("КРИТИЧЕСКАЯ ОШИБКА запуска: " + ex);
                MessageBox.Show(
                    "Не удалось запустить сторож:\n\n" + ex.Message +
                    "\n\nПодробности в журнале:\n" + AppPaths.LogFile,
                    "Yandex Games Guard", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static bool HasFlag(string[] args, string flag)
        {
            foreach (string arg in args)
            {
                if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void RunSelfTest()
        {
            var output = new StringBuilder();
            output.AppendLine("=== Yandex Games Guard: самотест ===");
            output.AppendLine("Время: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            output.AppendLine("Папка данных: " + AppPaths.DataDir);

            // ---------- 1. live window state ----------
            output.AppendLine("");
            output.AppendLine("--- 1. Открытые окна браузеров ---");
            List<string> browserTitles = WindowWatcher.GetBrowserWindowTitles();
            output.AppendLine("Окон браузеров найдено: " + browserTitles.Count);
            foreach (string title in browserTitles)
                output.AppendLine("  [" + title + "]");

            output.AppendLine("Браузер запущен: " + WindowWatcher.AnyBrowserRunning());
            output.AppendLine("Заголовки читаются: " + WindowWatcher.HasReadableBrowserWindows());

            List<string> gameWindows;
            bool gameOpen = WindowWatcher.IsGameWindowOpen(out gameWindows);
            output.AppendLine("Открыта страница Яндекс Игр: " + gameOpen);
            foreach (string title in gameWindows)
                output.AppendLine("  ИГРА: [" + title + "]");

            // ---------- 2. history ----------
            GuardSettings settings = GuardSettings.Load();
            List<BrowserHistoryFile> files = HistoryLocator.Discover(settings.ExtraProfileRoots);
            output.AppendLine("");
            output.AppendLine("--- 2. История браузеров ---");
            output.AppendLine("Профилей найдено: " + files.Count);
            foreach (BrowserHistoryFile file in files)
                output.AppendLine("  " + file + "  ->  " + file.Path);

            foreach (BrowserHistoryFile file in files)
            {
                List<HistoryVisit> visits = HistoryReader.ReadRecent(file, 8);
                output.AppendLine("Последние записи " + file.Browser + "/" + file.Profile + ": " + visits.Count);
                foreach (HistoryVisit visit in visits)
                    output.AppendLine("  [" + (GameDetector.IsGameUrl(visit.Url) ? "ИГРА" : "    ") + "] " +
                                      visit.LocalTime.ToString("yyyy-MM-dd HH:mm:ss") + "  " + visit.Url);
            }

            output.AppendLine("");
            output.AppendLine("--- 3. Состояние последней игры в истории ---");
            GameVisitState visitState = HistoryReader.ReadGameState(files, 20);
            output.AppendLine(visitState == null ? "  записей нет" : "  " + visitState);

            // ---------- 4. pattern checks ----------
            output.AppendLine("");
            output.AppendLine("--- 4. Распознавание ссылок (url) ---");
            string[] urls = new[]
            {
                "https://yandex.ru/games/",
                "https://yandex.ru/games/app/123456",
                "https://yandex.ru/games/catalog?category=all",
                "https://games.yandex.ru/",
                "https://app-123456.ya.ru/",
                "https://yandex.ru/maps/",
                "https://education.yandex.ru/schoolbook/teams/1",
                "https://ya.ru/",
                "https://yandex.ru/gamesearch?text=1"
            };
            foreach (string sample in urls)
                output.AppendLine((GameDetector.IsGameUrl(sample) ? "  ДА  " : "  нет ") + sample);

            output.AppendLine("");
            output.AppendLine("--- 5. Распознавание заголовков окон (title) ---");
            string[] titles = new[]
            {
                "Три в ряд — Яндекс Игры",
                "Играть онлайн — Яндекс Игры",
                "Яндекс Игры - Yandex Browser",
                "Yandex Games - Google Chrome",
                "Яндекс Учебник",
                "Яндекс Карты — транспорт, навигация",
                "Почта — Яндекс",
                "Маланин Д.А. - Google Таблицы - Google Chrome",
                "ChatGPT",
                "main.ipynb - code - Visual Studio Code"
            };
            foreach (string sample in titles)
                output.AppendLine((GameDetector.TitleLooksLikeGamePage(sample) ? "  ДА  " : "  нет ") + sample);

            // ---------- 6. environment ----------
            output.AppendLine("");
            output.AppendLine("--- 6. Окружение ---");
            output.AppendLine("Пользователь: " + Environment.UserName);
            output.AppendLine("Сессия: " + Native.CurrentSessionId);
            output.AppendLine("Активных сессий: " + string.Join(", ", Native.GetActiveSessionIds().ConvertAll(delegate(int id) { return id.ToString(); }).ToArray()));
            output.AppendLine("Экранов: " + Screen.AllScreens.Length);
            foreach (Screen screen in Screen.AllScreens)
                output.AppendLine("  " + screen.DeviceName + "  " + screen.Bounds + (screen.Primary ? "  (основной)" : ""));
            output.AppendLine("Сирена: " + (SoundFactory.EnsureAlarmWav() ?? "не создалась"));
            output.AppendLine("Автозапуск включён: " + StartupInstaller.IsInstalled());
            output.AppendLine("Версия .NET: " + Environment.Version);

            string path = Path.Combine(Path.GetTempPath(), "ygg-selftest.txt");
            try
            {
                File.WriteAllText(path, output.ToString(), Encoding.UTF8);
                output.AppendLine("");
                output.AppendLine("Отчёт сохранён: " + path);
            }
            catch
            {
            }

            try
            {
                Console.OutputEncoding = Encoding.UTF8;
                Console.Write(output.ToString());
            }
            catch
            {
                // No console attached (launched from Explorer) — the file above is enough.
            }

            // A window is shown only when explicitly requested, so automated runs never block.
            if (HasFlag(Environment.GetCommandLineArgs(), "--show"))
            {
                try
                {
                    MessageBox.Show(output.ToString(), "Yandex Games Guard: самотест",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>Keeps the app alive without a visible window; owns the tray icon lifecycle.</summary>
    internal sealed class TrayContext : ApplicationContext
    {
        private readonly ControlPanel _panel;
        private readonly GuardEngine _engine;
        private readonly HotkeyWindow _hotkey;
        private readonly GuardSettings _settings;

        public TrayContext(ControlPanel panel, GuardEngine engine, HotkeyWindow hotkey, GuardSettings settings)
        {
            _panel = panel;
            _engine = engine;
            _hotkey = hotkey;
            _settings = settings;

            // The panel hides instead of closing, so a real close means "quit".
            _panel.FormClosed += delegate { ExitThread(); };
        }

        public void Quit()
        {
            ExitThread();
        }

        protected override void ExitThreadCore()
        {
            try
            {
                _engine.Dispose();
            }
            catch
            {
            }
            try
            {
                _hotkey.Dispose();
            }
            catch
            {
            }
            try
            {
                _settings.Save();
            }
            catch
            {
            }
            Log.Write("=== Yandex Games Guard остановлен ===");
            base.ExitThreadCore();
        }
    }

    /// <summary>
    /// Invisible control that owns the global unlock hotkey and doubles as the marshaller
    /// used to post work from the poller thread onto the UI thread.
    /// </summary>
    internal sealed class HotkeyWindow : Control
    {
        private const int HotkeyId = 0xB001;
        private bool _registered;

        public event EventHandler UnlockRequested;

        public HotkeyWindow()
        {
            SetStyle(ControlStyles.Selectable, false);
            CreateControl();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                EventHandler handler = UnlockRequested;
                if (handler != null)
                    handler(this, EventArgs.Empty);
                return;
            }
            base.WndProc(ref m);
        }

        public bool Register()
        {
            // Ctrl+Alt+Shift+U — hard for a child to guess, easy for a parent to remember.
            _registered = Native.RegisterHotKey(Handle, HotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT | Native.MOD_NOREPEAT, 0x55);
            if (!_registered)
                Log.Write("Не удалось занять горячую клавишу Ctrl+Alt+Shift+U (возможно, занята другой программой).");
            return _registered;
        }

        public void Unregister()
        {
            if (_registered)
            {
                Native.UnregisterHotKey(Handle, HotkeyId);
                _registered = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            Unregister();
            base.Dispose(disposing);
        }
    }
}
