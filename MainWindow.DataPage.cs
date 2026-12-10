using System;
using System.Windows;
using System.Windows.Controls;

namespace AzulGroove
{
    // Página "Seus dados": Histórico, Resumo de uso e Retrospectiva juntos, em abas
    public partial class MainWindow
    {
        int dataTab;   // 0 = Histórico, 1 = Resumo de uso, 2 = Retrospectiva

        void RefreshDataView()
        {
            if (HistoryView == null) return;
            BuildDataTabs();
            ShowDataTab();
        }

        void BuildDataTabs()
        {
            DataTabs.Children.Clear();
            string[] names = { "Histórico", "Resumo de uso", "Retrospectiva" };
            for (int i = 0; i < names.Length; i++)
            {
                int tab = i;
                Button b = BrandedButton(T.Get(names[i]), dataTab == i, dataTab != i);
                b.Padding = new Thickness(20, 8, 20, 8); b.Margin = new Thickness(0, 0, 8, 0);
                b.Click += (s, e) => { if (dataTab == tab) return; dataTab = tab; RefreshDataView(); };
                DataTabs.Children.Add(b);
            }
        }

        void ShowDataTab()
        {
            DataHistPane.Visibility = dataTab == 0 ? Visibility.Visible : Visibility.Collapsed;
            DataStatsPane.Visibility = dataTab == 1 ? Visibility.Visible : Visibility.Collapsed;
            DataRecapPane.Visibility = dataTab == 2 ? Visibility.Visible : Visibility.Collapsed;
            HistClearBtn.Visibility = dataTab == 0 ? Visibility.Visible : Visibility.Collapsed;
            try
            {
                if (dataTab == 0) RefreshHistoryView();
                else if (dataTab == 1)
                {
                    HistSub.Text = T.Get("Mais ouvidas, artistas e horários");
                    DataStatsHost.Children.Clear();
                    DataStatsHost.Children.Add(BuildStatsContent());
                }
                else
                {
                    HistSub.Text = T.Get("Semana, mês e ano: músicas, artistas e hábitos");
                    DataRecapHost.Children.Clear();
                    DataRecapHost.Children.Add(BuildRecapContent());
                }
            }
            catch (Exception ex) { App.LogError("Seus dados", ex); }
        }
    }
}
