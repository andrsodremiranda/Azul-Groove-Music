using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace AzulGroove
{
    public partial class MainWindow
    {
        // Aba Recomendados: suas curtidas + coisas da própria biblioteca (mais ouvidas, faz tempo que não ouve, ainda não ouvidas)
        void RefreshRecsView()
        {
            if (RecsView == null) return;
            try
            {
                RefreshLikedCards();
                var rnd = new Random();
                var songs = lib.Where(i => i != null && !i.IsVideo && !i.IsStream && !string.IsNullOrEmpty(i.FilePath)).ToList();
                long monthAgo = DateTime.UtcNow.AddDays(-30).Ticks;
                var top = songs.Where(i => plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count > 0)
                               .OrderByDescending(i => plays[i.FilePath].Count).ThenByDescending(i => plays[i.FilePath].LastTicks).Take(12).ToList();
                var topSet = new HashSet<Item>(top);
                var old = songs.Where(i => !topSet.Contains(i) && plays.TryGetValue(i.FilePath, out PlayStat st) && st.Count >= 2 && st.LastTicks < monthAgo)
                               .OrderBy(_ => rnd.Next()).Take(12).ToList();
                var fresh = songs.Where(i => !plays.ContainsKey(i.FilePath)).OrderBy(_ => rnd.Next()).Take(12).ToList();
                RecsTopList.ItemsSource = top; RecsTopPanel.Visibility = top.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                RecsOldList.ItemsSource = old; RecsOldPanel.Visibility = old.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                RecsNewList.ItemsSource = fresh; RecsNewPanel.Visibility = fresh.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                AddonRecsUpdate();   // seções dos addons (ex.: "Em alta agora")
            }
            catch (Exception ex) { App.LogError("Recomendados", ex); }
        }
    }
}
