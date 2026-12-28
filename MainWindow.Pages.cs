using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Páginas declarativas (addons do tipo "pagina", v1.12.0): cada página ligada vira uma aba em Configurações.
    // O addon só descreve blocos em JSON; o app desenha. Links só abrem se o addon declarou "links" e depois de você confirmar.
    public partial class MainWindow
    {
        List<Addon> pageAddons = new List<Addon>();
        readonly List<RadioButton> pageTabs = new List<RadioButton>();
        int pageToken;

        void RefreshPageTabs()
        {
            try
            {
                if (SettingsTabs == null) return;
                List<Addon> list = AddonStore.All().Where(x => x.State.Enabled && x.IsPage && x.Manifest.Pagina != null).ToList();
                Func<IEnumerable<Addon>, string> sig = l => string.Join("|", l.Select(x => x.Manifest.Id + "@" + x.Manifest.Versao + "@" + x.Manifest.Pagina.Titulo));
                if (sig(list) == sig(pageAddons)) return;

                bool wasOnPage = settingsTab >= 100;
                foreach (RadioButton b in pageTabs) SettingsTabs.Children.Remove(b);
                pageTabs.Clear();
                pageAddons = list;
                for (int k = 0; k < list.Count; k++)
                {
                    var rb = new RadioButton
                    {
                        Style = (Style)FindResource("SetTab"), GroupName = "settab", Uid = (100 + k).ToString(),
                        Tag = "\uE8A5", Content = list[k].Manifest.Pagina.Titulo
                    };
                    rb.Checked += SettingsTab_Checked;
                    SettingsTabs.Children.Add(rb);
                    pageTabs.Add(rb);
                }
                if (wasOnPage && SettingsTabs.Children[0] is RadioButton first) first.IsChecked = true;
            }
            catch (Exception ex) { App.LogError("Abas de página", ex); }
        }

        void ShowAddonPage(int k)
        {
            SetPgAddonPage.Children.Clear();
            int token = ++pageToken;
            if (k < 0 || k >= pageAddons.Count) return;
            Addon a = pageAddons[k];
            PageSpec pg = a.Manifest.Pagina;
            string[] usa = a.Manifest.Usa ?? Array.Empty<string>();
            Brush mute = (Brush)FindResource("Mute");

            var card = new Border { Style = (Style)FindResource("SetCard"), Padding = new Thickness(20, 18, 20, 20), Margin = new Thickness(0, 0, 0, 14) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = pg.Titulo, FontSize = 20, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = a.Manifest.Nome + " " + a.Manifest.Versao + (string.IsNullOrWhiteSpace(a.Manifest.Autor) ? string.Empty : "  ·  " + a.Manifest.Autor), FontSize = 11.5, Foreground = mute, Opacity = 0.8, Margin = new Thickness(0, 2, 0, 6) });

            foreach (PageBlock b in pg.Blocos ?? Array.Empty<PageBlock>())
            {
                switch (b.Tipo)
                {
                    case "titulo":
                        sp.Children.Add(new TextBlock { Text = b.Texto, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) });
                        break;
                    case "texto":
                        sp.Children.Add(new TextBlock { Text = b.Texto, FontSize = 13, LineHeight = 19, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                        break;
                    case "separador":
                        sp.Children.Add(new Border { Height = 1, Background = AddonHex("#22FFFFFF"), Margin = new Thickness(0, 14, 0, 2) });
                        break;
                    case "link":
                        {
                            string url = b.Link;
                            Button lb = BrandedButton(b.Texto, false, false);
                            lb.HorizontalAlignment = HorizontalAlignment.Left; lb.Margin = new Thickness(0, 10, 0, 0);
                            lb.Click += (x, y) => OpenPageLink(url, usa);
                            sp.Children.Add(lb);
                            break;
                        }
                    case "buscar":
                        {
                            string q = b.Buscar;
                            Button sb = BrandedButton(b.Texto, true, false);
                            sb.HorizontalAlignment = HorizontalAlignment.Left; sb.Margin = new Thickness(0, 10, 0, 0);
                            sb.Click += (x, y) => RunPageSearch(q);
                            sp.Children.Add(sb);
                            break;
                        }
                    case "comando":
                        {
                            string cmd = b.Comando, val = b.Valor, who = a.Manifest.Nome;
                            Button cb = BrandedButton(b.Texto, true, false);
                            cb.HorizontalAlignment = HorizontalAlignment.Left; cb.Margin = new Thickness(0, 10, 0, 0);
                            if (!usa.Contains("controle")) { cb.IsEnabled = false; cb.ToolTip = T.Get("Este botão precisa da permissão de controle."); }
                            else cb.Click += (x, y) => RunAddonCommand(who, cmd, val);   // só roda quando o usuário clica
                            sp.Children.Add(cb);
                            break;
                        }
                    case "lista":
                        {
                            var host = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
                            sp.Children.Add(host);
                            if (!string.IsNullOrWhiteSpace(b.Fonte))
                            {
                                if (usa.Contains("internet")) _ = FillPageListAsync(host, b, usa, token);
                                else host.Children.Add(new TextBlock { Text = T.Get("Esta lista precisa da permissão de internet."), FontSize = 12.5, Foreground = mute });
                            }
                            else FillPageList(host, b.Itens, usa);
                            break;
                        }
                }
            }
            card.Child = sp;
            SetPgAddonPage.Children.Add(card);
        }

        void FillPageList(StackPanel host, IEnumerable<PageItem> items, string[] usa)
        {
            Brush mute = (Brush)FindResource("Mute");
            host.Children.Clear();
            int n = 0;
            foreach (PageItem it in items ?? Enumerable.Empty<PageItem>())
            {
                if (it == null || string.IsNullOrWhiteSpace(it.Titulo)) continue;
                if (++n > 50) break;
                var row = new Border { Background = AddonHex("#12FFFFFF"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var info = new StackPanel();
                info.Children.Add(new TextBlock { Text = it.Titulo.Trim(), FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrWhiteSpace(it.Texto))
                    info.Children.Add(new TextBlock { Text = it.Texto.Trim(), FontSize = 12, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                g.Children.Add(info);
                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                if (!string.IsNullOrWhiteSpace(it.Buscar))
                {
                    string q = it.Buscar.Trim();
                    Button bb = BrandedButton(T.Get("Buscar"), true, false);
                    bb.Click += (x, y) => RunPageSearch(q);
                    btns.Children.Add(bb);
                }
                if (!string.IsNullOrWhiteSpace(it.Link) && usa.Contains("links"))
                {
                    string url = it.Link.Trim();
                    Button lb = BrandedButton(T.Get("Abrir"), false, false);
                    lb.Margin = new Thickness(8, 0, 0, 0);
                    lb.Click += (x, y) => OpenPageLink(url, usa);
                    btns.Children.Add(lb);
                }
                Grid.SetColumn(btns, 1); g.Children.Add(btns);
                row.Child = g;
                host.Children.Add(row);
            }
            if (n == 0) host.Children.Add(new TextBlock { Text = T.Get("A lista está vazia."), FontSize = 12.5, Foreground = mute });
        }

        // Lista baixada de um link https (permissão "internet"): JSON com uma lista de objetos {titulo, texto, link, buscar}
        async Task FillPageListAsync(StackPanel host, PageBlock b, string[] usa, int token)
        {
            Brush mute = (Brush)FindResource("Mute");
            host.Children.Add(new TextBlock { Text = T.Get("Carregando a lista…"), FontSize = 12.5, Foreground = mute });
            try
            {
                string text;
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                    text = await AddonInstaller.FetchTextAsync(b.Fonte.Trim(), cts.Token);
                if (token != pageToken) return;   // o usuário já trocou de aba
                var items = new List<PageItem>();
                using (JsonDocument doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
                {
                    JsonElement e = doc.RootElement;
                    if (!string.IsNullOrWhiteSpace(b.Caminho))
                        foreach (string part in b.Caminho.Split('.'))
                        {
                            if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(part, out JsonElement next)) e = next;
                            else if (e.ValueKind == JsonValueKind.Array && int.TryParse(part, out int ix) && ix >= 0 && ix < e.GetArrayLength()) e = e[ix];
                            else { e = default; break; }
                        }
                    if (e.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement x in e.EnumerateArray())
                        {
                            if (x.ValueKind != JsonValueKind.Object) continue;
                            string S(string n) => x.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                            string link = S("link");
                            items.Add(new PageItem
                            {
                                Titulo = Trunc(S("titulo"), 100), Texto = Trunc(S("texto"), 300), Buscar = Trunc(S("buscar"), 100),
                                Link = !string.IsNullOrEmpty(link) && link.Length <= 500 && Uri.TryCreate(link, UriKind.Absolute, out Uri lu) && lu.Scheme == Uri.UriSchemeHttps ? link : null
                            });
                            if (items.Count >= 50) break;
                        }
                }
                FillPageList(host, items, usa);
            }
            catch (Exception ex)
            {
                App.LogError("Lista da página", ex);
                if (token != pageToken) return;
                host.Children.Clear();
                host.Children.Add(new TextBlock { Text = T.Get("Não foi possível carregar a lista: {0}", ex.Message), FontSize = 12.5, Foreground = AddonHex("#FF9AA5"), TextWrapping = TextWrapping.Wrap });
            }
        }

        static string Trunc(string s, int max) { s = (s ?? string.Empty).Trim(); return s.Length > max ? s.Substring(0, max) : s; }

        void RunPageSearch(string q)
        {
            if (string.IsNullOrWhiteSpace(q)) return;
            Search.Text = q.Trim();            // a busca do app abre a página Músicas sozinha
            Search.Focus();
            Search.CaretIndex = Search.Text.Length;
        }

        void OpenPageLink(string url, string[] usa)
        {
            try
            {
                if (!usa.Contains("links") || !Uri.TryCreate(url, UriKind.Absolute, out Uri u) || u.Scheme != Uri.UriSchemeHttps) return;
                if (!BrandedAsk(T.Get("Abrir link?"), T.Get("Abrir no seu navegador:\n{0}", u.Host), T.Get("Abrir"), T.Get("Cancelar"), "\uE71B")) return;
                Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) { App.LogError("Abrir link da página", ex); }
        }
    }
}
