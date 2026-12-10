using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace AzulGroove
{
    sealed class DownloadSettings
    {
        public string Folder { get; set; }
    }

    // Pasta onde ficam as músicas baixadas pelos addons (Audio\<addon>\ e Video\<addon>\)
    public partial class MainWindow
    {
        static readonly string AppDataDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove");
        static readonly string DownloadSettingsFile = System.IO.Path.Combine(AppDataDir, "downloads.json");
        string ytFolder;   // pasta de downloads (nunca vazia depois de InitDownloads)

        void InitDownloads()
        {
            string folder = null;
            try
            {
                // downloads.json é o atual; youtube.json é de versões antigas (mantém a pasta que o usuário já escolheu)
                foreach (string name in new[] { "downloads.json", "youtube.json" })
                {
                    string f = System.IO.Path.Combine(AppDataDir, name);
                    if (!File.Exists(f)) continue;
                    var st = JsonSerializer.Deserialize<DownloadSettings>(File.ReadAllText(f));
                    if (st != null && !string.IsNullOrWhiteSpace(st.Folder)) { folder = st.Folder; break; }
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load downloads settings: " + ex.Message); }

            string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrWhiteSpace(folder))
            {
                string old = System.IO.Path.Combine(music, "Azul Groove YouTube");   // pasta padrão das versões antigas
                folder = Directory.Exists(old) ? old : System.IO.Path.Combine(music, "Azul Groove");
            }
            ytFolder = folder;
            CleanOldOnlineFiles();
        }

        // Apaga o que as versões antigas guardavam para o YouTube (yt-dlp, ffmpeg e caches); agora isso é coisa dos addons
        void CleanOldOnlineFiles()
        {
            _ = Task.Run(() =>
            {
                try
                {
                    string tools = System.IO.Path.Combine(AppDataDir, "tools");
                    if (Directory.Exists(tools)) Directory.Delete(tools, true);
                    foreach (string name in new[] { "youtube-search-cache.json", "youtube-home-recs.json", "youtube-trending.json" })
                    {
                        string f = System.IO.Path.Combine(AppDataDir, name);
                        if (File.Exists(f)) File.Delete(f);
                    }
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not clean old online files: " + ex.Message); }
            });
        }

        void SaveDownloadSettings()
        {
            try
            {
                Directory.CreateDirectory(AppDataDir);
                string temp = DownloadSettingsFile + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(new DownloadSettings { Folder = ytFolder }));
                File.Move(temp, DownloadSettingsFile, true);
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not save downloads settings: " + ex.Message); }
        }

        // Botão "Escolher pasta" das Configurações
        void PickDownloadsFolder()
        {
            var dlg = new OpenFolderDialog { Title = T.Get("Escolha a pasta dos downloads"), InitialDirectory = Directory.Exists(ytFolder) ? ytFolder : null };
            if (dlg.ShowDialog(this) != true) return;
            ytFolder = dlg.FolderName;
            SaveDownloadSettings();
            if (watchersOn) RebuildWatchers();   // a pasta nova também é vigiada
            SyncYtFolderPlaylist();
        }
    }
}
