using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Um dia da retrospectiva: só contagens (não guarda caminhos de arquivo nem endereços)
    sealed class RecapDay
    {
        public int D { get; set; }                 // data local no formato yyyyMMdd
        public int Plays { get; set; }
        public long Secs { get; set; }
        public int[] H { get; set; }               // reproduções por hora (0-23)
        public List<RecapTrack> Tracks { get; set; } = new List<RecapTrack>();
    }

    sealed class RecapTrack
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public int Count { get; set; }
        public int Secs { get; set; }              // duração de uma reprodução (estimada se o app não sabe)
    }

    sealed class RecapStats
    {
        public int Plays;
        public long Secs;
        public int Days, Streak;
        public int[] Hours = new int[24];
        public int[] Weekdays = new int[7];        // segunda = 0
        public Dictionary<int, int> PerDay = new Dictionary<int, int>();
        public Dictionary<string, RecapTrack> Tracks = new Dictionary<string, RecapTrack>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> Artists = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    // Retrospectiva: semana, mês e ano, como a retrospectiva do YouTube, mas só neste computador.
    // Guarda por dia apenas contagens (música, artista, hora). O histórico de 7 dias continua separado.
    public partial class MainWindow
    {
        static readonly string RecapFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "recap.json");
        const int RecapKeepDays = 800;
        List<RecapDay> recapDays;   // null até carregar; ordenado por data

        static int DayKey(DateTime d) => d.Year * 10000 + d.Month * 100 + d.Day;
        static DateTime DayOf(int k) => new DateTime(k / 10000, k / 100 % 100, k % 100);

        static int ParseSecs(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 0;
            int total = 0;
            foreach (string p in s.Trim().Split(':'))
            {
                if (!int.TryParse(p, out int v)) return 0;
                total = total * 60 + v;
            }
            return total;
        }

        void EnsureRecap()
        {
            if (recapDays != null) return;
            recapDays = new List<RecapDay>();
            try
            {
                if (File.Exists(RecapFile))
                {
                    var list = JsonSerializer.Deserialize<List<RecapDay>>(File.ReadAllText(RecapFile));
                    if (list != null) recapDays = list.Where(d => d != null && d.D > 20000101).OrderBy(d => d.D).ToList();
                }
                else if (prefs.RecapEnabled && history.Count > 0)
                {
                    foreach (HistoryEntry h in history.OrderBy(x => x.Ticks)) AddToRecap(h);   // começa com o que o histórico de 7 dias já tem
                    SaveRecap();
                }
            }
            catch (Exception ex) { App.LogError("Retrospectiva", ex); }
        }

        void SaveRecap()
        {
            string json = JsonSerializer.Serialize(recapDays);
            _ = System.Threading.Tasks.Task.Run(() => WriteAtomic(RecapFile, json));
        }

        // Chamado a cada reprodução registrada (passou de 30 s), junto com o histórico
        void RecordRecap(HistoryEntry e)
        {
            if (!prefs.RecapEnabled || e == null || string.IsNullOrWhiteSpace(e.Key)) return;
            try
            {
                EnsureRecap();
                AddToRecap(e);
                int cutoff = DayKey(DateTime.Today.AddDays(-RecapKeepDays));
                recapDays.RemoveAll(d => d.D < cutoff);
                SaveRecap();
            }
            catch (Exception ex) { App.LogError("Retrospectiva", ex); }
        }

        void AddToRecap(HistoryEntry e)
        {
            DateTime when = new DateTime(e.Ticks, DateTimeKind.Utc).ToLocalTime();
            int k = DayKey(when);
            RecapDay day = recapDays.LastOrDefault(d => d.D == k);
            if (day == null)
            {
                day = new RecapDay { D = k, H = new int[24] };
                recapDays.Add(day);
                recapDays.Sort((a, b) => a.D.CompareTo(b.D));
            }
            int secs = ParseSecs(e.Duration);
            if (secs <= 0) secs = 180;
            day.Plays++; day.Secs += secs;
            if (day.H == null || day.H.Length != 24) day.H = new int[24];
            day.H[when.Hour]++;
            RecapTrack t = day.Tracks.FirstOrDefault(x => string.Equals(x.Key, e.Key, StringComparison.OrdinalIgnoreCase));
            if (t == null) day.Tracks.Add(t = new RecapTrack { Key = e.Key, Title = (e.Title ?? string.Empty).Trim(), Artist = (e.Artist ?? string.Empty).Trim(), Secs = secs });
            t.Count++;
        }

        // kind: 0 = semana (segunda a domingo), 1 = mês, 2 = ano; offset: 0 = atual, -1 = anterior...
        static void RecapRange(int kind, int offset, out DateTime start, out DateTime end, out string title)
        {
            DateTime today = DateTime.Today;
            if (kind == 0)
            {
                int back = ((int)today.DayOfWeek + 6) % 7;
                start = today.AddDays(-back + 7 * offset);
                end = start.AddDays(6);
                title = T.Get("Semana de {0} a {1}", start.ToString("dd/MM"), end.ToString("dd/MM/yyyy"));
            }
            else if (kind == 1)
            {
                start = new DateTime(today.Year, today.Month, 1).AddMonths(offset);
                end = start.AddMonths(1).AddDays(-1);
                string m = start.ToString("MMMM 'de' yyyy", CultureInfo.CurrentUICulture);
                title = m.Length > 0 ? char.ToUpper(m[0], CultureInfo.CurrentUICulture) + m.Substring(1) : m;
            }
            else
            {
                start = new DateTime(today.Year + offset, 1, 1);
                end = new DateTime(today.Year + offset, 12, 31);
                title = start.Year.ToString();
            }
        }

        RecapStats BuildRecap(DateTime start, DateTime end)
        {
            var r = new RecapStats();
            int a = DayKey(start), b = DayKey(end);
            DateTime prev = DateTime.MinValue;
            int run = 0;
            foreach (RecapDay d in recapDays)
            {
                if (d.D < a || d.D > b || d.Plays <= 0) continue;
                DateTime dt = DayOf(d.D);
                r.Plays += d.Plays; r.Secs += d.Secs; r.Days++;
                if (d.H != null && d.H.Length == 24) for (int h = 0; h < 24; h++) r.Hours[h] += d.H[h];
                r.Weekdays[((int)dt.DayOfWeek + 6) % 7] += d.Plays;
                r.PerDay[d.D] = d.Plays;
                run = prev != DateTime.MinValue && (dt - prev).Days == 1 ? run + 1 : 1;
                if (run > r.Streak) r.Streak = run;
                prev = dt;
                foreach (RecapTrack t in d.Tracks)
                {
                    string key = t.Key ?? string.Empty;
                    if (!r.Tracks.TryGetValue(key, out RecapTrack acc)) r.Tracks[key] = acc = new RecapTrack { Key = key, Title = t.Title, Artist = t.Artist, Secs = t.Secs };
                    acc.Count += t.Count;
                    string ar = (t.Artist ?? string.Empty).Trim();
                    if (ar.Length > 0) { r.Artists.TryGetValue(ar, out int n); r.Artists[ar] = n + t.Count; }
                }
            }
            return r;
        }

        // "Dj Kantik - Música" com artista "Dj Kantik" vira "Dj Kantik – Música"
        static string RecapName(RecapTrack t)
        {
            string name = (t.Title ?? string.Empty).Trim(), artist = (t.Artist ?? string.Empty).Trim();
            if (artist.Length > 0 && name.Length > artist.Length && name.StartsWith(artist, StringComparison.OrdinalIgnoreCase))
            {
                string rest = name.Substring(artist.Length).TrimStart();
                if (rest.Length > 1 && "-–—:|".IndexOf(rest[0]) >= 0)
                {
                    rest = rest.Substring(1).TrimStart();
                    if (rest.Length > 0) name = rest;
                }
            }
            return artist.Length > 0 ? artist + " – " + name : name;
        }

        static string RecapTime(long secs)
        {
            int m = (int)(secs / 60);
            return m < 1 ? "< 1 min" : m >= 60 ? (m / 60) + " h " + (m % 60).ToString("00") + " min" : m + " min";
        }

        static string RecapProfile(int hour) =>
            hour < 5 ? "Coruja noturna" : hour < 9 ? "Madrugador" : hour < 12 ? "Manhã animada" : hour < 18 ? "Ritmo da tarde" : hour < 22 ? "Noite embalada" : "Coruja noturna";

        // Conteúdo da aba "Retrospectiva" (página Seus dados)
        FrameworkElement BuildRecapContent()
        {
            EnsureRecap();
            var foam = (Brush)FindResource("Foam");
            var mute = (Brush)FindResource("Mute");
            var cyan = (Brush)FindResource("Cyan");
            var grad = (Brush)FindResource("Grad");
            var tileBg = (Brush)new BrushConverter().ConvertFromString("#1A78AAFF");
            var tileBorder = (Brush)new BrushConverter().ConvertFromString("#2278AAFF");

            int kind = 1, offset = 0;
            string summary = string.Empty;
            var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var nav = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var content = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };

            TextBlock Heading(string t) => new TextBlock { Text = T.Get(t), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = cyan, Margin = new Thickness(0, 16, 0, 7) };

            UIElement Tile(string value, string label)
            {
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = value, FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(new TextBlock { Text = T.Get(label), FontSize = 11.5, Foreground = mute, TextTrimming = TextTrimming.CharacterEllipsis });
                return new Border { Background = tileBg, BorderBrush = tileBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 7, 11, 8), Margin = new Thickness(0, 0, 8, 8), Child = sp };
            }

            UIElement Hero(string label, string value, string sub)
            {
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = T.Get(label), FontSize = 11.5, Foreground = cyan });
                sp.Children.Add(new TextBlock { Text = value, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, ToolTip = value, Margin = new Thickness(0, 2, 0, 1) });
                sp.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = mute });
                return new Border { Background = tileBg, BorderBrush = tileBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 11), Margin = new Thickness(0, 0, 0, 8), Child = sp };
            }

            UIElement RankRow(int pos, string text, int count, int top)
            {
                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var num = new TextBlock { Text = pos.ToString(), FontSize = 13, Foreground = mute };
                var name = new TextBlock { Text = text, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text };
                var cnt = new TextBlock { Text = "▶ " + count, FontSize = 12.5, Foreground = cyan, Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(name, 1); Grid.SetColumn(cnt, 2);
                line.Children.Add(num); line.Children.Add(name); line.Children.Add(cnt);
                double ratio = Math.Min(1, Math.Max(0.04, (double)count / Math.Max(1, top)));
                var bar = new Grid { Height = 3, Margin = new Thickness(24, 4, 0, 0) };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = grad, Opacity = 0.85 });
                var box = new StackPanel { Margin = new Thickness(0, 0, 0, 7) };
                box.Children.Add(line); box.Children.Add(bar);
                return box;
            }

            void AddChart(string heading, int[] vals, string[] labels, Func<int, string> tip)
            {
                content.Children.Add(Heading(heading));
                int max = Math.Max(1, vals.Max()), peak = Array.IndexOf(vals, vals.Max());
                var bars = new System.Windows.Controls.Primitives.UniformGrid { Columns = vals.Length, Rows = 1, Height = 60 };
                var labs = new System.Windows.Controls.Primitives.UniformGrid { Columns = vals.Length, Rows = 1, Margin = new Thickness(0, 3, 0, 0) };
                for (int i = 0; i < vals.Length; i++)
                {
                    var holder = new Grid { Background = Brushes.Transparent, ToolTip = tip(i) };
                    holder.Children.Add(new Border
                    {
                        Height = vals[i] <= 0 ? 2 : Math.Max(3, 60.0 * vals[i] / max), CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(1.5, 0, 1.5, 0), Background = grad, Opacity = vals[i] <= 0 ? 0.2 : (i == peak ? 1 : 0.55)
                    });
                    bars.Children.Add(holder);
                    labs.Children.Add(new TextBlock { Text = labels[i], FontSize = 9.5, Foreground = mute, HorizontalAlignment = HorizontalAlignment.Center });
                }
                content.Children.Add(bars);
                content.Children.Add(labs);
            }

            void Render()
            {
                RecapRange(kind, offset, out DateTime start, out DateTime end, out string title);
                RecapRange(kind, offset - 1, out DateTime pStart, out DateTime pEnd, out string pTitle);

                // Abas Semana / Mês / Ano
                tabs.Children.Clear();
                string[] names = { "Semana", "Mês", "Ano" };
                for (int i = 0; i < 3; i++)
                {
                    int k = i;
                    Button b = BrandedButton(T.Get(names[i]), kind == i, kind != i);
                    b.Padding = new Thickness(20, 8, 20, 8); b.Margin = new Thickness(0, 0, 8, 0);
                    b.Click += (a, c) => { kind = k; offset = 0; Render(); };
                    tabs.Children.Add(b);
                }

                // Período e setas
                nav.Children.Clear();
                Button prevB = BrandedButton("◀", false, true), nextB = BrandedButton("▶", false, true);
                prevB.IsEnabled = recapDays.Count > 0 && DayKey(start) > recapDays[0].D;
                nextB.IsEnabled = offset < 0;
                prevB.Click += (a, c) => { offset--; Render(); };
                nextB.Click += (a, c) => { offset++; Render(); };
                var ttl = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(ttl, 1); Grid.SetColumn(nextB, 2);
                nav.Children.Add(prevB); nav.Children.Add(ttl); nav.Children.Add(nextB);

                content.Children.Clear();
                summary = string.Empty;
                RecapStats r = BuildRecap(start, end);
                if (r.Plays == 0)
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = T.Get(!prefs.RecapEnabled ? "A retrospectiva está desligada. Ligue abaixo para começar a guardar o que você ouve." : recapDays.Count == 0 ? "A retrospectiva começa a contar a partir de agora: ouça algumas músicas e volte aqui." : "Ainda não há reproduções neste período"),
                        Foreground = mute, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 24, 0, 24), TextAlignment = TextAlignment.Center
                    });
                    return;
                }

                var topT = r.Tracks.Values.OrderByDescending(t => t.Count).ThenBy(t => t.Title).Take(5).ToList();
                var topA = r.Artists.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(5).ToList();

                content.Children.Add(Hero("Música mais ouvida", RecapName(topT[0]), T.Get("{0} vezes", topT[0].Count)));
                if (topA.Count > 0) content.Children.Add(Hero("Artista mais ouvido", topA[0].Key, T.Get("{0} vezes", topA[0].Value)));

                var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -8, 0) };
                tiles.Children.Add(Tile(r.Plays.ToString(), "Reproduções"));
                tiles.Children.Add(Tile(RecapTime(r.Secs), "Tempo ouvindo (estimado)"));
                tiles.Children.Add(Tile(r.Tracks.Count.ToString(), "Músicas diferentes"));
                tiles.Children.Add(Tile(r.Artists.Count.ToString(), "Artistas diferentes"));
                tiles.Children.Add(Tile(r.Days.ToString(), "Dias ouvindo"));
                tiles.Children.Add(Tile(T.Get("{0} dias", r.Streak), "Maior sequência"));
                content.Children.Add(tiles);

                int prevPlays = BuildRecap(pStart, pEnd).Plays;
                if (prevPlays > 0)
                {
                    int delta = r.Plays - prevPlays;
                    content.Children.Add(new TextBlock
                    {
                        Text = delta > 0 ? T.Get("▲ {0} reproduções a mais que no período anterior", delta) : delta < 0 ? T.Get("▼ {0} reproduções a menos que no período anterior", -delta) : T.Get("Mesmo ritmo do período anterior"),
                        FontSize = 12, Foreground = mute, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap
                    });
                }

                content.Children.Add(Heading("Músicas mais ouvidas"));
                int rank = 1;
                foreach (RecapTrack t in topT) content.Children.Add(RankRow(rank++, RecapName(t), t.Count, topT[0].Count));

                if (topA.Count > 0)
                {
                    content.Children.Add(Heading("Artistas mais ouvidos"));
                    rank = 1;
                    foreach (var a in topA) content.Children.Add(RankRow(rank++, a.Key, a.Value, topA[0].Value));
                }

                // Atividade ao longo do período
                var dayNames = CultureInfo.CurrentUICulture.DateTimeFormat.AbbreviatedDayNames;
                var monthNames = CultureInfo.CurrentUICulture.DateTimeFormat.AbbreviatedMonthNames;
                if (kind == 2)
                {
                    var vals = new int[12];
                    foreach (var p in r.PerDay) vals[p.Key / 100 % 100 - 1] += p.Value;
                    AddChart("Mês a mês", vals, Enumerable.Range(0, 12).Select(i => monthNames[i]).ToArray(), i => T.Get("{0}: {1} reproduções", monthNames[i], vals[i]));
                }
                else
                {
                    int n = (end - start).Days + 1;
                    var vals = new int[n];
                    for (int i = 0; i < n; i++) r.PerDay.TryGetValue(DayKey(start.AddDays(i)), out vals[i]);
                    var labels = Enumerable.Range(0, n).Select(i => kind == 0 ? dayNames[(int)start.AddDays(i).DayOfWeek] : (i == 0 || (i + 1) % 5 == 0 ? (i + 1).ToString() : string.Empty)).ToArray();
                    AddChart("Reproduções por dia", vals, labels, i => T.Get("{0}: {1} reproduções", start.AddDays(i).ToString("dd/MM"), vals[i]));
                }

                int[] hours = r.Hours;
                int peakH = Array.IndexOf(hours, hours.Max());
                AddChart(T.Get("Quando você mais ouve (pico por volta das {0} h)", peakH), hours, Enumerable.Range(0, 24).Select(h => h % 3 == 0 ? h.ToString() : string.Empty).ToArray(), h => T.Get("{0} h: {1} reproduções", h, hours[h]));

                if (kind != 0)
                {
                    int[] wd = r.Weekdays;
                    AddChart("Dias da semana", wd, Enumerable.Range(0, 7).Select(i => dayNames[(i + 1) % 7]).ToArray(), i => T.Get("{0}: {1} reproduções", dayNames[(i + 1) % 7], wd[i]));
                }

                content.Children.Add(new TextBlock
                {
                    Text = T.Get("Perfil de ouvinte: {0}", T.Get(RecapProfile(peakH))),
                    FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = cyan, Margin = new Thickness(0, 16, 0, 4)
                });

                var sb = new StringBuilder();
                sb.AppendLine(T.Get("Minha retrospectiva no Azul Groove Music") + " – " + title);
                sb.AppendLine("▶ " + T.Get("{0} reproduções", r.Plays) + " · " + RecapTime(r.Secs));
                sb.AppendLine(T.Get("Música mais ouvida") + ": " + RecapName(topT[0]));
                if (topA.Count > 0) sb.AppendLine(T.Get("Artista mais ouvido") + ": " + topA[0].Key);
                sb.AppendLine();
                sb.AppendLine(T.Get("Músicas mais ouvidas"));
                for (int i = 0; i < topT.Count; i++) sb.AppendLine((i + 1) + ". " + RecapName(topT[i]) + " (" + topT[i].Count + ")");
                if (topA.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine(T.Get("Artistas mais ouvidos"));
                    for (int i = 0; i < topA.Count; i++) sb.AppendLine((i + 1) + ". " + topA[i].Key + " (" + topA[i].Value + ")");
                }
                summary = sb.ToString().TrimEnd();
            }

            // Rodapé: guardar dados (liga/desliga), copiar resumo, apagar e fechar
            var toggleRow = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            toggleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toggleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var toggleText = new StackPanel { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            toggleText.Children.Add(new TextBlock { Text = T.Get("Guardar dados da retrospectiva"), FontSize = 13, FontWeight = FontWeights.SemiBold });
            toggleText.Children.Add(new TextBlock { Text = T.Get("Só neste computador: por dia, a música, o artista e a hora. Dá para apagar quando quiser."), FontSize = 11.5, Foreground = mute, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            var toggle = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = prefs.RecapEnabled, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(toggle, 1);
            toggleRow.Children.Add(toggleText); toggleRow.Children.Add(toggle);
            toggle.Click += (a, c) => { prefs.RecapEnabled = toggle.IsChecked == true; prefs.Save(); Render(); };

            var copy = BrandedButton(T.Get("Copiar resumo"), false, false);
            var clear = BrandedButton(T.Get("Apagar dados"), false, true);
            copy.Margin = new Thickness(0, 0, 8, 0); clear.Margin = new Thickness(0, 0, 8, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 24) };
            buttons.Children.Add(copy); buttons.Children.Add(clear);

            var outer = new StackPanel { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
            outer.Children.Add(tabs); outer.Children.Add(nav); outer.Children.Add(content); outer.Children.Add(toggleRow); outer.Children.Add(buttons);
            copy.Click += (a, c) =>
            {
                if (string.IsNullOrEmpty(summary)) { Toast("Ainda não há reproduções neste período"); return; }
                try { Clipboard.SetText(summary); Toast("Resumo copiado"); }
                catch (Exception) { Toast("Não consegui copiar o resumo"); }
            };
            clear.Click += (a, c) =>
            {
                if (!BrandedAsk(T.Get("Apagar os dados da retrospectiva?"),
                    T.Get("Isso apaga só a contagem guardada para a retrospectiva. Suas músicas, favoritas e o histórico de 7 dias não mudam."),
                    T.Get("Apagar"), T.Get("Cancelar"), "\uE74D", true)) return;
                recapDays.Clear();
                try { if (File.Exists(RecapFile)) File.Delete(RecapFile); } catch (Exception ex) { App.LogError("Retrospectiva", ex); }
                Toast("Dados da retrospectiva apagados");
                Render();
            };

            Render();
            return outer;
        }
    }
}
