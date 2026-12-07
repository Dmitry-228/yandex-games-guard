using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace YandexGamesGuard
{
    internal static class Setup
    {
        private const string Title = "Установка Yandex Games Guard";
        private const string GuardExe = "YandexGamesGuard.exe";

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            if (MessageBox.Show(
                "Установить Yandex Games Guard для текущего пользователя?\n\n" +
                "После установки откроется панель управления. При первой установке " +
                "программа будет запускаться вместе с Windows.",
                Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.OK)
                return 0;

            try
            {
                bool firstInstance;
                using (var mutex = new Mutex(true, "Local\\YandexGamesGuard.Setup", out firstInstance))
                {
                    if (!firstInstance)
                        throw new InvalidOperationException("Установка уже выполняется.");

                    string folder = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "YandexGamesGuard", "App");
                    string target = Path.Combine(folder, GuardExe);
                    InstallProgram(target);

                    if (GuardSettings.Load().StartWithWindows && !StartupInstaller.Install(target))
                        throw new InvalidOperationException(
                            "Программа скопирована, но включить автозапуск Windows не удалось.");

                    using (Process.Start(new ProcessStartInfo(target) { WorkingDirectory = folder }))
                    {
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void InstallProgram(string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(GuardExe))
                {
                    if (payload == null)
                        throw new InvalidDataException("В установщике отсутствует файл " + GuardExe + ".");

                    using (FileStream output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write))
                        payload.CopyTo(output);
                }

                if (File.Exists(target))
                {
                    try
                    {
                        File.Replace(staged, target, null);
                    }
                    catch (IOException ex)
                    {
                        throw new IOException(
                            "Не удалось обновить Yandex Games Guard. Если он запущен, " +
                            "выйдите из него через меню в трее и повторите установку.\n\n" + ex.Message, ex);
                    }
                }
                else
                {
                    File.Move(staged, target);
                }
            }
            finally
            {
                File.Delete(staged);
            }
        }
    }
}
