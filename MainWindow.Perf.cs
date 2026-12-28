using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace AzulGroove
{
    // Medição simples de desempenho, só no log local (%AppData%\AzulGroove\logs): tempo até a janela abrir e uso de memória/CPU
    public partial class MainWindow
    {
        bool perfLogged;
        System.Threading.Timer perfTimer;
        DateTime lastHiddenTrim = DateTime.MinValue;

        [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr hProcess, uint flags);   // 0 = objetos GDI, 1 = objetos USER

        // A cada 10 minutos anota no log memória, threads, handles e objetos gráficos: se algum número só sobe, é vazamento.
        void StartPerfSampler()
        {
            if (perfTimer != null) return;
            perfTimer = new System.Threading.Timer(_ => PerfSample(), null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));
        }

        void PerfSample()
        {
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    p.Refresh();
                    AppLog.Write("Desempenho", "Amostra: memória " + (p.WorkingSet64 / 1048576) + " MB (privada " + (p.PrivateMemorySize64 / 1048576) + " MB, .NET " + (GC.GetTotalMemory(false) / 1048576) + " MB), "
                        + p.Threads.Count + " threads, " + p.HandleCount + " handles, GDI " + GetGuiResources(p.Handle, 0) + ", USER " + GetGuiResources(p.Handle, 1) + ", tocando: " + (isPlaying ? "sim" : "não"));
                }
            }
            catch (Exception ex) { AppLog.Write("Desempenho", "Amostra falhou: " + ex.Message); }
        }

        // Na bandeja a memória volta a crescer devagar: a cada 5 minutos devolve de novo o que sobrou ao Windows
        void TrimWhileHidden()
        {
            if (IsVisible || (DateTime.UtcNow - lastHiddenTrim).TotalMinutes < 5) return;
            lastHiddenTrim = DateTime.UtcNow;
            _ = Task.Run(() => StartupBoost.TrimMemory());
        }

        void LogPerf()
        {
            if (perfLogged) return;
            perfLogged = true;
            try
            {
                StartPerfSampler();
                Process p = Process.GetCurrentProcess();
                double ms = (DateTime.Now - p.StartTime).TotalMilliseconds;
                AppLog.Write("Desempenho", "Janela pronta em " + ms.ToString("0") + " ms (biblioteca: " + lib.Count + " itens, PC fraco: " + (StartupBoost.IsLowEnd ? "sim" : "não") + ")");
                Task.Delay(20000).ContinueWith(_ =>
                {
                    try
                    {
                        p.Refresh();
                        AppLog.Write("Desempenho", "Após 20 s: memória " + (p.WorkingSet64 / 1048576) + " MB (privada " + (p.PrivateMemorySize64 / 1048576) + " MB), "
                            + p.Threads.Count + " threads, CPU gasta " + p.TotalProcessorTime.TotalSeconds.ToString("0.0") + " s");
                    }
                    catch (Exception exc) { AppLog.Write("ERRO Desempenho", exc.Message); }
                });
            }
            catch (Exception ex) { AppLog.Write("Desempenho", "Não foi possível medir: " + ex.Message); }
        }
    }
}
