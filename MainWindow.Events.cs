using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AzulGroove
{
    // Eventos do app para addons programa (v1.12.0): o addon declara "usa": ["eventos"], "eventos": [...] e a ação "evento".
    // O app só manda o evento para quem declarou e só com título, artista, álbum, duração e posição (nunca o caminho do arquivo).
    // Cada evento roda o programa uma vez (como nas outras ações), um de cada vez por addon e sem travar a música.
    public partial class MainWindow
    {
        sealed class EventLane { public Task Last = Task.CompletedTask; public int Pending; }

        readonly Dictionary<string, EventLane> eventLanes = new Dictionary<string, EventLane>();
        Item evLast;                 // faixa já anunciada (null: nada tocando ainda ou a faixa acabou)
        DateTime evTrackAt;          // quando anunciamos a última faixa (para não repetir "retomar" logo no começo dela)

        // A faixa mudou (chamado de UpdateNow). Repetir a mesma faixa depois de "fim" conta de novo.
        void AddonTrackChanged()
        {
            if (cur == null || ReferenceEquals(cur, evLast)) return;
            evLast = cur;
            evTrackAt = DateTime.UtcNow;
            AddonEmit("faixa");
        }

        // Tocar/pausar (chamado de SetPlayState). Só depois de uma faixa anunciada; o começo da faixa não vira "retomar".
        void AddonPlayStateChanged(bool wasPlaying, bool nowPlaying)
        {
            if (wasPlaying == nowPlaying || evLast == null) return;
            if (nowPlaying && (DateTime.UtcNow - evTrackAt).TotalSeconds < 2) return;
            AddonEmit(nowPlaying ? "retomar" : "pausa");
        }

        // A faixa acabou sozinha (chamado quando o player chega ao fim)
        void AddonTrackEnded()
        {
            if (evLast == null) return;
            AddonEmit("fim");
            evLast = null;
        }

        void AddonEmit(string ev)
        {
            try
            {
                List<Addon> targets = AddonStore.All().Where(x => x.State.Enabled && x.IsProgram && x.Has("evento")
                    && x.Manifest.Usa != null && x.Manifest.Usa.Contains("eventos")
                    && x.Manifest.Eventos != null && x.Manifest.Eventos.Contains(ev)).ToList();
                if (targets.Count == 0) return;

                Item it = evLast ?? cur;
                foreach (Addon a in targets)
                {
                    EventLane lane;
                    if (!eventLanes.TryGetValue(a.Manifest.Id, out lane)) eventLanes[a.Manifest.Id] = lane = new EventLane();
                    if (lane.Pending >= 3) continue;   // o programa está lento: não acumula eventos velhos

                    var req = new Dictionary<string, object> { ["acao"] = "evento", ["evento"] = ev };
                    if (it != null)
                    {
                        req["titulo"] = it.Name ?? string.Empty;
                        req["artista"] = it.Artist ?? string.Empty;
                        req["album"] = it.Album ?? string.Empty;
                        req["duracao"] = (int)Math.Round(it.Duration.TotalSeconds);
                        req["posicao"] = (int)(Volatile.Read(ref curTime) / 1000);
                        req["video"] = it.IsVideo;
                    }
                    Addon addon = a;
                    Interlocked.Increment(ref lane.Pending);
                    lane.Last = lane.Last.ContinueWith(async _ =>
                    {
                        try { await AddonRunner.SendEventAsync(addon, req, e => AddonEventLine(addon, e)); }
                        catch (Exception ex) { App.LogError("Evento " + ev + " para " + addon.Manifest.Id, ex); }
                        finally { Interlocked.Decrement(ref lane.Pending); }
                    }, TaskScheduler.Default).Unwrap();
                }
            }
            catch (Exception ex) { App.LogError("Eventos dos addons", ex); }
        }
    }
}
