using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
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
    // Um resultado da busca online (vem dos addons; aparece acima dos resultados da biblioteca)
    sealed class YtResult : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        string state = string.Empty, source = "web"; bool canDownload = true, canListen = true;
        public string Id { get; set; }
        public string Title { get; set; }
        public string Channel { get; set; }
        public string Duration { get; set; }

        // "ad:" + id do addon. Curtidas e histórico antigos ("yt", "sc") passam para os addons "youtube" e "soundcloud"
        public string Source
        {
            get => source;
            set
            {
                string v = value ?? string.Empty;
                source = v == "yt" ? "ad:youtube" : v == "sc" ? "ad:soundcloud" : v.Length == 0 ? "web" : v;
            }
        }
        public string Cover { get; set; }   // capa (endereço http) entregue pelo addon
        public string Url { get; set; }     // endereço da faixa (é o que toca e o que o addon baixa)
        public bool IsAddon => source.StartsWith("ad:", StringComparison.Ordinal);
        public string AddonId => IsAddon ? source.Substring(3) : null;
        public string Key => Source + ":" + Id;   // chave do cache do endereço de áudio
        public string SourceLabel => IsAddon ? AddonStore.LabelFor(source, Url) : "Web";   // a plataforma (ex.: SoundCloud) vem do endereço da faixa
        public string FolderName => IsAddon ? SafeFolder(SourceLabel) : "Outros";   // pasta dentro de Audio/ onde o download fica
        static string SafeFolder(string n) { foreach (char c in System.IO.Path.GetInvalidFileNameChars()) n = n.Replace(c, '_'); n = n.Trim().TrimEnd('.'); return n.Length == 0 ? "Addon" : n; }
        public string ThumbGlyph => !string.IsNullOrEmpty(Cover) ? string.Empty : IsAddon ? AddonStore.SiglaFor(source, Url) : "WEB";   // sem capa: sigla da fonte
        public Visibility VideoVisibility => IsAddon && AddonStore.VideoFor(source, Url) ? Visibility.Visible : Visibility.Collapsed;   // só addons/plataformas que baixam vídeo
        public string CoverUrl => Cover;   // capa usada no player quando você clica em Ouvir

        // Miniatura na lista: a capa que o addon entregou; baixa em segundo plano
        System.Windows.Media.ImageSource thumb;
        public System.Windows.Media.ImageSource Thumb
        {
            get
            {
                if (thumb != null) return thumb;
                if (string.IsNullOrEmpty(Cover)) return null;
                try
                {
                    if (!Uri.TryCreate(Cover, UriKind.Absolute, out Uri thumbUri) || (thumbUri.Scheme != Uri.UriSchemeHttp && thumbUri.Scheme != Uri.UriSchemeHttps)) return null;
                    var img = new System.Windows.Media.Imaging.BitmapImage();
                    img.BeginInit();
                    img.UriSource = thumbUri;
                    img.DecodePixelWidth = 192;
                    img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;   // não segura a conexão/arquivo aberto
                    img.EndInit();
                    // Congelar libera os ganchos internos do WPF (imagem da internet não congelada é um vazamento clássico)
                    if (img.IsDownloading) img.DownloadCompleted += (x, y) => { try { img.Freeze(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Freeze thumb: " + ex.Message); } };
                    else img.Freeze();
                    thumb = img;
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load thumbnail: " + ex.Message); }
                return thumb;
            }
        }
        public string Subtitle => string.Join("  ·  ", new[] { SourceLabel, Channel, Duration }.Where(x => !string.IsNullOrWhiteSpace(x)));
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
        public string Source { get; set; }
        public string Url { get; set; }
        public string Cover { get; set; }
    }

    sealed class YtCacheEntry
    {
        public long Ticks { get; set; }
        public List<YtCacheItem> Items { get; set; } = new List<YtCacheItem>();
    }

    // Busca pela barra de pesquisa nos addons instalados + "Ouvir" e "Baixar" (feitos pelo próprio addon)
    public partial class MainWindow
    {
        readonly ObservableCollection<YtResult> ytResults = new ObservableCollection<YtResult>();
        readonly SemaphoreSlim ytDlLock = new SemaphoreSlim(1, 1);
        readonly CancellationTokenSource ytDlCts = new CancellationTokenSource();
        DispatcherTimer ytSearchTimer;
        CancellationTokenSource ytSearchCts;
        string ytSearchLast;

        // ---------- Cache das buscas (memória + disco, 24 h, até 40 buscas) ----------
        static readonly string YtSearchCacheFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "online-search-cache.json");
        static readonly TimeSpan YtCacheTtl = TimeSpan.FromHours(24);
        const int YtCacheMax = 40;
        Dictionary<string, YtCacheEntry> ytCache;

        string YtKey(string q) => Regex.Replace(q.Trim().ToLowerInvariant(), @"\s+", " ") + AddonStore.SearchKey();

        // Link colado na busca (os addons buscam por texto, não por link)
        static bool IsLinkQuery(string q) => !string.IsNullOrEmpty(q) && q.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase) && q.Contains("://");

        // Aceita a busca se tiver pelo menos 2 letras e algum addon de busca estiver ligado
        bool YtSearchAllowed(string q) => q != null && q.Length >= 2 && !IsLinkQuery(q) && AddonStore.Enabled("buscar").Count > 0;

        // Nomes dos addons ligados, para os textos "No YouTube, SoundCloud" etc.
        string YtSourceNames() => string.Join(", ", AddonStore.Enabled("buscar").Select(a => a.SearchName()).Distinct());
        string YtSearchTitleText(string q) => T.Get("No {0}", YtSourceNames());
        string YtSearchingText(string q) => T.Get("Buscando em {0}...", YtSourceNames());

        void LoadYtCache()
        {
            if (ytCache != null) return;
            try
            {
                if (File.Exists(YtSearchCacheFile))
                    ytCache = JsonSerializer.Deserialize<Dictionary<string, YtCacheEntry>>(File.ReadAllText(YtSearchCacheFile));
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load search cache: " + ex.Message); }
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
                Items = found.Select(r => new YtCacheItem { Id = r.Id, Title = r.Title, Channel = r.Channel, Duration = r.Duration, Source = r.Source, Url = r.Url, Cover = r.Cover }).ToList()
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
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not save search cache: " + ex.Message); }
            });
        }

        void PrefYtCacheClear_Click(object s, RoutedEventArgs e)
        {
            ytCache = new Dictionary<string, YtCacheEntry>();
            ytSearchLast = null;
            try { if (File.Exists(YtSearchCacheFile)) File.Delete(YtSearchCacheFile); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not delete search cache: " + ex.Message); }
            Toast("Cache da busca limpo");
        }

        void InitYtSearch()
        {
            YtResults.ItemsSource = ytResults;
        }

        void YtSearchCancel()
        {
            try { ytSearchCts?.Cancel(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not cancel search: " + ex.Message); }
        }

        // Chamado quando o texto da busca muda (ou quando um addon liga/desliga)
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
            if (TryYtCache(q, out List<YtCacheItem> cached))   // já buscou isso antes: aparece na hora
            {
                YtSearchCancel();
                ytSearchTimer.Stop();
                ytResults.Clear();
                foreach (var c in cached) ytResults.Add(new YtResult { Id = c.Id, Title = c.Title, Channel = c.Channel, Duration = c.Duration, Source = c.Source, Url = c.Url, Cover = c.Cover });
                ytSearchLast = q;
                YtSearchStatus.Text = T.Get(ytResults.Count + " resultados (salvos)");
                return;
            }
            YtSearchStatus.Text = YtSearchingText(q);
            ytSearchTimer.Stop(); ytSearchTimer.Start();
        }

        async Task YtSearchRunAsync()
        {
            string q = Search.Text.Trim();
            if (!YtSearchAllowed(q) || q == ytSearchLast) return;
            YtSearchCancel();
            var cts = ytSearchCts = CancellationTokenSource.CreateLinkedTokenSource(ytDlCts.Token);
            CancellationToken ct = cts.Token;
            List<Addon> addonSources = AddonStore.Enabled("buscar");
            YtSearchStatus.Text = YtSearchingText(q);
            try
            {
                var found = new List<YtResult>();
                var seen = new HashSet<string>();
                bool first = true;   // só mexida na thread da tela
                string failure = null;

                void Deliver(YtResult r)
                {
                    lock (found) { if (!seen.Add(r.Key)) return; found.Add(r); }
                    UI(() =>   // cada resultado aparece assim que o addon o entrega
                    {
                        if (ct.IsCancellationRequested || Search.Text.Trim() != q) return;
                        if (first) { first = false; ytResults.Clear(); }
                        ytResults.Add(r);
                        YtSearchStatus.Text = T.Get(ytResults.Count + " resultados");
                    });
                }

                var jobs = addonSources.Select(a => AddonSearchAsync(a, q, Deliver, ct)).ToList();
                // Um addon que falha não derruba os outros
                foreach (Task job in jobs)
                {
                    try { await job; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { App.LogError("Busca (um dos addons)", ex); failure = ex.Message; }
                }
                ct.ThrowIfCancellationRequested();
                if (Search.Text.Trim() != q) return;   // o texto mudou durante a busca

                List<YtResult> final;
                lock (found) { final = found.ToList(); }
                if (ytResults.Count != final.Count || !ytResults.Select(x => x.Key).SequenceEqual(final.Select(x => x.Key)))
                {
                    ytResults.Clear();
                    foreach (var r in final) ytResults.Add(r);
                }
                if (final.Count > 0 || failure == null) ytSearchLast = q;
                StoreYtCache(q, final);
                YtSearchStatus.Text = final.Count > 0 ? T.Get(final.Count + " resultados")
                    : failure != null ? T.Get("Não foi possível buscar: {0}", failure)
                    : T.Get("Nada encontrado em {0}", YtSourceNames());
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                App.LogError("Busca online", ex);
                if (!ct.IsCancellationRequested) YtSearchStatus.Text = T.Get("Não foi possível buscar nos addons");
            }
        }

        void YtResultAudio_Click(object s, RoutedEventArgs e) => _ = YtDownloadResultAsync((s as FrameworkElement)?.DataContext as YtResult, 0);
        void YtResultVideo_Click(object s, RoutedEventArgs e) => _ = YtDownloadResultAsync((s as FrameworkElement)?.DataContext as YtResult, 1);

        async Task YtDownloadResultAsync(YtResult r, int mode)
        {
            if (r == null || !r.CanDownload) return;
            r.CanDownload = false; r.State = "Na fila...";
            CancellationToken ct = ytDlCts.Token;
            await ytDlLock.WaitAsync();
            try
            {
                ct.ThrowIfCancellationRequested();
                r.State = "Preparando...";
                await AddonDownloadAsync(r, mode);
            }
            catch (OperationCanceledException) { r.State = "Cancelada"; r.CanDownload = true; }
            catch (Exception ex)
            {
                App.LogError("Download (addon)", ex);
                r.State = "Falhou"; r.CanDownload = true;
                Toast("Não foi possível baixar: " + ex.Message);
            }
            finally { ytDlLock.Release(); }
        }
    }
}
