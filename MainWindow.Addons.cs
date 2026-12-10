using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Addons (v1.0.9): janela para instalar/ligar/atualizar/remover e a ligação com a busca, o "Ouvir" e o "Baixar".
    public partial class MainWindow
    {
        // A lista de resultados/busca precisa ser refeita quando um addon liga, desliga, entra ou sai
        void AddonsChanged()
        {
            ytSearchLast = null;
            try { YtSearchSchedule(); RefreshAddonMenus(); ApplyAccent(); RefreshV105Settings(); } catch (Exception ex) { App.LogError("Addons mudaram", ex); }   // ApplyAccent: um addon de temas que entra, sai, liga, desliga ou atualiza pode mudar as cores
        }

        void PrefAddons_Click(object s, RoutedEventArgs e) => OpenAddonsWindow();

        bool AddonConfirm(AddonManifest m, string origem, bool update)
        {
            var sb = new StringBuilder();
            sb.Append(m.Nome).Append(' ').Append(m.Versao);
            if (!string.IsNullOrWhiteSpace(m.Autor)) sb.Append("  ·  por ").Append(m.Autor);
            sb.Append('\n');
            if (!string.IsNullOrWhiteSpace(m.Descricao)) sb.Append(m.Descricao).Append('\n');
            sb.Append('\n');
            bool program = string.Equals(m.Tipo, "programa", StringComparison.OrdinalIgnoreCase);
            bool theme = string.Equals(m.Tipo, "temas", StringComparison.OrdinalIgnoreCase);
            sb.Append(program
                ? "Programa: roda no seu computador, com as mesmas permissões do seu usuário. Instale só de quem você confia."
                : theme
                    ? T.Get("Só cores: muda as cores do app ({0} temas); não roda nenhum programa e não acessa a internet.", m.Temas?.Length ?? 0)
                    : "Só JSON: não roda nenhum programa; o app apenas consulta os endereços descritos no addon.");
            if (m.Permissoes != null && m.Permissoes.Length > 0)
            {
                sb.Append("\n\nO que ele faz:");
                foreach (string p in m.Permissoes.Take(8)) sb.Append("\n• ").Append(p);
            }
            sb.Append("\n\nOrigem: ").Append(origem);
            return BrandedAsk(update ? "Atualizar addon?" : "Instalar addon?", sb.ToString(), update ? "Atualizar" : "Instalar", "Cancelar", "\uE896");
        }

        // ---------- opções dos addons (fontes de busca etc.) ----------
        void PrefSources_Click(object s, RoutedEventArgs e) => OpenSearchOptions();
        void YtSources_Click(object s, RoutedEventArgs e) => OpenSearchOptions();

        void SaveAddonOption(Addon addon, OptionSpec spec, string value)
        {
            if (addon.State.Config == null) addon.State.Config = new Dictionary<string, string>(StringComparer.Ordinal);
            addon.State.Config[spec.Id] = value;
            try { AddonStore.Save(addon); } catch (Exception ex) { App.LogError("Salvar opção do addon", ex); }
            AddonsChanged();   // a busca é refeita com a nova escolha
        }

        // Nome + descrição + o seletor da opção (usado no cartão do addon e na janela de fontes)
        FrameworkElement BuildOptionRow(Addon addon, OptionSpec spec)
        {
            var row = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(new TextBlock { Text = spec.Nome, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Cyan") });
            if (!string.IsNullOrWhiteSpace(spec.Descricao))
                row.Children.Add(new TextBlock { Text = spec.Descricao, FontSize = 12, Foreground = (Brush)FindResource("Mute"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(BuildOptionEditor(addon, spec));
            return row;
        }

        // "escolha": caixa de seleção. "multipla": uma chave liga/desliga por valor (sempre fica pelo menos uma ligada)
        FrameworkElement BuildOptionEditor(Addon addon, OptionSpec spec)
        {
            if (!Addon.IsMulti(spec))
            {
                var box = new ComboBox { Height = 38, MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                string current = addon.Opt(spec);
                foreach (OptionValue val in spec.Valores)
                {
                    var item = new ComboBoxItem { Content = val.Nome, Tag = val.Valor };
                    box.Items.Add(item);
                    if (val.Valor == current) box.SelectedItem = item;
                }
                box.SelectionChanged += (a, b) =>
                {
                    string chosen = (box.SelectedItem as ComboBoxItem)?.Tag as string;
                    if (chosen == null || chosen == addon.Opt(spec)) return;
                    SaveAddonOption(addon, spec, chosen);
                };
                return box;
            }

            var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var switches = new List<KeyValuePair<string, CheckBox>>();
            List<string> ligadas = addon.OptList(spec);
            foreach (OptionValue val in spec.Valores)
            {
                string valor = val.Valor;
                var line = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.Children.Add(new TextBlock { Text = val.Nome, FontSize = 13, Foreground = (Brush)FindResource("Foam"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
                var sw = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = ligadas.Contains(valor), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(sw, 1);
                line.Children.Add(sw);
                switches.Add(new KeyValuePair<string, CheckBox>(valor, sw));
                sw.Click += (a, b) =>
                {
                    List<string> marked = switches.Where(k => k.Value.IsChecked == true).Select(k => k.Key).ToList();
                    if (marked.Count == 0) { sw.IsChecked = true; return; }   // precisa sobrar pelo menos uma fonte
                    SaveAddonOption(addon, spec, string.Join(",", marked));
                };
                panel.Children.Add(line);
            }
            return panel;
        }

        // Fontes de busca e sugestões: as opções que os addons marcaram para aparecer aqui (biblioteca e Configurações)
        void OpenSearchOptions()
        {
            var mute = (Brush)FindResource("Mute");
            var body = new StackPanel { Margin = new Thickness(30, 10, 30, 24) };
            body.Children.Add(new TextBlock { Text = T.Get("Fontes e sugestões de busca"), FontSize = 22, FontWeight = FontWeights.SemiBold });
            body.Children.Add(new TextBlock
            {
                Text = T.Get("Escolha onde o app procura músicas. Tudo aqui vem dos addons instalados."),
                FontSize = 13, LineHeight = 20, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6)
            });
            int shown = 0;
            foreach (Addon ad in AddonStore.All().Where(x => x.State.Enabled && x.HasOptions))
            {
                var opts = ad.Manifest.Opcoes.Where(o => o != null && o.Biblioteca).ToList();
                if (opts.Count == 0) continue;
                body.Children.Add(new TextBlock { Text = ad.Manifest.Nome, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 0) });
                foreach (OptionSpec op in opts) { body.Children.Add(BuildOptionRow(ad, op)); shown++; }
            }
            if (shown == 0)
                body.Children.Add(new TextBlock { Text = T.Get("Nenhum addon instalado tem opções de busca. Instale um em Configurações → Addons."), FontSize = 13, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) });
            Button closeX;
            Window win = NewBrandedWindow(560, new ScrollViewer { MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Focusable = false }, out closeX);
            win.Title = T.Get("Fontes e sugestões de busca · Azul Groove Music");
            win.ShowDialog();
        }

        void OpenAddonsWindow()
        {
            var foam = (Brush)FindResource("Foam");
            var mute = (Brush)FindResource("Mute");
            var cyan = (Brush)FindResource("Cyan");
            var glass = (Brush)new BrushConverter().ConvertFromString("#1BFFFFFF");
            var edge = (Brush)new BrushConverter().ConvertFromString("#2678AAFF");

            var body = new StackPanel { Margin = new Thickness(30, 10, 30, 24) };
            body.Children.Add(new TextBlock { Text = T.Get("Addons"), FontSize = 22, FontWeight = FontWeights.SemiBold });
            body.Children.Add(new TextBlock
            {
                Text = T.Get("Addons são complementos que dão ao app novas fontes de música (buscar, ouvir e baixar). Instale pelo link do GitHub do addon (usuario/repositorio), colando o JSON dele ou abrindo um arquivo do seu computador."),
                FontSize = 13, LineHeight = 20, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 14)
            });

            var input = new TextBox
            {
                MinHeight = 40, MaxHeight = 110, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 13.5, Padding = new Thickness(10, 8, 10, 8), Background = glass, Foreground = foam, CaretBrush = foam, BorderBrush = edge, BorderThickness = new Thickness(1)
            };
            body.Children.Add(input);

            var install = BrandedButton(T.Get("Instalar"), true, false);
            var openFile = BrandedButton(T.Get("Abrir arquivo…"), false, true);
            openFile.ToolTip = T.Get("Escolha o manifest.json de um addon que está no seu computador (se for do tipo programa, o .exe fica na mesma pasta)");
            openFile.Margin = new Thickness(0, 0, 8, 0);
            var installRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            installRow.Children.Add(openFile); installRow.Children.Add(install);
            body.Children.Add(installRow);

            var status = new TextBlock { FontSize = 12.5, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
            body.Children.Add(status);

            body.Children.Add(new TextBlock { Text = T.Get("Instalados"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = cyan, Margin = new Thickness(0, 18, 0, 0) });
            var list = new StackPanel();
            body.Children.Add(new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false });

            Button closeX;
            Window win = NewBrandedWindow(640, body, out closeX);
            win.Title = T.Get("Addons · Azul Groove Music");

            bool busy = false;
            CancellationTokenSource cts = null;
            win.Closing += (a, b) => { if (busy) b.Cancel = true; };
            void SetBusy(bool v) { busy = v; closeX.IsEnabled = !v; install.IsEnabled = !v; openFile.IsEnabled = !v; input.IsEnabled = !v; }

            void Refresh()
            {
                list.Children.Clear();
                IReadOnlyList<Addon> all = AddonStore.All();
                if (all.Count == 0)
                {
                    list.Children.Add(new TextBlock { Text = T.Get("Nenhum addon instalado ainda."), FontSize = 13, Foreground = mute, Margin = new Thickness(0, 10, 0, 0) });
                    return;
                }
                foreach (Addon ad in all)
                {
                    Addon addon = ad;
                    var card = new Border { Background = glass, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 10, 0, 0) };
                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                    var info = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                    var head = new TextBlock { FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
                    head.Inlines.Add(new System.Windows.Documents.Run(addon.Manifest.Nome));
                    head.Inlines.Add(new System.Windows.Documents.Run("   " + addon.Manifest.Versao) { Foreground = mute, FontWeight = FontWeights.Normal, FontSize = 12.5 });
                    info.Children.Add(head);
                    string kind = addon.IsProgram ? "programa" : addon.IsTheme ? "temas" : "json";
                    string sub = kind + (string.IsNullOrWhiteSpace(addon.Manifest.Autor) ? string.Empty : "  ·  " + addon.Manifest.Autor) + (string.IsNullOrEmpty(addon.State.Repo) ? string.Empty : "  ·  github.com/" + addon.State.Repo);
                    info.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
                    if (!string.IsNullOrWhiteSpace(addon.Manifest.Descricao))
                        info.Children.Add(new TextBlock { Text = addon.Manifest.Descricao, FontSize = 12.5, LineHeight = 18, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                    if (addon.HasOptions)   // opções do addon (ex.: fontes de busca): a escolha vale na hora e fica salva
                        foreach (OptionSpec op in addon.Manifest.Opcoes)
                            info.Children.Add(BuildOptionRow(addon, op));
                    Grid.SetColumn(info, 0); g.Children.Add(info);

                    var toggle = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = addon.State.Enabled, VerticalAlignment = VerticalAlignment.Top };
                    toggle.Click += (a, b) =>
                    {
                        addon.State.Enabled = toggle.IsChecked == true;
                        try { AddonStore.Save(addon); } catch (Exception ex) { App.LogError("Salvar addon", ex); }
                        AddonsChanged();
                    };
                    Grid.SetColumn(toggle, 1); g.Children.Add(toggle);

                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 8, 0, 0) };
                    if (!string.IsNullOrEmpty(addon.State.Repo))
                    {
                        var upd = BrandedButton(T.Get("Procurar atualização"), false, true);
                        upd.Click += async (a, b) => await RunInstall(addon.State.Repo);
                        buttons.Children.Add(upd);
                    }
                    var rem = BrandedButton(T.Get("Remover"), false, true);
                    rem.Click += (a, b) =>
                    {
                        if (!BrandedAsk("Remover addon?", "Remover " + addon.Manifest.Nome + " apaga o addon e os arquivos dele (as músicas já baixadas continuam na sua biblioteca).", "Remover", "Cancelar", "\uE74D", true)) return;
                        try { AddonStore.Remove(addon); status.Text = T.Get("Removido: {0}", addon.Manifest.Nome); }
                        catch (Exception ex) { App.LogError("Remover addon", ex); status.Text = T.Get("Não foi possível remover: {0}", ex.Message); }
                        Refresh(); AddonsChanged();
                    };
                    buttons.Children.Add(rem);
                    Grid.SetRow(buttons, 1); Grid.SetColumnSpan(buttons, 2); g.Children.Add(buttons);

                    card.Child = g;
                    list.Children.Add(card);
                }
            }

            async Task RunInstall(string text)
            {
                if (busy) return;
                SetBusy(true);
                cts = new CancellationTokenSource();
                try
                {
                    status.Foreground = mute;
                    AddonInstallOutcome o = await AddonInstaller.InstallAsync(text, AddonConfirm, s => status.Text = s, cts.Token);
                    status.Text = o.Message;
                    if (o.Changed) { input.Text = string.Empty; AddonsChanged(); }
                }
                catch (OperationCanceledException) { status.Text = T.Get("Cancelado."); }
                catch (Exception ex)
                {
                    App.LogError("Instalar addon", ex);
                    status.Foreground = (Brush)new BrushConverter().ConvertFromString("#FF8A8F");
                    status.Text = T.Get("Não foi possível instalar: {0}", ex.Message);
                }
                finally { SetBusy(false); Refresh(); }
            }

            install.Click += async (a, b) => await RunInstall(input.Text);
            openFile.Click += async (a, b) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = T.Get("Escolha o manifest.json do addon"),
                    Filter = T.Get("Addon (manifest.json)") + "|*.json|" + T.Get("Todos os arquivos") + "|*.*",
                    CheckFileExists = true
                };
                if (dlg.ShowDialog(win) != true) return;
                await RunInstall(dlg.FileName);   // o mesmo caminho do botão Instalar: mostra o que o addon faz e pede a confirmação
            };
            Refresh();
            win.ShowDialog();
        }

        // ---------- ligação com a busca ----------
        async Task AddonSearchAsync(Addon a, string q, Action<YtResult> deliver, CancellationToken ct)
        {
            string source = "ad:" + a.Manifest.Id;
            await AddonRunner.SearchAsync(a, q, r => deliver(new YtResult
            {
                Id = r.Id, Title = r.Titulo, Channel = r.Artista, Duration = r.Duracao, Source = source, Url = r.Url, Cover = r.Capa
            }), ct);
        }

        // "Ouvir": pede o endereço do áudio ao addon e toca
        async Task AddonListenAsync(YtResult r, int gen)
        {
            Addon a = AddonStore.FromSource(r.Source);
            if (a == null || !a.State.Enabled) { r.State = "Addon desligado"; Toast("Este addon está desligado ou foi removido"); return; }
            string direct = null;
            lock (ytStreamCache)
                if (ytStreamCache.TryGetValue(r.Key, out YtStreamHit hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(90)) direct = hit.Url;
            if (direct == null)
            {
                r.State = "Buscando o áudio...";
                direct = await AddonRunner.ResolveAsync(a, r.Url, r.Id, ytDlCts.Token);
                if (!string.IsNullOrEmpty(direct))
                    lock (ytStreamCache) ytStreamCache[r.Key] = new YtStreamHit { Url = direct, At = DateTime.UtcNow };
            }
            if (string.IsNullOrEmpty(direct))
            {
                r.State = "Não foi possível tocar";
                Toast(T.Get("Não foi possível tocar esta faixa de {0}", r.SourceLabel));
                return;
            }
            if (gen != ytListenGen) { r.State = string.Empty; return; }
            if (ytPlayingResult != null && !ReferenceEquals(ytPlayingResult, r)) ytPlayingResult.State = string.Empty;
            PlayStream(new Item(r.Url, false, r.Title, r.Channel, r.SourceLabel, ParseYtDuration(r.Duration), DateTime.Now) { ArtUrl = r.CoverUrl }, direct);
            ytPlayingResult = r;
            r.State = "Tocando ▶";
        }

        // "Baixar": o addon baixa para a pasta do app e a música entra na biblioteca
        async Task AddonDownloadAsync(YtResult r, int mode)
        {
            Addon a = AddonStore.FromSource(r.Source);
            if (a == null || !a.State.Enabled)
            {
                r.State = "Addon desligado"; r.CanDownload = true;
                Toast("Este addon está desligado ou foi removido");
                return;
            }
            if (mode == 1 && !a.Manifest.Video) mode = 0;
            string modeDir = System.IO.Path.Combine(ytFolder, mode == 0 ? "Audio" : "Video");
            string dir = System.IO.Path.Combine(modeDir, r.FolderName);
            Directory.CreateDirectory(dir);

            r.State = "Baixando...";
            int lastPct = -2;
            string path = await AddonRunner.DownloadAsync(a, r.Url, r.Id, r.Title, mode, dir, (pct, text) =>
            {
                if (pct >= 0 && pct != lastPct) { lastPct = pct; UI(() => r.State = pct >= 100 ? "Convertendo..." : "Baixando " + pct + "%"); }
                else if (pct < 0 && !string.IsNullOrEmpty(text)) UI(() => r.State = text);
            }, ytDlCts.Token);

            if (path != null)
            {
                await AddPathsAsync(new[] { path }, false);
                SyncYtFolderPlaylist();
                r.State = "Baixada ✓";
                Toast("Baixada: " + r.Title);
                if (r.Liked) { favs.Add(path); SaveFavs(); RefreshSmartPlaylists(); }
                if (itemsByPath.TryGetValue(path, out Item downloaded))
                    AutoEnqueue(new[] { downloaded }, "Baixada e no player: " + r.Title);
            }
            else
            {
                r.State = "Falhou"; r.CanDownload = true;
                Toast("Não foi possível baixar esta faixa");
            }
        }

        static string FormatSecs(long secs)
        {
            TimeSpan t = TimeSpan.FromSeconds(secs);
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        static string SafeId(string raw)
        {
            raw = (raw ?? string.Empty).Trim();
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw))).Substring(0, 12).ToLowerInvariant();
        }

        // Faixa da internet que está na fila (ex.: uma curtida): descobre o addon dela e toca pelo endereço que ele resolve
        async Task PlayQueuedStreamAsync(Item it)
        {
            int gen = ++ytListenGen;   // se você escolher outra faixa enquanto esta abre, só a última toca
            try
            {
                Addon a = null;
                OnlineLike like = null;
                if (onlineLikes.TryGetValue(it.FilePath, out like)) a = AddonStore.FromSource(YtResultSource(like.Source));
                if (a == null) a = AddonStore.All().FirstOrDefault(x => x.State.Enabled && x.Has("resolver") && (string.Equals(x.Manifest.Nome, it.Album, StringComparison.CurrentCultureIgnoreCase) || (x.Manifest.Plataformas != null && x.Manifest.Plataformas.Any(pl => pl != null && string.Equals(pl.Nome, it.Album, StringComparison.CurrentCultureIgnoreCase)))));
                if (a == null || !a.State.Enabled || !a.Has("resolver"))
                {
                    queue.Remove(it); RefreshQueue();
                    Toast("O addon desta música não está instalado ou está desligado; passando para a próxima");
                    Step(1, true);
                    return;
                }
                string direct = null;
                lock (ytStreamCache)
                    if (ytStreamCache.TryGetValue(it.FilePath, out YtStreamHit hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(90)) direct = hit.Url;
                if (direct == null)
                {
                    Toast("Abrindo a música da internet…");
                    direct = await AddonRunner.ResolveAsync(a, it.FilePath, like?.Id, ytDlCts.Token);
                    if (!string.IsNullOrEmpty(direct)) lock (ytStreamCache) ytStreamCache[it.FilePath] = new YtStreamHit { Url = direct, At = DateTime.UtcNow };
                }
                if (gen != ytListenGen) return;
                queue.Remove(it); RefreshQueue();
                if (string.IsNullOrEmpty(direct))
                {
                    Toast("Não foi possível tocar esta música da internet; passando para a próxima");
                    Step(1, true);
                    return;
                }
                ytPlayingResult = new YtResult
                {
                    Id = like?.Id ?? SafeId(it.FilePath), Title = it.Name, Channel = it.Artist, Source = "ad:" + a.Manifest.Id, Url = it.FilePath, Cover = it.ArtUrl,
                    Duration = it.Duration.TotalSeconds > 0 ? FormatSecs((long)it.Duration.TotalSeconds) : string.Empty
                };   // para curtir (♥) e entrar no histórico
                PlayStream(it, direct);
                SmartQueueFill();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { App.LogError("Tocar da fila (internet)", ex); }
        }

        static string YtResultSource(string source) => new YtResult { Source = source }.Source;   // normaliza "yt"/"sc" antigos
    }
}
