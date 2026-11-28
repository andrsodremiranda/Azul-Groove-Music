using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace AzulGroove
{
    // "Em alta agora": vídeos de música do momento no YouTube, na aba Recomendados (não depende do seu gosto)
    public partial class MainWindow
    {
        readonly ObservableCollection<YtResult> trendRecs = new ObservableCollection<YtResult>();
        static readonly string TrendFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "youtube-trending.json");
        static readonly TimeSpan TrendTtl = TimeSpan.FromHours(3);
        const int TrendMax = 24;
        bool trendLoading, trendDiskLoaded;
        long trendTicks, trendTryTicks;

        void SetTrendStatus(string text) { if (TrendStatus != null) TrendStatus.Text = text; }

        void InitTrending() { TrendYtList.ItemsSource = trendRecs; }

        // O que buscar: o ano e o mês atuais deixam o YouTube trazer o que está bombando agora (e a lista muda ao longo do tempo)
        static List<string> TrendQueries()
        {
            var now = DateTime.Now;
            string year = now.Year.ToString();
            string month = now.ToString("MMMM yyyy", new System.Globalization.CultureInfo("pt-BR"));
            return new List<string>
            {
                "músicas mais tocadas " + month,
                "top músicas Brasil " + year + " clipe oficial",
                "top hits internacional " + year + " official video",
                "lançamentos música da semana " + year
            };
        }

        void LoadTrendFromDisk()
        {
            trendDiskLoaded = true;
            try
            {
                if (!File.Exists(TrendFile)) return;
                var cache = JsonSerializer.Deserialize<HomeRecCache>(File.ReadAllText(TrendFile));
                if (cache?.Items == null || cache.Items.Count == 0) return;
                trendTicks = cache.Ticks;
                trendRecs.Clear();
                foreach (var c in cache.Items.Where(c => c != null && YtIdRx.IsMatch(c.Id ?? string.Empty)).Take(TrendMax))
                    trendRecs.Add(new YtResult { Id = c.Id, Title = c.Title, Channel = c.Channel, Duration = c.Duration });
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load YouTube trending: " + ex.Message); }
        }

        void SaveTrend(List<YtResult> list)
        {
            string json = JsonSerializer.Serialize(new HomeRecCache
            {
                Ticks = trendTicks,
                Items = list.Select(r => new YtCacheItem { Id = r.Id, Title = r.Title, Channel = r.Channel, Duration = r.Duration }).ToList()
            });
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(TrendFile));
                    string temp = TrendFile + ".tmp";
                    File.WriteAllText(temp, json);
                    File.Move(temp, TrendFile, true);
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not save YouTube trending: " + ex.Message); }
            });
        }

        // Chamado ao abrir a aba Recomendados
        void EnsureTrendLoaded()
        {
            if (!trendDiskLoaded) LoadTrendFromDisk();
            bool stale = trendRecs.Count == 0 || DateTime.UtcNow.Ticks - trendTicks > TrendTtl.Ticks;
            if (!stale) { if (trendRecs.Count > 0) SetTrendStatus(T.Get("Música do momento no YouTube")); return; }
            if (!File.Exists(System.IO.Path.Combine(ToolsDir, "yt-dlp.exe")))
            {
                if (trendRecs.Count == 0) SetTrendStatus(T.Get("Clique em Atualizar para preparar o YouTube e ver as recomendações"));
                return;
            }
            if (DateTime.UtcNow.Ticks - trendTryTicks < TimeSpan.FromMinutes(10).Ticks) return;
            _ = TrendFetchAsync(false);
        }

        void TrendRefresh_Click(object s, RoutedEventArgs e) => _ = TrendFetchAsync(true);

        async Task TrendFetchAsync(bool manual)
        {
            if (trendLoading) return;
            if (ytBusy) { if (manual) SetTrendStatus(T.Get("Aguarde a sincronização do YouTube terminar")); return; }
            trendLoading = true;
            trendTryTicks = DateTime.UtcNow.Ticks;
            CancellationToken ct = ytDlCts.Token;
            SetTrendStatus(T.Get("Buscando recomendações..."));
            try
            {
                if (!File.Exists(System.IO.Path.Combine(ToolsDir, "yt-dlp.exe")))
                {
                    if (!manual) return;
                    SetTrendStatus(T.Get("Preparando o YouTube pela primeira vez (pode demorar)..."));
                    await EnsureYtToolsAsync(ct, false);
                    SetTrendStatus(T.Get("Buscando recomendações..."));
                }
                var known = new HashSet<string>(lib.Select(i => YtIdInName.Match(i.FilePath ?? string.Empty)).Where(m => m.Success).Select(m => m.Groups[1].Value));
                var lists = new List<List<YtResult>>();
                foreach (string query in TrendQueries())
                {
                    ct.ThrowIfCancellationRequested();
                    var list = new List<YtResult>();
                    lists.Add(list);
                    var args = new[]
                    {
                        "ytsearch10:" + query, "--flat-playlist", "--no-warnings", "--ignore-errors", "--skip-download", "--ignore-config",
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
                        // só clipes e músicas: sem lives, sem mixes de horas e sem vídeos muito curtos
                        if (len < TimeSpan.FromSeconds(60) || len > TimeSpan.FromMinutes(10)) return;
                        lock (list) list.Add(new YtResult { Id = id, Title = p[1].Trim(), Channel = p[2].Trim(), Duration = p[3].Trim() });
                    }, YtErrLine, ct);
                    ct.ThrowIfCancellationRequested();
                    var merged = HomeRecMerge(lists, known).Take(TrendMax).ToList();   // mostra o que já chegou, sem esperar as outras buscas
                    if (merged.Count > 0 && page == 11)
                    {
                        var before = trendRecs.Where(x => x.Id != null).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                        trendRecs.Clear();
                        foreach (var r in merged) trendRecs.Add(before.TryGetValue(r.Id, out YtResult same) ? same : r);   // reaproveita o item: a miniatura não baixa de novo
                    }
                }
                trendTicks = DateTime.UtcNow.Ticks;
                if (trendRecs.Count > 0) { SaveTrend(trendRecs.ToList()); SetTrendStatus(T.Get("Música do momento no YouTube")); }
                else SetTrendStatus(T.Get("Nada encontrado no YouTube"));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                App.LogError("Em alta agora", ex);
                SetTrendStatus(T.Get("Não foi possível carregar as recomendações (sem internet?)"));
            }
            finally { trendLoading = false; }
        }
    }
}
