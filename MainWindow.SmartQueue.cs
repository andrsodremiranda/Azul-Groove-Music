using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace AzulGroove
{
    sealed class SmartState
    {
        public Dictionary<string, int> Skips { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // faixa -> vezes que foi pulada logo no começo
        public List<string> Seen { get; set; } = new List<string>();                                                          // ids já sugeridos (nunca repete)
        public List<string> Blocked { get; set; } = new List<string>();                                                       // faixas que você pediu para nunca sugerir
        public List<string> BlockedArtists { get; set; } = new List<string>();                                                // artistas que você pediu para nunca sugerir
    }

    // Fila inteligente: a cada troca de música o app completa a fila sozinho, aprendendo com o seu uso
    // (quanto você ouve cada faixa/artista, quão recente, em que hora do dia, o que você pula).
    public partial class MainWindow
    {
        static readonly string SmartFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "smartqueue.json");
        int smartEndFlag;   // 1 = já conferiu a fila perto do fim desta faixa

        SmartState smart;
        readonly HashSet<string> smartBlockTracks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> smartBlockArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Random smartRnd = new Random();

        void LoadSmart()
        {
            if (smart != null) return;
            try { if (File.Exists(SmartFile)) smart = JsonSerializer.Deserialize<SmartState>(File.ReadAllText(SmartFile)); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load smart queue state: " + ex.Message); }
            smart = smart ?? new SmartState();
            smart.Skips = new Dictionary<string, int>(smart.Skips ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
            smart.Seen = smart.Seen ?? new List<string>();
            smart.Blocked = smart.Blocked ?? new List<string>();
            smart.BlockedArtists = smart.BlockedArtists ?? new List<string>();
            foreach (string p in smart.Blocked) smartBlockTracks.Add(p);
            foreach (string a in smart.BlockedArtists) smartBlockArtists.Add(a);
        }

        void SaveSmart()
        {
            if (smart == null) return;
            while (smart.Seen.Count > 2000) smart.Seen.RemoveAt(0);
            string json = JsonSerializer.Serialize(smart);
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SmartFile));
                    string temp = SmartFile + ".tmp";
                    File.WriteAllText(temp, json);
                    File.Move(temp, SmartFile, true);
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not save smart queue state: " + ex.Message); }
            });
        }

        // Pular uma faixa antes de ela contar como reprodução (30 s) é sinal de que você não quis ouvir aquilo
        void SmartNoteSkip()
        {
            if (!prefs.SmartQueue || cur == null || !ReferenceEquals(countItem, cur)) return;
            LoadSmart();
            smart.Skips.TryGetValue(cur.FilePath, out int n);
            smart.Skips[cur.FilePath] = n + 1;
            SaveSmart();
        }

        static double SmartDecay(long ticks)   // meia-vida de 30 dias: o que você ouviu semana passada pesa mais que o de meses atrás
        {
            double days = Math.Max(0, (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerDay);
            return Math.Pow(0.5, days / 30.0);
        }

        // Chamado a cada troca de faixa: mantém a fila com pelo menos "SmartAhead" músicas escolhidas pelo seu gosto
        void SmartQueueFill()
        {
            try
            {
                if (!prefs.SmartQueue || cur == null || _mp == null || repeat == 2) return;
                LoadSmart();
                int target = Math.Max(1, Math.Min(10, prefs.SmartAhead));
                int guard = 0;
                bool added = false;
                SmartCtx ctx = queue.Count < target ? SmartBuildCtx() : null;   // fila já cheia: nem gasta tempo calculando
                while (queue.Count < target && guard++ < 12)
                {
                    Item pick = SmartPick(ctx);
                    if (pick == null) break;
                    queue.Add(pick); added = true;
                }
                if (added) RefreshQueue();
                QueuePreloadCheck();   // addon "fila": mantém músicas novas já preparadas na frente da fila
            }
            catch (Exception ex) { App.LogError("Fila inteligente", ex); }
        }

        // Faltando ~30 s para a faixa acabar: se a fila está vazia, completa agora (e pede uma música nova), para nunca acabar sem ter a próxima
        void SmartEndGuard()
        {
            try
            {
                if (!prefs.SmartQueue || cur == null || queue.Count > 0) return;
                SmartQueueFill();
            }
            catch (Exception ex) { App.LogError("Fila inteligente (fim da faixa)", ex); }
        }

        sealed class SmartCtx
        {
            public List<Item> Cand;
            public readonly Dictionary<string, double> Artist = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, int> ArtistSkips = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public double MaxArtist = 1;
            public readonly HashSet<string> LibArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public int Hour;
        }

        // Cada posição é uma "razão" que soma nota; as duas maiores da faixa escolhida aparecem ao passar o mouse na fila
        static readonly string[] SmartReasons =
        {
            "você ouve bastante", "costuma ouvir nesta hora", "ainda não ouvida", "nova na biblioteca",
            "artista que você curte", "mesmo artista da faixa atual", "mesmo álbum da faixa atual", "está nas favoritas", "combina com os gostos que você marcou"
        };

        bool SmartBlocked(Item i) => smartBlockTracks.Contains(i.FilePath) || (!string.IsNullOrEmpty(i.Artist) && smartBlockArtists.Contains(i.Artist));

        // Tudo que não muda entre uma escolha e outra é calculado uma vez por preenchimento da fila
        // (antes a biblioteca inteira era varrida de novo a cada música escolhida, e mesmo com a fila já cheia)
        SmartCtx SmartBuildCtx()
        {
            var ctx = new SmartCtx { Hour = DateTime.Now.Hour };
            var recentSet = new HashSet<Item>(recent.Take(15));
            var inQueue = new HashSet<Item>(queue);
            bool Ok(Item i) => !i.IsVideo && !i.IsStream && !ReferenceEquals(i, cur) && !inQueue.Contains(i) && !SmartBlocked(i);
            ctx.Cand = lib.Where(i => Ok(i) && !recentSet.Contains(i)).ToList();
            if (ctx.Cand.Count == 0) ctx.Cand = lib.Where(Ok).ToList();   // biblioteca pequena: deixa repetir

            // afinidade por artista (reproduções com peso maior para as recentes) e artistas que você mais pula
            foreach (Item it in lib)
            {
                if (string.IsNullOrWhiteSpace(it.Artist)) continue;
                ctx.LibArtists.Add(it.Artist);
                if (plays.TryGetValue(it.FilePath, out PlayStat st) && st.Count > 0)
                {
                    ctx.Artist.TryGetValue(it.Artist, out double a);
                    ctx.Artist[it.Artist] = a + st.Count * SmartDecay(st.LastTicks);
                }
                if (smart.Skips.TryGetValue(it.FilePath, out int sk))
                {
                    ctx.ArtistSkips.TryGetValue(it.Artist, out int b);
                    ctx.ArtistSkips[it.Artist] = b + sk;
                }
            }
            ApplyLikeAffinity(ctx);   // artistas das músicas que você curtiu (♥) ganham peso, mesmo as da internet
            ctx.MaxArtist = ctx.Artist.Count > 0 ? ctx.Artist.Values.Max() : 1;
            if (ctx.MaxArtist <= 0) ctx.MaxArtist = 1;
            return ctx;
        }

        // Nota da faixa (sem o sorteio). Se "parts" vier preenchido, guarda quanto cada razão contribuiu.
        double SmartScore(Item it, SmartCtx ctx, double[] parts)
        {
            double s = 0;
            void Add(int reason, double v) { s += v; if (parts != null) parts[reason] = v; }
            if (plays.TryGetValue(it.FilePath, out PlayStat st) && st.Count > 0)
            {
                Add(0, 1.2 * Math.Log(1 + st.Count) * (0.4 + 0.6 * SmartDecay(st.LastTicks)));   // o que você já gosta
                if (st.Hours != null && st.Hours.Length == 24)                                    // e costuma ouvir nesta hora do dia
                {
                    int total = st.Hours.Sum();
                    int hour = ctx.Hour;
                    if (total > 0) Add(1, 2.0 * (st.Hours[hour] + 0.5 * (st.Hours[(hour + 23) % 24] + st.Hours[(hour + 1) % 24])) / total);
                }
            }
            else
            {
                Add(2, 0.6 * TasteNoveltyWeight);                                                          // nunca tocada: chance de ser descoberta
                if (it.FileDate > DateTime.Now.AddDays(-14)) Add(3, 0.4 * TasteNoveltyWeight);             // e as novas na biblioteca ganham um empurrão
            }
            if (!string.IsNullOrWhiteSpace(it.Artist))
            {
                if (ctx.Artist.TryGetValue(it.Artist, out double aff)) Add(4, 1.5 * aff / ctx.MaxArtist);
                if (ctx.ArtistSkips.TryGetValue(it.Artist, out int ask)) s -= 0.4 * ask;
                if (cur != null && string.Equals(it.Artist, cur.Artist, StringComparison.OrdinalIgnoreCase)) Add(5, 1.5);   // combina com a que está tocando
            }
            if (cur != null && !string.IsNullOrWhiteSpace(it.Album) && string.Equals(it.Album, cur.Album, StringComparison.OrdinalIgnoreCase)) Add(6, 0.8);
            if (smart.Skips.TryGetValue(it.FilePath, out int skips)) s -= 1.5 * skips;   // você pulou: some por um tempo
            if (favs.Contains(it.FilePath)) Add(7, 1.2);                                  // favoritas (♥) têm preferência
            double taste = TasteBonus(it, ctx.Artist.Count >= 5);                        // o que a pessoa marcou no assistente de gostos
            if (taste > 0) Add(8, taste);
            return s;
        }

        string SmartWhy(Item it, SmartCtx ctx)
        {
            var parts = new double[SmartReasons.Length];
            SmartScore(it, ctx, parts);
            List<string> labels = Enumerable.Range(0, parts.Length).Where(i => parts[i] >= 0.3).OrderByDescending(i => parts[i]).Take(2).Select(i => SmartReasons[i]).ToList();
            return labels.Count == 0 ? "Sorteada para variar a fila" : "Na fila porque: " + string.Join(" · ", labels);
        }

        Item SmartPick(SmartCtx ctx)
        {
            if (ctx == null || ctx.Cand.Count == 0) return null;
            // guarda só as 6 melhores (uma passada, sem ordenar a biblioteca inteira)
            const int N = 6;
            var topItem = new Item[N]; var topScore = new double[N]; int count = 0;
            foreach (Item it in ctx.Cand)
            {
                double sc = SmartScore(it, ctx, null) + smartRnd.NextDouble() * 0.8;   // um pouco de acaso para não ficar repetitivo
                if (count == N && sc <= topScore[N - 1]) continue;
                int pos = count < N ? count++ : N - 1;
                while (pos > 0 && topScore[pos - 1] < sc) { topScore[pos] = topScore[pos - 1]; topItem[pos] = topItem[pos - 1]; pos--; }
                topScore[pos] = sc; topItem[pos] = it;
            }
            // sorteia entre as melhores, com mais chance para as de nota maior
            double best = topScore[0], sum = 0;
            for (int i = 0; i < count; i++) sum += Math.Exp(topScore[i] - best);
            double roll = smartRnd.NextDouble() * sum;
            Item chosen = topItem[0];
            for (int i = 0; i < count; i++)
            {
                roll -= Math.Exp(topScore[i] - best);
                if (roll <= 0) { chosen = topItem[i]; break; }
            }
            ctx.Cand.Remove(chosen);
            chosen.Reason = SmartWhy(chosen, ctx);
            return chosen;
        }

        // Aviso: com o app em uso aparece o toast dentro da janela; com o app minimizado, na bandeja ou
        // com você em outro programa, aparece como notificação do Windows (canto da tela)
        bool balloonHooked;
        void Notify(string title, string text)
        {
            title = T.Get(title); text = T.Get(text);
            try
            {
                bool background = !IsVisible || WindowState == WindowState.Minimized || !IsActive;
                if (!background) { Toast(text); return; }
                EnsureTray();
                if (!balloonHooked) { trayIcon.BalloonTipClicked += (a, b) => RestoreFromTray(); balloonHooked = true; }
                bool wasVisible = trayIcon.Visible;
                trayIcon.Visible = true;
                trayIcon.ShowBalloonTip(6000, title, Clip(text, 120), System.Windows.Forms.ToolTipIcon.Info);
                if (!wasVisible)   // janela aberta: esconde o ícone da bandeja de novo depois que o aviso sumir
                {
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
                    t.Tick += (a, b) => { t.Stop(); if (trayIcon != null && IsVisible && WindowState != WindowState.Minimized) trayIcon.Visible = false; };
                    t.Start();
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Notify failed: " + ex.Message); Toast(text); }
        }

        static string SmartNorm(string s) => Regex.Replace((s ?? string.Empty).ToLowerInvariant(), @"[^\p{L}\p{N}]+", string.Empty);

        // ---------- Configurações ----------
        static readonly int[] SmartAheadSteps = { 1, 2, 3, 5 };

        void UpdateSmartButton()
        {
            if (PlAutoBtn != null) PlAutoBtn.Content = T.Get(prefs.SmartQueue ? "Música automática: ligada" : "Música automática: desligada");
            if (PrefSmart != null) PrefSmart.IsChecked = prefs.SmartQueue;
        }

        // Botão da página Playlists: liga/desliga a música automática (fila inteligente)
        void PlAuto_Click(object s, RoutedEventArgs e)
        {
            prefs.SmartQueue = !prefs.SmartQueue;
            prefs.Save();
            UpdateSmartButton();
            RefreshSmartPlaylists();
            if (prefs.SmartQueue) SmartQueueFill();
            Toast(prefs.SmartQueue ? "Música automática ligada" : "Música automática desligada");
        }

        void PrefSmart_Click(object s, RoutedEventArgs e)
        {
            prefs.SmartQueue = ((System.Windows.Controls.CheckBox)s).IsChecked == true;
            prefs.Save();
            UpdateSmartButton();
            RefreshSmartPlaylists();
            if (prefs.SmartQueue) SmartQueueFill();
        }

        void PrefSmartAhead_Click(object s, RoutedEventArgs e)
        {
            int i = Array.IndexOf(SmartAheadSteps, prefs.SmartAhead);
            prefs.SmartAhead = SmartAheadSteps[(i + 1) % SmartAheadSteps.Length];
            prefs.Save();
            PrefSmartAheadBtn.Content = T.Get("Músicas à frente: {0}", prefs.SmartAhead);
            SmartQueueFill();
        }

    }
}
