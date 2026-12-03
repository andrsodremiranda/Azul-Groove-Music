using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AzulGroove
{
    // Uma linha da lista de sugestões da busca
    sealed class SugItem
    {
        public string Text { get; set; }
        public string Sub { get; set; }
        public string Value { get; set; }     // o que vai para a caixa de busca ao escolher
        public string Glyph { get; set; }
        public bool Recent { get; set; }
        public Visibility SubVisibility => string.IsNullOrEmpty(Sub) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility DeleteVisibility => Recent ? Visibility.Visible : Visibility.Collapsed;
    }

    // Comparação de texto sem acento e sem diferença de maiúsculas ("cafe" acha "Café"), com várias palavras em qualquer ordem
    public static class SearchFold
    {
        public static string Fold(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string d = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (char c in d)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
        }

        public static string[] Terms(string query) => Fold(query).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        public static bool Matches(string foldedText, string[] terms)
        {
            if (terms.Length == 0) return true;
            foreach (string t in terms)
                if (foldedText.IndexOf(t, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        // Quanto menor, mais relevante: começa pelo título, depois palavra do título, depois artista, depois o resto
        public static int Score(Item it, string[] terms)
        {
            if (terms.Length == 0) return 0;
            string name = Fold(it.Name), artist = Fold(it.Artist);
            if (name.StartsWith(terms[0], StringComparison.Ordinal)) return 0;
            if (name.Contains(" " + terms[0], StringComparison.Ordinal)) return 1;
            if (artist.StartsWith(terms[0], StringComparison.Ordinal)) return 2;
            return 3;
        }
    }

    // Sugestões enquanto você digita (como a busca do YouTube): buscas recentes, artistas e músicas da biblioteca e, se a busca no YouTube estiver ligada, sugestões do YouTube
    public partial class MainWindow
    {
        static readonly string SearchHistFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "search-history.json");
        static readonly HttpClient sugHttp = CreateSugHttp();
        readonly List<string> searchHist = new List<string>();   // mais recente primeiro
        readonly ObservableCollection<SugItem> sugItems = new ObservableCollection<SugItem>();
        DispatcherTimer sugTimer;
        CancellationTokenSource sugCts;
        bool sugSuppress;
        const int SugMax = 8, SugHistMax = 30;

        static HttpClient CreateSugHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
            return h;
        }

        void InitSuggest()
        {
            try
            {
                if (File.Exists(SearchHistFile))
                {
                    var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(SearchHistFile));
                    if (list != null) searchHist.AddRange(list.Where(x => !string.IsNullOrWhiteSpace(x)).Take(SugHistMax));
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load search history: " + ex.Message); }
            SugList.ItemsSource = sugItems;
            sugTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            sugTimer.Tick += (a, b) => { sugTimer.Stop(); _ = SuggestRunAsync(); };
        }

        void SaveSearchHist()
        {
            string json = JsonSerializer.Serialize(searchHist);
            _ = Task.Run(() => WriteAtomic(SearchHistFile, json));
        }

        void SugRemember(string q)
        {
            q = (q ?? string.Empty).Trim();
            if (q.Length < 2 || IsLinkQuery(q)) return;
            searchHist.RemoveAll(h => string.Equals(h, q, StringComparison.OrdinalIgnoreCase));
            searchHist.Insert(0, q);
            if (searchHist.Count > SugHistMax) searchHist.RemoveRange(SugHistMax, searchHist.Count - SugHistMax);
            SaveSearchHist();
        }

        void SugClose()
        {
            if (SugPopup == null) return;
            SugPopup.IsOpen = false;
            SugList.SelectedIndex = -1;
        }

        // Chamado a cada mudança do texto da busca
        void SuggestSchedule()
        {
            if (sugSuppress || !IsLoaded || sugTimer == null) return;
            sugTimer.Stop();
            if (!Search.IsKeyboardFocused) { SugClose(); return; }
            sugTimer.Start();
        }

        void SugShow(List<SugItem> list)
        {
            string keep = (SugList.SelectedItem as SugItem)?.Value;
            sugItems.Clear();
            foreach (SugItem s in list.Take(SugMax)) sugItems.Add(s);
            if (keep != null)
            {
                SugItem again = sugItems.FirstOrDefault(s => s.Value == keep);
                if (again != null) SugList.SelectedItem = again;
            }
            SugPopup.IsOpen = sugItems.Count > 0 && Search.IsKeyboardFocused;
        }

        List<SugItem> BuildLocalSuggestions(string q)
        {
            var res = new List<SugItem>();
            string[] terms = SearchFold.Terms(q);
            if (terms.Length == 0)
            {
                foreach (string h in searchHist.Take(SugMax))
                    res.Add(new SugItem { Text = h, Value = h, Glyph = "\uE81C", Recent = true });
                return res;
            }

            string foldedQuery = SearchFold.Fold(q).Trim();
            foreach (string h in searchHist)
            {
                if (res.Count >= 3) break;
                string fh = SearchFold.Fold(h);
                if (fh != foldedQuery && SearchFold.Matches(fh, terms)) res.Add(new SugItem { Text = h, Value = h, Glyph = "\uE81C", Recent = true });
            }

            var artists = new Dictionary<string, string>(StringComparer.Ordinal);
            var songs = new List<KeyValuePair<int, Item>>();
            foreach (Item it in lib)
            {
                if (!SearchFold.Matches(it.SearchText, terms)) continue;
                if (!string.IsNullOrWhiteSpace(it.Artist))
                {
                    string fa = SearchFold.Fold(it.Artist);
                    if (SearchFold.Matches(fa, terms) && !artists.ContainsKey(fa)) artists[fa] = it.Artist;
                }
                songs.Add(new KeyValuePair<int, Item>(SearchFold.Score(it, terms), it));
            }

            var seen = new HashSet<string>(res.Select(s => SearchFold.Fold(s.Value)), StringComparer.Ordinal);
            foreach (var kv in artists.OrderBy(x => x.Key.StartsWith(terms[0], StringComparison.Ordinal) ? 0 : 1).ThenBy(x => x.Key, StringComparer.Ordinal).Take(2))
                if (seen.Add(kv.Key)) res.Add(new SugItem { Text = kv.Value, Sub = "Artista", Value = kv.Value, Glyph = "\uE77B" });
            foreach (var kv in songs.OrderBy(x => x.Key).ThenBy(x => x.Value.Name, StringComparer.CurrentCultureIgnoreCase).Take(3))
            {
                Item it = kv.Value;
                if (seen.Add(SearchFold.Fold(it.Name))) res.Add(new SugItem { Text = it.Name, Sub = it.Artist, Value = it.Name, Glyph = it.IsVideo ? "\uE714" : "\uE8D6" });
            }
            return res;
        }

        async Task SuggestRunAsync()
        {
            sugCts?.Cancel();
            var cts = sugCts = new CancellationTokenSource();
            string q = Search.Text.Trim();
            List<SugItem> list = BuildLocalSuggestions(q);
            SugShow(list);
            if (q.Length < 2 || !prefs.YtSearch || IsLinkQuery(q)) return;   // sugestões online só com a busca no YouTube ligada (o texto digitado vai ao YouTube)
            try
            {
                List<string> web = await FetchWebSuggestionsAsync(q, cts.Token);
                if (cts.IsCancellationRequested || Search.Text.Trim() != q || !Search.IsKeyboardFocused) return;
                var seen = new HashSet<string>(list.Select(s => SearchFold.Fold(s.Value)), StringComparer.Ordinal);
                foreach (string w in web)
                {
                    if (list.Count >= SugMax) break;
                    if (seen.Add(SearchFold.Fold(w))) list.Add(new SugItem { Text = w, Value = w, Glyph = "\uE721" });
                }
                SugShow(list);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Search suggestions failed: " + ex.Message); }
        }

        static async Task<List<string>> FetchWebSuggestionsAsync(string q, CancellationToken ct)
        {
            var res = new List<string>();
            string url = "https://suggestqueries.google.com/complete/search?client=firefox&ds=yt&hl=" + Uri.EscapeDataString(CultureInfo.CurrentUICulture.Name) + "&q=" + Uri.EscapeDataString(q);
            using HttpResponseMessage resp = await sugHttp.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return res;
            byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 1 && root[1].ValueKind == JsonValueKind.Array)
                foreach (JsonElement e in root[1].EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String)
                    {
                        string s = e.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) res.Add(s.Trim());
                    }
            return res;
        }

        void SugPick(SugItem s)
        {
            if (s == null) return;
            sugSuppress = true;
            try { Search.Text = s.Value; Search.CaretIndex = Search.Text.Length; }
            finally { sugSuppress = false; }
            SugClose();
            SugRemember(s.Value);
        }

        // ---------- eventos da caixa de busca ----------
        void Search_GotFocus(object s, KeyboardFocusChangedEventArgs e) { SuggestSchedule(); }

        void Search_LostFocus(object s, KeyboardFocusChangedEventArgs e)
        {
            sugTimer?.Stop();
            sugCts?.Cancel();
            Dispatcher.BeginInvoke(new Action(() => { if (!Search.IsKeyboardFocused) SugClose(); }), DispatcherPriority.Input);
        }

        void Search_PreviewKeyDown(object s, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Down:
                case Key.Up:
                    if (!SugPopup.IsOpen) { _ = SuggestRunAsync(); e.Handled = true; return; }
                    int n = sugItems.Count, i = SugList.SelectedIndex;
                    if (e.Key == Key.Down) { i++; if (i >= n) i = -1; }
                    else { i--; if (i < -1) i = n - 1; }
                    SugList.SelectedIndex = i;
                    if (i >= 0) SugList.ScrollIntoView(sugItems[i]);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (SugPopup.IsOpen && SugList.SelectedItem is SugItem picked) { SugPick(picked); e.Handled = true; }
                    else { SugRemember(Search.Text); SugClose(); }
                    break;
                case Key.Escape:
                    if (SugPopup.IsOpen) { SugClose(); e.Handled = true; }
                    break;
                case Key.Tab:
                    SugClose();
                    break;
            }
        }

        static bool SugInButton(DependencyObject d)
        {
            while (d != null)
            {
                if (d is System.Windows.Controls.Primitives.ButtonBase) return true;
                if (d is ListBoxItem) return false;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        void SugList_PreviewMouseDown(object s, MouseButtonEventArgs e)
        {
            var src = e.OriginalSource as DependencyObject;
            if (SugInButton(src)) return;   // o ✕ de remover tem o próprio clique
            object dc = (e.OriginalSource as FrameworkElement)?.DataContext ?? (e.OriginalSource as FrameworkContentElement)?.DataContext;
            if (dc is SugItem item) { SugPick(item); e.Handled = true; }
        }

        void SugDelete_Click(object s, RoutedEventArgs e)
        {
            e.Handled = true;
            var item = (s as FrameworkElement)?.DataContext as SugItem;
            if (item == null) return;
            searchHist.RemoveAll(h => string.Equals(h, item.Value, StringComparison.OrdinalIgnoreCase));
            SaveSearchHist();
            sugItems.Remove(item);
            if (sugItems.Count == 0) SugClose();
        }
    }
}
