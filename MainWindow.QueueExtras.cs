using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace AzulGroove
{
    // Extras da fila inteligente, vindos de um addon do tipo "fila" (Configurações → Addons):
    //  - Lote: de tempos em tempos baixa várias músicas novas pelo seu gosto, sem mexer na fila.
    //  - Pré-carregar: mantém N músicas novas já preparadas (baixadas ou com o endereço de áudio resolvido) na frente da fila.
    // O motor usa os outros addons (os que buscam e baixam/tocam); o addon "fila" só traz as opções.
    public partial class MainWindow
    {
        sealed class QueueExtrasCfg
        {
            public int Batch, BatchMinutes, Preload, Limit, PerArtist;
            public bool PreloadStream, Auto;   // Auto = opção do próprio app (sem addon de fila): só deixa o áudio pronto, não baixa nada
        }

        DispatcherTimer extrasTimer;
        DateTime extrasStart = DateTime.UtcNow, batchLastUtc = DateTime.MinValue;
        bool batchBusy, preBusy;
        readonly HashSet<Item> extrasPre = new HashSet<Item>();     // faixas que o pré-carregamento colocou na fila
        readonly List<YtResult> prePool = new List<YtResult>();     // músicas novas já escolhidas, esperando a vez
        DateTime prePoolAt = DateTime.MinValue, preRetryAt = DateTime.MinValue;   // preRetryAt: depois de uma busca sem resultado, espera um pouco antes de tentar de novo

        void InitQueueExtras()
        {
            extrasTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            extrasTimer.Tick += (a, b) => { _ = QueueBatchTickAsync(); QueuePreloadCheck(); TrimWhileHidden(); };   // a cada minuto também repõe as músicas novas da fila
            extrasTimer.Start();
        }

        // Opções escolhidas no addon do tipo "fila" (null = nenhum ligado)
        QueueExtrasCfg QueueExtrasConfig()
        {
            Addon a = AddonStore.All().FirstOrDefault(x => x.State.Enabled && x.IsQueue);
            QueueExtrasCfg own = null;
            if (prefs.NewInQueue) own = new QueueExtrasCfg { Batch = 0, BatchMinutes = 60, Preload = Math.Max(1, Math.Min(10, prefs.NewAhead)), Limit = 200, PerArtist = 2, PreloadStream = true, Auto = true };
            if (a == null) return own;
            string Raw(string id)
            {
                OptionSpec o = a.Manifest.Opcoes?.FirstOrDefault(x => x != null && x.Id == id);
                return o == null ? null : a.Opt(o);
            }
            int I(string id, int def, int min, int max) =>
                int.TryParse(Raw(id), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Max(min, Math.Min(max, n)) : def;
            var fromAddon = new QueueExtrasCfg
            {
                Batch = I("lote", 0, 0, 200),
                BatchMinutes = I("intervalo", 60, 15, 1440),
                Preload = I("precarregar", 0, 0, 10),
                Limit = I("limite", 200, 10, 1000),
                PerArtist = I("porartista", 2, 1, 20),
                PreloadStream = string.Equals(Raw("modo"), "stream", StringComparison.Ordinal)
            };
            if (fromAddon.Preload <= 0 && own != null) { own.Batch = fromAddon.Batch; own.BatchMinutes = fromAddon.BatchMinutes; own.Limit = fromAddon.Limit; own.PerArtist = fromAddon.PerArtist; return own; }   // addon sem pré-carregar: vale a opção do app
            return fromAddon;
        }

        // O addon que busca músicas novas: baixar = precisa baixar; senão precisa resolver o endereço do áudio
        static Addon QueueSourceAddon(bool needDownload) =>
            AddonStore.All().FirstOrDefault(x => x.State.Enabled && x.Has("buscar") && (needDownload ? x.Has("baixar") : x.Has("resolver")));

        string AutoDir() => System.IO.Path.Combine(ytFolder ?? string.Empty, "Audio", "Automatico");
        bool IsAutoPath(string path) => !string.IsNullOrWhiteSpace(ytFolder) && path != null &&
            path.StartsWith(AutoDir() + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        static string QNorm(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        // Procura músicas que você ainda não tem: usa os artistas e estilos que você mais ouve como termos de busca
        async Task<List<YtResult>> QueueFindNewAsync(Addon a, int want, int perArtist, CancellationToken ct)
        {
            LoadSmart();
            var libKeys = new HashSet<string>();
            foreach (Item i in lib.Where(x => !x.IsStream))
            {
                string t = QNorm(i.Name); if (t.Length > 0) libKeys.Add(t);
                string at = QNorm((i.Artist ?? string.Empty) + i.Name); if (at.Length > 0) libKeys.Add(at);
            }
            var picked = new List<YtResult>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var byArtist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string source = "ad:" + a.Manifest.Id;
            for (int round = 0; round < 4 && picked.Count < want; round++)
            {
                foreach (string seed in CatalogSeeds())
                {
                    if (picked.Count >= want) break;
                    ct.ThrowIfCancellationRequested();
                    var found = new List<AddonResult>();
                    try { await AddonRunner.SearchAsync(a, seed, r => { lock (found) found.Add(r); }, ct); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { App.LogError("Fila inteligente (buscar músicas novas)", ex); continue; }
                    List<AddonResult> list;
                    lock (found) list = found.OrderBy(_ => smartRnd.Next()).ToList();
                    foreach (AddonResult r in list)
                    {
                        if (picked.Count >= want) break;
                        if (r == null || string.IsNullOrWhiteSpace(r.Url) || string.IsNullOrWhiteSpace(r.Titulo) || !IsHttpLink(r.Url)) continue;
                        string key = string.IsNullOrEmpty(r.Id) ? r.Url : r.Id;
                        if (seen.Contains(key) || smart.Seen.Contains(key) || smartBlockTracks.Contains(r.Url)) continue;
                        string artist = (r.Artista ?? string.Empty).Trim();
                        if (artist.Length > 0 && smartBlockArtists.Contains(artist)) continue;
                        TimeSpan dur = ParseYtDuration(r.Duracao ?? string.Empty);
                        if (dur > TimeSpan.Zero && (dur < TimeSpan.FromSeconds(45) || dur > TimeSpan.FromMinutes(10))) continue;   // sem vinhetas nem mixes enormes
                        if (libKeys.Contains(QNorm(r.Titulo)) || libKeys.Contains(QNorm(artist + r.Titulo))) continue;      // já está na biblioteca
                        string who = artist.Length > 0 ? artist : key;
                        byArtist.TryGetValue(who, out int n);
                        if (n >= perArtist) continue;
                        byArtist[who] = n + 1;
                        seen.Add(key);
                        smart.Seen.Add(key);   // a fila inteligente nunca repete
                        picked.Add(new YtResult { Id = r.Id, Title = r.Titulo, Channel = r.Artista, Duration = r.Duracao, Source = source, Url = r.Url, Cover = r.Capa });
                    }
                }
            }
            SaveSmart();
            return picked;
        }

        async Task<string> QueueDownloadAsync(Addon a, YtResult r, CancellationToken ct)
        {
            string dir = AutoDir();
            Directory.CreateDirectory(dir);
            await ytDlLock.WaitAsync(ct);   // um download de cada vez (junto com os da busca)
            try
            {
                string saved = await AddonRunner.DownloadAsync(a, r.Url, r.Id, r.Title, 0, dir, (p, t) => { }, ct);
                if (saved != null && !string.IsNullOrEmpty(r.Cover)) await CoverStore.SaveFromUrlAsync(saved, r.Cover);   // guarda a capa antes de a música entrar na biblioteca
                return saved;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { App.LogError("Fila inteligente (baixar)", ex); return null; }
            finally { ytDlLock.Release(); }
        }

        // ---------- Lote ----------
        async Task QueueBatchTickAsync()
        {
            try
            {
                QueueExtrasCfg cfg = QueueExtrasConfig();
                if (cfg == null || cfg.Batch <= 0 || batchBusy || !prefs.SmartQueue) return;
                if (DateTime.UtcNow - extrasStart < TimeSpan.FromMinutes(2)) return;   // dá tempo do app abrir tranquilo
                if (batchLastUtc != DateTime.MinValue && DateTime.UtcNow - batchLastUtc < TimeSpan.FromMinutes(cfg.BatchMinutes)) return;
                if (cur != null && cur.IsVideo) return;                                // não pesa no PC durante um vídeo
                await QueueBatchAsync(cfg);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { App.LogError("Fila inteligente (lote)", ex); }
        }

        async Task QueueBatchAsync(QueueExtrasCfg cfg)
        {
            batchBusy = true;
            try
            {
                batchLastUtc = DateTime.UtcNow;
                if (string.IsNullOrWhiteSpace(ytFolder)) return;
                Addon a = QueueSourceAddon(true);
                if (a == null) return;   // sem addon que busque e baixe: nada a fazer (sem avisar a cada hora)
                int room = cfg.Limit - lib.Count(i => IsAutoPath(i.FilePath));
                if (room <= 0) { Toast("Lote não baixado: limite de músicas automáticas atingido (aumente em Configurações → Fila inteligente)"); return; }
                CancellationToken ct = ytDlCts.Token;
                Toast("Baixando um lote de músicas novas…");
                List<YtResult> picks = await QueueFindNewAsync(a, Math.Min(cfg.Batch, room), cfg.PerArtist, ct);
                int ok = 0;
                foreach (YtResult r in picks)
                {
                    ct.ThrowIfCancellationRequested();
                    string path = await QueueDownloadAsync(a, r, ct);
                    if (path == null) continue;
                    await AddPathsAsync(new[] { path }, false);   // entra na biblioteca (e só nela: o lote não mexe na fila)
                    ok++;
                }
                if (ok > 0)
                {
                    SyncYtFolderPlaylist();
                    RefreshSmartPlaylists();
                    Toast(T.Get("Lote concluído: {0} músicas novas", ok));
                }
            }
            finally { batchBusy = false; }
        }

        // ---------- Pré-carregar ----------
        // Chamado a cada troca de faixa (SmartQueueFill) e perto do fim da faixa (SmartEndGuard)
        void QueuePreloadCheck()
        {
            try
            {
                QueueExtrasCfg cfg = QueueExtrasConfig();
                if (cfg == null || cfg.Preload <= 0 || preBusy || !prefs.SmartQueue || cur == null || repeat == 2 || DateTime.UtcNow < preRetryAt) return;
                extrasPre.RemoveWhere(i => !queue.Contains(i));
                int need = cfg.Preload - extrasPre.Count;
                if (need > 0) _ = QueuePreloadAsync(cfg, need);
            }
            catch (Exception ex) { App.LogError("Fila inteligente (pré-carregar)", ex); }
        }

        async Task QueuePreloadAsync(QueueExtrasCfg cfg, int need)
        {
            preBusy = true;
            try
            {
                Addon a = QueueSourceAddon(!cfg.PreloadStream);
                if (a == null) return;
                if (!cfg.PreloadStream && !string.IsNullOrWhiteSpace(ytFolder) && lib.Count(i => IsAutoPath(i.FilePath)) >= cfg.Limit) return;   // limite de automáticas
                CancellationToken ct = ytDlCts.Token;
                if (prePool.Count < need || DateTime.UtcNow - prePoolAt > TimeSpan.FromMinutes(30))
                {
                    List<YtResult> fresh = await QueueFindNewAsync(a, Math.Max(need * 3, 8), cfg.PerArtist, ct);
                    prePool.Clear(); prePool.AddRange(fresh); prePoolAt = DateTime.UtcNow;
                    if (fresh.Count == 0) preRetryAt = DateTime.UtcNow.AddMinutes(2);
                }
                int added = 0, tries = 0;
                while (added < need && prePool.Count > 0 && tries++ < need * 4)
                {
                    ct.ThrowIfCancellationRequested();
                    YtResult r = prePool[0]; prePool.RemoveAt(0);
                    Item item = null;
                    if (cfg.PreloadStream)
                    {
                        string direct = await AddonRunner.ResolveAsync(a, r.Url, r.Id, ct);   // já deixa o endereço pronto: a faixa abre na hora
                        if (string.IsNullOrEmpty(direct)) continue;
                        StreamCachePut(r.Url, direct);
                        item = new Item(r.Url, false, r.Title, r.Channel, r.SourceLabel, ParseYtDuration(r.Duration ?? string.Empty), DateTime.Now) { ArtUrl = r.CoverUrl };
                    }
                    else
                    {
                        string path = await QueueDownloadAsync(a, r, ct);
                        if (path == null) continue;
                        await AddPathsAsync(new[] { path }, false);
                        itemsByPath.TryGetValue(path, out item);
                    }
                    if (item == null) continue;
                    if (!prefs.SmartQueue || cur == null) break;   // o usuário desligou ou parou enquanto preparava
                    int at = 0;
                    while (at < queue.Count && userNext.Contains(queue[at])) at++;                  // o que você mandou tocar a seguir vem primeiro
                    queue.Insert(Math.Min(queue.Count, at + 1 + added * 2), item);                  // as novas entram no meio das sugestões, a primeira logo depois da próxima
                    extrasPre.Add(item); added++;
                    RefreshQueue();
                }
                if (added > 0 && !cfg.PreloadStream) { SyncYtFolderPlaylist(); RefreshSmartPlaylists(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { App.LogError("Fila inteligente (pré-carregar)", ex); }
            finally { preBusy = false; }
        }
    }
}
