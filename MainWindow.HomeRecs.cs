using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AzulGroove
{
    sealed class HomeRecCache
    {
        public long Ticks { get; set; }
        public List<YtCacheItem> Items { get; set; } = new List<YtCacheItem>();
    }

    // "Vídeos recomendados" no Início, como a página inicial do YouTube: miniaturas em fileira, escolhidas pelo que você ouve e pelos seus gostos
    public partial class MainWindow
    {
        readonly ObservableCollection<YtResult> homeRecs = new ObservableCollection<YtResult>();
        static readonly string HomeRecFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "youtube-home-recs.json");
        static readonly TimeSpan HomeRecTtl = TimeSpan.FromHours(6);
        const int HomeRecMax = 24;
        static readonly Regex YtIdInName = new Regex(@"\[([A-Za-z0-9_-]{11})\]\.[^.\\/]+$", RegexOptions.Compiled);
        bool homeRecLoading, homeRecDiskLoaded, homeRecScrolled;
        long homeRecTicks, homeRecTryTicks;   // homeRecTryTicks: última tentativa de busca (evita insistir sem parar quando a internet falha)

        void SetRecStatus(string text)
        {
            if (HomeRecStatus != null) HomeRecStatus.Text = text;
            if (RecsStatus != null) RecsStatus.Text = text;
        }

        void InitHomeRecs() { HomeRecList.ItemsSource = homeRecs; RecsYtList.ItemsSource = homeRecs; }

        // Chamado ao entrar no Início, ao digitar na busca e ao ligar/desligar a opção
        void HomeRecsUpdate()
        {
            if (HomeRecPanel == null) return;
            bool show = prefs.HomeRecs && page == 0 && Search.Text.Trim().Length == 0;
            HomeRecPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            homeRecScrolled = false;
            HomeRecsApplyLayout();
            if (!homeRecDiskLoaded) LoadHomeRecsFromDisk();
            bool stale = homeRecs.Count == 0 || DateTime.UtcNow.Ticks - homeRecTicks > HomeRecTtl.Ticks;
            if (!stale) return;
            if (DateTime.UtcNow.Ticks - homeRecTryTicks < TimeSpan.FromMinutes(10).Ticks) return;   // acabou de tentar: não busca de novo toda hora
            if (!File.Exists(System.IO.Path.Combine(ToolsDir, "yt-dlp.exe")))
            {
                // não baixa as ferramentas sozinho: o usuário confirma clicando em Atualizar
                if (homeRecs.Count == 0) SetRecStatus(T.Get("Clique em Atualizar para preparar o YouTube e ver as recomendações"));
                return;
            }
            _ = HomeRecsFetchAsync(false);
        }

        // A fileira ocupa espaço: some sozinha quando você rola a biblioteca para baixo (e volta ao chegar no topo) ou quando você clica em Ocultar
        void HomeRecsApplyLayout()
        {
            if (HomeRecScroll == null) return;
            HomeRecScroll.Visibility = !prefs.HomeRecsCollapsed && !homeRecScrolled ? Visibility.Visible : Visibility.Collapsed;
            HomeRecToggle.Content = T.Get(prefs.HomeRecsCollapsed ? "Mostrar" : "Ocultar");
        }

        void HomeRecToggle_Click(object s, RoutedEventArgs e)
        {
            prefs.HomeRecsCollapsed = !prefs.HomeRecsCollapsed;
            prefs.Save();
            HomeRecsApplyLayout();
        }

        void HomeRecsOnScroll(ScrollChangedEventArgs e)
        {
            if (HomeRecPanel == null || HomeRecPanel.Visibility != Visibility.Visible || prefs.HomeRecsCollapsed) return;
            // só recolhe se, depois de ganhar o espaço da fileira, a lista ainda tiver o que rolar (senão ficava abrindo e fechando)
            if (!homeRecScrolled && e.VerticalOffset > 40 && e.ExtentHeight > e.ViewportHeight + 220) { homeRecScrolled = true; HomeRecsApplyLayout(); }
            else if (homeRecScrolled && e.VerticalOffset < 1) { homeRecScrolled = false; HomeRecsApplyLayout(); }
        }

        void HomeRecRefresh_Click(object s, RoutedEventArgs e) => _ = HomeRecsFetchAsync(true);

        // A fileira rola na horizontal com a roda do mouse
        void HomeRecScroll_Wheel(object s, MouseWheelEventArgs e)
        {
            if (s is ScrollViewer sv) { sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta); e.Handled = true; }
        }

        void PrefHomeRecs_Click(object s, RoutedEventArgs e)
        {
            prefs.HomeRecs = ((CheckBox)s).IsChecked == true;
            prefs.Save();
            HomeRecsUpdate();
        }

        void LoadHomeRecsFromDisk()
        {
            homeRecDiskLoaded = true;
            try
            {
                if (!File.Exists(HomeRecFile)) return;
                var cache = JsonSerializer.Deserialize<HomeRecCache>(File.ReadAllText(HomeRecFile));
                if (cache?.Items == null || cache.Items.Count == 0) return;
                homeRecTicks = cache.Ticks;
                homeRecs.Clear();
                foreach (var c in cache.Items.Where(c => c != null && YtIdRx.IsMatch(c.Id ?? string.Empty)).Take(HomeRecMax))
                    homeRecs.Add(new YtResult { Id = c.Id, Title = c.Title, Channel = c.Channel, Duration = c.Duration });
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load YouTube recommendations: " + ex.Message); }
        }

        void SaveHomeRecs(List<YtResult> list)
        {
            string json = JsonSerializer.Serialize(new HomeRecCache
            {
                Ticks = homeRecTicks,
                Items = list.Select(r => new YtCacheItem { Id = r.Id, Title = r.Title, Channel = r.Channel, Duration = r.Duration }).ToList()
            });
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(HomeRecFile));
                    string temp = HomeRecFile + ".tmp";
                    File.WriteAllText(temp, json);
                    File.Move(temp, HomeRecFile, true);
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not save YouTube recommendations: " + ex.Message); }
            });
        }

        // O que buscar: artistas e estilos que você marcou + artistas que você mais ouve (sempre com um pouco de sorteio, para a lista mudar)
        List<string> HomeRecQueries()
        {
            var rnd = new Random();
            var top = lib.Where(i => !i.IsVideo && !i.IsStream && !string.IsNullOrWhiteSpace(i.Artist) && plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count > 0)
                         .GroupBy(i => i.Artist.Trim(), StringComparer.OrdinalIgnoreCase)
                         .OrderByDescending(g => g.Sum(i => plays[i.FilePath].Count)).Take(8).Select(g => g.Key);
            IEnumerable<string> Pick(IEnumerable<string> src, int n) =>
                src.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(_ => rnd.Next()).Take(n);
            var qs = new List<string>();
            var likedNames = LikedArtistCounts().OrderByDescending(kv => kv.Value).Take(8).Select(kv => kv.Key).ToList();
            var usedArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string a in Pick(likedNames, 2)) { qs.Add(a + " músicas"); usedArtists.Add(a); }   // artistas das músicas curtidas (♥) vêm primeiro
            foreach (string a in Pick(prefs.TasteArtists.Concat(top).Where(x => !usedArtists.Contains((x ?? string.Empty).Trim())), 3 - qs.Count)) qs.Add(a + " músicas");
            foreach (string g in Pick(prefs.TasteGenres, 2)) qs.Add(g + " melhores músicas");
            if (qs.Count == 0) { qs.Add("músicas mais tocadas"); qs.Add("novos lançamentos músicas"); }
            return qs.Take(4).ToList();
        }

        // Intercala os resultados de cada busca (como a mistura do YouTube), sem repetir e sem o que você já tem baixado
        static List<YtResult> HomeRecMerge(List<List<YtResult>> lists, HashSet<string> known)
        {
            var seen = new HashSet<string>();
            var res = new List<YtResult>();
            for (int i = 0; res.Count < HomeRecMax; i++)
            {
                bool any = false;
                foreach (var l in lists)
                {
                    YtResult[] snap;
                    lock (l) snap = l.ToArray();
                    if (i >= snap.Length) continue;
                    any = true;
                    var r = snap[i];
                    if (known.Contains(r.Id) || !seen.Add(r.Id)) continue;
                    res.Add(r);
                    if (res.Count >= HomeRecMax) break;
                }
                if (!any) break;
            }
            return res;
        }

        // Aba Recomendados: vídeos do YouTube pelo seu gosto + coisas da própria biblioteca
        void EnsureRecsLoaded()
        {
            if (!homeRecDiskLoaded) LoadHomeRecsFromDisk();
            bool stale = homeRecs.Count == 0 || DateTime.UtcNow.Ticks - homeRecTicks > HomeRecTtl.Ticks;
            if (!stale) { if (homeRecs.Count > 0) SetRecStatus(T.Get("Pelo que você ouve e pelos seus gostos")); return; }
            if (!File.Exists(System.IO.Path.Combine(ToolsDir, "yt-dlp.exe")))
            {
                if (homeRecs.Count == 0) SetRecStatus(T.Get("Clique em Atualizar para preparar o YouTube e ver as recomendações"));
                return;
            }
            if (DateTime.UtcNow.Ticks - homeRecTryTicks < TimeSpan.FromMinutes(10).Ticks) return;
            _ = HomeRecsFetchAsync(false);
        }

        void RefreshRecsView()
        {
            if (RecsView == null) return;
            try
            {
                RefreshLikedCards();
                EnsureTrendLoaded();
                EnsureRecsLoaded();
                var rnd = new Random();
                var songs = lib.Where(i => i != null && !i.IsVideo && !i.IsStream && !string.IsNullOrEmpty(i.FilePath)).ToList();
                long monthAgo = DateTime.UtcNow.AddDays(-30).Ticks;
                var top = songs.Where(i => plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count > 0)
                               .OrderByDescending(i => plays[i.FilePath].Count).ThenByDescending(i => plays[i.FilePath].LastTicks).Take(12).ToList();
                var topSet = new HashSet<Item>(top);
                var old = songs.Where(i => !topSet.Contains(i) && plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count >= 2 && st.LastTicks < monthAgo)
                               .OrderBy(_ => rnd.Next()).Take(12).ToList();
                var fresh = songs.Where(i => !plays.ContainsKey(i.FilePath)).OrderBy(_ => rnd.Next()).Take(12).ToList();
                RecsTopList.ItemsSource = top; RecsTopPanel.Visibility = top.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                RecsOldList.ItemsSource = old; RecsOldPanel.Visibility = old.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                RecsNewList.ItemsSource = fresh; RecsNewPanel.Visibility = fresh.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { App.LogError("Recomendados", ex); }
        }

        async Task HomeRecsFetchAsync(bool manual)
        {
            if (homeRecLoading) return;
            if (ytBusy) { if (manual) SetRecStatus(T.Get("Aguarde a sincronização do YouTube terminar")); return; }
            homeRecLoading = true;
            homeRecTryTicks = DateTime.UtcNow.Ticks;
            CancellationToken ct = ytDlCts.Token;
            SetRecStatus(T.Get("Buscando recomendações..."));
            try
            {
                if (!File.Exists(System.IO.Path.Combine(ToolsDir, "yt-dlp.exe")))
                {
                    if (!manual) return;
                    SetRecStatus(T.Get("Preparando o YouTube pela primeira vez (pode demorar)..."));
                    await EnsureYtToolsAsync(ct, false);
                    SetRecStatus(T.Get("Buscando recomendações..."));
                }
                var known = new HashSet<string>(lib.Select(i => YtIdInName.Match(i.FilePath ?? string.Empty)).Where(m => m.Success).Select(m => m.Groups[1].Value));
                var lists = new List<List<YtResult>>();
                foreach (string query in HomeRecQueries())
                {
                    ct.ThrowIfCancellationRequested();
                    var list = new List<YtResult>();
                    lists.Add(list);
                    var args = new[]
                    {
                        "ytsearch8:" + query, "--flat-playlist", "--no-warnings", "--ignore-errors", "--skip-download", "--ignore-config",
                        "--socket-timeout", "10", "--extractor-retries", "1",
                        "--print", "%(id)s\t%(title)s\t%(channel,uploader|)s\t%(duration_string|)s"
                    };
                    await RunYtAsync(args, line =>
                    {
                        string[] p = line.Split('\t');
                        if (p.Length < 4) return;
                        string id = p[0].Trim();
                        if (!YtIdRx.IsMatch(id)) return;
                        TimeSpan len = ParseYtDuration(p[3].Trim());
                        if (len <= TimeSpan.Zero || len > TimeSpan.FromMinutes(15)) return;   // sem lives e sem vídeos enormes
                        lock (list) list.Add(new YtResult { Id = id, Title = p[1].Trim(), Channel = p[2].Trim(), Duration = p[3].Trim() });
                    }, YtErrLine, ct);
                    ct.ThrowIfCancellationRequested();
                    var merged = HomeRecMerge(lists, known);   // já mostra o que chegou, sem esperar as outras buscas
                    if (merged.Count > 0 && (prefs.HomeRecs || page == 11))
                    {
                        var before = homeRecs.Where(x => x.Id != null).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                        homeRecs.Clear();
                        foreach (var r in merged) homeRecs.Add(before.TryGetValue(r.Id, out YtResult same) ? same : r);   // reaproveita o item: a miniatura não baixa de novo
                    }
                }
                homeRecTicks = DateTime.UtcNow.Ticks;
                if (homeRecs.Count > 0) { SaveHomeRecs(homeRecs.ToList()); SetRecStatus(T.Get("Pelo que você ouve e pelos seus gostos")); }
                else SetRecStatus(T.Get("Nada encontrado no YouTube"));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                App.LogError("Recomendados no Início", ex);
                SetRecStatus(T.Get("Não foi possível carregar as recomendações (sem internet?)"));
            }
            finally { homeRecLoading = false; }
        }
    }
}
