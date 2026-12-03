using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace AzulGroove
{
    // Curtida de música da internet (YouTube, SoundCloud, Spotify...): guarda o suficiente para listar e tocar de novo
    sealed class OnlineLike
    {
        public string Url { get; set; }
        public string Source { get; set; }
        public string Id { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Duration { get; set; }
        public string Cover { get; set; }
        public long Ticks { get; set; }
    }

    // Curtidas (♥): valem para músicas do computador (favoritas) e para músicas da internet (busca, recomendados, "Ouvir").
    // Elas entram na fila inteligente (artista e faixa ganham nota), no download automático (a semente) e nas recomendações do YouTube.
    public partial class MainWindow
    {
        static readonly string LikesFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "likes-online.json");
        readonly Dictionary<string, OnlineLike> onlineLikes = new Dictionary<string, OnlineLike>(StringComparer.Ordinal);
        readonly ObservableCollection<YtResult> likedCards = new ObservableCollection<YtResult>();
        const double LikeArtistWeight = 2.5;   // cada curtida vale como ~2,5 reproduções do artista na fila inteligente
        const int LikedCardsMax = 24;

        void InitLikes()
        {
            YtResult.LikeLookup = url => !string.IsNullOrEmpty(url) && onlineLikes.ContainsKey(url);
            if (LikedYtList != null) LikedYtList.ItemsSource = likedCards;
        }

        void LoadOnlineLikes()
        {
            try
            {
                if (!File.Exists(LikesFile)) return;
                var list = JsonSerializer.Deserialize<List<OnlineLike>>(File.ReadAllText(LikesFile));
                if (list == null) return;
                foreach (OnlineLike l in list)
                    if (l != null && !string.IsNullOrWhiteSpace(l.Url)) onlineLikes[l.Url] = l;
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load likes: " + ex.Message); }
        }

        void SaveOnlineLikes()
        {
            string json = JsonSerializer.Serialize(onlineLikes.Values.ToList());
            _ = System.Threading.Tasks.Task.Run(() => WriteAtomic(LikesFile, json));
        }

        // Faixa que não é arquivo do computador (stream http ou busca do Spotify "ytsearch1:")
        static bool IsOnlineItem(Item it) => it != null && (it.IsStream || (it.FilePath ?? string.Empty).StartsWith("ytsearch", StringComparison.OrdinalIgnoreCase));

        bool IsLikedItem(Item it) => it != null && (IsOnlineItem(it) ? onlineLikes.ContainsKey(it.FilePath) : favs.Contains(it.FilePath));

        // "Fulano - Topic", "FulanoVEVO" e "Fulano Official" viram "Fulano", para casar com o artista das músicas da biblioteca
        static string LikeArtist(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = Regex.Replace(raw.Trim(), @"\s*-\s*Topic$|\s*VEVO$|\s+Official$", string.Empty, RegexOptions.IgnoreCase).Trim();
            return s;
        }

        // Quantas curtidas cada artista tem (músicas favoritas da biblioteca + curtidas da internet)
        Dictionary<string, int> LikedArtistCounts()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Add(string artist)
            {
                string a = LikeArtist(artist);
                if (a.Length == 0) return;
                d.TryGetValue(a, out int n);
                d[a] = n + 1;
            }
            foreach (Item it in lib)
                if (!it.IsVideo && !it.IsStream && favs.Contains(it.FilePath)) Add(it.Artist);
            foreach (OnlineLike l in onlineLikes.Values) Add(l.Artist);
            return d;
        }

        // ---------- Curtir pela lista (busca, recomendados, em alta, curtidas) ----------
        void YtResultLike_Click(object s, RoutedEventArgs e)
        {
            var r = (s as FrameworkElement)?.DataContext as YtResult;
            if (r == null || string.IsNullOrEmpty(r.Url)) return;
            ToggleOnlineLike(new OnlineLike
            {
                Url = r.Url, Source = r.Source, Id = r.Id, Title = r.Title, Artist = r.Channel,
                Duration = r.Duration, Cover = r.CoverUrl
            });
        }

        // Curtir a faixa da internet que está tocando (botão ♥ da barra, tecla H)
        void ToggleStreamLike(Item it)
        {
            OnlineLike m = StreamMeta(it);
            if (m != null) ToggleOnlineLike(m);
        }

        // Dados de uma faixa da internet que está tocando (usados pela curtida e pelo histórico)
        OnlineLike StreamMeta(Item it)
        {
            if (it == null || string.IsNullOrEmpty(it.FilePath)) return null;
            YtResult playing = ytPlayingResult != null && ytPlayingResult.Url == it.FilePath ? ytPlayingResult : null;
            return new OnlineLike
            {
                Url = it.FilePath,
                Source = playing?.Source ?? "web",
                Id = playing?.Id ?? SafeId(it.FilePath),
                Title = it.Name,
                Artist = it.Artist,
                Duration = it.Duration.TotalSeconds > 0 ? FormatSecs((long)it.Duration.TotalSeconds) : string.Empty,
                Cover = it.ArtUrl
            };
        }

        void ToggleOnlineLike(OnlineLike l)
        {
            bool on = !onlineLikes.ContainsKey(l.Url);
            if (on) { l.Ticks = DateTime.UtcNow.Ticks; onlineLikes[l.Url] = l; }
            else onlineLikes.Remove(l.Url);
            SaveOnlineLikes();
            RaiseLikeEverywhere(l.Url);
            UpdateFavBtn();
            RefreshLikedCards();
            HomeRecsStale();   // as recomendações do YouTube passam a considerar o artista na próxima atualização
            Toast(on ? "♥ Curtida: o app vai recomendar e tocar mais coisas assim" : "Curtida removida");
        }

        void RaiseLikeEverywhere(string url)
        {
            foreach (var list in new IEnumerable<YtResult>[] { ytResults, homeRecs, trendRecs, likedCards })
                foreach (YtResult r in list.ToList())
                    if (r.Url == url) r.RaiseLike();
        }

        // Faz a próxima visita à aba Recomendados buscar de novo (sem esperar as 6 horas) depois de uma curtida nova
        void HomeRecsStale() { homeRecTicks = 0; homeRecTryTicks = 0; }

        // Fileira "♥ Suas curtidas" na aba Recomendados (só aparece se houver curtidas da internet)
        void RefreshLikedCards()
        {
            if (LikedPanel == null) return;
            var keep = onlineLikes.Values.OrderByDescending(l => l.Ticks).Take(LikedCardsMax).ToList();
            var current = likedCards.Select(c => c.Url).ToList();
            if (!current.SequenceEqual(keep.Select(l => l.Url)))
            {
                likedCards.Clear();
                foreach (OnlineLike l in keep)
                    likedCards.Add(new YtResult { Id = l.Id, Title = l.Title, Channel = l.Artist ?? string.Empty, Duration = l.Duration ?? string.Empty, Source = string.IsNullOrEmpty(l.Source) ? "yt" : l.Source, Url = l.Url, Cover = l.Cover });
            }
            LikedPanel.Visibility = likedCards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // Uma das suas músicas favoritas como ponto de partida do download automático (a "semente")
        Item PickLikedSeed()
        {
            var cands = lib.Where(i => !i.IsVideo && !i.IsStream && favs.Contains(i.FilePath) && !(smart.Skips.TryGetValue(i.FilePath, out int sk) && sk > 0)).ToList();
            return cands.Count == 0 ? null : cands[smartRnd.Next(cands.Count)];
        }

        // Soma o peso das curtidas na afinidade por artista da fila inteligente (só artistas que existem na biblioteca)
        void ApplyLikeAffinity(SmartCtx ctx)
        {
            foreach (var kv in LikedArtistCounts())
            {
                if (!ctx.LibArtists.Contains(kv.Key)) continue;
                ctx.Artist.TryGetValue(kv.Key, out double a);
                ctx.Artist[kv.Key] = a + LikeArtistWeight * kv.Value;
            }
        }
    }
}
