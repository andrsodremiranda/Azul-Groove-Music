using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Atualização: ao abrir o app (se estiver ligado nas Configurações) consulta os Releases do GitHub,
    // procura o instalador "AzulGrooveMusic-Setup*.exe" e, se houver versão mais nova, oferece baixar e instalar.
    public partial class MainWindow
    {
        // Procura nos dois repositórios (o primeiro é o principal): vale o release mais novo que tenha o instalador
        static readonly string[] UpdateRepos = { "andrsodremiranda/Azul-Groove-Music", "andrsodremiranda/Azul-Groove-app" };
        const string UpdateUrgentFlag = "urgente.flag";   // anexe um arquivo com este nome ao release para forçar a atualização
        const string UpdateReleasesUrl = "https://github.com/andrsodremiranda/Azul-Groove-Music/releases";
        const string UpdateAssetPrefix = "AzulGrooveMusic-Setup";

        static readonly HttpClient updHttp = CreateUpdHttp(TimeSpan.FromSeconds(20));
        static readonly HttpClient updDownload = CreateUpdHttp(System.Threading.Timeout.InfiniteTimeSpan, true);
        bool updBusy;

        sealed class UpdateInfo
        {
            public Version Version;
            public string Tag, AssetName, AssetUrl, Sha256, Notes, Repo;
            public bool Critical;   // o release tem o arquivo "urgente.flag" anexado: instala na hora, mesmo com a instalação automática desligada
        }

        static HttpClient CreateUpdHttp(TimeSpan timeout, bool binary = false)
        {
            var c = new HttpClient { Timeout = timeout };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("AzulGrooveMusic/" + UpdCurrent().ToString(3));
            c.DefaultRequestHeaders.Accept.ParseAdd(binary ? "application/octet-stream" : "application/vnd.github+json");   // baixar o .exe: não pede "JSON da API" a um arquivo
            return c;
        }

        static Version UpdNormalize(Version v) => new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
        static Version UpdCurrent() => UpdNormalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0));

        static Version UpdParse(string tag)
        {
            Match m = Regex.Match(tag ?? string.Empty, @"\d+(\.\d+){1,3}");
            return m.Success && Version.TryParse(m.Value, out Version v) ? UpdNormalize(v) : null;
        }

        void SetUpdStatus(string text) { if (UpdStatusTxt != null) UpdStatusTxt.Text = T.Get(text); }

        // Consulta todos os repositórios e fica com o release mais novo (preferindo o que tem instalador)
        async Task<UpdateInfo> UpdFetchLatestAsync()
        {
            UpdateInfo best = null; Exception last = null; int ok = 0;
            foreach (string repo in UpdateRepos)
            {
                try
                {
                    UpdateInfo i = await UpdFetchRepoAsync(repo); ok++;
                    if (i == null) continue;
                    bool iHas = !string.IsNullOrEmpty(i.AssetUrl), bHas = best != null && !string.IsNullOrEmpty(best.AssetUrl);
                    if (best == null || (iHas && !bHas) || (iHas == bHas && i.Version > best.Version)) best = i;
                    if (best != null && !string.IsNullOrEmpty(best.AssetUrl)) break;   // o principal já tem o instalador: não gasta consulta com o outro (o GitHub limita as consultas)
                }
                catch (Exception ex) { last = ex; AppLog.Write("Atualização", repo + ": " + ex.Message); }
            }
            if (best == null && ok == 0 && last != null) throw last;   // nenhum repositório respondeu: é erro de rede
            return best;
        }

        sealed class UpdRateLimitException : Exception
        {
            public DateTime? Reset;
            public UpdRateLimitException(DateTime? reset) : base("GitHub rate limit") { Reset = reset; }
        }

        static string UpdCachePath(string repo, string ext) =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "update-" + repo.Replace('/', '_') + ext);

        // Consulta o release mais novo. Guarda a resposta e o ETag: perguntar de novo com o ETag volta "304 não mudou",
        // que NÃO conta no limite de consultas do GitHub. Se o limite já estourou, usa a última resposta guardada.
        async Task<UpdateInfo> UpdFetchRepoAsync(string repo)
        {
            string bodyFile = UpdCachePath(repo, ".json"), etagFile = UpdCachePath(repo, ".etag");
            string cachedBody = null, etag = null;
            try
            {
                if (File.Exists(bodyFile) && File.Exists(etagFile)) { cachedBody = File.ReadAllText(bodyFile, Encoding.UTF8); etag = File.ReadAllText(etagFile).Trim(); }
            }
            catch (Exception ex) { AppLog.Write("Atualização", "Ler cache: " + ex.Message); cachedBody = null; etag = null; }

            using (var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + repo + "/releases/latest"))
            {
                if (cachedBody != null && !string.IsNullOrEmpty(etag)) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
                using (HttpResponseMessage r = await updHttp.SendAsync(req))
                {
                    string body;
                    if (r.StatusCode == HttpStatusCode.NotModified && cachedBody != null) body = cachedBody;
                    else if (r.StatusCode == HttpStatusCode.NotFound)
                    {
                        try { File.Delete(bodyFile); File.Delete(etagFile); } catch { }
                        return null;   // ainda não há nenhum release
                    }
                    else if (r.StatusCode == HttpStatusCode.Forbidden || (int)r.StatusCode == 429)
                    {
                        DateTime? reset = null;
                        if (r.Headers.TryGetValues("x-ratelimit-reset", out IEnumerable<string> vals) && long.TryParse(vals.FirstOrDefault(), out long epoch))
                            reset = DateTimeOffset.FromUnixTimeSeconds(epoch).LocalDateTime;
                        AppLog.Write("Atualização", repo + ": limite de consultas do GitHub" + (reset.HasValue ? " (volta às " + reset.Value.ToString("HH:mm") + ")" : string.Empty) + (cachedBody != null ? "; usando a última resposta guardada" : string.Empty));
                        if (cachedBody == null) throw new UpdRateLimitException(reset);
                        body = cachedBody;
                    }
                    else
                    {
                        r.EnsureSuccessStatusCode();
                        body = await r.Content.ReadAsStringAsync();
                        try
                        {
                            string tag = r.Headers.ETag?.ToString();
                            Directory.CreateDirectory(Path.GetDirectoryName(bodyFile));
                            if (!string.IsNullOrEmpty(tag)) { File.WriteAllText(bodyFile, body, new UTF8Encoding(false)); File.WriteAllText(etagFile, tag); }
                        }
                        catch (Exception ex) { AppLog.Write("Atualização", "Guardar cache: " + ex.Message); }
                    }
                    return UpdParseRelease(repo, body);
                }
            }
        }

        UpdateInfo UpdParseRelease(string repo, string json)
        {
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                JsonElement root = doc.RootElement;
                string tag = root.TryGetProperty("tag_name", out JsonElement t) ? t.GetString() : null;
                Version v = UpdParse(tag);
                if (v == null) return null;
                var info = new UpdateInfo { Version = v, Tag = tag, Repo = repo };
                if (root.TryGetProperty("body", out JsonElement notes) && notes.ValueKind == JsonValueKind.String) info.Notes = notes.GetString();
                if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement a in assets.EnumerateArray())
                    {
                        string name = a.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
                        if (string.Equals(name, UpdateUrgentFlag, StringComparison.OrdinalIgnoreCase)) { info.Critical = true; continue; }   // arquivo-marca de emergência
                        if (info.AssetName != null) continue;   // o instalador já foi achado; só falta ver se há o arquivo-marca
                        if (name == null || !name.StartsWith(UpdateAssetPrefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                        info.AssetName = name;
                        info.AssetUrl = a.TryGetProperty("browser_download_url", out JsonElement u) ? u.GetString() : null;
                        string digest = a.TryGetProperty("digest", out JsonElement d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                        if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) info.Sha256 = digest.Substring(7);
                    }
                }
                return info;
            }
        }

        // Chamado ao abrir o app: espera a janela terminar de carregar e consulta em segundo plano
        async Task UpdateAutoCheckAsync()
        {
            try
            {
                await Task.Delay(1500); await UpdateCheckAsync(false);   // logo ao abrir (antes esperava 6 s, ou 20 s em PC fraco)
                // Com a instalação automática ligada, continua olhando a cada 30 min enquanto o app está aberto
                // (assim a versão nova do dia do lançamento chega mesmo com o app aberto desde o dia anterior)
                while (prefs.AutoInstall) { await Task.Delay(TimeSpan.FromMinutes(30)); await UpdateCheckAsync(false); }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Auto update check failed: " + ex.Message); }
        }

        DateTime updLastEnd = DateTime.MinValue;

        async Task UpdateCheckAsync(bool manual)
        {
            if (updBusy) return;
            if (manual && (DateTime.UtcNow - updLastEnd).TotalSeconds < 5) return;   // vários cliques seguidos não viram várias consultas
            updBusy = true;
            UpdCleanup();
            try
            {
                if (manual) SetUpdStatus("Procurando atualizações…");
                UpdateInfo info = await UpdFetchLatestAsync();
                Version current = UpdCurrent();
                if (info == null || info.Version <= current)
                {
                    updPending = null; UpdShowPending();
                    SetUpdStatus("Você está na versão mais recente (" + current.ToString(3) + ").");
                    if (manual) Toast("Você já está na versão mais recente");
                    return;
                }
                if (string.IsNullOrEmpty(info.AssetUrl) || !info.AssetUrl.StartsWith("https://github.com/" + info.Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                {
                    SetUpdStatus("Versão " + info.Version.ToString(3) + " encontrada, mas sem o instalador " + UpdateAssetPrefix + " nos Releases.");
                    updPending = null; UpdShowPending();
                    if (manual) Toast("Versão nova encontrada, mas sem instalador nos Releases");
                    return;
                }
                SetUpdStatus("Nova versão disponível: " + info.Version.ToString(3) + " (você tem " + current.ToString(3) + ").");
                updPending = info; UpdShowPending();   // o botão "Atualizar agora" fica nas Configurações enquanto houver versão nova
                // Instalação automática: só quando a música está parada; se não der (tocando, sem hash ou falhou), mostra a janela normal
                bool force = !manual && info.Critical;   // atualização de emergência (arquivo urgente.flag no release): ignora a preferência e o "agora não"
                if (!manual && (prefs.AutoInstall || force) && !string.IsNullOrEmpty(info.Sha256) && await UpdSilentInstallAsync(info, force)) return;
                if (!manual && string.Equals(prefs.UpdateSkipped, info.Tag, StringComparison.OrdinalIgnoreCase)) { Toast("Versão " + info.Version.ToString(3) + " disponível: Configurações → Sobre"); return; }   // você já disse "agora não" para esta

                if (!manual && updPromptedTag == info.Tag) return;   // a busca de 30 em 30 min não repete a janela para a mesma versão na mesma sessão
                updPromptedTag = info.Tag;
                await UpdOfferAsync(info, current);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine("Update check failed: " + ex.Message);
                AppLog.Write("Atualização", "Falha ao buscar atualizações: " + ex.GetType().Name + ": " + ex.Message);
                if (manual) { SetUpdStatus(UpdErrorText(ex)); Toast("Não foi possível buscar atualizações"); }
            }
            finally { updBusy = false; updLastEnd = DateTime.UtcNow; }
        }

        // Diz o motivo de verdade, em vez de sempre culpar a internet (o GitHub limita consultas sem login, por exemplo)
        static string UpdErrorText(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is UpdRateLimitException rl)
                    return rl.Reset.HasValue
                        ? T.Get("O GitHub limitou as consultas por agora. Tente de novo depois das {0}.", rl.Reset.Value.ToString("HH:mm"))
                        : "O GitHub limitou as consultas por agora (muitas buscas seguidas). Tente de novo em alguns minutos.";
                if (e is HttpRequestException h && h.StatusCode.HasValue)
                {
                    int code = (int)h.StatusCode.Value;
                    if (code == 403 || code == 429) return "O GitHub limitou as consultas por agora (muitas buscas seguidas). Tente de novo em alguns minutos.";
                    return "O GitHub respondeu com erro (" + code + "). Tente de novo mais tarde.";
                }
                if (e is System.Security.Authentication.AuthenticationException) return "Falha na conexão segura com o GitHub. Confira a data e a hora do Windows e se o antivírus não está bloqueando.";
                if (e is TaskCanceledException || e is TimeoutException) return "A consulta ao GitHub demorou demais. Confira a conexão e tente de novo.";
            }
            return "Sem conexão com o GitHub. Confira a internet, o firewall ou o antivírus. Os detalhes ficam em %AppData%\\AzulGroove\\logs.";
        }

        string updPromptedTag;
        UpdateInfo updPending;   // versão nova achada na última busca (alimenta o botão "Atualizar agora" nas Configurações)

        // Mostra a janela de atualização; se ela não abrir por algum erro, usa uma caixa simples para não ficar sem a opção
        async Task UpdOfferAsync(UpdateInfo info, Version current)
        {
            try { await UpdPromptAsync(info, current); }
            catch (Exception ex)
            {
                App.LogError("Janela de atualização", ex);
                try
                {
                    var r = MessageBox.Show(this, "Há uma versão nova do Azul Groove Music: " + info.Version.ToString(3) + " (você tem " + current.ToString(3) + ").\n\nAbrir a página de downloads?",
                        "Atualização disponível", MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (r == MessageBoxResult.Yes) Process.Start(new ProcessStartInfo(UpdateReleasesUrl) { UseShellExecute = true });
                }
                catch (Exception ex2) { App.LogError("Aviso de atualização", ex2); }
            }
        }

        void UpdShowPending()
        {
            if (PrefUpdateInstall == null) return;
            PrefUpdateInstall.Visibility = updPending != null ? Visibility.Visible : Visibility.Collapsed;
            if (updPending != null) PrefUpdateInstall.Content = T.Get("Atualizar para a {0}", updPending.Version.ToString(3));
        }

        async void PrefUpdateInstall_Click(object s, RoutedEventArgs e)
        {
            if (updPending == null || updBusy) return;
            await UpdOfferAsync(updPending, UpdCurrent());
        }

        // ---------- Página "Sobre" ----------
        void RefreshAboutView()
        {
            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            AboutVersionTxt.Text = T.Get("Versão {0}", v != null ? v.ToString(3) : "?");
            try { AboutIcon.Source = TitleIcon?.Source; AboutHeadIcon.Source = TitleIcon?.Source; } catch { }   // ícone do app na página Sobre
            PrefAutoInstall.IsChecked = prefs.AutoInstall;
            UpdShowPending();
        }

        void PrefAutoInstall_Click(object s, RoutedEventArgs e)
        {
            prefs.AutoInstall = ((CheckBox)s).IsChecked == true;
            prefs.Save();
        }

        async void PrefUpdateNow_Click(object s, RoutedEventArgs e) => await UpdateCheckAsync(true);

        void PrefReleases_Click(object s, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(UpdateReleasesUrl) { UseShellExecute = true }); }
            catch (Exception ex) { Toast("Não foi possível abrir o navegador: " + ex.Message); }
        }

        void PrefLicense_Click(object s, RoutedEventArgs e)
        {
            string text = "Licença não encontrada.";
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE.txt"))
                    if (st != null) using (var rd = new StreamReader(st, Encoding.UTF8)) text = rd.ReadToEnd();
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not read license: " + ex.Message); }

            var abyss = (Brush)FindResource("Abyss");
            var foam = (Brush)FindResource("Foam");
            var mute = (Brush)FindResource("Mute");
            var cyan = (Brush)FindResource("Cyan");
            var cardBg = (Brush)new BrushConverter().ConvertFromString("#1BFFFFFF");
            var cardBorder = (Brush)new BrushConverter().ConvertFromString("#2678AAFF");

            var win = new Window
            {
                Title = "Licença de uso · Azul Groove Music",
                Width = 780, Height = 680, MinWidth = 520, MinHeight = 420,
                Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = abyss, Foreground = foam,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                UseLayoutRounding = true, SnapsToDevicePixels = true, Icon = Icon
            };
            System.Windows.Shell.WindowChrome.SetWindowChrome(win, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 48, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
            });

            var root = ModernBackdrop();

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Children.Add(grid);

            // Barra de título própria (igual à do app)
            var bar = new Grid();
            var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0) };
            if (TitleIcon != null && TitleIcon.Source != null)
                left.Children.Add(new System.Windows.Controls.Image { Source = TitleIcon.Source, Width = 22, Height = 22, Margin = new Thickness(0, 0, 10, 0) });
            left.Children.Add(new TextBlock { Text = "Azul Groove Music", FontSize = 12.5, Foreground = mute, VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(left);
            var closeX = new Button
            {
                Style = (Style)FindResource("CapBtn"), Content = "\uE8BB", HorizontalAlignment = HorizontalAlignment.Right,
                Tag = FindResource("CloseHover")
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(closeX, true);
            closeX.Click += (a, b) => win.Close();
            bar.Children.Add(closeX);
            grid.Children.Add(bar);

            // Conteúdo: título + cartão com a licença em seções
            var lines = text.Replace("\r", "").TrimStart('\uFEFF').Split('\n');
            var content = new StackPanel { Margin = new Thickness(32, 8, 32, 8) };
            content.Children.Add(new TextBlock
            {
                Text = "Licença de uso", FontSize = 28, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Grad"), Margin = new Thickness(0, 0, 0, 4)
            });

            int idx = 0;
            // 1ª linha = título do documento (já representado acima); linhas seguintes até o 1º espaço = versão e copyright
            if (lines.Length > 3) idx = 1;
            var sub = new List<string>();
            while (idx < lines.Length && !string.IsNullOrWhiteSpace(lines[idx])) sub.Add(lines[idx++].Trim());
            if (sub.Count > 0)
                content.Children.Add(new TextBlock { Text = string.Join("\n", sub), FontSize = 13, Foreground = mute, Margin = new Thickness(0, 0, 0, 16), LineHeight = 20 });

            var card = new Border { Background = cardBg, BorderBrush = cardBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(24, 20, 24, 22) };
            var body = new StackPanel();
            card.Child = body;
            content.Children.Add(card);

            var heading = new Regex(@"^\d+\.\s+\S", RegexOptions.Compiled);
            var subItem = new Regex(@"^(\d+\.\d+\.|[a-z]\))\s", RegexOptions.Compiled);
            bool first = true;
            for (; idx < lines.Length; idx++)
            {
                string ln = lines[idx].Trim();
                if (ln.Length == 0) continue;
                if (heading.IsMatch(ln) && !subItem.IsMatch(ln) && ln == ln.ToUpperInvariant() && ln.Length < 80)
                {
                    body.Children.Add(new TextBlock
                    {
                        Text = ln, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = cyan,
                        Margin = new Thickness(0, first ? 0 : 20, 0, 6)
                    });
                    first = false;
                    continue;
                }
                bool isSub = subItem.IsMatch(ln);
                body.Children.Add(new TextBlock
                {
                    Text = ln, FontSize = 13.5, LineHeight = 21, TextWrapping = TextWrapping.Wrap,
                    Foreground = isSub ? foam : mute,
                    Margin = new Thickness(isSub ? 14 : 0, 0, 0, 6)
                });
                first = false;
            }

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content, Focusable = false };
            Grid.SetRow(scroll, 1);
            grid.Children.Add(scroll);

            var close = new Button
            {
                Style = (Style)FindResource("PillBtn"), Content = "Fechar", Padding = new Thickness(34, 10, 34, 10),
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(32, 8, 32, 22), IsCancel = true, IsDefault = true
            };
            close.Click += (a, b) => win.Close();
            Grid.SetRow(close, 2);
            grid.Children.Add(close);

            var frame = new Border { BorderBrush = ModernOutline(), BorderThickness = new Thickness(1), Child = root };
            win.Content = frame;
            ModernizeWindow(win, frame);
            win.ShowDialog();
        }
    }
}
