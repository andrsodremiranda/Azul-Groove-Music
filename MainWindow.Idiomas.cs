using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Idioma da interface: escolha nas Configurações e download das traduções do GitHub (ver Localization.cs)
    public partial class MainWindow
    {
        void RefreshLanguageUi()
        {
            if (PrefLangBtn == null) return;
            PrefLangBtn.Content = LangButtonText();
            RefreshSettingsView();
            UpdateNow();
            UpdateTrayText();
        }

        // Texto do botão em Configurações: "Automático · English" quando segue o Windows
        string LangButtonText() => string.IsNullOrWhiteSpace(prefs.Language) ? T.Get("Automático") + " · " + T.NameOf(T.Current) : T.NameOf(T.Current);

        void PrefLang_Click(object s, RoutedEventArgs e) => OpenLanguagePicker();

        void SetInterfaceLanguage(string code)   // code vazio = automático (idioma do Windows)
        {
            prefs.Language = code ?? string.Empty;
            prefs.Save();
            T.SetLanguage(string.IsNullOrWhiteSpace(code) ? T.AutoLanguage() : code);
            T.Refresh();
            RefreshLanguageUi();
        }

        string LangSourceText(string code)
        {
            switch (T.SourceOf(code))
            {
                case "Padrão": return T.Get("Idioma original do app");
                case "Do app": return T.Get("Vem com o app");
                case "Baixado": return T.Get("Baixado do GitHub");
                case "Addon": return T.Get("De um addon");
                default: return string.Empty;
            }
        }

        // Menu de idiomas: lista com o idioma atual marcado, opção automática, atualização e dica de onde achar mais idiomas
        void OpenLanguagePicker()
        {
            var mute = (Brush)FindResource("Mute");
            var idle = (Brush)new BrushConverter().ConvertFromString("#2678AAFF");
            var hoverBg = (Brush)new BrushConverter().ConvertFromString("#24FFFFFF");
            var normalBg = (Brush)new BrushConverter().ConvertFromString("#14FFFFFF");
            var body = new StackPanel { Margin = new Thickness(30, 10, 30, 22) };
            Window win = null;
            TextBlock status = null;

            void Build()
            {
                body.Children.Clear();
                body.Children.Add(new TextBlock { Text = T.Get("Idioma"), FontSize = 22, FontWeight = FontWeights.SemiBold });
                body.Children.Add(new TextBlock { Text = T.Get("Escolha o idioma do app. A mudança vale na hora."), FontSize = 13, LineHeight = 20, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
                if (win != null) win.Title = T.Get("Idioma") + " · Azul Groove Music";

                bool auto = string.IsNullOrWhiteSpace(prefs.Language);
                string AutoName() => T.NameOf(T.AutoLanguage());
                AddRow(T.Get("Automático"), T.Get("Segue o idioma do Windows (agora: {0})", AutoName()), auto, () => SetInterfaceLanguage(string.Empty));
                foreach (string code in T.Available())
                {
                    string c = code;
                    string src = LangSourceText(c);
                    int n = T.StringCount(c);
                    string sub = c.ToUpperInvariant() + (src.Length > 0 ? "  ·  " + src : string.Empty) + (n > 0 ? "  ·  " + T.Get("{0} frases", n) : string.Empty);
                    AddRow(T.NameOf(c), sub, !auto && T.Normalize(prefs.Language) == c, () => SetInterfaceLanguage(c));
                }

                body.Children.Add(new TextBlock
                {
                    Text = StoreAddon() != null
                        ? T.Get("Quer outro idioma? Procure um addon de idiomas na aba Loja, em Configurações.")
                        : T.Get("Quer outro idioma? Instale um addon de idiomas em Configurações → Addons."),
                    FontSize = 12, LineHeight = 18, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 0)
                });

                status = new TextBlock { FontSize = 12.5, Foreground = mute, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0) };
                var upd = BrandedButton(T.Get("Atualizar idiomas"), false, true);
                upd.Click += async (a, b) =>
                {
                    upd.IsEnabled = false;
                    status.Text = T.Get("Baixando idiomas…");
                    try
                    {
                        bool changed = await T.UpdateFromGitHubAsync();
                        if (changed) { T.Reload(); RefreshLanguageUi(); Build(); Toast(T.Get("Idiomas atualizados")); }
                        else { status.Text = T.Get("Os idiomas já estão em dia"); upd.IsEnabled = true; }
                    }
                    catch (Exception ex) { AppLog.Write("Idiomas", "Atualizar pelo menu: " + ex.Message); status.Text = T.Get("Não foi possível baixar os idiomas agora."); upd.IsEnabled = true; }
                };
                var done = BrandedButton(T.Get("Concluído"), true, false);
                done.Click += (a, b) => win?.Close();
                var foot = new Grid { Margin = new Thickness(0, 16, 0, 0) };
                foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(upd); left.Children.Add(status);
                foot.Children.Add(left);
                Grid.SetColumn(done, 1); foot.Children.Add(done);
                body.Children.Add(foot);
            }

            void AddRow(string name, string sub, bool selected, Action pick)
            {
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = mute, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
                var check = new TextBlock { Text = "\uE73E", FontFamily = new FontFamily("Segoe MDL2 Assets, Segoe Fluent Icons"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Visibility = selected ? Visibility.Visible : Visibility.Collapsed };
                check.SetResourceReference(TextBlock.ForegroundProperty, "Cyan");
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(info); Grid.SetColumn(check, 1); g.Children.Add(check);
                var row = new Border { Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Background = normalBg, Cursor = System.Windows.Input.Cursors.Hand, Child = g };
                if (selected) row.SetResourceReference(Border.BorderBrushProperty, "Cyan"); else row.BorderBrush = idle;
                row.MouseEnter += (a, b) => row.Background = hoverBg;
                row.MouseLeave += (a, b) => row.Background = normalBg;
                row.MouseLeftButtonUp += (a, b) =>
                {
                    try { pick(); Build(); Toast(T.Get("Idioma: {0}", T.NameOf(T.Current))); }
                    catch (Exception ex) { App.LogError("Escolher idioma", ex); }
                };
                body.Children.Add(row);
            }

            Build();
            Button closeX;
            win = NewBrandedWindow(520, new ScrollViewer { MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 140), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Focusable = false }, out closeX);
            win.Title = T.Get("Idioma") + " · Azul Groove Music";
            win.ShowDialog();
        }

        async void PrefLangUpd_Click(object s, RoutedEventArgs e)
        {
            Toast("Baixando idiomas…");
            bool changed = await T.UpdateFromGitHubAsync();
            if (changed) { T.Reload(); RefreshLanguageUi(); Toast("Idiomas atualizados"); }
            else Toast("Os idiomas já estão em dia");
        }

        // Ao abrir o app (com "Buscar atualizações ao abrir" ligado): baixa traduções novas sem atrapalhar a abertura
        async Task RefreshLanguagesAsync()
        {
            try
            {
                await Task.Delay(4000);
                if (await T.UpdateFromGitHubAsync())
                    await Dispatcher.InvokeAsync(() => { T.Reload(); RefreshLanguageUi(); });
            }
            catch (Exception ex) { AppLog.Write("Idiomas", "RefreshLanguagesAsync: " + ex.Message); }
        }
    }
}
