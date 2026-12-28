using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.ComponentModel;

namespace AzulGroove
{
    // Uma reprodução registrada no histórico (conta quando a faixa passa de 30 s, igual à contagem de reproduções)
    sealed class HistoryEntry
    {
        public string Key { get; set; }        // caminho do arquivo (da biblioteca) ou endereço da faixa (da internet)
        public bool Local { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Source { get; set; }     // "ad:" + id do addon ("yt"/"sc" nas versões antigas)
        public string Id { get; set; }
        public string Cover { get; set; }
        public string Duration { get; set; }
        public long Ticks { get; set; }        // UTC
    }

    // Linha da lista do histórico
    sealed class HistRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        ImageSource localThumb;
        public HistoryEntry E;
        public YtResult R;     // faixa da internet (dá a miniatura e o estado do ♥)
        public Item Local;     // faixa da biblioteca
        public string DayHeader { get; set; }
        public string LikeGlyph { get; set; }
        public string Title => E.Title;
        public string Subtitle => string.Join("  ·  ", new[] { E.Artist, R != null ? R.SourceLabel : T.Get("Biblioteca"), E.Duration }.Where(x => !string.IsNullOrWhiteSpace(x)));
        public string TimeText => new DateTime(E.Ticks, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm");
        public Visibility HeaderVisibility => string.IsNullOrEmpty(DayHeader) ? Visibility.Collapsed : Visibility.Visible;
        public ImageSource Thumb => R != null ? R.Thumb : localThumb;
        public string ThumbGlyph => R != null ? R.ThumbGlyph : localThumb != null ? string.Empty : "♪";

        // Faixa da biblioteca: carrega a capa fora da tela (a guardada em capas\ ou a de dentro do arquivo) e avisa a lista quando chegar
        public void LoadLocalThumb(System.Windows.Threading.Dispatcher ui)
        {
            Item it = Local;
            if (it == null) return;
            Task.Run(() =>
            {
                ImageSource src = null;
                try
                {
                    src = CoverStore.Load(it.FilePath);
                    if (src == null && it.Art is ImageBrush ib) src = ib.ImageSource;
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Histórico: capa: " + ex.Message); }
                if (src == null || !src.IsFrozen) return;
                ui.BeginInvoke(new Action(() =>
                {
                    localThumb = src;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ThumbGlyph)));
                }));
            });
        }
    }

    // Histórico de reprodução: o que você ouviu e quando, inclusive as músicas da internet que só toca ("Ouvir"), sem baixar
    public partial class MainWindow
    {
        static readonly string HistoryFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "history.json");
        const int HistoryMax = 500, HistoryShown = 100, HistoryDays = 7;   // o histórico guarda só os últimos 7 dias
        readonly List<HistoryEntry> history = new List<HistoryEntry>();   // mais recente primeiro
        readonly ObservableCollection<HistRow> histRows = new ObservableCollection<HistRow>();
        Item histArmed;   // faixa da internet esperando passar de 30 s para entrar no histórico

        void InitHistory() { if (HistList != null) HistList.ItemsSource = histRows; }

        void LoadHistory()
        {
            try
            {
                if (!File.Exists(HistoryFile)) return;
                var list = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(HistoryFile));
                if (list == null) return;
                long cutoff = DateTime.UtcNow.Ticks - TimeSpan.FromDays(HistoryDays).Ticks;
                history.AddRange(list.Where(h => h != null && !string.IsNullOrWhiteSpace(h.Key) && h.Ticks >= cutoff).OrderByDescending(h => h.Ticks).Take(HistoryMax));
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not load history: " + ex.Message); }
        }

        void SaveHistory()
        {
            string json = JsonSerializer.Serialize(history);
            _ = System.Threading.Tasks.Task.Run(() => WriteAtomic(HistoryFile, json));
        }

        void AddHistory(HistoryEntry e)
        {
            long now = DateTime.UtcNow.Ticks;
            history.RemoveAll(h => h.Key == e.Key && now - h.Ticks < TimeSpan.FromMinutes(2).Ticks);   // repetir a mesma faixa em seguida não enche a lista
            e.Ticks = now;
            RecordRecap(e);   // a retrospectiva guarda só contagens por dia (semana, mês e ano)
            history.Insert(0, e);
            if (history.Count > HistoryMax) history.RemoveRange(HistoryMax, history.Count - HistoryMax);
            long cutoff = now - TimeSpan.FromDays(HistoryDays).Ticks;
            history.RemoveAll(h => h.Ticks < cutoff);
            SaveHistory();
            if (page == 12 && dataTab == 0) RefreshHistoryView();
        }

        // Chamado quando uma faixa do computador passa de 30 s (junto com a contagem de reproduções)
        void RecordLocalHistory(Item it)
        {
            if (it == null) return;
            SnapshotVideoCover(it);
            AddHistory(new HistoryEntry
            {
                Key = it.FilePath, Local = true, Source = "local", Title = it.Name, Artist = it.Artist,
                Duration = it.Duration.TotalSeconds > 0 ? FormatSecs((long)it.Duration.TotalSeconds) : string.Empty
            });
        }

        // Vídeo sem capa: tira uma imagem do próprio vídeo que está tocando e guarda em capas\ (aparece no Histórico e na biblioteca)
        void SnapshotVideoCover(Item it)
        {
            try
            {
                if (it == null || !it.IsVideo || _mp == null || !ReferenceEquals(cur, it) || CoverStore.Has(it.FilePath)) return;
                if (!_mp.TakeSnapshot(0, CoverStore.SnapshotPath(it.FilePath), 320, 0)) return;
                _ = Task.Delay(1500).ContinueWith(_ => UI(() =>
                {
                    it.ReloadArt();
                    if (page == 12 && dataTab == 0) RefreshHistoryView();
                }), TaskScheduler.Default);
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Capa do vídeo: " + ex.Message); }
        }

        // Chamado pelo tempo do player quando a faixa da internet passa de 30 s
        void RecordStreamHistory(Item it)
        {
            OnlineLike m = StreamMeta(it);
            if (m == null) return;
            AddHistory(new HistoryEntry { Key = m.Url, Local = false, Source = m.Source, Id = m.Id, Title = m.Title, Artist = m.Artist, Cover = m.Cover, Duration = m.Duration });
        }

        // Chamado pelo evento de tempo do VLC (fora da thread da tela)
        void OnHistoryTime(long timeMs)
        {
            Item hs = histArmed;
            if (hs == null || timeMs < PlayCountAfterMs(hs)) return;
            if (Interlocked.CompareExchange(ref histArmed, null, hs) == hs) UI(() => RecordStreamHistory(hs));
        }

        static string HistDayText(DateTime day)
        {
            if (day.Date == DateTime.Today) return T.Get("Hoje");
            if (day.Date == DateTime.Today.AddDays(-1)) return T.Get("Ontem");
            return day.ToString("dd/MM/yyyy");
        }

        void RefreshHistoryView()
        {
            if (HistoryView == null) return;
            try
            {
                histRows.Clear();
                DateTime lastDay = DateTime.MinValue;
                foreach (HistoryEntry h in history)
                {
                    if (histRows.Count >= HistoryShown) break;
                    Item local = null;
                    YtResult r = null;
                    if (h.Local)
                    {
                        if (!itemsByPath.TryGetValue(h.Key, out local)) continue;   // arquivo que saiu da biblioteca
                    }
                    else
                    {
                        r = new YtResult { Id = h.Id ?? string.Empty, Title = h.Title, Channel = h.Artist ?? string.Empty, Duration = h.Duration ?? string.Empty, Source = string.IsNullOrEmpty(h.Source) ? "yt" : h.Source, Url = h.Key, Cover = h.Cover };
                    }
                    DateTime when = new DateTime(h.Ticks, DateTimeKind.Utc).ToLocalTime();
                    var row = new HistRow { E = h, R = r, Local = local };
                    if (when.Date != lastDay) { row.DayHeader = HistDayText(when); lastDay = when.Date; }
                    row.LikeGlyph = (h.Local ? favs.Contains(h.Key) : onlineLikes.ContainsKey(h.Key)) ? "♥" : "♡";
                    histRows.Add(row);
                    row.LoadLocalThumb(Dispatcher);
                }
                HistEmpty.Visibility = histRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                HistSub.Text = T.Get("{0} reproduções nos últimos 7 dias, da mais recente para a mais antiga", history.Count);
            }
            catch (Exception ex) { App.LogError("Histórico", ex); }
        }

        void HistPlay_Click(object s, RoutedEventArgs e)
        {
            var row = (s as FrameworkElement)?.DataContext as HistRow;
            if (row == null) return;
            if (row.Local != null) Play(row.Local);
            else if (row.R != null) _ = YtListenAsync(row.R);
        }

        void HistLike_Click(object s, RoutedEventArgs e)
        {
            var row = (s as FrameworkElement)?.DataContext as HistRow;
            if (row == null) return;
            if (row.Local != null) ToggleFav(row.Local);
            else if (row.R != null)
                ToggleOnlineLike(new OnlineLike { Url = row.E.Key, Source = row.E.Source, Id = row.E.Id, Title = row.E.Title, Artist = row.E.Artist, Duration = row.E.Duration, Cover = row.E.Cover });
            RefreshHistoryView();
        }

        void HistClear_Click(object s, RoutedEventArgs e)
        {
            if (history.Count == 0) return;
            if (!BrandedAsk(T.Get("Limpar o histórico?"), T.Get("O histórico de reprodução será apagado. A contagem de reproduções e as curtidas continuam."), T.Get("Limpar"), T.Get("Cancelar"), "\uE74D", true)) return;
            history.Clear();
            SaveHistory();
            RefreshHistoryView();
            Toast("Histórico apagado");
        }
    }
}
