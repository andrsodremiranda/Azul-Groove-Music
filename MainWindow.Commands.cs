using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Windows;

namespace AzulGroove
{
    // Comandos e avisos que os addons podem dar ao app (v1.12.0).
    //  - "controle": o addon declara a permissão em "usa" e o app só executa comandos da lista fechada AddonPerms.KnownCommands.
    //    Programas dão comandos em resposta a um evento; páginas têm blocos "comando" que só rodam quando o usuário clica.
    //  - "avisos": o programa pode mostrar um aviso curto na tela, também em resposta a um evento.
    // Nada aqui dá acesso a arquivos, ao caminho das músicas, ao teclado ou a outros programas.
    public partial class MainWindow
    {
        readonly Dictionary<string, Queue<DateTime>> addonCmdTimes = new Dictionary<string, Queue<DateTime>>();

        // No máximo 10 comandos/avisos por addon a cada 10 segundos (evita addon que fica pulando música sem parar)
        bool AddonCmdAllowed(string addonId)
        {
            lock (addonCmdTimes)
            {
                if (!addonCmdTimes.TryGetValue(addonId, out Queue<DateTime> q)) addonCmdTimes[addonId] = q = new Queue<DateTime>();
                DateTime now = DateTime.UtcNow;
                while (q.Count > 0 && (now - q.Peek()).TotalSeconds > 10) q.Dequeue();
                if (q.Count >= 10) return false;
                q.Enqueue(now);
                return true;
            }
        }

        // Linha que o programa mandou em resposta a um evento (roda fora da tela principal: o JSON só vale durante a chamada)
        void AddonEventLine(Addon a, JsonElement e)
        {
            try
            {
                if (e.ValueKind != JsonValueKind.Object) return;
                string tipo = JStr(e, "tipo");
                string[] usa = a.Manifest.Usa ?? Array.Empty<string>();
                if (tipo == "comando" && usa.Contains("controle"))
                {
                    string cmd = JStr(e, "comando"), val = JStr(e, "valor");
                    if (!AddonCmdAllowed(a.Manifest.Id)) { AppLog.Write("Addons", a.Manifest.Id + ": comandos demais, ignorado " + cmd); return; }
                    string who = a.Manifest.Nome;
                    Dispatcher.BeginInvoke(new Action(() => RunAddonCommand(who, cmd, val)));
                }
                else if (tipo == "aviso" && usa.Contains("avisos"))
                {
                    string txt = (JStr(e, "texto") ?? string.Empty).Trim();
                    if (txt.Length == 0 || !AddonCmdAllowed(a.Manifest.Id)) return;
                    if (txt.Length > 120) txt = txt.Substring(0, 120);
                    string line = a.Manifest.Nome + ": " + txt;
                    Dispatcher.BeginInvoke(new Action(() => ToastRaw(line)));
                }
            }
            catch (Exception ex) { App.LogError("Comando do addon " + a.Manifest.Id, ex); }
        }

        static string JStr(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v)
                ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null)
                : null;

        static bool JNum(string s, out double n) => double.TryParse((s ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n);

        // Executa um comando da lista fechada. Roda na tela principal. Retorna false se o comando não existe ou o valor é inválido.
        bool RunAddonCommand(string addonName, string cmd, string val)
        {
            try
            {
                if (cmd == null || !AddonPerms.KnownCommands.Contains(cmd)) return false;
                double n = 0;
                switch (cmd)
                {
                    case "alternar": Play_Click(null, null); break;
                    case "tocar": if (!isPlaying) Play_Click(null, null); break;
                    case "pausar": if (isPlaying) Play_Click(null, null); break;
                    case "proxima": Next_Click(null, null); break;
                    case "anterior": Prev_Click(null, null); break;
                    case "mudo": Mute_Click(null, null); break;
                    case "aleatorio": Shuf_Click(null, null); break;
                    case "repetir": Rep_Click(null, null); break;
                    case "mini": ToggleMini(); break;
                    case "favoritar": if (cur != null) ToggleFav(cur); break;
                    case "volume":
                        if (!JNum(val, out n)) return false;
                        muted = false;
                        VolSlider.Value = Math.Max(0, Math.Min(100, n));
                        Toast("Volume " + (int)VolSlider.Value + "%");
                        break;
                    case "pular":
                        if (!JNum(val, out n)) return false;
                        Skip((long)(Math.Max(-300, Math.Min(300, n)) * 1000));
                        break;
                    case "posicao":
                        if (!JNum(val, out n)) return false;
                        SeekPercent((int)Math.Max(0, Math.Min(100, n)));
                        break;
                    case "buscar":
                        if (string.IsNullOrWhiteSpace(val)) return false;
                        RunPageSearch(val.Length > 100 ? val.Substring(0, 100) : val);
                        break;
                }
                AppLog.Write("Addons", (addonName ?? "?") + ": comando " + cmd);
                return true;
            }
            catch (Exception ex) { App.LogError("Comando " + cmd, ex); return false; }
        }
    }
}
