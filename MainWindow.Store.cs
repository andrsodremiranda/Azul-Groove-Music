using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Lê a lista de um addon do tipo "loja": itens do próprio manifest ou do link "indice" (com cópia salva para quando não há internet)
    static class StoreCatalog
    {
        static readonly Regex RepoRx = new Regex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.Compiled);

        static string Cut(string s, int max)
        {
            s = (s ?? string.Empty).Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        // Devolve o item limpo ou null quando é inválido (itens inválidos são ignorados e anotados no log)
        static StoreEntry Clean(StoreEntry e)
        {
            if (e == null || !AddonStore.ValidId(e.Id)) return null;
            string nome = Cut(e.Nome, 60);
            if (nome.Length == 0) return null;
            string tipo = (e.Tipo ?? string.Empty).Trim().ToLowerInvariant();
            string repo = (e.Repo ?? string.Empty).Trim();
            string url = (e.Url ?? string.Empty).Trim();
            if (repo.Length > 0 && !RepoRx.IsMatch(repo)) return null;
            if (repo.Length == 0)
            {
                if (url.Length == 0 || !(Uri.TryCreate(url, UriKind.Absolute, out Uri u) && u.Scheme == Uri.UriSchemeHttps)) return null;
                if (tipo == "programa") return null;   // programa só instala pelo release do GitHub (o app confere o hash)
            }
            string versao = Version.TryParse((e.Versao ?? string.Empty).Trim(), out _) ? e.Versao.Trim() : null;
            return new StoreEntry
            {
                Id = e.Id, Nome = nome, Descricao = Cut(e.Descricao, 300), Autor = Cut(e.Autor, 60), Versao = versao, Tipo = tipo,
                Repo = repo.Length > 0 ? repo : null, Url = repo.Length > 0 ? null : url,
                Tags = (e.Tags ?? Array.Empty<string>()).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => Cut(t, 24)).Take(5).ToArray()
            };
        }

        static List<StoreEntry> CleanAll(IEnumerable<StoreEntry> raw)
        {
            var res = new List<StoreEntry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (StoreEntry e in raw ?? Enumerable.Empty<StoreEntry>())
            {
                StoreEntry c = Clean(e);
                if (c == null) { App.LogError("Item inválido na loja", new InvalidOperationException(e?.Id ?? "(sem id)")); continue; }
                if (ids.Add(c.Id)) res.Add(c);   // com o mesmo id, vale o primeiro
                if (res.Count >= 200) break;
            }
            return res;
        }

        // (título, itens, aviso). Com "indice": baixa a lista; sem internet vale a última que deu certo; se nunca deu, valem os "addons" do manifest
        public static async Task<(string Title, List<StoreEntry> Items, string Note)> LoadAsync(Addon a, CancellationToken ct)
        {
            StoreSpec spec = a.Manifest.Loja ?? new StoreSpec();
            string title = string.IsNullOrWhiteSpace(spec.Titulo) ? null : spec.Titulo.Trim();
            string note = null;
            List<StoreEntry> items = CleanAll(spec.Addons);

            if (!string.IsNullOrWhiteSpace(spec.Indice))
            {
                string cache = Path.Combine(a.Dir, "indice-cache.json");
                string text = null;
                try
                {
                    text = await AddonInstaller.FetchTextAsync(spec.Indice, ct);
                    try { Directory.CreateDirectory(a.Dir); File.WriteAllText(cache, text); } catch (Exception ex) { App.LogError("Salvar a lista da loja", ex); }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    App.LogError("Baixar a lista da loja", ex);
                    try { if (File.Exists(cache)) { text = File.ReadAllText(cache); note = "Sem conexão com a lista online: mostrando a última lista salva."; } }
                    catch (Exception ex2) { App.LogError("Ler a lista salva da loja", ex2); }
                    if (text == null) note = "Não foi possível baixar a lista online: mostrando a lista que vem com a loja.";
                }

                if (text != null)
                {
                    try
                    {
                        using (JsonDocument doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
                        {
                            JsonElement root = doc.RootElement;
                            JsonElement list = root;
                            if (root.ValueKind == JsonValueKind.Object)
                            {
                                if (root.TryGetProperty("titulo", out JsonElement t) && t.ValueKind == JsonValueKind.String && title == null) title = Cut(t.GetString(), 60);
                                if (!root.TryGetProperty("addons", out list)) list = default;
                            }
                            if (list.ValueKind == JsonValueKind.Array)
                            {
                                StoreEntry[] raw = JsonSerializer.Deserialize<StoreEntry[]>(list.GetRawText(), AddonStore.Json);
                                List<StoreEntry> fromIndex = CleanAll(raw);
                                if (fromIndex.Count > 0) items = fromIndex;
                            }
                        }
                    }
                    catch (Exception ex) { App.LogError("Ler a lista da loja", ex); note = "A lista online não pôde ser lida: mostrando a lista que vem com a loja."; }
                }
            }
            return (title, items, note);
        }
    }

    public partial class MainWindow
    {
        List<StoreEntry> storeItems = new List<StoreEntry>();
        string storeLoadedFor;      // id@versão da loja cuja lista está na tela
        string storeNote;
        bool storeLoading, storeBusy, storeBuilt;
        TextBox storeSearch;
        TextBlock storeTitleTxt, storeStatusTxt;
        Border storeStatusBox;
        StackPanel storeList;

        // A aba Loja só existe enquanto houver um addon do tipo "loja" ligado
        Addon StoreAddon() => AddonStore.All().FirstOrDefault(x => x.State.Enabled && x.IsStore);

        void RefreshStoreTab()
        {
            try
            {
                if (SetTabStore == null) return;
                Addon a = StoreAddon();
                SetTabStore.Visibility = a != null ? Visibility.Visible : Visibility.Collapsed;
                if (a == null)
                {
                    storeLoadedFor = null; storeItems.Clear();
                    if (settingsTab == 6)
                    {
                        if (SettingsTabs.Children[0] is RadioButton first) first.IsChecked = true;   // a loja saiu: volta para Aparência
                    }
                    return;
                }
                if (settingsTab == 6 && storeBuilt) RenderStore();   // instalados/atualizações podem ter mudado
            }
            catch (Exception ex) { App.LogError("Aba Loja", ex); }
        }

        void BuildStoreUi()
        {
            if (storeBuilt) return;
            storeBuilt = true;
            Brush mute = (Brush)FindResource("Mute");

            var card = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(0, 0, 0, 14) };
            var sp = new StackPanel();
            storeTitleTxt = new TextBlock { Text = T.Get("Loja de addons"), FontSize = 16, FontWeight = FontWeights.SemiBold };
            sp.Children.Add(storeTitleTxt);
            sp.Children.Add(new TextBlock
            {
                Text = T.Get("Instale addons com um toque. Antes de instalar, o app mostra o que o addon faz e pede a sua confirmação. Instale só de quem você confia."),
                FontSize = 12.5, LineHeight = 18, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12)
            });

            storeSearch = BrandedTextBox(string.Empty);
            storeSearch.FontSize = 13.5; storeSearch.MinHeight = 42;
            var placeholder = new TextBlock
            {
                Text = T.Get("Procurar addons…"), FontSize = 13.5, Foreground = mute, Opacity = 0.65,
                IsHitTestVisible = false, Margin = new Thickness(14, 11, 14, 0), VerticalAlignment = VerticalAlignment.Top
            };
            storeSearch.TextChanged += (a, b) => { placeholder.Visibility = storeSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; RenderStore(); };
            var host = new Grid();
            host.Children.Add(storeSearch); host.Children.Add(placeholder);
            sp.Children.Add(host);

            var refresh = BrandedButton(T.Get("Atualizar lista"), false, false);
            refresh.HorizontalAlignment = HorizontalAlignment.Right;
            refresh.Margin = new Thickness(0, 12, 0, 0);
            refresh.Click += async (a, b) => await LoadStoreAsync(true);
            sp.Children.Add(refresh);

            storeStatusTxt = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            storeStatusBox = new Border { Background = AddonHex("#1A2F8CFF"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed, Child = storeStatusTxt };
            sp.Children.Add(storeStatusBox);
            card.Child = sp;

            storeList = new StackPanel();
            SetPgStore.Children.Add(card);
            SetPgStore.Children.Add(storeList);
        }

        void SetStoreStatus(string text, bool error = false)
        {
            if (storeStatusBox == null) return;
            if (string.IsNullOrEmpty(text)) { storeStatusBox.Visibility = Visibility.Collapsed; return; }
            storeStatusTxt.Text = text;
            storeStatusTxt.Foreground = error ? AddonHex("#FF9AA5") : (Brush)FindResource("Mute");
            storeStatusBox.Background = AddonHex(error ? "#26FF4D6A" : "#1A2F8CFF");
            storeStatusBox.Visibility = Visibility.Visible;
        }

        async Task LoadStoreAsync(bool force)
        {
            Addon a = StoreAddon();
            if (a == null || storeLoading) return;
            string key = a.Manifest.Id + "@" + a.Manifest.Versao;
            if (!force && storeLoadedFor == key) { RenderStore(); return; }
            storeLoading = true;
            SetStoreStatus(T.Get("Carregando a lista…"));
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                {
                    var r = await StoreCatalog.LoadAsync(a, cts.Token);
                    storeItems = r.Items;
                    storeNote = r.Note;
                    storeLoadedFor = key;
                    storeTitleTxt.Text = r.Title ?? T.Get("Loja de addons");
                }
                SetStoreStatus(storeNote == null ? null : T.Get(storeNote));
            }
            catch (Exception ex)
            {
                App.LogError("Carregar a loja", ex);
                SetStoreStatus(T.Get("Não foi possível carregar a lista: {0}", ex.Message), true);
            }
            finally { storeLoading = false; RenderStore(); }
        }

        string StoreTypeName(string tipo)
        {
            switch (tipo)
            {
                case "programa": return T.Get("Programa");
                case "temas": return T.Get("Temas");
                case "idiomas": return T.Get("Idioma");
                case "fila": return T.Get("Fila inteligente");
                case "loja": return T.Get("Loja");
                case "json": return "JSON";
                default: return null;
            }
        }

        void RenderStore()
        {
            if (storeList == null) return;
            storeList.Children.Clear();
            Brush mute = (Brush)FindResource("Mute");
            string q = (storeSearch?.Text ?? string.Empty).Trim();
            IEnumerable<StoreEntry> view = storeItems;
            if (q.Length > 0)
                view = view.Where(e => StoreContains(e.Nome, q) || StoreContains(e.Descricao, q) || StoreContains(e.Autor, q) || StoreContains(e.Id, q) || (e.Tags ?? Array.Empty<string>()).Any(t => StoreContains(t, q)));
            List<StoreEntry> list = view.ToList();

            if (list.Count == 0)
            {
                var empty = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(24, 26, 24, 26) };
                empty.Child = new TextBlock
                {
                    Text = storeLoading ? T.Get("Carregando a lista…") : (storeItems.Count == 0 ? T.Get("A loja não tem nenhum addon na lista.") : T.Get("Nenhum addon encontrado.")),
                    FontSize = 13.5, Foreground = mute, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center
                };
                storeList.Children.Add(empty);
                return;
            }

            foreach (StoreEntry e in list)
            {
                StoreEntry entry = e;
                Addon installed = AddonStore.Find(entry.Id);
                bool hasUpdate = false;
                if (installed != null && Version.TryParse(entry.Versao ?? string.Empty, out Version nv) && Version.TryParse(installed.Manifest.Versao ?? string.Empty, out Version cur)) hasUpdate = nv > cur;

                var card = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 12) };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
                var head = new WrapPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new TextBlock { Text = entry.Nome, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                if (!string.IsNullOrEmpty(entry.Versao)) head.Children.Add(AddonChip("v" + entry.Versao, "#C9DCF5", "#1FFFFFFF"));
                string tn = StoreTypeName(entry.Tipo);
                if (tn != null) head.Children.Add(AddonChip(tn, "#9FD2FF", "#262F8CFF"));
                if (installed != null) head.Children.Add(hasUpdate ? AddonChip(T.Get("Atualização disponível"), "#FFE2A8", "#26FFB020") : AddonChip(T.Get("Instalado"), "#B8F5D2", "#2630D978"));
                info.Children.Add(head);

                if (!string.IsNullOrWhiteSpace(entry.Descricao))
                    info.Children.Add(new TextBlock { Text = entry.Descricao, FontSize = 12.5, LineHeight = 18, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

                string sub = string.IsNullOrWhiteSpace(entry.Autor) ? string.Empty : T.Get("por {0}", entry.Autor);
                if (entry.Tags != null && entry.Tags.Length > 0) sub += (sub.Length > 0 ? "  ·  " : string.Empty) + string.Join(", ", entry.Tags);
                if (sub.Length > 0)
                    info.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = mute, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                g.Children.Add(info);

                string label = installed == null ? T.Get("Instalar") : (hasUpdate ? T.Get("Atualizar") : T.Get("Instalado"));
                var btn = BrandedButton(label, installed == null || hasUpdate, false);
                btn.VerticalAlignment = VerticalAlignment.Top;
                btn.IsEnabled = !storeBusy && (installed == null || hasUpdate);
                btn.Click += async (a, b) => await StoreInstallAsync(entry);
                Grid.SetColumn(btn, 1); g.Children.Add(btn);

                card.Child = g;
                storeList.Children.Add(card);
            }
        }

        static bool StoreContains(string text, string q) => !string.IsNullOrEmpty(text) && text.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;

        // Instalar pela loja é o mesmo caminho de sempre: o app lê o manifest de verdade, mostra o que o addon faz e só instala depois do OK
        async Task StoreInstallAsync(StoreEntry entry)
        {
            if (storeBusy) return;
            storeBusy = true;
            RenderStore();
            SetStoreStatus(T.Get("Instalando…"));
            try
            {
                using (var cts = new CancellationTokenSource())
                {
                    AddonInstallOutcome o = await AddonInstaller.InstallAsync(entry.Repo ?? entry.Url, AddonConfirm, s => SetStoreStatus(s), cts.Token);
                    SetStoreStatus(o.Message);
                    if (o.Changed) AddonsChanged();
                }
            }
            catch (OperationCanceledException) { SetStoreStatus(T.Get("Cancelado.")); }
            catch (Exception ex)
            {
                App.LogError("Instalar addon pela loja", ex);
                SetStoreStatus(T.Get("Não foi possível instalar: {0}", ex.Message), true);
            }
            finally { storeBusy = false; RenderStore(); }
        }
    }
}
