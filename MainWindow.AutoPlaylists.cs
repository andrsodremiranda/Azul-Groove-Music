using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AzulGroove
{
    // Playlists automáticas pelo seu uso (v1.12.0). O app calcula tudo neste computador, com o que já guarda
    // (contagem de reproduções, horários e histórico de 7 dias), e mantém as playlists atualizadas sozinho.
    // Como as outras playlists ★, elas não são salvas: são refeitas a partir dos dados. Dá para ligar/desligar tudo ou cada tipo.
    public partial class MainWindow
    {
        const int AutoPlMax = 40;           // faixas por playlist
        DispatcherTimer autoPlTimer;
        bool autoPlPending;   // faltou refazer porque a janela estava escondida na bandeja

        static readonly (string Kind, string Name, int From, int To)[] DayParts =
        {
            ("day-madrugada", "★ Sua madrugada", 0, 5),
            ("day-manha", "★ Sua manhã", 6, 11),
            ("day-tarde", "★ Sua tarde", 12, 17),
            ("day-noite", "★ Sua noite", 18, 23)
        };

        // Chamado quando a janela volta da bandeja
        void AutoPlaylistsWake()
        {
            if (!autoPlPending) return;
            autoPlPending = false;
            ScheduleSmartRefresh();
        }

        static bool IsUsagePlaylist(string kind) =>
            kind != null && (kind == "week" || kind == "discover" || kind.StartsWith("day-") || kind.StartsWith("artist:"));

        // Depois de contar uma música, refaz as playlists daqui a pouco (junta várias de uma vez)
        void ScheduleSmartRefresh()
        {
            try
            {
                if (autoPlTimer == null)
                {
                    autoPlTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                    autoPlTimer.Tick += (a, b) =>
                    {
                        autoPlTimer.Stop();
                        if (!IsVisible) { autoPlPending = true; return; }   // na bandeja ninguém está vendo: refaz quando a janela voltar
                        RefreshSmartPlaylists();
                    };
                }
                if (!autoPlTimer.IsEnabled) autoPlTimer.Start();
            }
            catch (Exception ex) { App.LogError("Agendar playlists automáticas", ex); }
        }

        void RefreshAutoPlaylists()
        {
            var keep = new HashSet<string>();
            if (prefs.AutoPlaylists)
            {
                List<Item> music = lib.Where(i => !i.IsVideo).ToList();
                if (prefs.AutoPlWeek) BuildWeekPlaylist(keep);
                if (prefs.AutoPlDay) BuildDayPlaylists(music, keep);
                if (prefs.AutoPlArtists || prefs.AutoPlDiscover)
                {
                    var top = TopArtists(music);
                    if (prefs.AutoPlArtists) BuildArtistPlaylists(music, top, keep);
                    if (prefs.AutoPlDiscover) BuildDiscoverPlaylist(music, top, keep);
                }
            }
            // Tira as que não valem mais: opção desligada, pouco uso ou o artista saiu do topo
            foreach (SavedPlaylist pl in playlists.Where(p => IsUsagePlaylist(p.Smart) && !keep.Contains(p.Smart)).ToList())
            {
                bool selected = ReferenceEquals(PlaylistList.SelectedItem, pl);
                playlists.Remove(pl);
                if (selected && page == 5) RefreshPlaylistTracks();
            }
        }

        // As músicas que mais tocaram nos últimos 7 dias (do histórico)
        void BuildWeekPlaylist(HashSet<string> keep)
        {
            long cutoff = DateTime.UtcNow.AddDays(-7).Ticks;
            var ranked = history
                .Where(h => h.Local && h.Ticks >= cutoff && !string.IsNullOrEmpty(h.Key) && itemsByPath.ContainsKey(h.Key))
                .GroupBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new { Path = g.Key, N = g.Count(), Last = g.Max(h => h.Ticks) })
                .OrderByDescending(x => x.N).ThenByDescending(x => x.Last)
                .ToList();
            if (ranked.Count < 5) return;
            keep.Add("week");
            UpsertSmart("week", "★ Mix da sua semana", ranked.Take(AutoPlMax).Select(x => x.Path).ToList(), 0, true);
        }

        // Os dois momentos do dia em que você mais ouve (precisa de uso suficiente para valer a pena)
        void BuildDayPlaylists(List<Item> music, HashSet<string> keep)
        {
            var parts = new List<(string Kind, string Name, int Total, List<string> Files)>();
            foreach (var part in DayParts)
            {
                var scored = new List<(string Path, int N, long Last)>();
                int total = 0;
                foreach (Item i in music)
                {
                    if (!plays.TryGetValue(i.FilePath, out PlayStat st) || st.Hours == null || st.Hours.Length != 24) continue;
                    int n = 0;
                    for (int h = part.From; h <= part.To; h++) n += st.Hours[h];
                    if (n > 0) { scored.Add((i.FilePath, n, st.LastTicks)); total += n; }
                }
                if (total < 15 || scored.Count < 5) continue;
                parts.Add((part.Kind, part.Name, total, scored.OrderByDescending(x => x.N).ThenByDescending(x => x.Last).Take(AutoPlMax).Select(x => x.Path).ToList()));
            }
            foreach (var p in parts.OrderByDescending(x => x.Total).Take(2))
            {
                keep.Add(p.Kind);
                UpsertSmart(p.Kind, p.Name, p.Files, 0, true);
            }
        }

        // Os artistas que você mais ouve (por reproduções das músicas da biblioteca)
        List<(string Norm, string Name, int Plays)> TopArtists(List<Item> music)
        {
            return music
                .Where(i => !string.IsNullOrWhiteSpace(i.Artist) && plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count > 0)
                .GroupBy(i => SmartNorm(i.Artist))
                .Where(g => g.Key.Length > 0)
                .Select(g => (Norm: g.Key,
                              Name: g.GroupBy(i => i.Artist.Trim()).OrderByDescending(x => x.Count()).First().Key,
                              Plays: g.Sum(i => plays[i.FilePath].Count)))
                .OrderByDescending(x => x.Plays)
                .Take(10)
                .ToList();
        }

        // "Mais de {artista}" para cada um dos 3 artistas mais ouvidos
        void BuildArtistPlaylists(List<Item> music, List<(string Norm, string Name, int Plays)> top, HashSet<string> keep)
        {
            foreach (var a in top.Take(3))
            {
                if (a.Plays < 5) continue;
                string norm = a.Norm;
                List<string> files = music
                    .Where(i => SmartNorm(i.Artist) == norm)
                    .OrderByDescending(i => plays.TryGetValue(i.FilePath, out PlayStat st) ? st.Count : 0).ThenBy(i => i.Name)
                    .Take(AutoPlMax).Select(i => i.FilePath).ToList();
                if (files.Count < 4) continue;
                string kind = "artist:" + norm;
                keep.Add(kind);
                UpsertSmart(kind, T.Get("★ Mais de {0}", a.Name), files, 0, true);
            }
        }

        // Músicas ainda não ouvidas dos seus artistas favoritos (os mais ouvidos + os que você marcou no assistente de gostos)
        void BuildDiscoverPlaylist(List<Item> music, List<(string Norm, string Name, int Plays)> top, HashSet<string> keep)
        {
            var fav = new HashSet<string>(top.Select(a => a.Norm));
            foreach (string t in prefs.TasteArtists ?? new List<string>())
            {
                string n = SmartNorm(t);
                if (n.Length > 0) fav.Add(n);
            }
            if (fav.Count == 0) return;
            List<string> files = music
                .Where(i => !(plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count > 0) && fav.Contains(SmartNorm(i.Artist)))
                .OrderByDescending(i => i.FileDate)
                .Take(AutoPlMax).Select(i => i.FilePath).ToList();
            if (files.Count < 3) return;
            keep.Add("discover");
            UpsertSmart("discover", "★ Descobertas para você", files, 0, true);
        }

        // ---------- Opções ----------
        void UpdateAutoPlUi()
        {
            if (PlAutoPlBtn != null) PlAutoPlBtn.Content = T.Get(prefs.AutoPlaylists ? "Playlists por uso: ligadas" : "Playlists por uso: desligadas");
            if (PrefAutoPl != null) PrefAutoPl.IsChecked = prefs.AutoPlaylists;
            void Sub(CheckBox cb, bool value) { if (cb == null) return; cb.IsChecked = value; cb.IsEnabled = prefs.AutoPlaylists; }
            Sub(PrefAutoPlWeek, prefs.AutoPlWeek);
            Sub(PrefAutoPlDay, prefs.AutoPlDay);
            Sub(PrefAutoPlArtists, prefs.AutoPlArtists);
            Sub(PrefAutoPlDiscover, prefs.AutoPlDiscover);
        }

        void SetAutoPlaylists(bool on)
        {
            prefs.AutoPlaylists = on;
            prefs.Save();
            UpdateAutoPlUi();
            RefreshSmartPlaylists();
            Toast(T.Get(on ? "Playlists por uso ligadas" : "Playlists por uso desligadas"));
        }

        void PlAutoPl_Click(object s, RoutedEventArgs e) => SetAutoPlaylists(!prefs.AutoPlaylists);

        void PrefAutoPl_Click(object s, RoutedEventArgs e) => SetAutoPlaylists(((CheckBox)s).IsChecked == true);

        void PrefAutoPlKind_Click(object s, RoutedEventArgs e)
        {
            var cb = (CheckBox)s;
            bool on = cb.IsChecked == true;
            switch (cb.Name)
            {
                case "PrefAutoPlWeek": prefs.AutoPlWeek = on; break;
                case "PrefAutoPlDay": prefs.AutoPlDay = on; break;
                case "PrefAutoPlArtists": prefs.AutoPlArtists = on; break;
                case "PrefAutoPlDiscover": prefs.AutoPlDiscover = on; break;
            }
            prefs.Save();
            RefreshSmartPlaylists();
        }
    }
}
