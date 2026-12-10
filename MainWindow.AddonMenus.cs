using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AzulGroove
{
    // Menus que os addons trazem para o app (como os addons do Stremio):
    //  - seções de catálogo em Início e Recomendados (ex.: "Em alta agora", "Para você")
    //  - uma página no menu lateral para importar links/playlists
    // Tudo some sozinho quando o addon é desligado ou removido.
    public partial class MainWindow
    {
        sealed class CatalogData
        {
            public Addon Addon;
            public CatalogSpec Spec;
            public readonly ObservableCollection<YtResult> Items = new ObservableCollection<YtResult>();
            public readonly List<TextBlock> Statuses = new List<TextBlock>();
            public string StatusText = string.Empty;
            public DateTime Loaded = DateTime.MinValue, Tried = DateTime.MinValue;
            public bool Loading;
        }

        readonly Dictionary<string, CatalogData> catalogData = new Dictionary<string, CatalogData>();
        readonly List<CatalogData> homeCatalogs = new List<CatalogData>(), recsCatalogs = new List<CatalogData>();

        // Chamado quando os addons mudam (liga, desliga, instala, remove) e ao abrir o app
        void RefreshAddonMenus()
        {
            try
            {
                Addon imp = AddonStore.ImportAddon();
                if (NavImport != null)
                {
                    NavImport.Visibility = imp != null ? Visibility.Visible : Visibility.Collapsed;
                    if (imp != null) NavImport.Content = imp.Manifest.Importar.Nome;
                }
                if (imp == null && page == 6 && NavHome != null) NavHome.IsChecked = true;   // o addon da página saiu: volta para o Início
                else if (imp != null && page == 6) RefreshImportView();
                BuildCatalogSections();
                AddonHomeUpdate();
                if (page == 11) RefreshRecsView();
            }
            catch (Exception ex) { App.LogError("Menus dos addons", ex); }
        }

        // ---------- Catálogos ----------
        void BuildCatalogSections()
        {
            if (AddonHomeHost == null || AddonRecsHost == null) return;
            AddonHomeHost.Children.Clear(); AddonRecsHost.Children.Clear();
            homeCatalogs.Clear(); recsCatalogs.Clear();
            foreach (CatalogData d in catalogData.Values) d.Statuses.Clear();
            var alive = new HashSet<string>();
            foreach (string onde in new[] { "inicio", "recomendados" })
                foreach (var (addon, spec) in AddonStore.CatalogsFor(onde))
                {
                    string key = addon.Manifest.Id + "/" + spec.Id;
                    alive.Add(key);
                    if (!catalogData.TryGetValue(key, out CatalogData d) || d.Addon.Manifest.Versao != addon.Manifest.Versao) { d = new CatalogData { Addon = addon, Spec = spec }; catalogData[key] = d; }
                    else { d.Addon = addon; d.Spec = spec; }
                    if (d.StatusText.Length == 0 && d.Items.Count > 0) d.StatusText = spec.Descricao ?? string.Empty;
                    if (onde == "inicio") { AddonHomeHost.Children.Add(BuildCatalogSection(d, true)); homeCatalogs.Add(d); }
                    else { AddonRecsHost.Children.Add(BuildCatalogSection(d, false)); recsCatalogs.Add(d); }
                }
            foreach (string gone in catalogData.Keys.Where(k => !alive.Contains(k)).ToList()) catalogData.Remove(gone);
        }

        FrameworkElement BuildCatalogSection(CatalogData d, bool horizontal)
        {
            var mute = (Brush)FindResource("Mute");
            var cyan = (Brush)FindResource("Cyan");
            var root = new StackPanel { Margin = horizontal ? new Thickness(2, 0, 16, 14) : new Thickness(0) };
            var head = new Grid { Margin = new Thickness(2, 0, 0, horizontal ? 0 : 12) };
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = d.Spec.Nome, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = cyan });
            var status = new TextBlock { Text = d.StatusText, FontSize = 12, Foreground = mute, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 1, 0, 0) };
            d.Statuses.Add(status);
            left.Children.Add(status);
            head.Children.Add(left);
            var refresh = new Button
            {
                Style = (Style)FindResource("PillBtn"), Padding = new Thickness(14, 5, 14, 5), FontSize = 12, Content = T.Get("Atualizar"),
                ToolTip = T.Get("Buscar outras sugestões"), HorizontalAlignment = HorizontalAlignment.Right
            };
            refresh.Click += (s, e) => CatalogEnsure(d, true);
            head.Children.Add(refresh);
            root.Children.Add(head);

            var list = new ItemsControl { Focusable = false, ItemsSource = d.Items, ItemTemplate = (DataTemplate)FindResource("RecCardT"), Margin = new Thickness(0, 0, 0, horizontal ? 0 : 18) };
            if (horizontal)
            {
                var panel = new FrameworkElementFactory(typeof(StackPanel));
                panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
                list.ItemsPanel = new ItemsPanelTemplate(panel);
                var scroll = new ScrollViewer
                {
                    Margin = new Thickness(0, 10, 0, 0), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Focusable = false, Content = list
                };
                scroll.PreviewMouseWheel += (s, e) => { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled = true; };   // a fileira rola na horizontal com a roda
                root.Children.Add(scroll);
            }
            else
            {
                list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
                root.Children.Add(list);
            }
            return root;
        }

        void SetCatalogStatus(CatalogData d, string text)
        {
            d.StatusText = text ?? string.Empty;
            foreach (TextBlock t in d.Statuses) t.Text = d.StatusText;
        }

        // A fileira do Início só aparece no Início, sem texto na busca
        void AddonHomeUpdate()
        {
            if (AddonHomeHost == null || !IsLoaded) return;
            bool show = page == 0 && Search.Text.Trim().Length == 0 && homeCatalogs.Count > 0;
            AddonHomeHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            foreach (CatalogData d in homeCatalogs) CatalogEnsure(d, false);
        }

        void AddonRecsUpdate()
        {
            foreach (CatalogData d in recsCatalogs) CatalogEnsure(d, false);
        }

        // Busca de novo só se a lista está velha (3 h; 6 h nas personalizadas), e nunca mais de uma tentativa a cada 10 min
        void CatalogEnsure(CatalogData d, bool manual)
        {
            if (d.Loading) return;
            if (!manual)
            {
                if (d.Spec.Personalizado && !d.Addon.State.PersonalOk)
                {
                    if (d.Items.Count == 0) SetCatalogStatus(d, T.Get("Clique em Atualizar para ver sugestões pelo que você ouve (o addon usa seus artistas mais ouvidos)"));
                    return;
                }
                bool stale = d.Items.Count == 0 || DateTime.UtcNow - d.Loaded > TimeSpan.FromHours(d.Spec.Personalizado ? 6 : 3);
                if (!stale || DateTime.UtcNow - d.Tried < TimeSpan.FromMinutes(10)) return;
            }
            else if (d.Spec.Personalizado && !d.Addon.State.PersonalOk)
            {
                d.Addon.State.PersonalOk = true;   // você clicou em Atualizar: autoriza enviar seus artistas ao addon
                try { AddonStore.Save(d.Addon); } catch (Exception ex) { App.LogError("Salvar addon", ex); }
            }
            _ = CatalogFetchAsync(d);
        }

        async Task CatalogFetchAsync(CatalogData d)
        {
            d.Loading = true;
            d.Tried = DateTime.UtcNow;
            SetCatalogStatus(d, T.Get("Buscando..."));
            try
            {
                List<string> seeds = d.Spec.Personalizado ? CatalogSeeds() : new List<string>();
                string source = "ad:" + d.Addon.Manifest.Id;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                bool first = true;
                await AddonRunner.CatalogAsync(d.Addon, d.Spec.Id, 24, seeds, r =>
                {
                    if (!seen.Add(r.Id)) return;
                    if (first) { first = false; d.Items.Clear(); }   // a lista nova entra aos poucos, sem apagar a antiga antes de chegar algo
                    d.Items.Add(new YtResult { Id = r.Id, Title = r.Titulo, Channel = r.Artista, Duration = r.Duracao, Source = source, Url = r.Url, Cover = r.Capa });
                }, ytDlCts.Token);
                d.Loaded = DateTime.UtcNow;
                SetCatalogStatus(d, d.Items.Count > 0 ? (d.Spec.Descricao ?? string.Empty) : T.Get("Nada encontrado"));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                App.LogError("Catálogo do addon (" + d.Spec.Nome + ")", ex);
                SetCatalogStatus(d, T.Get("Não foi possível carregar (sem internet?)"));
            }
            finally { d.Loading = false; }
        }

        // O que o addon recebe nas seções personalizadas: artistas das curtidas, os que você mais ouve e seus gostos (com um pouco de sorteio, para a lista mudar)
        List<string> CatalogSeeds()
        {
            var rnd = new Random();
            var top = lib.Where(i => !i.IsVideo && !i.IsStream && !string.IsNullOrWhiteSpace(i.Artist) && plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count > 0)
                         .GroupBy(i => i.Artist.Trim(), StringComparer.OrdinalIgnoreCase)
                         .OrderByDescending(g => g.Sum(i => plays[i.FilePath].Count)).Take(8).Select(g => g.Key);
            IEnumerable<string> Pick(IEnumerable<string> src, int n) =>
                src.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(_ => rnd.Next()).Take(n);
            var qs = new List<string>();
            var likedNames = LikedArtistCounts().OrderByDescending(kv => kv.Value).Take(8).Select(kv => kv.Key).ToList();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string a in Pick(likedNames, 2)) { qs.Add(a + " músicas"); used.Add(a); }
            foreach (string a in Pick(prefs.TasteArtists.Concat(top).Where(x => !used.Contains((x ?? string.Empty).Trim())), Math.Max(0, 3 - qs.Count))) qs.Add(a + " músicas");
            foreach (string g in Pick(prefs.TasteGenres, 2)) qs.Add(g + " melhores músicas");
            if (qs.Count == 0) { qs.Add("músicas mais tocadas"); qs.Add("novos lançamentos músicas"); }
            return qs.Take(4).ToList();
        }

        // ---------- Página de importar (menu lateral) ----------
        CancellationTokenSource importCts;
        bool importBusy;

        static bool IsHttpLink(string x) => Uri.TryCreate(x, UriKind.Absolute, out Uri u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

        void RefreshImportView()
        {
            Addon a = AddonStore.ImportAddon();
            if (a == null) return;
            ImportTitle.Text = string.IsNullOrWhiteSpace(a.Manifest.Importar.Titulo) ? a.Manifest.Importar.Nome : a.Manifest.Importar.Titulo;
            ImportHint.Text = string.IsNullOrWhiteSpace(a.Manifest.Importar.Dica) ? T.Get("Cole os links, um por linha") : a.Manifest.Importar.Dica;
            ImportFolderTxt.Text = T.Get("Pasta dos downloads: {0}", ytFolder);
            ((ComboBoxItem)ImportMode.Items[1]).Visibility = a.Manifest.Importar.Video ? Visibility.Visible : Visibility.Collapsed;
            if (!a.Manifest.Importar.Video) ImportMode.SelectedIndex = 0;
        }

        void ImportLogLine(string text)
        {
            ImportLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\n");
            ImportLog.ScrollToEnd();
        }

        void SetImportBusy(bool busy)
        {
            ImportSyncBtn.IsEnabled = !busy;
            ImportTestBtn.IsEnabled = !busy;
            ImportCancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (busy) { ImportBar.Visibility = Visibility.Visible; ImportBar.IsIndeterminate = true; }
        }

        void ImportFolder_Click(object s, RoutedEventArgs e)
        {
            PickDownloadsFolder();
            ImportFolderTxt.Text = T.Get("Pasta dos downloads: {0}", ytFolder);
        }

        void ImportCopyLog_Click(object s, RoutedEventArgs e)
        {
            try { Clipboard.SetText(ImportLog.Text ?? string.Empty); Toast("Log copiado"); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not copy log: " + ex.Message); }
        }

        void ImportCancel_Click(object s, RoutedEventArgs e)
        {
            try { importCts?.Cancel(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not cancel import: " + ex.Message); }
        }

        async void ImportTest_Click(object s, RoutedEventArgs e)
        {
            Addon a = AddonStore.ImportAddon();
            if (a == null || importBusy) return;
            string link = ImportLinks.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).FirstOrDefault(IsHttpLink);
            if (link == null) { ImportStatus.Text = T.Get("Cole pelo menos um link (começando com http)."); return; }
            importBusy = true;
            importCts = CancellationTokenSource.CreateLinkedTokenSource(ytDlCts.Token);
            SetImportBusy(true);
            ImportStatus.Text = T.Get("Testando o link...");
            try
            {
                await AddonRunner.TestLinkAsync(a, link, ImportLogLine, importCts.Token);
                ImportStatus.Text = T.Get("Teste concluído. Veja o log.");
            }
            catch (OperationCanceledException) { ImportStatus.Text = T.Get("Cancelado."); }
            catch (Exception ex)
            {
                App.LogError("Testar link (addon)", ex);
                ImportStatus.Text = T.Get("Falhou: {0}", ex.Message);
                ImportLogLine(ex.Message);
            }
            finally { importBusy = false; SetImportBusy(false); ImportBar.Visibility = Visibility.Collapsed; }
        }

        async void ImportSync_Click(object s, RoutedEventArgs e)
        {
            Addon a = AddonStore.ImportAddon();
            if (a == null || importBusy) return;
            var links = ImportLinks.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(IsHttpLink).Distinct().ToList();
            if (links.Count == 0) { ImportStatus.Text = T.Get("Cole pelo menos um link (começando com http)."); return; }
            int mode = ImportMode.SelectedIndex == 1 && a.Manifest.Importar.Video ? 1 : 0;
            string dir = System.IO.Path.Combine(ytFolder, mode == 0 ? "Audio" : "Video");
            importBusy = true;
            importCts = CancellationTokenSource.CreateLinkedTokenSource(ytDlCts.Token);
            SetImportBusy(true);
            ImportLog.Clear();
            bool lockHeld = false;
            try
            {
                await ytDlLock.WaitAsync(importCts.Token);   // um download de cada vez (junto com os da busca)
                lockHeld = true;
                ImportStatus.Text = T.Get("Sincronizando...");
                var lists = await AddonRunner.ImportAsync(a, links, mode, dir, (pct, text) =>
                {
                    if (pct >= 0) { ImportBar.IsIndeterminate = false; ImportBar.Value = Math.Min(pct, 100); }
                    else ImportBar.IsIndeterminate = true;
                    if (!string.IsNullOrEmpty(text)) ImportStatus.Text = text;
                }, ImportLogLine, importCts.Token);

                int total = 0;
                foreach (var (nome, files) in lists)
                {
                    if (files.Count == 0) continue;
                    await AddPathsAsync(files, false);   // entram na biblioteca...
                    string name = (string.IsNullOrWhiteSpace(nome) ? a.Manifest.Nome : nome.Trim()) + (mode == 1 ? " (vídeo)" : string.Empty);
                    SavedPlaylist existing = playlists.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (existing != null) existing.Files = files;   // ...e viram (ou atualizam) uma playlist do app
                    else AddPlaylistSorted(new SavedPlaylist { Name = name, Files = files });
                    ImportLogLine("Playlist \"" + name + "\" atualizada com " + files.Count + " faixas.");
                    total += files.Count;
                }
                SavePlaylists();
                SyncYtFolderPlaylist();   // a pasta inteira também vira uma playlist
                if (page == 5) RefreshPlaylistTracks();
                ImportBar.IsIndeterminate = false; ImportBar.Value = 100;
                ImportStatus.Text = total > 0 ? T.Get("Pronto! Tudo sincronizado.") : T.Get("Nada foi baixado. Veja o log.");
            }
            catch (OperationCanceledException) { ImportStatus.Text = T.Get("Cancelado."); }
            catch (Exception ex)
            {
                App.LogError("Importar playlists (addon)", ex);
                ImportStatus.Text = T.Get("Falhou: {0}", ex.Message);
                ImportLogLine(ex.Message);
            }
            finally
            {
                if (lockHeld) ytDlLock.Release();
                importBusy = false;
                SetImportBusy(false);
            }
        }
    }
}
