using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Loja de addons: a janela que o addon do tipo "loja" abre em Configurações → Addons → Loja de addons.
    // Lista os addons da loja, deixa procurar e instalar/atualizar com um toque. A instalação é a de sempre
    // (AddonInstaller.InstallAsync + AddonConfirm): o app lê o manifest de verdade e pede o seu OK antes de instalar.
    public partial class MainWindow
    {
        // Configurações → Loja de addons → Abrir loja: abre a loja; se ainda não existe, instala a oficial (com a confirmação de sempre)
        async void PrefStore_Click(object s, RoutedEventArgs e)
        {
            try
            {
                if (AddonStore.StoreAddon() == null)
                {
                    Addon off = AddonStore.All().FirstOrDefault(x => x.IsStore);
                    if (off != null)   // instalada, só desligada: liga
                    {
                        off.State.Enabled = true;
                        AddonStore.Save(off);
                        AddonsChanged();
                    }
                    else
                    {
                        AddonInstallOutcome o = await AddonInstaller.InstallAsync(StoreCatalog.OfficialManifest, AddonConfirm, null, CancellationToken.None);
                        if (o.Changed) AddonsChanged();
                    }
                }
                if (AddonStore.StoreAddon() != null) OpenAddonStore();
            }
            catch (Exception ex)
            {
                App.LogError("Abrir a loja", ex);
                Toast("Não foi possível abrir a loja: " + ex.Message);
            }
        }

        void OpenAddonStore()
        {
            Addon storeAddon = AddonStore.StoreAddon();
            if (storeAddon == null) { Toast("Instale e ligue um addon de loja para abrir a loja"); return; }

            var mute = (Brush)FindResource("Mute");
            var foam = (Brush)FindResource("Foam");
            string title = string.IsNullOrWhiteSpace(storeAddon.Manifest.Loja?.Titulo) ? T.Get("Loja de addons") : storeAddon.Manifest.Loja.Titulo.Trim();

            // ---- estado (declarado antes das funções locais que usam) ----
            List<StoreEntry> items = StoreCatalog.Embedded(storeAddon);
            bool installing = false, loading = false;
            CancellationTokenSource loadCts = null;
            Button closeX = null;

            var body = new StackPanel { Margin = new Thickness(30, 4, 30, 26) };
            body.Children.Add(AddonHero(title, "\uE719", out TextBlock summary));
            summary.TextWrapping = TextWrapping.Wrap;
            summary.Text = T.Get("Escolha um addon e toque em Instalar. Cada um mostra o que faz antes de instalar.");

            // ---- busca + atualizar lista ----
            TextBox search = BrandedTextBox(string.Empty);
            search.FontSize = 13.5;
            var placeholder = new TextBlock
            {
                Text = T.Get("Procurar addons"), FontSize = 13.5, Foreground = mute, Opacity = 0.65,
                IsHitTestVisible = false, Margin = new Thickness(14, 12, 14, 0), VerticalAlignment = VerticalAlignment.Top
            };
            var searchHost = new Grid();
            searchHost.Children.Add(search); searchHost.Children.Add(placeholder);
            Button reload = BrandedButton(T.Get("Atualizar lista"), false, false);
            reload.Margin = new Thickness(10, 0, 0, 0);
            reload.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(reload, 1);
            var searchRow = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchRow.Children.Add(searchHost); searchRow.Children.Add(reload);
            body.Children.Add(searchRow);

            var status = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var statusBox = new Border { Background = AddonHex("#1A2F8CFF"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed, Child = status };
            body.Children.Add(statusBox);

            var list = new StackPanel();
            body.Children.Add(list);

            void SetStatus(string text, bool error = false)
            {
                status.Text = text ?? string.Empty;
                status.Foreground = error ? AddonHex("#FF9AA2") : foam;
                statusBox.Background = AddonHex(error ? "#26FF5A6A" : "#1A2F8CFF");
                statusBox.Visibility = string.IsNullOrWhiteSpace(status.Text) ? Visibility.Collapsed : Visibility.Visible;
            }

            void Render()
            {
                list.Children.Clear();
                string q = (search.Text ?? string.Empty).Trim();
                List<StoreEntry> shown = q.Length == 0 ? items : items.Where(x => StoreMatches(x, q)).ToList();
                foreach (StoreEntry entry in shown)
                    list.Children.Add(BuildStoreCard(entry, async picked => await InstallFromStore(picked)));
                if (shown.Count == 0)
                {
                    var empty = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(24, 26, 24, 26) };
                    empty.Child = new TextBlock
                    {
                        Text = items.Count == 0 ? T.Get("Esta loja ainda não tem nenhum addon.") : T.Get("Nada encontrado para essa busca."),
                        FontSize = 13, Foreground = mute, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
                    };
                    list.Children.Add(empty);
                }
                summary.Text = items.Count == 0
                    ? T.Get("Escolha um addon e toque em Instalar. Cada um mostra o que faz antes de instalar.")
                    : T.Get("{0} addons na loja · toque em Instalar; cada um mostra o que faz antes de instalar.", items.Count);
            }

            async Task InstallFromStore(StoreEntry entry)
            {
                if (installing) return;
                installing = true; closeX.IsEnabled = false; list.IsEnabled = false;
                try
                {
                    SetStatus(T.Get("Instalando…"));
                    AddonInstallOutcome o = await AddonInstaller.InstallAsync(entry.Source, AddonConfirm, s => SetStatus(s), CancellationToken.None);
                    SetStatus(o.Message);
                    if (o.Changed) AddonsChanged();
                }
                catch (Exception ex)
                {
                    App.LogError("Instalar da loja", ex);
                    SetStatus(T.Get("Não foi possível instalar: {0}", ex.Message), true);
                }
                finally { installing = false; closeX.IsEnabled = true; list.IsEnabled = true; Render(); }
            }

            async Task LoadList()
            {
                if (loading) return;
                loading = true; reload.IsEnabled = false;
                loadCts = new CancellationTokenSource();
                try
                {
                    SetStatus(T.Get("Carregando a lista…"));
                    StoreResult r = await StoreCatalog.LoadAsync(storeAddon, loadCts.Token);
                    items = r.Items;
                    SetStatus(string.IsNullOrEmpty(r.Note) ? string.Empty : T.Get(r.Note), r.Error);
                }
                catch (OperationCanceledException) { SetStatus(string.Empty); }   // a janela foi fechada no meio
                catch (Exception ex)
                {
                    App.LogError("Loja de addons", ex);
                    SetStatus(T.Get("Não foi possível carregar a loja: {0}", ex.Message), true);
                }
                finally { loading = false; reload.IsEnabled = true; Render(); }
            }

            Window win = NewBrandedWindow(700, new ScrollViewer { MaxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 140), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Focusable = false }, out closeX);
            win.Title = title + " · Azul Groove Music";
            win.Closing += (sender, args) => { if (installing) args.Cancel = true; else loadCts?.Cancel(); };
            search.TextChanged += (sender, args) => { placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Render(); };
            reload.Click += async (sender, args) => await LoadList();

            Render();                 // já mostra a lista que veio com o addon (funciona offline)...
            _ = LoadList();           // ...e em seguida pega a lista atualizada, se o addon tiver um endereço "indice"
            win.ShowDialog();
        }

        static bool StoreMatches(StoreEntry e, string q)
        {
            bool Has(string s) => !string.IsNullOrEmpty(s) && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(e.Nome) || Has(e.Descricao) || Has(e.Autor) || Has(e.Id) || Has(e.Tipo) || (e.Tags != null && e.Tags.Any(Has));
        }

        // Selo colorido com a inicial (a cor sai do id, então é sempre a mesma)
        Border StoreAvatar(StoreEntry e, double size)
        {
            string[][] pal =
            {
                new[] { "#2F8CFF", "#4FD1FF" }, new[] { "#7C5CFF", "#B38BFF" }, new[] { "#13B58C", "#5BE3B8" },
                new[] { "#FF7A59", "#FFB36B" }, new[] { "#E0529C", "#FF8FC5" }
            };
            int h = 0;
            foreach (char c in e.Id ?? e.Nome ?? string.Empty) h = unchecked(h * 31 + c);
            string[] p = pal[Math.Abs(h % pal.Length)];
            string name = (e.Nome ?? "?").Trim();
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.3), VerticalAlignment = VerticalAlignment.Top,
                Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(p[0]), (Color)ColorConverter.ConvertFromString(p[1]), 45),
                Child = new TextBlock
                {
                    Text = name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "?", Foreground = Brushes.White,
                    FontSize = size * 0.42, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        Border StoreTypeChip(string tipo)
        {
            switch (tipo)
            {
                case "programa": return AddonChip(T.Get("Programa"), "#9FD2FF", "#262F8CFF");
                case "temas": return AddonChip(T.Get("Temas"), "#E3C2FF", "#2A9B5CFF");
                case "idiomas": return AddonChip(T.Get("Idioma"), "#FFE2A8", "#26FFB020");
                case "fila": return AddonChip(T.Get("Fila inteligente"), "#B8F5D2", "#2630D978");
                case "json": return AddonChip("JSON", "#9FF0D0", "#2613B58C");
                case "loja": return AddonChip(T.Get("Loja"), "#FFD0EE", "#26FF6AD5");
                default: return null;
            }
        }

        FrameworkElement BuildStoreCard(StoreEntry entry, Func<StoreEntry, Task> install)
        {
            var mute = (Brush)FindResource("Mute");
            StoreState st = StoreCatalog.StateOf(entry);

            var card = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 12) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border avatar = StoreAvatar(entry, 46);
            avatar.Margin = new Thickness(0, 0, 14, 0);
            g.Children.Add(avatar);

            var info = new StackPanel();
            var head = new WrapPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock { Text = entry.Nome, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            if (!string.IsNullOrEmpty(entry.Versao)) head.Children.Add(AddonChip("v" + entry.Versao, "#C9DCF5", "#1FFFFFFF"));
            Border typeChip = StoreTypeChip(entry.Tipo);
            if (typeChip != null) head.Children.Add(typeChip);
            if (st == StoreState.Installed) head.Children.Add(AddonChip(T.Get("Instalado"), "#B8F5D2", "#2630D978"));
            else if (st == StoreState.Update) head.Children.Add(AddonChip(T.Get("Atualização disponível"), "#FFE2A8", "#26FFB020"));
            info.Children.Add(head);

            string sub = (string.IsNullOrWhiteSpace(entry.Autor) ? string.Empty : entry.Autor) +
                         (string.IsNullOrEmpty(entry.Repo) ? string.Empty : (string.IsNullOrWhiteSpace(entry.Autor) ? string.Empty : "  ·  ") + "github.com/" + entry.Repo);
            if (sub.Length > 0)
                info.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (!string.IsNullOrWhiteSpace(entry.Descricao))
                info.Children.Add(new TextBlock { Text = entry.Descricao, FontSize = 12.5, LineHeight = 18, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            if (entry.Tags != null && entry.Tags.Length > 0)
            {
                var tags = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                foreach (string tag in entry.Tags) tags.Children.Add(AddonChip(tag, "#C9DCF5", "#14FFFFFF"));
                info.Children.Add(tags);
            }
            Grid.SetColumn(info, 1); g.Children.Add(info);

            string label = st == StoreState.Installed ? T.Get("Instalado") : st == StoreState.Update ? T.Get("Atualizar addon") : T.Get("Instalar");
            Button act = BrandedButton(label, st != StoreState.Installed, false);
            act.IsEnabled = st != StoreState.Installed;
            act.VerticalAlignment = VerticalAlignment.Top;
            act.Margin = new Thickness(12, 0, 0, 0);
            act.Click += async (sender, args) => await install(entry);
            Grid.SetColumn(act, 2); g.Children.Add(act);

            card.Child = g;
            return card;
        }
    }
}
