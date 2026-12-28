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
    // Addons (v1.0.9, visual novo na v1.10.0): janela para instalar/ligar/atualizar/remover e a ligação com a busca, o "Ouvir" e o "Baixar".
    public partial class MainWindow
    {
        // A lista de resultados/busca precisa ser refeita quando um addon liga, desliga, entra ou sai
        string langAddonSig;   // assinatura dos addons de idiomas ligados; só muda quando algum entra, sai ou é atualizado

        void AddonsChanged()
        {
            ytSearchLast = null;
            try { YtSearchSchedule(); RefreshAddonMenus(); ApplyAccent(); RefreshV105Settings(); RefreshStoreTab(); RefreshPageTabs(); } catch (Exception ex) { App.LogError("Addons mudaram", ex); }   // ApplyAccent: um addon de temas que entra, sai, liga, desliga ou atualiza pode mudar as cores
            try   // idem para um addon de idiomas: o idioma escolhido volta (ou cai para o português) na hora
            {
                string sig = AddonStore.LanguageSignature();
                if (sig != langAddonSig) { langAddonSig = sig; T.ReloadFor(prefs.Language); RefreshLanguageUi(); }
            }
            catch (Exception ex) { App.LogError("Idiomas dos addons", ex); }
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
            bool language = string.Equals(m.Tipo, "idiomas", StringComparison.OrdinalIgnoreCase);
            bool queueAddon = string.Equals(m.Tipo, "fila", StringComparison.OrdinalIgnoreCase);
            bool storeAddon = string.Equals(m.Tipo, "loja", StringComparison.OrdinalIgnoreCase);
            bool pageAddon = string.Equals(m.Tipo, "pagina", StringComparison.OrdinalIgnoreCase);
            sb.Append(program
                ? "Programa: roda no seu computador, com as mesmas permissões do seu usuário. Instale só de quem você confia."
                : theme
                    ? T.Get("Só cores: muda as cores do app ({0} temas); não roda nenhum programa e não acessa a internet.", m.Temas?.Length ?? 0)
                    : language
                        ? T.Get("Só idioma: traduz os textos do app; não roda nenhum programa e não acessa a internet.")
                        : queueAddon
                            ? T.Get("Só fila inteligente: traz opções de lote e de pré-carregamento de músicas novas; para buscar e baixar usa os seus outros addons.")
                            : pageAddon
                                ? T.Get("Só página: mostra uma página em Configurações com textos, botões e listas; não roda nenhum programa. Links só abrem se você clicar e confirmar.")
                                : storeAddon
                                ? T.Get("Só loja: mostra uma lista de addons para você instalar com um toque (aba Loja em Configurações); não roda nenhum programa. Cada addon da lista ainda pede a sua confirmação.")
                                : "Só JSON: não roda nenhum programa; o app apenas consulta os endereços descritos no addon.");
            if (m.Usa != null && m.Usa.Length > 0)
            {
                sb.Append("\n\nPermissões que ele pede:");
                foreach (string u in m.Usa.Take(5)) sb.Append("\n• ").Append(AddonPerms.Describe(u));
                if (m.Eventos != null && m.Eventos.Length > 0) sb.Append("\n   (eventos: ").Append(string.Join(", ", m.Eventos.Take(4))).Append(')');
            }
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

        // ---------- peças visuais das janelas de Addons ----------
        static Brush AddonHex(string c) => (Brush)new BrushConverter().ConvertFromString(c);

        // Selinho de informação (versão, tipo, desligado)
        Border AddonChip(string text, string fg, string bg)
        {
            return new Border
            {
                Background = AddonHex(bg), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 3),
                Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = AddonHex(fg) }
            };
        }

        // Botão de ação com ícone (atualizar, remover)
        Button AddonActionButton(string glyph, string text, bool danger)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            string hover = danger ? "#33FF5A6A" : "#1FFFFFFF";
            var b = new Button
            {
                Content = sp, Cursor = System.Windows.Input.Cursors.Hand, FocusVisualStyle = (Style)FindResource("FocusRing"),
                Foreground = danger ? AddonHex("#FF9AA2") : (Brush)FindResource("Foam"),
                Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0)
            };
            b.Template = ParseButtonTemplate("<Border x:Name='b' CornerRadius='10' Background='#0FFFFFFF' BorderBrush='#2678AAFF' BorderThickness='1' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='" + hover + "'/></Trigger>" +
                "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger></ControlTemplate.Triggers>");
            return b;
        }

        readonly Dictionary<string, ImageSource> addonCovers = new Dictionary<string, ImageSource>(StringComparer.Ordinal);

        // Capa do manifest (data URI) já decodificada; null se o addon não tem capa ou ela não abre
        ImageSource AddonCover(Addon addon)
        {
            string capa = addon.Manifest.Capa;
            if (string.IsNullOrWhiteSpace(capa)) return null;
            string key = addon.Manifest.Id + ":" + capa.Length + ":" + capa.GetHashCode();
            if (addonCovers.TryGetValue(key, out ImageSource cached)) return cached;
            ImageSource img = null;
            try
            {
                int comma = capa.IndexOf(',');
                byte[] data = Convert.FromBase64String(capa.Substring(comma + 1));
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 192;
                bmp.StreamSource = new MemoryStream(data);
                bmp.EndInit();
                bmp.Freeze();
                img = bmp;
            }
            catch (Exception ex) { App.LogError("Capa do addon " + addon.Manifest.Id, ex); }
            addonCovers[key] = img;
            return img;
        }

        // Selo do addon: a capa do manifest ou, sem ela, um selo colorido com a inicial (a cor sai do id, então é sempre a mesma)
        Border AddonAvatar(Addon addon, double size)
        {
            ImageSource cover = AddonCover(addon);
            if (cover != null)
                return new Border
                {
                    Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.3), VerticalAlignment = VerticalAlignment.Top,
                    Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill },
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1)
                };
            string[][] pal =
            {
                new[] { "#2F8CFF", "#4FD1FF" }, new[] { "#7C5CFF", "#B38BFF" }, new[] { "#13B58C", "#5BE3B8" },
                new[] { "#FF7A59", "#FFB36B" }, new[] { "#E0529C", "#FF8FC5" }
            };
            int h = 0;
            foreach (char c in addon.Manifest.Id ?? addon.Manifest.Nome ?? string.Empty) h = unchecked(h * 31 + c);
            string[] p = pal[Math.Abs(h % pal.Length)];
            string name = (addon.Manifest.Nome ?? "?").Trim();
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

        // Cabeçalho das janelas de addons: selo com ícone + título + subtítulo (o subtítulo é devolvido para ser atualizado)
        Grid AddonHero(string title, string glyph, out TextBlock subtitle)
        {
            var hero = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = new Border
            {
                Width = 52, Height = 52, CornerRadius = new CornerRadius(16), Background = (Brush)FindResource("Grad"), Margin = new Thickness(0, 0, 16, 0),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = (Color)FindResource("CyanColor"), BlurRadius = 22, ShadowDepth = 0, Opacity = 0.35 },
                Child = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            hero.Children.Add(badge);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = title, FontSize = 26, FontWeight = FontWeights.SemiBold });
            subtitle = new TextBlock { FontSize = 13, Foreground = (Brush)FindResource("Mute"), Margin = new Thickness(1, 2, 0, 0) };
            texts.Children.Add(subtitle);
            Grid.SetColumn(texts, 1); hero.Children.Add(texts);
            return hero;
        }

        // Fontes e sugestões de busca: as opções que os addons marcaram para aparecer aqui (biblioteca e Configurações)
        void OpenSearchOptions()
        {
            var mute = (Brush)FindResource("Mute");
            var body = new StackPanel { Margin = new Thickness(30, 4, 30, 26) };
            body.Children.Add(AddonHero(T.Get("Fontes e sugestões de busca"), "\uE721", out TextBlock sub));
            sub.Text = T.Get("Escolha onde o app procura músicas. Tudo aqui vem dos addons instalados.");
            sub.TextWrapping = TextWrapping.Wrap;
            int shown = 0;
            foreach (Addon ad in AddonStore.All().Where(x => x.State.Enabled && x.HasOptions))
            {
                var opts = ad.Manifest.Opcoes.Where(o => o != null && o.Biblioteca).ToList();
                if (opts.Count == 0) continue;
                var card = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(18, 14, 18, 16), Margin = new Thickness(0, 0, 0, 12) };
                var inner = new StackPanel();
                var title = new Grid();
                title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var av = AddonAvatar(ad, 34); av.Margin = new Thickness(0, 0, 12, 0); av.VerticalAlignment = VerticalAlignment.Center;
                title.Children.Add(av);
                var nm = new TextBlock { Text = ad.Manifest.Nome, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(nm, 1); title.Children.Add(nm);
                inner.Children.Add(title);
                foreach (OptionSpec op in opts) { inner.Children.Add(BuildOptionRow(ad, op)); shown++; }
                card.Child = inner;
                body.Children.Add(card);
            }
            if (shown == 0)
            {
                var empty = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(24, 26, 24, 26) };
                var es = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                es.Children.Add(new TextBlock { Text = "\uE774", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 30, Foreground = (Brush)FindResource("Cyan"), Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Center });
                es.Children.Add(new TextBlock { Text = T.Get("Nenhum addon instalado tem opções de busca. Instale um em Configurações → Addons."), FontSize = 13, Foreground = mute, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 420, Margin = new Thickness(0, 10, 0, 0) });
                empty.Child = es;
                body.Children.Add(empty);
            }
            Button closeX;
            Window win = NewBrandedWindow(600, new ScrollViewer { MaxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 140), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Focusable = false }, out closeX);
            win.Title = T.Get("Fontes e sugestões de busca · Azul Groove Music");
            win.ShowDialog();
        }

        void OpenAddonsWindow()
        {
            var foam = (Brush)FindResource("Foam");
            var mute = (Brush)FindResource("Mute");
            var cyan = (Brush)FindResource("Cyan");

            var body = new StackPanel { Margin = new Thickness(30, 4, 30, 26) };
            body.Children.Add(AddonHero(T.Get("Addons"), "\uE774", out TextBlock summary));

            // ---- cartão de instalação ----
            var installCard = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(18, 16, 18, 16) };
            var ic = new StackPanel();
            ic.Children.Add(new TextBlock { Text = T.Get("Instalar um addon"), FontSize = 14.5, FontWeight = FontWeights.SemiBold });
            ic.Children.Add(new TextBlock
            {
                Text = T.Get("Addons são complementos que dão ao app novas fontes de música (buscar, ouvir e baixar). Cada addon é de quem o criou: instale só de quem você confia."),
                FontSize = 12.5, LineHeight = 18, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12)
            });

            TextBox input = BrandedTextBox(string.Empty);
            input.AcceptsReturn = true; input.TextWrapping = TextWrapping.Wrap; input.MinHeight = 46; input.MaxHeight = 110; input.FontSize = 13.5;
            var placeholder = new TextBlock
            {
                Text = T.Get("usuario/repositorio, link do GitHub ou o JSON do addon"), FontSize = 13.5, Foreground = mute, Opacity = 0.65,
                IsHitTestVisible = false, Margin = new Thickness(14, 12, 14, 0), VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis
            };
            input.TextChanged += (a, b) => placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var inputHost = new Grid();
            inputHost.Children.Add(input); inputHost.Children.Add(placeholder);
            ic.Children.Add(inputHost);

            var install = BrandedButton(T.Get("Instalar"), true, false);
            var openFile = BrandedButton(T.Get("Abrir arquivo…"), false, false);
            openFile.ToolTip = T.Get("Escolha o .exe e o .json do addon juntos (ou só um deles, ou um .zip). O outro arquivo é procurado na mesma pasta.");
            openFile.Margin = new Thickness(0, 0, 10, 0);
            var installRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var openDrop = BrandedButton(T.Get("Abrir pasta"), false, false);
            openDrop.ToolTip = T.Get("Abre a pasta onde você solta o .exe e o .json do addon (ou um .zip). Quando você voltar para esta janela, o app instala sozinho.");
            openDrop.Margin = new Thickness(0, 0, 10, 0);
            installRow.Children.Add(openDrop); installRow.Children.Add(openFile); installRow.Children.Add(install);
            ic.Children.Add(installRow);

            var status = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var statusBox = new Border { Background = AddonHex("#1A2F8CFF"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed, Child = status };
            ic.Children.Add(statusBox);
            installCard.Child = ic;
            body.Children.Add(installCard);

            void SetStatus(string text, bool error = false)
            {
                status.Text = text ?? string.Empty;
                status.Foreground = error ? AddonHex("#FF9AA2") : foam;
                statusBox.Background = AddonHex(error ? "#26FF5A6A" : "#1A2F8CFF");
                statusBox.Visibility = string.IsNullOrWhiteSpace(status.Text) ? Visibility.Collapsed : Visibility.Visible;
            }

            // ---- lista de instalados ----
            var listHead = new Grid { Margin = new Thickness(2, 22, 0, 10) };
            var listTitle = new TextBlock { Text = T.Get("Instalados"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = cyan, VerticalAlignment = VerticalAlignment.Center };
            listHead.Children.Add(listTitle);
            body.Children.Add(listHead);
            var list = new StackPanel();
            body.Children.Add(list);

            Button closeX;
            Window win = NewBrandedWindow(700, new ScrollViewer { MaxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 140), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Focusable = false }, out closeX);
            win.Title = T.Get("Addons · Azul Groove Music");

            bool busy = false;
            CancellationTokenSource cts = null;
            win.Closing += (a, b) => { if (busy) b.Cancel = true; };
            void SetBusy(bool v) { busy = v; closeX.IsEnabled = !v; install.IsEnabled = !v; openFile.IsEnabled = !v; openDrop.IsEnabled = !v; input.IsEnabled = !v; }

            void Refresh()
            {
                list.Children.Clear();
                IReadOnlyList<Addon> all = AddonStore.All();
                int on = all.Count(x => x.State.Enabled);
                summary.Text = all.Count == 0 ? T.Get("Nenhum addon instalado ainda.") : T.Get("{0} instalados · {1} ligados", all.Count, on);
                if (all.Count == 0)
                {
                    var empty = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(24, 28, 24, 28) };
                    var es = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                    es.Children.Add(new TextBlock { Text = "\uE774", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 32, Foreground = cyan, Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Center });
                    es.Children.Add(new TextBlock { Text = T.Get("Nenhum addon instalado ainda."), FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) });
                    es.Children.Add(new TextBlock { Text = T.Get("Cole um link do GitHub acima para começar."), FontSize = 12.5, Foreground = mute, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
                    empty.Child = es;
                    list.Children.Add(empty);
                    return;
                }
                foreach (Addon ad in all)
                {
                    Addon addon = ad;
                    var card = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 12) };
                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    Border avatar = AddonAvatar(addon, string.IsNullOrWhiteSpace(addon.Manifest.Capa) ? 46 : 72);   // com capa o selo é maior
                    avatar.Margin = new Thickness(0, 0, 14, 0);
                    g.Children.Add(avatar);

                    var info = new StackPanel();
                    var head = new WrapPanel { Orientation = Orientation.Horizontal };
                    head.Children.Add(new TextBlock { Text = addon.Manifest.Nome, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                    if (!string.IsNullOrWhiteSpace(addon.Manifest.Versao))
                    {
                        string ver = addon.Manifest.Versao.Trim();
                        head.Children.Add(AddonChip(ver.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? ver : "v" + ver, "#C9DCF5", "#1FFFFFFF"));
                    }
                    if (addon.IsProgram) head.Children.Add(AddonChip(T.Get("Programa"), "#9FD2FF", "#262F8CFF"));
                    else if (addon.IsTheme) head.Children.Add(AddonChip(T.Get("Temas"), "#E3C2FF", "#2A9B5CFF"));
                    else if (addon.IsLanguage) head.Children.Add(AddonChip(T.Get("Idioma"), "#FFE2A8", "#26FFB020"));
                    else if (addon.IsQueue) head.Children.Add(AddonChip(T.Get("Fila inteligente"), "#B8F5D2", "#2630D978"));
                    else if (addon.IsPage) head.Children.Add(AddonChip(T.Get("Página"), "#FFE2A8", "#26FFB020"));
                    else if (addon.IsStore) head.Children.Add(AddonChip(T.Get("Loja"), "#FFC9E3", "#26FF5FA8"));
                    else head.Children.Add(AddonChip("JSON", "#9FF0D0", "#2613B58C"));
                    Border offChip = AddonChip(T.Get("Desligado"), "#FFC7A0", "#33FF8A3D");
                    offChip.Visibility = addon.State.Enabled ? Visibility.Collapsed : Visibility.Visible;
                    head.Children.Add(offChip);
                    info.Children.Add(head);

                    string sub = (string.IsNullOrWhiteSpace(addon.Manifest.Autor) ? string.Empty : addon.Manifest.Autor) +
                                 (string.IsNullOrEmpty(addon.State.Repo) ? string.Empty : (string.IsNullOrWhiteSpace(addon.Manifest.Autor) ? string.Empty : "  ·  ") + "github.com/" + addon.State.Repo);
                    if (sub.Length > 0)
                        info.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });

                    var details = new StackPanel();
                    if (!string.IsNullOrWhiteSpace(addon.Manifest.Descricao))
                        details.Children.Add(new TextBlock { Text = addon.Manifest.Descricao, FontSize = 12.5, LineHeight = 18, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                    if (addon.HasOptions)   // opções do addon (ex.: fontes de busca): a escolha vale na hora e fica salva
                        foreach (OptionSpec op in addon.Manifest.Opcoes)
                            details.Children.Add(BuildOptionRow(addon, op));
                    info.Children.Add(details);

                    var buttons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
                    if (!string.IsNullOrEmpty(addon.State.Repo))
                    {
                        var upd = AddonActionButton("\uE72C", T.Get("Procurar atualização"), false);
                        upd.Click += async (a, b) => await RunInstall(addon.State.Repo);
                        buttons.Children.Add(upd);
                    }
                    var rem = AddonActionButton("\uE74D", T.Get("Remover"), true);
                    rem.Click += (a, b) =>
                    {
                        if (!BrandedAsk("Remover addon?", "Remover " + addon.Manifest.Nome + " apaga o addon e os arquivos dele (as músicas já baixadas continuam na sua biblioteca).", "Remover", "Cancelar", "\uE74D", true)) return;
                        try { AddonStore.Remove(addon); SetStatus(T.Get("Removido: {0}", addon.Manifest.Nome)); }
                        catch (Exception ex) { App.LogError("Remover addon", ex); SetStatus(T.Get("Não foi possível remover: {0}", ex.Message), true); }
                        Refresh(); AddonsChanged();
                    };
                    buttons.Children.Add(rem);
                    info.Children.Add(buttons);
                    Grid.SetColumn(info, 1); g.Children.Add(info);

                    var toggle = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = addon.State.Enabled, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 2, 0, 0) };
                    void Dim() { double o = addon.State.Enabled ? 1 : 0.5; avatar.Opacity = o; details.Opacity = o; offChip.Visibility = addon.State.Enabled ? Visibility.Collapsed : Visibility.Visible; }
                    Dim();
                    toggle.Click += (a, b) =>
                    {
                        addon.State.Enabled = toggle.IsChecked == true;
                        try { AddonStore.Save(addon); } catch (Exception ex) { App.LogError("Salvar addon", ex); }
                        Dim();
                        AddonsChanged();
                    };
                    Grid.SetColumn(toggle, 2); g.Children.Add(toggle);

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
                    SetStatus(T.Get("Instalando…"));
                    AddonInstallOutcome o = await AddonInstaller.InstallAsync(text, AddonConfirm, s => SetStatus(s), cts.Token);
                    SetStatus(o.Message);
                    if (o.Changed)
                    {
                        input.Text = string.Empty; AddonsChanged();
                        if (string.Equals(text, AddonInstaller.DropDir, StringComparison.OrdinalIgnoreCase))   // já instalou: esvazia a pasta de soltar
                            foreach (string f in Directory.GetFiles(AddonInstaller.DropDir))
                                try { File.Delete(f); } catch (Exception ex) { AppLog.Write("ERRO Addons", "Limpar a pasta de addons: " + ex.Message); }
                    }
                }
                catch (OperationCanceledException) { SetStatus(T.Get("Cancelado.")); }
                catch (Exception ex)
                {
                    App.LogError("Instalar addon", ex);
                    SetStatus(T.Get("Não foi possível instalar: {0}", ex.Message), true);
                }
                finally { SetBusy(false); Refresh(); }
            }

            install.Click += async (a, b) => await RunInstall(input.Text);
            openFile.Click += async (a, b) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = T.Get("Escolha o .exe e o .json do addon (pode marcar os dois juntos)"),
                    Filter = T.Get("Addon (.json, .exe, .zip)") + "|*.json;*.exe;*.zip|" + T.Get("Todos os arquivos") + "|*.*",
                    CheckFileExists = true, Multiselect = true
                };
                if (dlg.ShowDialog(win) != true || dlg.FileNames.Length == 0) return;
                // com vários arquivos marcados, vale o .json (o .exe é achado na mesma pasta); só o .exe também funciona
                string pick = dlg.FileNames.FirstOrDefault(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) ?? dlg.FileNames[0];
                await RunInstall(pick);   // o mesmo caminho do botão Instalar: mostra o que o addon faz e pede a confirmação
            };

            openDrop.Click += (a, b) =>
            {
                try
                {
                    Directory.CreateDirectory(AddonInstaller.DropDir);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + AddonInstaller.DropDir + "\"") { UseShellExecute = true });
                    SetStatus(T.Get("Solte aqui o .exe e o .json do addon (ou um .zip) e volte para esta janela: o app instala sozinho."));
                }
                catch (Exception ex) { App.LogError("Abrir pasta de addons", ex); SetStatus(T.Get("Não foi possível abrir a pasta: {0}", ex.Message), true); }
            };

            // Ao voltar para a janela, instala o que foi solto na pasta (uma vez por conteúdo: se você cancelar, não pergunta de novo)
            string lastDropSig = null;
            win.Activated += async (a, b) =>
            {
                if (busy) return;
                try
                {
                    if (!Directory.Exists(AddonInstaller.DropDir)) return;
                    var files = new DirectoryInfo(AddonInstaller.DropDir).GetFiles().Where(f => f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                        || f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name).ToList();
                    if (files.Count == 0) { lastDropSig = null; return; }
                    string sig = string.Join("|", files.Select(f => f.Name + ":" + f.Length + ":" + f.LastWriteTimeUtc.Ticks));
                    if (sig == lastDropSig) return;
                    lastDropSig = sig;
                    await RunInstall(AddonInstaller.DropDir);
                }
                catch (Exception ex) { App.LogError("Pasta de addons", ex); }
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
                    StreamCachePut(r.Key, direct);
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
                if (!string.IsNullOrEmpty(r.Cover)) await CoverStore.SaveFromUrlAsync(path, r.Cover);   // a capa fica guardada (vídeos e áudios sem capa no arquivo)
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
                    if (!string.IsNullOrEmpty(direct)) StreamCachePut(it.FilePath, direct);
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
