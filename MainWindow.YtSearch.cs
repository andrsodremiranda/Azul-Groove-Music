using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace AzulGroove
{
    // Um resultado da busca online (aparece acima dos resultados da biblioteca)
    sealed class YtResult : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        string state = string.Empty; bool canDownload = true, canListen = true;
        public string Id { get; set; }
        public string Title { get; set; }
        public string Channel { get; set; }
        public string Duration { get; set; }
        public string Source { get; set; } = "yt";   // "yt" YouTube, "sc" SoundCloud, "bc" Bandcamp, "mc" Mixcloud, "sp" Spotify (toca pelo YouTube), "web" outro site que o yt-dlp entende
        public string Cover { get; set; }            // capa/miniatura (endereço http); no YouTube ela é calculada pelo número do vídeo
        string url;
        public string Url { get => url ?? (IsYouTube ? "https://www.youtube.com/watch?v=" + Id : null); set => url = value; }   // endereço da faixa (o yt-dlp entende todos)
        public bool IsYouTube => Source == "yt";
        public bool IsSoundCloud => Source == "sc";
        public string Key => (IsYouTube ? string.Empty : Source + ":") + Id;   // chave do cache do endereço de áudio
        public string SourceLabel => Source == "sc" ? "SoundCloud" : Source == "bc" ? "Bandcamp" : Source == "mc" ? "Mixcloud" : Source == "sp" ? "Spotify" : Source == "web" ? "Web" : "YouTube";
        public string FolderName => IsYouTube ? "Avulsos" : Source == "web" ? "Outros" : SourceLabel;   // pasta dentro de Audio/ onde o download fica
        public string ThumbGlyph => IsYouTube || !string.IsNullOrEmpty(Cover) ? string.Empty : Source == "sc" ? "SC" : Source == "bc" ? "BC" : Source == "mc" ? "MC" : Source == "sp" ? "SP" : "WEB";   // sem capa: mostra a sigla
        public Visibility VideoVisibility => IsYouTube ? Visibility.Visible : Visibility.Collapsed;   // só o YouTube tem o botão de vídeo
        public string CoverUrl => IsYouTube ? "https://i.ytimg.com/vi/" + Id + "/hqdefault.jpg" : Cover;   // capa usada no player quando você clica em Ouvir

        // Miniatura na lista (YouTube: endereço fixo pelo número do vídeo; outras fontes: a capa que a própria fonte entregou); baixa em segundo plano
        System.Windows.Media.ImageSource thumb;
        public System.Windows.Media.ImageSource Thumb
        {
            get
            {
                if (thumb != null) return thumb;
                string thumbUrl = IsYouTube ? (string.IsNullOrEmpty(Id) ? null : "https://i.ytimg.com/vi/" + Id + "/mqdefault.jpg") : Cover;
                if (string.IsNullOrEmpty(thumbUrl)) return null;
                try
                {
                    if (!Uri.TryCreate(thumbUrl, UriKind.Absolute, out Uri thumbUri) || (thumbUri.Scheme != Uri.UriSchemeHttp && thumbUri.Scheme != Uri.UriSchemeHttps)) return null;
                    var img = new System.Windows.Media.Imaging.BitmapImage();
                    img.BeginInit();
                    img.UriSource = thumbUri;
                    img.DecodePixelWidth = 192;
                    img.EndInit();
                    thumb = img;
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load thumbnail: " + ex.Message); }
                return thumb;
            }
        }
        public string Subtitle => string.Join("  ·  ", new[] { IsYouTube ? null : SourceLabel, Channel, Duration }.Where(x => !string.IsNullOrWhiteSpace(x)));
        public static Func<string, bool> LikeLookup;   // quem sabe se uma faixa está curtida (ligado pela janela principal)
        public bool Liked => LikeLookup != null && !string.IsNullOrEmpty(Url) && LikeLookup(Url);
        public string LikeGlyph => Liked ? "♥" : "♡";
        public void RaiseLike() { Raise(nameof(LikeGlyph)); }
        public string State { get => state; set { if (state == value) return; state = value; Raise(nameof(State)); } }
        public bool CanDownload { get => canDownload; set { if (canDownload == value) return; canDownload = value; Raise(nameof(CanDownload)); } }
        public bool CanListen { get => canListen; set { if (canListen == value) return; canListen = value; Raise(nameof(CanListen)); } }
        void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    sealed class YtCacheItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Channel { get; set; }
        public string Duration { get; set; }
        public string Source { get; set; }   // vazio nos caches antigos = YouTube
        public string Url { get; set; }
        public string Cover { get; set; }
    }

    sealed class YtCacheEntry
    {
        public long Ticks { get; set; }
        public List<YtCacheItem> Items { get; set; } = new List<YtCacheItem>();
    }

    // Busca no YouTube pela barra de pesquisa + download para o aparelho (usa o mesmo yt-dlp/ffmpeg da página YouTube)
    public partial class MainWindow
    {
        readonly ObservableCollection<YtResult> ytResults = new ObservableCollection<YtResult>();
        readonly SemaphoreSlim ytDlLock = new SemaphoreSlim(1, 1);
        readonly CancellationTokenSource ytDlCts = new CancellationTokenSource();
        DispatcherTimer ytSearchTimer;
        CancellationTokenSource ytSearchCts;
        string ytSearchLast;

        // ---------- Cache das buscas (memória + disco, 24 h, até 40 buscas) ----------
        static readonly string YtSearchCacheFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "youtube-search-cache.json");
        static readonly TimeSpan YtCacheTtl = TimeSpan.FromHours(24);
        const int YtCacheMax = 40;
        Dictionary<string, YtCacheEntry> ytCache;

        string YtKey(string q) => Regex.Replace(q.Trim().ToLowerInvariant(), @"\s+", " ") + (prefs.YtSearch ? "|yt" : string.Empty) + (prefs.ScSearch ? "|sc" : string.Empty) + (prefs.BcSearch ? "|bc" : string.Empty) + (prefs.McSearch ? "|mc" : string.Empty);

        void LoadYtCache()
        {
            if (ytCache != null) return;
            try
            {
                if (File.Exists(YtSearchCacheFile))
                    ytCache = JsonSerializer.Deserialize<Dictionary<string, YtCacheEntry>>(File.ReadAllText(YtSearchCacheFile));
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load YouTube search cache: " + ex.Message); }
            ytCache = ytCache ?? new Dictionary<string, YtCacheEntry>();
            long limit = (DateTime.UtcNow - YtCacheTtl).Ticks;
            foreach (string k in ytCache.Where(kv => kv.Value == null || kv.Value.Ticks < limit || kv.Value.Items == null || kv.Value.Items.Count == 0).Select(kv => kv.Key).ToList())
                ytCache.Remove(k);
        }

        bool TryYtCache(string q, out List<YtCacheItem> items)
        {
            items = null;
            LoadYtCache();
            if (!ytCache.TryGetValue(YtKey(q), out YtCacheEntry entry)) return false;
            if (entry.Ticks < (DateTime.UtcNow - YtCacheTtl).Ticks) { ytCache.Remove(YtKey(q)); return false; }
            items = entry.Items;
            return true;
        }

        void StoreYtCache(string q, List<YtResult> found)
        {
            if (found.Count == 0) return;
            LoadYtCache();
            ytCache[YtKey(q)] = new YtCacheEntry
            {
                Ticks = DateTime.UtcNow.Ticks,
                Items = found.Select(r => new YtCacheItem { Id = r.Id, Title = r.Title, Channel = r.Channel, Duration = r.Duration, Source = r.Source, Url = r.IsYouTube ? null : r.Url, Cover = r.IsYouTube ? null : r.Cover }).ToList()
            };
            while (ytCache.Count > YtCacheMax)
            {
                string oldest = ytCache.OrderBy(kv => kv.Value.Ticks).First().Key;
                ytCache.Remove(oldest);
            }
            string json = JsonSerializer.Serialize(ytCache);
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(YtSearchCacheFile));
                    string temp = YtSearchCacheFile + ".tmp";
                    File.WriteAllText(temp, json);
                    File.Move(temp, YtSearchCacheFile, true);
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not save YouTube search cache: " + ex.Message); }
            });
        }

        void PrefYtCacheClear_Click(object s, RoutedEventArgs e)
        {
            ytCache = new Dictionary<string, YtCacheEntry>();
            ytSearchLast = null;
            try { if (File.Exists(YtSearchCacheFile)) File.Delete(YtSearchCacheFile); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not delete YouTube search cache: " + ex.Message); }
            Toast("Cache da busca limpo");
        }

        void InitYtSearch()
        {
            YtResults.ItemsSource = ytResults;
            // "Baixar todas" aparece quando a busca é um link colado (playlist do Spotify, álbum do Bandcamp...) com mais de uma faixa
            ytResults.CollectionChanged += (a, b) =>
            {
                if (YtDownloadAllBtn != null)
                    YtDownloadAllBtn.Visibility = ytResults.Count > 1 && IsLinkQuery(Search.Text.Trim()) ? Visibility.Visible : Visibility.Collapsed;
            };
        }

        void YtSearchCancel()
        {
            try { ytSearchCts?.Cancel(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not cancel YouTube search: " + ex.Message); }
        }

        // Chamado quando o texto da busca muda (ou quando a opção é ligada/desligada)
        void YtSearchSchedule()
        {
            if (YtSearchPanel == null) return;
            string q = Search.Text.Trim();
            if (!YtSearchAllowed(q))
            {
                YtSearchCancel();
                ytSearchTimer?.Stop();
                YtSearchPanel.Visibility = Visibility.Collapsed;
                ytResults.Clear();
                ytSearchLast = null;
                return;
            }
            if (ytSearchTimer == null)
            {
                ytSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };   // espera parar de digitar
                ytSearchTimer.Tick += async (a, b) => { ytSearchTimer.Stop(); await YtSearchRunAsync(); };
            }
            YtSearchPanel.Visibility = Visibility.Visible;
            YtSearchTitle.Text = YtSearchTitleText(q);
            if (q == ytSearchLast) return;
            if (TryYtCache(q, out List<YtCacheItem> cached))   // já buscou isso antes: aparece na hora, sem rodar o yt-dlp
            {
                YtSearchCancel();
                ytSearchTimer.Stop();
                ytResults.Clear();
                foreach (var c in cached) ytResults.Add(new YtResult { Id = c.Id, Title = c.Title, Channel = c.Channel, Duration = c.Duration, Source = string.IsNullOrEmpty(c.Source) ? "yt" : c.Source, Url = c.Url, Cover = c.Cover });
                ytSearchLast = q;
                YtSearchStatus.Text = T.Get(ytResults.Count + " resultados (salvos)");
                YtPrefetch(ytResults.ToList());
                return;
            }
            YtSearchStatus.Text = YtSearchingText(q);
            ytSearchTimer.Stop(); ytSearchTimer.Start();
        }

        static readonly Regex ScIdRx = new Regex(@"^\d{1,15}$", RegexOptions.Compiled);

        // Põe o resultado na lista: YouTube primeiro, as outras fontes depois (cada uma na ordem em que chega)
        void YtAddResult(YtResult r)
        {
            if (!r.IsYouTube) { ytResults.Add(r); return; }
            int at = 0;
            while (at < ytResults.Count && ytResults[at].IsYouTube) at++;
            ytResults.Insert(at, r);
        }

        async Task YtSearchRunAsync()
        {
            string q = Search.Text.Trim();
            if (!YtSearchAllowed(q) || q == ytSearchLast) return;
            if (ytBusy) { YtSearchStatus.Text = T.Get("Aguarde a sincronização do YouTube terminar"); return; }
            YtSearchCancel();
            var cts = ytSearchCts = CancellationTokenSource.CreateLinkedTokenSource(ytDlCts.Token);
            CancellationToken ct = cts.Token;
            bool isLink = IsLinkQuery(q);
            bool useYt = !isLink && prefs.YtSearch, useSc = !isLink && prefs.ScSearch, useBc = !isLink && prefs.BcSearch, useMc = !isLink && prefs.McSearch;
            YtSearchStatus.Text = YtSearchingText(q);
            try
            {
                string ytdlp = System.IO.Path.Combine(ToolsDir, "yt-dlp.exe");
                if (!File.Exists(ytdlp))   // só prepara as ferramentas na primeira vez (a atualização diária fica para o download)
                {
                    YtSearchStatus.Text = T.Get("Preparando o YouTube pela primeira vez (pode demorar)...");
                    await EnsureYtToolsAsync(ct, false);
                    ct.ThrowIfCancellationRequested();
                    YtSearchStatus.Text = YtSearchingText(q);
                }

                var found = new List<YtResult>();
                var seen = new HashSet<string>();
                bool first = true;   // só mexida na thread da tela

                void Deliver(YtResult r)
                {
                    lock (found) { if (!seen.Add(r.Key)) return; found.Add(r); }
                    UI(() =>   // cada resultado aparece assim que o yt-dlp o entrega
                    {
                        if (ct.IsCancellationRequested || Search.Text.Trim() != q) return;
                        if (first) { first = false; ytResults.Clear(); }
                        YtAddResult(r);
                        YtSearchStatus.Text = T.Get(ytResults.Count + " resultados");
                    });
                }

                var jobs = new List<Task>();
                if (isLink) jobs.Add(LinkImportAsync(q, Deliver, ct));
                if (useYt)
                {
                    var args = new[]
                    {
                        "ytsearch10:" + q, "--flat-playlist", "--no-warnings", "--ignore-errors", "--skip-download", "--ignore-config",
                        "--socket-timeout", "10", "--extractor-retries", "1",
                        "--print", "%(id)s\t%(title)s\t%(channel,uploader|)s\t%(duration_string|)s"
                    };
                    jobs.Add(RunYtAsync(args, line =>
                    {
                        string[] p = line.Split('\t');
                        if (p.Length < 2) return;
                        string id = p[0].Trim();
                        if (!YtIdRx.IsMatch(id)) return;
                        Deliver(new YtResult
                        {
                            Id = id,
                            Title = p[1].Trim(),
                            Channel = p.Length > 2 ? p[2].Trim() : string.Empty,
                            Duration = p.Length > 3 && p[3].Trim() != "NA" ? p[3].Trim() : string.Empty
                        });
                    }, YtErrLine, ct));
                }
                if (useSc)
                {
                    var args = new[]
                    {
                        "scsearch10:" + q, "--flat-playlist", "--no-warnings", "--ignore-errors", "--skip-download", "--ignore-config",
                        "--socket-timeout", "10", "--extractor-retries", "1",
                        "--print", "%(id)s\t%(title)s\t%(uploader,channel|)s\t%(duration_string|)s\t%(url,webpage_url|)s"
                    };
                    jobs.Add(RunYtAsync(args, line =>
                    {
                        string[] p = line.Split('\t');
                        if (p.Length < 2) return;
                        string id = p[0].Trim();
                        if (!ScIdRx.IsMatch(id)) return;
                        string link = p.Length > 4 ? p[4].Trim() : string.Empty;
                        if (!link.StartsWith("http", StringComparison.OrdinalIgnoreCase) || link.IndexOf("soundcloud.com", StringComparison.OrdinalIgnoreCase) < 0)
                            link = "https://api.soundcloud.com/tracks/" + id;   // o yt-dlp também aceita o endereço da API pelo número da faixa
                        Deliver(new YtResult
                        {
                            Id = id,
                            Source = "sc",
                            Url = link,
                            Title = p[1].Trim(),
                            Channel = p.Length > 2 && p[2].Trim() != "NA" ? p[2].Trim() : string.Empty,
                            Duration = p.Length > 3 && p[3].Trim() != "NA" ? p[3].Trim() : string.Empty
                        });
                    }, YtErrLine, ct));
                }
                if (useBc) jobs.Add(BandcampSearchAsync(q, Deliver, ct));
                if (useMc) jobs.Add(MixcloudSearchAsync(q, Deliver, ct));
                // Uma fonte que falha (ex.: SoundCloud fora do ar) não derruba a outra
                foreach (Task job in jobs)
                {
                    try { await job; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { App.LogError("Busca (uma das fontes)", ex); }
                }
                ct.ThrowIfCancellationRequested();
                if (Search.Text.Trim() != q) return;   // o texto mudou durante a busca

                List<YtResult> final;
                lock (found) { final = found.Where(x => x.IsYouTube).Concat(found.Where(x => !x.IsYouTube)).ToList(); }
                if (ytResults.Count != final.Count || !ytResults.Select(x => x.Key).SequenceEqual(final.Select(x => x.Key)))
                {
                    ytResults.Clear();
                    foreach (var r in final) ytResults.Add(r);
                }
                ytSearchLast = q;
                StoreYtCache(q, final);
                YtSearchStatus.Text = final.Count == 0 ? (isLink ? T.Get("Nada encontrado neste link") : T.Get("Nada encontrado em {0}", YtSourceNames())) : T.Get(final.Count + " resultados");
                YtPrefetch(final);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                App.LogError("Busca online", ex);
                if (!ct.IsCancellationRequested) YtSearchStatus.Text = T.Get("Não foi possível buscar no YouTube (sem internet? tente atualizar pela página YouTube)");
            }
        }

        void YtResultAudio_Click(object s, RoutedEventArgs e) => _ = YtDownloadResultAsync((s as FrameworkElement)?.DataContext as YtResult, 0);
        void YtResultVideo_Click(object s, RoutedEventArgs e) => _ = YtDownloadResultAsync((s as FrameworkElement)?.DataContext as YtResult, 1);

        async Task YtDownloadResultAsync(YtResult r, int mode)
        {
            if (r == null || !r.CanDownload) return;
            if (ytBusy) { Toast("Aguarde a sincronização do YouTube terminar"); return; }
            r.CanDownload = false; r.State = "Na fila...";
            CancellationToken ct = ytDlCts.Token;
            await ytDlLock.WaitAsync();
            try
            {
                ct.ThrowIfCancellationRequested();
                r.State = "Preparando...";
                bool other = !r.IsYouTube;
                if (other) mode = 0;   // as outras fontes só têm áudio (o botão Vídeo é só do YouTube)
                string modeDir = System.IO.Path.Combine(ytFolder, mode == 0 ? "Audio" : "Video");
                Directory.CreateDirectory(modeDir);
                await EnsureYtToolsAsync(ct);

                var args = new List<string>
                {
                    "--no-playlist", "--ignore-errors", "--no-warnings", "--newline", "--no-overwrites", "--continue",
                    "--socket-timeout", "30", "--retries", "5", "--fragment-retries", "5",
                    "--windows-filenames", "--embed-metadata",
                    "--ffmpeg-location", ToolsDir,
                    "-o", System.IO.Path.Combine(modeDir, r.FolderName, other ? "%(title).100s [" + r.Source + "-" + r.Id + "].%(ext)s" : "%(title).100s [%(id)s].%(ext)s")
                };
                if (mode == 0)
                    args.AddRange(new[] { "-f", "bestaudio/best", "-x", "--audio-format", "mp3", "--audio-quality", "0", "--embed-thumbnail", "--convert-thumbnails", "jpg" });
                else
                    args.AddRange(new[] { "-f", "bv*[height<=1080][ext=mp4]+ba[ext=m4a]/b[height<=1080][ext=mp4]/bv*[height<=1080]+ba/b", "--merge-output-format", "mp4" });
                args.Add(r.Url);

                int lastPct = -1;
                r.State = "Baixando...";
                await RunYtAsync(args, line =>
                {
                    Match m = YtPctRx.Match(line);
                    if (m.Success)
                    {
                        int pct = (int)double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (pct != lastPct) { lastPct = pct; UI(() => r.State = "Baixando " + pct + "%"); }
                    }
                    else if (line.Contains("[ExtractAudio]") || line.Contains("[Merger]") || line.Contains("[Metadata]"))
                        UI(() => r.State = "Convertendo...");
                }, YtErrLine, ct);

                string path = null;
                if (other)   // arquivos das outras fontes levam [sigla-código] no nome
                    path = await Task.Run(() => Directory.Exists(System.IO.Path.Combine(modeDir, r.FolderName))
                        ? Directory.EnumerateFiles(System.IO.Path.Combine(modeDir, r.FolderName), "* [" + r.Source + "-" + r.Id + "].*").FirstOrDefault(IsSupportedMedia)
                        : null, ct);
                else
                {
                    Dictionary<string, string> byId = await Task.Run(() => IndexYtFiles(modeDir), ct);
                    byId.TryGetValue(r.Id, out path);
                }
                if (path != null)
                {
                    await AddPathsAsync(new[] { path }, false);
                    SyncYtFolderPlaylist();
                    r.State = "Baixada ✓";
                    Toast("Baixada: " + r.Title);
                    if (r.Liked) { favs.Add(path); SaveFavs(); RefreshSmartPlaylists(); }   // curtida da internet vira ♥ favorita do computador
                    if (itemsByPath.TryGetValue(path, out Item downloaded))
                        AutoEnqueue(new[] { downloaded }, "Baixada e no player: " + r.Title);
                }
                else
                {
                    r.State = "Falhou";
                    r.CanDownload = true;
                    Toast(other ? "Não foi possível baixar esta faixa" : "Não foi possível baixar este vídeo");
                }
            }
            catch (OperationCanceledException) { r.State = "Cancelada"; r.CanDownload = true; }
            catch (Exception ex)
            {
                App.LogError("Download do YouTube", ex);
                r.State = "Falhou"; r.CanDownload = true;
            }
            finally { ytDlLock.Release(); }
        }
    }
}
