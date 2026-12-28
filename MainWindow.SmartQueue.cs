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
        public Dictionary<string, int> Skips { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);       // faixa -> vezes que foi pulada antes da metade
        public Dictionary<string, long> SkipAt { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);    // faixa -> quando foi pulada pela última vez (o peso do pulo diminui com o tempo)
        public Dictionary<string, int> Chosen { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);     // faixa -> vezes que você mandou tocar a seguir ou pôs na fila
        public Dictionary<string, long> ChosenAt { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); // faixa -> quando você escolheu pela última vez
        public Dictionary<string, int> Done { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);       // faixa -> vezes que você ouviu até o fim
        public List<string> Seen { get; set; } = new List<string>();                                                              // ids já sugeridos (nunca repete)
        public List<string> Blocked { get; set; } = new List<string>();                                                           // faixas que você pediu para nunca sugerir
        public List<string> BlockedArtists { get; set; } = new List<string>();                                                    // artistas que você pediu para nunca sugerir
    }

    // Fila inteligente: a cada troca de música o app completa a fila sozinho, aprendendo com o seu uso
    // (quanto você ouve cada faixa/artista, quão recente, em que hora do dia, o que você pula, o que você ouve até o fim
    // e o que você mesmo manda tocar a seguir).
    public partial class MainWindow
    {
        static readonly string SmartFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "smartqueue.json");
        int smartEndFlag;   // 1 = já conferiu a fila perto do fim desta faixa

        SmartState smart;
        readonly HashSet<string> smartBlockTracks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> smartBlockArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Random smartRnd = new Random();

        // Cache da parte do cálculo que só muda quando você ouve, pula, curte ou muda a biblioteca (v1.11.0):
        // as escolhas seguintes reaproveitam as notas fixas e só somam o que depende da faixa que está tocando
        SmartCtx smartBase;
        int smartBaseSig;
        DateTime smartBaseAt;
        bool smartDirty = true;

        void LoadSmart()
        {
            if (smart != null) return;
            try { if (File.Exists(SmartFile)) smart = JsonSerializer.Deserialize<SmartState>(File.ReadAllText(SmartFile)); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load smart queue state: " + ex.Message); }
            smart = smart ?? new SmartState();
            smart.Skips = new Dictionary<string, int>(smart.Skips ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
            smart.SkipAt = new Dictionary<string, long>(smart.SkipAt ?? new Dictionary<string, long>(), StringComparer.OrdinalIgnoreCase);
            smart.Chosen = new Dictionary<string, int>(smart.Chosen ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
            smart.ChosenAt = new Dictionary<string, long>(smart.ChosenAt ?? new Dictionary<string, long>(), StringComparer.OrdinalIgnoreCase);
            smart.Done = new Dictionary<string, int>(smart.Done ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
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

        // Pular uma faixa antes de ela contar como reprodução (30 s) ou antes da metade é sinal de que você não quis ouvir aquilo
        void SmartNoteSkip()
        {
            if (!prefs.SmartQueue || cur == null) return;
            long len = Volatile.Read(ref curLen), pos = Volatile.Read(ref curTime);
            bool early = ReferenceEquals(countItem, cur) || (len > 0 && pos < len / 2);
            if (!early) return;
            LoadSmart();
            smart.Skips.TryGetValue(cur.FilePath, out int n);
            smart.Skips[cur.FilePath] = n + 1;
            smart.SkipAt[cur.FilePath] = DateTime.UtcNow.Ticks;
            smartDirty = true;
            SaveSmart();
        }

        // A faixa tocou até o fim: sinal forte de que você gosta, e um pulo antigo dela é perdoado
        void SmartNoteFinish()
        {
            if (!prefs.SmartQueue || cur == null || cur.IsStream) return;
            LoadSmart();
            string path = cur.FilePath;
            smart.Done.TryGetValue(path, out int n);
            smart.Done[path] = n + 1;
            if (smart.Skips.TryGetValue(path, out int sk))
            {
                if (sk <= 1) { smart.Skips.Remove(path); smart.SkipAt.Remove(path); }
                else smart.Skips[path] = sk - 1;
            }
            smartDirty = true;
            SaveSmart();
        }

        // Você mesmo mandou tocar a seguir (ou pôs na fila): é o sinal mais claro do que você quer ouvir
        void SmartNoteChosen(Item it)
        {
            if (it == null || it.IsStream) return;
            LoadSmart();
            smart.Chosen.TryGetValue(it.FilePath, out int n);
            smart.Chosen[it.FilePath] = n + 1;
            smart.ChosenAt[it.FilePath] = DateTime.UtcNow.Ticks;
            smartDirty = true;
            SaveSmart();
        }

        static double SmartDecay(long ticks) => SmartDecay(ticks, 30.0);   // meia-vida de 30 dias: o que você ouviu semana passada pesa mais que o de meses atrás

        static double SmartDecay(long ticks, double halfLifeDays)
        {
            double days = Math.Max(0, (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerDay);
            return Math.Pow(0.5, days / halfLifeDays);
        }

        // Chamado a cada troca de faixa: mantém a fila com pelo menos "SmartAhead" músicas escolhidas pelo seu gosto.
        // Também roda ao abrir o app (sem nada tocando), para a próxima já estar pronta antes de você apertar play.
        void SmartQueueFill()
        {
            try
            {
                if (!prefs.SmartQueue || _mp == null || repeat == 2) return;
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
                if (!prefs.SmartQueue || cur == null) return;
                if (queue.Count == 0) SmartQueueFill();
                else QueuePreloadCheck();   // fila cheia, mas faltam músicas novas: última chance de achar antes de a atual acabar
            }
            catch (Exception ex) { App.LogError("Fila inteligente (fim da faixa)", ex); }
        }

        sealed class SmartCtx
        {
            public List<Item> Cand;
            public Dictionary<string, double> Artist = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, double> ArtistSkips = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            public double MaxArtist = 1;
            public HashSet<string> LibArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<Item, double> Static;   // nota fixa de cada faixa (vem do cache)
            public readonly Dictionary<string, double> Session = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);    // artistas das últimas faixas que você ouviu
            public readonly Dictionary<string, int> QueueArtists = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);     // artistas que já estão na fila (para variar)
            public int Hour;
        }

        // Cada posição é uma "razão" que soma nota; as duas maiores da faixa escolhida aparecem ao passar o mouse na fila
        static readonly string[] SmartReasons =
        {
            "você ouve bastante", "costuma ouvir nesta hora", "ainda não ouvida", "nova na biblioteca",
            "artista que você curte", "mesmo artista da faixa atual", "mesmo álbum da faixa atual", "está nas favoritas", "combina com os gostos que você marcou",
            "você escolheu antes", "você costuma ouvir até o fim", "combina com o que você ouviu agora"
        };

        bool SmartBlocked(Item i) => smartBlockTracks.Contains(i.FilePath) || (!string.IsNullOrEmpty(i.Artist) && smartBlockArtists.Contains(i.Artist));

        // A parte pesada (varrer a biblioteca inteira) fica em cache e só é refeita quando algo mudou de verdade;
        // a cada preenchimento só se monta a lista de candidatas e o que depende da faixa atual e da fila
        SmartCtx SmartBuildCtx()
        {
            int sig = HashCode.Combine(lib.Count, favs.Count, onlineLikes.Count, prefs.TasteGenres.Count, prefs.TasteArtists.Count, prefs.TasteDiscovery, DateTime.Now.Hour);
            if (smartBase == null || smartDirty || sig != smartBaseSig || (DateTime.UtcNow - smartBaseAt).TotalMinutes > 3)
            {
                smartBase = SmartBuildBase();
                smartBaseSig = sig; smartBaseAt = DateTime.UtcNow; smartDirty = false;
            }
            SmartCtx b = smartBase;
            var ctx = new SmartCtx { Hour = b.Hour, Artist = b.Artist, ArtistSkips = b.ArtistSkips, MaxArtist = b.MaxArtist, LibArtists = b.LibArtists, Static = b.Static };

            // artistas das últimas faixas (sem contar a que está tocando, que já tem bônus próprio)
            int idx = 0;
            foreach (Item r in recent.Take(9))
            {
                if (idx++ == 0 && ReferenceEquals(r, cur)) continue;
                if (r == null || r.IsStream || string.IsNullOrWhiteSpace(r.Artist)) continue;
                ctx.Session.TryGetValue(r.Artist, out double sv);
                ctx.Session[r.Artist] = sv + 1.0;
            }
            foreach (Item q in queue)
            {
                if (q == null || string.IsNullOrWhiteSpace(q.Artist)) continue;
                ctx.QueueArtists.TryGetValue(q.Artist, out int qn);
                ctx.QueueArtists[q.Artist] = qn + 1;
            }

            var recentSet = new HashSet<Item>(recent.Take(15));
            var inQueue = new HashSet<Item>(queue);
            bool Ok(Item i) => !i.IsVideo && !i.IsStream && !ReferenceEquals(i, cur) && !inQueue.Contains(i) && !SmartBlocked(i);
            ctx.Cand = lib.Where(i => Ok(i) && !recentSet.Contains(i)).ToList();
            if (ctx.Cand.Count == 0) ctx.Cand = lib.Where(Ok).ToList();   // biblioteca pequena: deixa repetir
            return ctx;
        }

        SmartCtx SmartBuildBase()
        {
            var ctx = new SmartCtx { Hour = DateTime.Now.Hour, Static = new Dictionary<Item, double>() };

            // afinidade por artista (reproduções e escolhas suas, com peso maior para as recentes) e artistas que você mais pula
            foreach (Item it in lib)
            {
                if (string.IsNullOrWhiteSpace(it.Artist)) continue;
                ctx.LibArtists.Add(it.Artist);
                if (plays.TryGetValue(it.FilePath, out PlayStat st) && st.Count > 0)
                {
                    ctx.Artist.TryGetValue(it.Artist, out double a);
                    ctx.Artist[it.Artist] = a + st.Count * SmartDecay(st.LastTicks);
                }
                if (smart.Chosen.TryGetValue(it.FilePath, out int ch) && ch > 0)
                {
                    double w = smart.ChosenAt.TryGetValue(it.FilePath, out long cat) ? SmartDecay(cat, 45.0) : 0.5;
                    ctx.Artist.TryGetValue(it.Artist, out double a);
                    ctx.Artist[it.Artist] = a + 1.5 * ch * w;
                }
                if (smart.Skips.TryGetValue(it.FilePath, out int sk))
                {
                    double w = smart.SkipAt.TryGetValue(it.FilePath, out long at) ? SmartDecay(at, 21.0) : 1.0;
                    ctx.ArtistSkips.TryGetValue(it.Artist, out double b);
                    ctx.ArtistSkips[it.Artist] = b + sk * w;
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
            double s;
            if (parts == null && ctx.Static != null)
            {
                if (!ctx.Static.TryGetValue(it, out s)) { s = SmartStaticScore(it, ctx, null); ctx.Static[it] = s; }
            }
            else s = SmartStaticScore(it, ctx, parts);
            return s + SmartDynamicScore(it, ctx, parts);
        }

        // Parte da nota que só depende da faixa e do seu histórico (vai para o cache)
        double SmartStaticScore(Item it, SmartCtx ctx, double[] parts)
        {
            double s = 0;
            void Add(int reason, double v) { s += v; if (parts != null) parts[reason] = v; }
            string path = it.FilePath;
            if (plays.TryGetValue(path, out PlayStat st) && st.Count > 0)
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
                if (ctx.ArtistSkips.TryGetValue(it.Artist, out double ask)) s -= 0.4 * Math.Min(ask, 3.0);
            }
            if (smart.Skips.TryGetValue(path, out int skips) && skips > 0)
            {
                double w = smart.SkipAt.TryGetValue(path, out long at) ? SmartDecay(at, 21.0) : 1.0;   // o pulo pesa menos com o tempo, mas nunca some de vez
                s -= 1.5 * Math.Min(skips, 4) * (0.25 + 0.75 * w);
            }
            if (favs.Contains(path)) Add(7, 1.2);                                         // favoritas (♥) têm preferência
            double taste = TasteBonus(it, ctx.Artist.Count >= 5);                         // o que a pessoa marcou no assistente de gostos
            if (taste > 0) Add(8, taste);
            if (smart.Chosen.TryGetValue(path, out int chosen) && chosen > 0)
            {
                double w = smart.ChosenAt.TryGetValue(path, out long cat) ? SmartDecay(cat, 45.0) : 0.5;
                Add(9, 1.4 * Math.Log(1 + chosen) * (0.3 + 0.7 * w));                     // você mesmo mandou tocar: sinal mais forte que ouvir
            }
            if (smart.Done.TryGetValue(path, out int done) && done > 0) Add(10, 0.5 * Math.Log(1 + done));   // costuma ouvir até o fim
            return s;
        }

        // Parte da nota que muda a cada troca de faixa: o que está tocando, o que você ouviu agora há pouco e o que já está na fila
        double SmartDynamicScore(Item it, SmartCtx ctx, double[] parts)
        {
            double s = 0;
            void Add(int reason, double v) { s += v; if (parts != null) parts[reason] = v; }
            if (!string.IsNullOrWhiteSpace(it.Artist))
            {
                if (cur != null && string.Equals(it.Artist, cur.Artist, StringComparison.OrdinalIgnoreCase)) Add(5, 1.5);   // combina com a que está tocando
                if (ctx.Session.TryGetValue(it.Artist, out double ses)) Add(11, Math.Min(1.2, 0.4 * ses));                   // e com o clima das últimas
                if (ctx.QueueArtists.TryGetValue(it.Artist, out int qa) && qa >= 2) s -= 0.9 * (qa - 1);                      // variedade: não enche a fila de um artista só
            }
            if (cur != null && !string.IsNullOrWhiteSpace(it.Album) && string.Equals(it.Album, cur.Album, StringComparison.OrdinalIgnoreCase)) Add(6, 0.8);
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
            // guarda só as 6 melhores (uma passada, sem ordenar a biblioteca inteira).
            // Biblioteca muito grande: avalia uma amostra sorteada, o que mantém a escolha rápida
            const int N = 6, Sample = 4000;
            var topItem = new Item[N]; var topScore = new double[N]; int count = 0;
            int total = ctx.Cand.Count, visit = Math.Min(total, Sample);
            for (int k = 0; k < visit; k++)
            {
                Item it = total <= Sample ? ctx.Cand[k] : ctx.Cand[smartRnd.Next(total)];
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
            if (!string.IsNullOrWhiteSpace(chosen.Artist))
            {
                ctx.QueueArtists.TryGetValue(chosen.Artist, out int qn);
                ctx.QueueArtists[chosen.Artist] = qn + 1;
            }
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

        static readonly Regex SmartNormRx = new Regex(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> smartNormCache = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();

        // Mesmo texto, sem acento de pontuação e em minúsculas. Guarda os resultados: os artistas se repetem muito (milhares de faixas, poucas centenas de artistas)
        static string SmartNorm(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (smartNormCache.TryGetValue(s, out string hit)) return hit;
            string r = SmartNormRx.Replace(s.ToLowerInvariant(), string.Empty);
            if (smartNormCache.Count > 20000) smartNormCache.Clear();   // limite: nunca cresce sem parar
            smartNormCache[s] = r;
            return r;
        }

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

        static readonly int[] NewAheadSteps = { 1, 2, 3, 5 };

        void PrefNewQ_Click(object s, RoutedEventArgs e)
        {
            prefs.NewInQueue = ((System.Windows.Controls.CheckBox)s).IsChecked == true;
            prefs.Save();
            if (prefs.NewInQueue) QueuePreloadCheck();
        }

        void PrefNewAhead_Click(object s, RoutedEventArgs e)
        {
            int i = Array.IndexOf(NewAheadSteps, prefs.NewAhead);
            prefs.NewAhead = NewAheadSteps[(i + 1) % NewAheadSteps.Length];
            prefs.Save();
            PrefNewAheadBtn.Content = T.Get("Músicas novas à frente: {0}", prefs.NewAhead);
            QueuePreloadCheck();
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
