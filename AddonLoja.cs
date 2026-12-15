using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AzulGroove
{
    // ============================================================================================
    //  LOJA DE ADDONS (tipo "loja")
    //  Um addon do tipo "loja" não roda programa nenhum: ele só traz uma LISTA de addons. O app mostra a
    //  janela "Loja de addons" (Configurações → Addons → Loja de addons) e cada item se instala com o
    //  mesmo caminho de sempre (AddonInstaller.InstallAsync), ou seja: o app baixa o manifest de verdade,
    //  mostra nome, autor, o que o addon faz e a origem, e só instala depois do seu OK.
    //  A lista pode vir dentro do próprio manifest ("loja.addons"), de um endereço https ("loja.indice",
    //  que dá para atualizar sem lançar o addon de novo) ou dos dois. Veja ADDONS.md.
    // ============================================================================================

    // Um addon da lista (só a vitrine: nome, descrição, de onde instalar). O que vale é o manifest.json dele, lido na hora de instalar.
    sealed class StoreEntry
    {
        public string Id { get; set; }
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public string Autor { get; set; }
        public string Versao { get; set; }            // opcional (1.2.3): permite avisar "Atualização disponível"
        public string Tipo { get; set; }              // opcional: programa, json, temas, idiomas, fila ou loja (só para mostrar o selo)
        public string Repo { get; set; }              // usuario/repositorio do GitHub (o app lê o último release)
        public string Url { get; set; }               // alternativa ao repo: endereço https de um manifest .json
        public string[] Tags { get; set; } = Array.Empty<string>();

        [JsonIgnore] public string Source => !string.IsNullOrEmpty(Repo) ? Repo : Url;   // o que vai para o instalador
    }

    sealed class StoreSpec
    {
        public string Titulo { get; set; }            // nome da loja (opcional, até 60 letras)
        public string Indice { get; set; }            // endereço https de um JSON {"addons":[...]} (opcional)
        public StoreEntry[] Addons { get; set; } = Array.Empty<StoreEntry>();
    }

    sealed class StoreResult
    {
        public List<StoreEntry> Items = new List<StoreEntry>();
        public string Note;      // aviso para mostrar (ex.: sem internet); texto em português, o app traduz
        public bool Error;       // o aviso é de problema
        public bool Remote;      // a lista veio do endereço "indice"
    }

    enum StoreState { Available, Installed, Update }

    static class StoreCatalog
    {
        // O manifest oficial da loja vai dentro do app: o botão "Abrir loja" das Configurações instala por ele quando ainda não há uma loja
        public const string OfficialManifest = """
{
  "id": "loja-addons",
  "nome": "Loja de Addons",
  "versao": "1.0.0",
  "autor": "andrsodremiranda",
  "descricao": "Uma loja dentro do app: veja uma lista de addons e instale com um toque, sem colar link. Em Configurações → Addons aparece o botão Loja de addons.",
  "tipo": "loja",
  "sigla": "LJ",
  "loja": {
    "titulo": "Loja Azul Groove",
    "addons": [
      {
        "id": "youtube",
        "nome": "YouTube",
        "descricao": "Busca músicas no YouTube, YouTube Music e SoundCloud, ouve na hora, baixa áudio (MP3) ou vídeo (MP4), sincroniza playlists e mostra Em alta e sugestões. Usa o yt-dlp e o ffmpeg.",
        "autor": "andrsodremiranda",
        "versao": "1.3.0",
        "tipo": "programa",
        "repo": "jowrerw-ai/azulgroove-addon",
        "tags": [
          "música",
          "vídeo",
          "playlists"
        ]
      }
    ]
  },
  "permissoes": [
    "Só mostra uma lista de addons; não roda nenhum programa",
    "Cada addon da lista ainda mostra o que faz e pede a sua confirmação antes de instalar"
  ]
}
""";

        const int MaxIndexBytes = 512 * 1024;
        const int MaxEntries = 200;
        static readonly string[] Types = { "programa", "json", "temas", "idiomas", "fila", "loja" };
        static readonly Regex RepoRx = new Regex(@"^[A-Za-z0-9_.-]{1,39}/[A-Za-z0-9_.-]{1,100}$", RegexOptions.Compiled);
        static readonly HttpClient http = CreateHttp();

        static HttpClient CreateHttp()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("AzulGrooveMusic-Addons/1.0");
            return c;
        }

        static bool IsHttps(string u) => !string.IsNullOrWhiteSpace(u) && u.Length <= 300 && Uri.TryCreate(u.Trim(), UriKind.Absolute, out Uri x) && x.Scheme == Uri.UriSchemeHttps;

        // "usuario/repo", "https://github.com/usuario/repo" ou ".../repo.git" -> "usuario/repo" (null se não for um repositório válido)
        static string NormalizeRepo(string r)
        {
            if (string.IsNullOrWhiteSpace(r)) return null;
            r = r.Trim();
            foreach (string pre in new[] { "https://github.com/", "https://www.github.com/" })
                if (r.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) { r = r.Substring(pre.Length); break; }
            r = r.TrimEnd('/');
            if (r.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) r = r.Substring(0, r.Length - 4);
            return RepoRx.IsMatch(r) ? r : null;
        }

        static string Cut(string s, int max)
        {
            s = (s ?? string.Empty).Trim();
            return s.Length <= max ? s : s.Substring(0, max).TrimEnd();
        }

        // Confere e arruma uma entrada da lista. Devolve null (e o motivo) se não dá para usar.
        static StoreEntry Clean(StoreEntry e, out string why)
        {
            why = null;
            if (e == null) { why = "entrada vazia"; return null; }
            if (!AddonStore.ValidId(e.Id)) { why = "id inválido"; return null; }
            string nome = Cut(e.Nome, 60);
            if (nome.Length == 0) { why = "falta o nome"; return null; }

            string repo = NormalizeRepo(e.Repo);
            if (!string.IsNullOrWhiteSpace(e.Repo) && repo == null) { why = "repo inválido (use usuario/repositorio)"; return null; }
            string url = IsHttps(e.Url) ? e.Url.Trim() : null;
            if (!string.IsNullOrWhiteSpace(e.Url) && url == null) { why = "url inválida (precisa ser https)"; return null; }
            if (repo == null && url == null) { why = "falta o repo ou a url"; return null; }

            string tipo = (e.Tipo ?? string.Empty).Trim().ToLowerInvariant();
            if (!Types.Contains(tipo)) tipo = string.Empty;
            string ver = !string.IsNullOrWhiteSpace(e.Versao) && Version.TryParse(e.Versao.Trim(), out _) ? e.Versao.Trim() : null;
            string[] tags = (e.Tags ?? Array.Empty<string>()).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => Cut(t, 20)).Take(5).ToArray();

            return new StoreEntry
            {
                Id = e.Id, Nome = nome, Descricao = Cut(e.Descricao, 300), Autor = Cut(e.Autor, 60),
                Versao = ver, Tipo = tipo, Repo = repo, Url = repo == null ? url : null, Tags = tags
            };
        }

        // Chamado na instalação do addon de loja: se o manifest tem erro, a instalação nem começa
        public static void ValidateSpec(AddonManifest m)
        {
            StoreSpec s = m.Loja;
            if (s == null) throw new InvalidOperationException("Addon de loja: falta o campo \"loja\".");
            if (s.Titulo != null && s.Titulo.Length > 60) throw new InvalidOperationException("O título da loja pode ter até 60 letras.");
            bool hasIndex = !string.IsNullOrWhiteSpace(s.Indice);
            if (hasIndex && !IsHttps(s.Indice)) throw new InvalidOperationException("O endereço \"loja.indice\" precisa ser um link https.");
            int n = s.Addons?.Length ?? 0;
            if (n == 0 && !hasIndex) throw new InvalidOperationException("Addon de loja: coloque pelo menos um addon em \"loja.addons\" ou um endereço em \"loja.indice\".");
            if (n > MaxEntries) throw new InvalidOperationException("A loja tem addons demais no manifest (o máximo é " + MaxEntries + ").");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (StoreEntry e in s.Addons ?? Array.Empty<StoreEntry>())
            {
                StoreEntry c = Clean(e, out string why);
                if (c == null) throw new InvalidOperationException("Um addon da loja é inválido (" + why + ")" + (!string.IsNullOrEmpty(e?.Id) ? ": " + e.Id : string.Empty) + ".");
                if (!ids.Add(c.Id)) throw new InvalidOperationException("O addon \"" + c.Id + "\" aparece mais de uma vez na loja.");
            }
        }

        // A lista que veio dentro do manifest (funciona offline)
        public static List<StoreEntry> Embedded(Addon store)
        {
            var list = new List<StoreEntry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (StoreEntry e in store?.Manifest?.Loja?.Addons ?? Array.Empty<StoreEntry>())
            {
                StoreEntry c = Clean(e, out _);
                if (c != null && ids.Add(c.Id)) list.Add(c);
            }
            return list;
        }

        static List<StoreEntry> ParseIndex(string text)
        {
            string t = (text ?? string.Empty).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            StoreEntry[] raw = t.StartsWith("[", StringComparison.Ordinal)
                ? JsonSerializer.Deserialize<StoreEntry[]>(t, AddonStore.Json)
                : JsonSerializer.Deserialize<StoreSpec>(t, AddonStore.Json)?.Addons;
            var list = new List<StoreEntry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (StoreEntry e in (raw ?? Array.Empty<StoreEntry>()).Take(MaxEntries))
            {
                StoreEntry c = Clean(e, out string why);
                if (c == null) { AppLog.Write("Loja", "Entrada ignorada: " + why); continue; }
                if (ids.Add(c.Id)) list.Add(c);
            }
            return list;
        }

        static async Task<string> FetchTextAsync(string url, CancellationToken ct)
        {
            using (HttpResponseMessage r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                r.EnsureSuccessStatusCode();
                if (r.Content.Headers.ContentLength > MaxIndexBytes) throw new InvalidOperationException("A lista da loja é grande demais.");
                string text = await r.Content.ReadAsStringAsync(ct);
                if (text.Length > MaxIndexBytes) throw new InvalidOperationException("A lista da loja é grande demais.");
                return text;
            }
        }

        // Lista da loja: a do endereço "indice" (se tiver e der certo), senão a última que deu certo, senão a do manifest
        public static async Task<StoreResult> LoadAsync(Addon store, CancellationToken ct)
        {
            var res = new StoreResult();
            string idx = store.Manifest.Loja?.Indice?.Trim();
            if (!string.IsNullOrEmpty(idx) && IsHttps(idx))
            {
                string cachePath = Path.Combine(store.Dir, "indice.cache.json");
                try
                {
                    string text = await FetchTextAsync(idx, ct);
                    List<StoreEntry> remote = ParseIndex(text);
                    if (remote.Count > 0)
                    {
                        res.Items = remote; res.Remote = true;
                        try { File.WriteAllText(cachePath, text); } catch (Exception ex) { AppLog.Write("Loja", "Não foi possível guardar a lista: " + ex.Message); }
                        return res;
                    }
                    res.Note = "A lista da loja veio vazia; mostrando a lista que veio com o addon.";
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    AppLog.Write("Loja", "Não foi possível baixar a lista: " + ex.Message);
                    res.Error = true;
                    try
                    {
                        if (File.Exists(cachePath))
                        {
                            List<StoreEntry> cached = ParseIndex(File.ReadAllText(cachePath));
                            if (cached.Count > 0) { res.Items = cached; res.Note = "Sem conexão com a loja; mostrando a última lista salva."; return res; }
                        }
                    }
                    catch (Exception ex2) { AppLog.Write("Loja", "Lista salva ilegível: " + ex2.Message); }
                    res.Note = "Não consegui atualizar a lista; mostrando a que veio com o addon.";
                }
            }
            res.Items = Embedded(store);
            return res;
        }

        // Já instalado? Tem versão nova na loja?
        public static StoreState StateOf(StoreEntry e)
        {
            Addon a = AddonStore.Find(e.Id);
            if (a == null) return StoreState.Available;
            if (Version.TryParse(e.Versao, out Version novo) && Version.TryParse(a.Manifest.Versao, out Version atual) && novo > atual) return StoreState.Update;
            return StoreState.Installed;
        }
    }
}
