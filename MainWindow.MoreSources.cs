using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace AzulGroove
{
    // Mais fontes na busca (v1.0.8): Bandcamp, Mixcloud, link colado (qualquer site que o yt-dlp entenda) e playlists do Spotify.
    // Tudo entra na mesma lista de resultados (YtResult) e usa o mesmo Ouvir / Baixar áudio do YouTube e do SoundCloud.
    public partial class MainWindow
    {
        sealed class SpTrack { public string Id, Title, Artist, Duration; }

        static readonly HttpClient srcHttp = CreateSrcHttp();
        static HttpClient CreateSrcHttp()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.8");
            return c;
        }

        static readonly Regex LinkRx = new Regex(@"^https?://\S+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex SafeIdRx = new Regex(@"^[A-Za-z0-9_-]{1,60}$", RegexOptions.Compiled);
        static readonly Regex SpotifyLinkRx = new Regex(@"open\.spotify\.com/(?:intl-[A-Za-z-]+/)?(playlist|album|track)/([A-Za-z0-9]{10,40})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static bool IsLinkQuery(string q) => !string.IsNullOrEmpty(q) && LinkRx.IsMatch(q);

        // Aceita a busca se tiver pelo menos 2 letras e (for um link colado ou alguma fonte estiver ligada)
        bool YtSearchAllowed(string q) => q != null && q.Length >= 2 && (IsLinkQuery(q) || prefs.YtSearch || prefs.ScSearch || prefs.BcSearch || prefs.McSearch);

        // Nomes das fontes ligadas, para os textos "No YouTube, SoundCloud" etc.
        string YtSourceNames()
        {
            var n = new List<string>();
            if (prefs.YtSearch) n.Add("YouTube");
            if (prefs.ScSearch) n.Add("SoundCloud");
            if (prefs.BcSearch) n.Add("Bandcamp");
            if (prefs.McSearch) n.Add("Mixcloud");
            return string.Join(", ", n);
        }
        string YtSearchTitleText(string q) => IsLinkQuery(q) ? T.Get("Do link colado") : T.Get("No {0}", YtSourceNames());
        string YtSearchingText(string q) => IsLinkQuery(q) ? T.Get("Lendo o link...") : T.Get("Buscando em {0}...", YtSourceNames());

        // Números/ids que podem ter símbolos estranhos viram um código curto (o nome do arquivo baixado leva esse código)
        static string SafeId(string raw)
        {
            raw = (raw ?? string.Empty).Trim();
            if (SafeIdRx.IsMatch(raw)) return raw;
            using (var sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                return BitConverter.ToString(h).Replace("-", "").Substring(0, 16).ToLowerInvariant();
            }
        }

        static string SourceFromUrl(string url)
        {
            string h = string.Empty;
            if (Uri.TryCreate(url, UriKind.Absolute, out Uri u)) h = u.Host.ToLowerInvariant();
            if (h.EndsWith("youtube.com") || h.EndsWith("youtu.be") || h.EndsWith("youtube-nocookie.com")) return "yt";
            if (h.EndsWith("soundcloud.com")) return "sc";
            if (h.EndsWith("bandcamp.com")) return "bc";
            if (h.EndsWith("mixcloud.com")) return "mc";
            return "web";
        }

        static string FormatSecs(long secs)
        {
            TimeSpan t = TimeSpan.FromSeconds(secs);
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        static string JStr(JsonElement o, string name)
            => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        static string CleanHtml(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            s = Regex.Replace(s, "<.*?>", " ", RegexOptions.Singleline);
            s = WebUtility.HtmlDecode(s);
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        static string HttpCover(string s) => !string.IsNullOrWhiteSpace(s) && s.StartsWith("http", StringComparison.OrdinalIgnoreCase) && s != "NA" ? s.Trim() : null;

        // ---------- Link colado: faixa, álbum ou playlist de qualquer site que o yt-dlp entenda ----------
        async Task LinkImportAsync(string link, Action<YtResult> deliver, CancellationToken ct)
        {
            Match sp = SpotifyLinkRx.Match(link);
            if (sp.Success) { await SpotifyImportAsync(sp.Groups[1].Value.ToLowerInvariant(), sp.Groups[2].Value, deliver, ct); return; }

            var args = new[]
            {
                link, "--flat-playlist", "--playlist-end", "60", "--no-warnings", "--ignore-errors", "--skip-download", "--ignore-config",
                "--socket-timeout", "10", "--extractor-retries", "1",
                "--print", "%(id)s\t%(title)s\t%(uploader,channel|)s\t%(duration_string|)s\t%(webpage_url,url|)s\t%(thumbnail|)s"
            };
            await RunYtAsync(args, line =>
            {
                string[] p = line.Split('\t');
                if (p.Length < 2) return;
                string id = p[0].Trim(), title = p[1].Trim();
                if (id.Length == 0 || id == "NA" || title.Length == 0) return;
                string channel = p.Length > 2 && p[2].Trim() != "NA" ? p[2].Trim() : string.Empty;
                string dur = p.Length > 3 && p[3].Trim() != "NA" ? p[3].Trim() : string.Empty;
                string page = p.Length > 4 ? p[4].Trim() : string.Empty;
                if (!page.StartsWith("http", StringComparison.OrdinalIgnoreCase)) page = link;
                string src = SourceFromUrl(page);
                if (src == "yt")
                {
                    if (!YtIdRx.IsMatch(id)) return;
                    deliver(new YtResult { Id = id, Title = title, Channel = channel, Duration = dur });
                    return;
                }
                deliver(new YtResult { Id = SafeId(id), Source = src, Url = page, Title = title, Channel = channel, Duration = dur, Cover = HttpCover(p.Length > 5 ? p[5] : null) });
            }, YtErrLine, ct);
        }

        // ---------- Mixcloud (API pública de busca) ----------
        async Task MixcloudSearchAsync(string q, Action<YtResult> deliver, CancellationToken ct)
        {
            string json = await srcHttp.GetStringAsync("https://api.mixcloud.com/search/?type=cloudcast&limit=10&q=" + Uri.EscapeDataString(q), ct);
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                if (!doc.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array) return;
                foreach (JsonElement it in data.EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    string url = JStr(it, "url"), name = JStr(it, "name");
                    if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(name)) continue;
                    string user = null;
                    if (it.TryGetProperty("user", out JsonElement u)) user = JStr(u, "name") ?? JStr(u, "username");
                    string cover = null;
                    if (it.TryGetProperty("pictures", out JsonElement pic)) cover = JStr(pic, "medium") ?? JStr(pic, "large") ?? JStr(pic, "320wx320h");
                    string dur = string.Empty;
                    if (it.TryGetProperty("audio_length", out JsonElement al) && al.ValueKind == JsonValueKind.Number && al.TryGetInt64(out long secs) && secs > 0)
                        dur = FormatSecs(secs);
                    deliver(new YtResult { Source = "mc", Id = SafeId(JStr(it, "key") ?? url), Url = url, Title = name, Channel = user ?? string.Empty, Duration = dur, Cover = HttpCover(cover) });
                }
            }
        }

        // ---------- Bandcamp (lê a página de busca do site; se o Bandcamp mudar o visual, só não aparecem resultados) ----------
        static readonly Regex BcItemRx = new Regex(@"<li[^>]*class=""[^""]*searchresult[^""]*""[^>]*>(.*?)</li>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BcHeadRx = new Regex(@"<div[^>]*class=""heading""[^>]*>\s*<a[^>]*href=""([^""]+)""[^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BcSubRx = new Regex(@"<div[^>]*class=""subhead""[^>]*>(.*?)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BcArtRx = new Regex(@"<div[^>]*class=""art""[^>]*>.*?<img[^>]*src=""([^""]+)""", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BcLenRx = new Regex(@"<div[^>]*class=""length""[^>]*>[^<]*?(\d{1,2}:\d{2})", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        async Task BandcampSearchAsync(string q, Action<YtResult> deliver, CancellationToken ct)
        {
            string html = await srcHttp.GetStringAsync("https://bandcamp.com/search?item_type=t&q=" + Uri.EscapeDataString(q), ct);
            int count = 0;
            foreach (Match m in BcItemRx.Matches(html))
            {
                ct.ThrowIfCancellationRequested();
                if (count >= 10) break;
                string block = m.Groups[1].Value;
                Match head = BcHeadRx.Match(block);
                if (!head.Success) continue;
                string href = WebUtility.HtmlDecode(head.Groups[1].Value).Split('?')[0].Trim();
                string title = CleanHtml(head.Groups[2].Value);
                if (title.Length == 0 || !href.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                string sub = CleanHtml(BcSubRx.Match(block).Groups[1].Value);
                Match by = Regex.Match(sub, @"\bby\s+(.+)$", RegexOptions.IgnoreCase);
                string channel = by.Success ? by.Groups[1].Value.Trim() : sub;
                Match len = BcLenRx.Match(block);
                Match art = BcArtRx.Match(block);
                deliver(new YtResult
                {
                    Source = "bc",
                    Id = SafeId(href),
                    Url = href,
                    Title = title,
                    Channel = channel,
                    Duration = len.Success ? len.Groups[1].Value : string.Empty,
                    Cover = art.Success ? HttpCover(WebUtility.HtmlDecode(art.Groups[1].Value)) : null
                });
                count++;
            }
        }

        // ---------- Spotify: lê a lista de faixas da página pública de incorporação (sem conta e sem chave) ----------
        // O Spotify não deixa o yt-dlp baixar direto (tem DRM), então cada faixa vira uma busca no YouTube ("ytsearch1:artista título"),
        // resolvida só quando você clica em Ouvir ou Baixar. A página pública entrega até ~100 faixas por playlist.
        async Task SpotifyImportAsync(string kind, string spId, Action<YtResult> deliver, CancellationToken ct)
        {
            string html = await srcHttp.GetStringAsync("https://open.spotify.com/embed/" + kind + "/" + spId, ct);
            Match m = Regex.Match(html, @"<script[^>]*id=""__NEXT_DATA__""[^>]*>(.*?)</script>", RegexOptions.Singleline);
            if (!m.Success) return;
            var tracks = new List<SpTrack>();
            using (JsonDocument doc = JsonDocument.Parse(m.Groups[1].Value))
                SpWalk(doc.RootElement, tracks, 0);
            var seen = new HashSet<string>();
            foreach (SpTrack t in tracks)
            {
                ct.ThrowIfCancellationRequested();
                if (!seen.Add(t.Id)) continue;
                string query = Regex.Replace((t.Artist + " " + t.Title + " audio").Trim(), @"\s+", " ");
                deliver(new YtResult { Source = "sp", Id = t.Id, Url = "ytsearch1:" + query, Title = t.Title, Channel = t.Artist ?? string.Empty, Duration = t.Duration ?? string.Empty });
            }
        }

        static void SpWalk(JsonElement el, List<SpTrack> acc, int depth)
        {
            if (depth > 16 || acc.Count >= 150) return;
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("trackList", out JsonElement tl) && tl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement t in tl.EnumerateArray()) SpAdd(t, acc);
                    if (acc.Count > 0) return;
                }
                if (JStr(el, "type") == "track" && el.TryGetProperty("artists", out _)) { SpAdd(el, acc); return; }
                foreach (JsonProperty p in el.EnumerateObject()) SpWalk(p.Value, acc, depth + 1);
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement c in el.EnumerateArray()) SpWalk(c, acc, depth + 1);
            }
        }

        static void SpAdd(JsonElement t, List<SpTrack> acc)
        {
            if (t.ValueKind != JsonValueKind.Object || acc.Count >= 150) return;
            string title = JStr(t, "title") ?? JStr(t, "name");
            if (string.IsNullOrWhiteSpace(title)) return;
            string artist = JStr(t, "subtitle");
            if (artist == null && t.TryGetProperty("artists", out JsonElement arts) && arts.ValueKind == JsonValueKind.Array)
                artist = string.Join(", ", arts.EnumerateArray().Select(a => JStr(a, "name")).Where(n => !string.IsNullOrWhiteSpace(n)));
            artist = WebUtility.HtmlDecode(artist ?? string.Empty).Replace('\u00a0', ' ').Trim();
            title = title.Trim();
            string dur = string.Empty;
            if (t.TryGetProperty("duration", out JsonElement d) && d.ValueKind == JsonValueKind.Number && d.TryGetInt64(out long ms) && ms > 0)
                dur = FormatSecs(ms / 1000);
            acc.Add(new SpTrack { Id = SafeId("sp|" + artist + "|" + title), Title = title, Artist = artist, Duration = dur });
        }

        // ---------- Baixar todas as faixas da lista (playlist do Spotify, álbum do Bandcamp...), uma por vez ----------
        async void YtDownloadAll_Click(object s, RoutedEventArgs e)
        {
            try
            {
                var list = ytResults.Where(r => r.CanDownload).ToList();
                if (list.Count == 0) return;
                if (ytBusy) { Toast("Aguarde a sincronização do YouTube terminar"); return; }
                if (list.Count > 20 && !BrandedAsk(T.Get("Baixar todas as faixas?"), T.Get("Baixar {0} faixas em MP3, uma de cada vez?", list.Count), T.Get("Baixar"), T.Get("Cancelar")))
                    return;
                Toast(T.Get("Baixando {0} faixas...", list.Count));
                foreach (YtResult r in list)
                {
                    if (ytDlCts.IsCancellationRequested) break;
                    await YtDownloadResultAsync(r, 0);
                }
            }
            catch (Exception ex) { App.LogError("Baixar todas", ex); }
        }
    }
}
