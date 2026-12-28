using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AzulGroove
{
    // ============================================================================================
    //  ADDONS (v1.0.9): fontes de música que ficam FORA do app, no estilo dos addons do Stremio.
    //  Um addon é um repositório do GitHub com um release que tem "manifest.json" (e, se for
    //  "programa", o .exe). Veja ADDONS.md para o protocolo completo.
    // ============================================================================================

    // Como achar a lista de resultados e os campos numa resposta JSON (addons do tipo "json")
    sealed class JsonSearchSpec
    {
        public string Url { get; set; }                         // ex.: https://exemplo.com/api/buscar?q={q}
        public string Itens { get; set; }                       // caminho até a lista, ex.: "data.results" (vazio = a resposta já é a lista)
        public Dictionary<string, string> Campos { get; set; }  // id, titulo, artista, duracao, capa, url -> caminho dentro de cada item
    }

    // Seção que o addon pede para o app mostrar (ex.: "Em alta agora" em Recomendados)
    sealed class CatalogSpec
    {
        public string Id { get; set; }
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public string[] Onde { get; set; } = Array.Empty<string>();   // "inicio" e/ou "recomendados"
        public bool Personalizado { get; set; }                       // o app envia os artistas que você mais ouve (só depois de você clicar em Atualizar)
    }

    // Página de importar por link (ex.: sincronizar playlists) que o addon pede para o app mostrar no menu
    sealed class ImportSpec
    {
        public string Nome { get; set; }     // texto do item no menu lateral
        public string Titulo { get; set; }   // título da página
        public string Dica { get; set; }     // frase embaixo do título
        public bool Video { get; set; }      // oferece também vídeo (MP4)
    }

    // Um valor que o usuário pode escolher numa opção (ex.: valor "soundcloud", nome "SoundCloud")
    sealed class OptionValue
    {
        public string Valor { get; set; }
        public string Nome { get; set; }
    }

    // Opção do addon que o usuário escolhe em Addons (ex.: "fonte" de busca). O app guarda a escolha e manda para o addon, em todo pedido, no campo "config".
    sealed class OptionSpec
    {
        public string Id { get; set; }
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public string Padrao { get; set; }       // numa opção "multipla": os valores ligados de início, separados por vírgula
        public string Tipo { get; set; }         // "escolha" (uma só, padrão) ou "multipla" (várias ligadas ao mesmo tempo)
        public bool Biblioteca { get; set; }     // também aparece na busca da biblioteca e em Configurações → Fontes e sugestões
        public OptionValue[] Valores { get; set; } = Array.Empty<OptionValue>();
    }

    // Plataforma que o addon pode entregar, reconhecida pelo endereço da faixa: muda o nome, a sigla e o botão Vídeo daquele resultado
    sealed class PlatformSpec
    {
        public string Host { get; set; }    // ex.: soundcloud.com (vale também para subdomínios)
        public string Nome { get; set; }
        public string Sigla { get; set; }
        public bool? Video { get; set; }    // vazio = igual ao addon
    }

    // Tema de cores (addons do tipo "temas"): só muda as cores do app
    sealed class ThemeSpec
    {
        public string Id { get; set; }
        public string Nome { get; set; }
        public string Cor1 { get; set; }      // destaque principal (#RRGGBB)
        public string Cor2 { get; set; }      // destaque claro (#RRGGBB)
        public string Fundo { get; set; }     // opcional: dá o tom (matiz e saturação) do fundo; sem ele vale a cor1
        public double? Escuro { get; set; }   // opcional, 0,2 a 1: menor = fundo mais escuro (1 = fundo normal)
    }

    // Idioma da interface (addons do tipo "idiomas"): só traduz os textos do app
    sealed class LanguageSpec
    {
        public string Codigo { get; set; }      // fr, de, it... (2 a 3 letras minúsculas, opcionalmente com região, ex.: es-mx)
        public string Nome { get; set; }        // nome mostrado no botão de idioma (ex.: Français)
        public int Versao { get; set; }         // inteiro; suba a cada correção (vale a maior versão entre o app, o GitHub e o addon)
        public Dictionary<string, string> Textos { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);   // "texto em português": "tradução"
    }

    // Páginas declarativas (addons do tipo "pagina"): o addon descreve a página em JSON e o app desenha
    sealed class PageItem
    {
        public string Titulo { get; set; }
        public string Texto { get; set; }
        public string Link { get; set; }                        // abre no navegador (permissão "links")
        public string Buscar { get; set; }                      // procura essa frase no app
    }

    sealed class PageBlock
    {
        public string Tipo { get; set; }                        // titulo, texto, separador, link, buscar, lista, comando
        public string Texto { get; set; }
        public string Link { get; set; }                        // link: endereço https
        public string Buscar { get; set; }                      // buscar: o que procurar
        public string Comando { get; set; }                     // comando: o que o app faz ao clicar (permissão "controle"); veja AddonPerms.KnownCommands
        public string Valor { get; set; }                       // comando: valor do comando (volume, pular, posicao, buscar)
        public string Fonte { get; set; }                       // lista: link https de um JSON com os itens (permissão "internet")
        public string Caminho { get; set; }                     // lista: onde está a lista dentro do JSON (ex.: "dados.itens")
        public PageItem[] Itens { get; set; } = Array.Empty<PageItem>();   // lista fixa
    }

    sealed class PageSpec
    {
        public string Titulo { get; set; }
        public PageBlock[] Blocos { get; set; } = Array.Empty<PageBlock>();
    }

    // Permissões que um addon pode declarar em "usa". O app só libera o que o addon declarou e mostra tudo isso antes de instalar
    static class AddonPerms
    {
        public static readonly string[] Known = { "eventos", "internet", "links", "controle", "avisos" };
        // Comandos que um addon com a permissão "controle" pode dar ao app (programa: resposta a um evento; página: bloco "comando")
        public static readonly string[] KnownCommands = { "tocar", "pausar", "alternar", "proxima", "anterior", "volume", "mudo", "pular", "posicao", "aleatorio", "repetir", "favoritar", "buscar", "mini" };
        // Comandos que precisam de "valor": volume (0-100), pular (segundos, -300 a 300), posicao (0-100) e buscar (texto)
        public static bool NeedsValue(string c) => c == "volume" || c == "pular" || c == "posicao" || c == "buscar";
        public static readonly string[] KnownEvents = { "faixa", "pausa", "retomar", "fim" };

        public static string Describe(string p)
        {
            switch (p)
            {
                case "eventos": return T.Get("Recebe do app o que você está ouvindo (título, artista, álbum e tempo) quando a música muda, pausa, retoma ou termina");
                case "internet": return T.Get("A página dele baixa listas de endereços https");
                case "links": return T.Get("Pode abrir links no seu navegador (só quando você clica)");
                case "controle": return T.Get("Pode controlar o player e o app: tocar, pausar, trocar de música, volume, pular, favoritar e buscar");
                case "avisos": return T.Get("Pode mostrar avisos curtos na tela do app");
                default: return p;
            }
        }
    }

    // Loja de addons (addons do tipo "loja"): só traz uma lista de addons para instalar com um toque
    sealed class StoreEntry
    {
        public string Id { get; set; }
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public string Autor { get; set; }
        public string Versao { get; set; }
        public string Tipo { get; set; }
        public string Repo { get; set; }                        // usuario/repositorio (último release)
        public string Url { get; set; }                         // alternativa: link https de um manifest.json (não vale para programa)
        public string[] Tags { get; set; } = Array.Empty<string>();
    }

    sealed class StoreSpec
    {
        public string Titulo { get; set; }
        public string Indice { get; set; }                      // link https de um JSON com a lista (opcional)
        public StoreEntry[] Addons { get; set; } = Array.Empty<StoreEntry>();
    }

    sealed class AddonManifest
    {
        public string Id { get; set; }
        public string Nome { get; set; }
        public string Versao { get; set; }
        public string Autor { get; set; }
        public string Descricao { get; set; }
        public string Tipo { get; set; }                        // "programa", "json", "temas", "idiomas" ou "fila"
        public string Executavel { get; set; }                  // programa: nome do .exe anexado ao release
        public string[] Argumentos { get; set; } = Array.Empty<string>();
        public string[] Acoes { get; set; } = Array.Empty<string>();   // buscar, resolver, baixar, preparar
        public string Sigla { get; set; }                       // 2 a 3 letras mostradas quando o resultado não tem capa
        public string Capa { get; set; }                        // foto/capa do addon no cartão: "data:image/png;base64,..." (png, jpeg ou webp; até ~150 KB, de preferência 256x256)
        public bool Video { get; set; }                         // o addon sabe baixar vídeo (mostra o botão Vídeo)
        public string[] Permissoes { get; set; } = Array.Empty<string>();   // frases curtas mostradas antes de instalar
        public JsonSearchSpec Buscar { get; set; }              // só no tipo "json"
        public CatalogSpec[] Catalogos { get; set; } = Array.Empty<CatalogSpec>();   // seções em Início/Recomendados (programa, ação "catalogo")
        public ImportSpec Importar { get; set; }                // página de importar playlists/links (programa, ações "importar" e "testar")
        public OptionSpec[] Opcoes { get; set; } = Array.Empty<OptionSpec>();             // opções escolhidas em Addons (ex.: fonte de busca), enviadas no campo "config" (programa)
        public PlatformSpec[] Plataformas { get; set; } = Array.Empty<PlatformSpec>();    // nomes/siglas por endereço, quando o addon entrega faixas de mais de uma plataforma (programa)
        public ThemeSpec[] Temas { get; set; } = Array.Empty<ThemeSpec>();                // temas de cores (tipo "temas")
        public LanguageSpec[] Idiomas { get; set; } = Array.Empty<LanguageSpec>();        // idiomas da interface (tipo "idiomas")
        public string[] Usa { get; set; } = Array.Empty<string>();                        // permissões que o addon pede: "eventos", "internet", "links", "controle", "avisos"
        public string[] Eventos { get; set; } = Array.Empty<string>();                    // programa: eventos que quer receber (faixa, pausa, retomar, fim); ação "evento" e permissão "eventos"
        public string AppMin { get; set; }                                                // versão mínima do app (ex.: "1.12.0")
        public PageSpec Pagina { get; set; }                                              // página do addon (tipo "pagina")
        public StoreSpec Loja { get; set; }                                               // lista de addons da loja (tipo "loja")
    }

    sealed class AddonState
    {
        public bool Enabled { get; set; } = true;
        public string Repo { get; set; }                        // "usuario/repositorio" (vazio = veio de JSON colado)
        public string Sha256 { get; set; }                      // hash do programa instalado
        public string Installed { get; set; }                   // data da instalação (ISO)
        public bool PersonalOk { get; set; }                    // você já clicou em Atualizar numa seção personalizada (autoriza enviar seus artistas ao addon)
        public Dictionary<string, string> Config { get; set; }  // opções escolhidas (id da opção -> valor)
    }

    sealed class AddonResult
    {
        public string Id, Titulo, Artista, Duracao, Capa, Url;
    }

    sealed class Addon
    {
        public AddonManifest Manifest;
        public AddonState State;
        public string Dir;
        public bool IsProgram => string.Equals(Manifest.Tipo, "programa", StringComparison.OrdinalIgnoreCase);
        public bool IsTheme => string.Equals(Manifest.Tipo, "temas", StringComparison.OrdinalIgnoreCase);
        public bool IsLanguage => string.Equals(Manifest.Tipo, "idiomas", StringComparison.OrdinalIgnoreCase);
        public bool IsQueue => string.Equals(Manifest.Tipo, "fila", StringComparison.OrdinalIgnoreCase);
        public bool IsPage => string.Equals(Manifest.Tipo, "pagina", StringComparison.OrdinalIgnoreCase);
        public bool IsStore => string.Equals(Manifest.Tipo, "loja", StringComparison.OrdinalIgnoreCase);
        public bool HasCatalogs => IsProgram && Has("catalogo") && Manifest.Catalogos != null && Manifest.Catalogos.Length > 0;
        public bool CanImport => IsProgram && Has("importar") && Manifest.Importar != null;
        public bool HasOptions => (IsProgram || IsQueue) && Manifest.Opcoes != null && Manifest.Opcoes.Length > 0;

        public static bool IsMulti(OptionSpec o) => string.Equals(o.Tipo, "multipla", StringComparison.OrdinalIgnoreCase);

        // Valores ligados de uma opção "multipla", na ordem do manifest (nunca vazio: sem escolha válida, vale o padrão)
        public List<string> OptList(OptionSpec o)
        {
            string raw = State.Config != null && State.Config.TryGetValue(o.Id, out string saved) ? saved : o.Padrao;
            List<string> chosen = PickValid(o, raw);
            return chosen.Count > 0 ? chosen : PickValid(o, o.Padrao);
        }

        static List<string> PickValid(OptionSpec o, string raw)
        {
            var set = new HashSet<string>((raw ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()), StringComparer.Ordinal);
            return (o.Valores ?? Array.Empty<OptionValue>()).Where(x => x != null && set.Contains(x.Valor)).Select(x => x.Valor).ToList();
        }

        // Valor escolhido de uma opção (ou o padrão do manifest, se não escolheu ou se o valor não existe mais)
        public string Opt(OptionSpec o)
        {
            if (IsMulti(o)) return string.Join(",", OptList(o));
            string v;
            if (State.Config != null && State.Config.TryGetValue(o.Id, out v) && o.Valores != null && o.Valores.Any(x => x != null && x.Valor == v)) return v;
            return o.Padrao;
        }

        // Todas as opções com o valor em uso: é o que vai no campo "config" de cada pedido
        public Dictionary<string, string> ResolvedConfig()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (Manifest.Opcoes != null)
                foreach (OptionSpec o in Manifest.Opcoes)
                    if (o != null && !string.IsNullOrEmpty(o.Id)) d[o.Id] = Opt(o);
            return d;
        }

        // Plataforma da faixa, pelo endereço (null = a do próprio addon)
        public PlatformSpec PlatformFor(string url)
        {
            if (Manifest.Plataformas == null || string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri u)) return null;
            string h = u.Host.ToLowerInvariant();
            return Manifest.Plataformas.FirstOrDefault(p =>
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Host)) return false;
                string ph = p.Host.Trim().ToLowerInvariant();
                return h == ph || h.EndsWith("." + ph, StringComparison.Ordinal);
            });
        }

        // Nome mostrado em "Buscando em ...": a fonte escolhida na opção "fonte" ou, sem ela, o nome do addon
        public string SearchName()
        {
            OptionSpec o = Manifest.Opcoes?.FirstOrDefault(x => x != null && (x.Id == "fonte" || x.Id == "fontes"));
            if (o == null) return Manifest.Nome;
            if (IsMulti(o))
            {
                List<string> names = OptList(o).Select(val => o.Valores.First(x => x != null && x.Valor == val).Nome).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
                if (names.Count == 0) return Manifest.Nome;
                return names.Count <= 3 ? string.Join(" + ", names) : names.Count + " fontes";
            }
            string cur = Opt(o);
            OptionValue v = o.Valores?.FirstOrDefault(x => x != null && x.Valor == cur);
            return string.IsNullOrWhiteSpace(v?.Nome) ? Manifest.Nome : v.Nome;
        }

        public bool Has(string acao)
        {
            if (IsTheme || IsLanguage || IsQueue || IsStore || IsPage) return false;   // tema só muda cores, idioma só traduz textos, fila só traz opções, loja e página só mostram telas: não buscam, não resolvem, não baixam
            if (!IsProgram) return acao == "buscar" ? Manifest.Buscar != null : acao == "resolver" || acao == "baixar";
            return Manifest.Acoes != null && Manifest.Acoes.Any(a => string.Equals(a, acao, StringComparison.OrdinalIgnoreCase));
        }
    }

    static class AddonStore
    {
        public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "addons");
        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, WriteIndented = true
        };
        static readonly Regex IdRx = new Regex(@"^[a-z0-9][a-z0-9-]{1,39}$", RegexOptions.Compiled);
        static readonly object gate = new object();
        static List<Addon> cache;

        public static bool ValidId(string id) => id != null && IdRx.IsMatch(id);

        public static IReadOnlyList<Addon> All()
        {
            lock (gate)
            {
                if (cache == null) Load();
                return cache.ToList();
            }
        }

        public static void Reload() { lock (gate) { cache = null; } }

        static void Load()
        {
            var list = new List<Addon>();
            try
            {
                if (Directory.Exists(Root))
                    foreach (string dir in Directory.GetDirectories(Root))
                    {
                        try
                        {
                            string mf = Path.Combine(dir, "manifest.json");
                            if (!File.Exists(mf)) continue;
                            var m = JsonSerializer.Deserialize<AddonManifest>(File.ReadAllText(mf), Json);
                            if (m == null || !ValidId(m.Id) || !string.Equals(m.Id, Path.GetFileName(dir), StringComparison.Ordinal)) continue;
                            var st = new AddonState();
                            string sf = Path.Combine(dir, "addon.json");
                            if (File.Exists(sf)) st = JsonSerializer.Deserialize<AddonState>(File.ReadAllText(sf), Json) ?? st;
                            list.Add(new Addon { Manifest = m, State = st, Dir = dir });
                        }
                        catch (Exception ex) { AppLog.Write("Addons", "Addon ignorado em " + dir + ": " + ex.Message); }
                    }
            }
            catch (Exception ex) { AppLog.Write("Addons", "Não foi possível listar os addons: " + ex.Message); }
            cache = list.OrderBy(a => a.Manifest.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static Addon Find(string id) => All().FirstOrDefault(a => string.Equals(a.Manifest.Id, id, StringComparison.Ordinal));

        public static List<Addon> Enabled(string acao) => All().Where(a => a.State.Enabled && a.Has(acao)).ToList();

        // Seções de catálogo dos addons ligados para um lugar do app ("inicio" ou "recomendados")
        public static List<(Addon Addon, CatalogSpec Spec)> CatalogsFor(string onde)
        {
            var res = new List<(Addon, CatalogSpec)>();
            foreach (Addon a in All().Where(x => x.State.Enabled && x.HasCatalogs))
                foreach (CatalogSpec c in a.Manifest.Catalogos)
                    if (c.Onde != null && c.Onde.Contains(onde)) res.Add((a, c));
            return res;
        }

        // Temas de cores dos addons ligados do tipo "temas"
        public static List<(Addon Addon, ThemeSpec Theme)> Themes()
        {
            var res = new List<(Addon, ThemeSpec)>();
            foreach (Addon a in All().Where(x => x.State.Enabled && x.IsTheme))
                foreach (ThemeSpec t in a.Manifest.Temas ?? Array.Empty<ThemeSpec>())
                    if (t != null) res.Add((a, t));
            return res;
        }

        // Idiomas da interface dos addons ligados do tipo "idiomas"
        public static List<(Addon Addon, LanguageSpec Language)> Languages()
        {
            var res = new List<(Addon, LanguageSpec)>();
            foreach (Addon a in All().Where(x => x.State.Enabled && x.IsLanguage))
                foreach (LanguageSpec l in a.Manifest.Idiomas ?? Array.Empty<LanguageSpec>())
                    if (l != null && !string.IsNullOrWhiteSpace(l.Codigo)) res.Add((a, l));
            return res;
        }

        // Muda quando um addon de idiomas entra, sai, liga, desliga ou é atualizado (o app só refaz a tradução da tela nesse caso)
        public static string LanguageSignature() =>
            string.Join("|", Languages().Select(x => x.Addon.Manifest.Id + "@" + x.Addon.Manifest.Versao + ":" + x.Language.Codigo + ":" + x.Language.Versao));

        // Addon que oferece a página de importar (o primeiro ligado)
        public static Addon ImportAddon() => All().FirstOrDefault(a => a.State.Enabled && a.CanImport);

        public static void Save(Addon a)
        {
            Directory.CreateDirectory(a.Dir);
            File.WriteAllText(Path.Combine(a.Dir, "addon.json"), JsonSerializer.Serialize(a.State, Json));
        }

        public static void Remove(Addon a)
        {
            try { if (Directory.Exists(a.Dir)) Directory.Delete(a.Dir, true); }
            finally { Reload(); }
        }

        // "ad:youtube" -> addon
        public static Addon FromSource(string source) => source != null && source.StartsWith("ad:", StringComparison.Ordinal) ? Find(source.Substring(3)) : null;   // o YtResult já converte "yt"/"sc" antigos em "ad:youtube"/"ad:soundcloud"
        public static string LabelFor(string source, string url = null)
        {
            Addon a = FromSource(source);
            PlatformSpec p = a?.PlatformFor(url);
            if (p != null && !string.IsNullOrWhiteSpace(p.Nome)) return p.Nome.Trim();
            return a?.Manifest.Nome ?? (source ?? "Addon");
        }
        public static string SiglaFor(string source, string url = null)
        {
            Addon a = FromSource(source);
            string s = a?.PlatformFor(url)?.Sigla;
            if (string.IsNullOrWhiteSpace(s)) s = a?.Manifest.Sigla;
            if (string.IsNullOrWhiteSpace(s)) s = a?.Manifest.Nome;
            if (string.IsNullOrWhiteSpace(s)) return "AD";
            s = s.Trim();
            return (s.Length > 3 ? s.Substring(0, 3) : s).ToUpperInvariant();
        }
        // O botão Vídeo vale para o addon, a não ser que a plataforma da faixa diga o contrário
        public static bool VideoFor(string source, string url = null)
        {
            Addon a = FromSource(source);
            if (a == null) return false;
            bool? pv = a.PlatformFor(url)?.Video;
            return pv ?? a.Manifest.Video;
        }

        // Entra na chave do cache da busca: se os addons ligados mudam, o cache de antes não vale
        public static string SearchKey()
        {
            var on = Enabled("buscar");
            return on.Count == 0 ? string.Empty : "|ad:" + string.Join(",", on.Select(a => a.Manifest.Id + "@" + a.Manifest.Versao + CfgKey(a)));
        }

        // A fonte de busca escolhida também vale na chave: trocar de plataforma não pode mostrar o cache da outra
        static string CfgKey(Addon a)
        {
            var c = a.ResolvedConfig();
            return c.Count == 0 ? string.Empty : ":" + string.Join(";", c.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value));
        }
    }

    sealed class AddonInstallOutcome
    {
        public Addon Addon;
        public bool Changed;
        public string Message;
    }

    // Instalar/atualizar: link do GitHub (usuario/repo), endereço de um .json ou o próprio JSON colado
    static class AddonInstaller
    {
        const long MaxManifestBytes = 256 * 1024;
        const long MaxProgramBytes = 300L * 1024 * 1024;
        static readonly HttpClient api = Create(TimeSpan.FromSeconds(30), true);
        static readonly HttpClient dl = Create(TimeSpan.FromMinutes(15), false);
        static readonly Regex RepoRx = new Regex(@"^(?:https?://(?:www\.)?github\.com/)?([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+?)(?:\.git)?(?:[/?#].*)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex CatIdRx = new Regex(@"^[a-z0-9-]{1,30}$", RegexOptions.Compiled);
        static readonly Regex ExeRx = new Regex(@"^[A-Za-z0-9._-]{1,80}\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static HttpClient Create(TimeSpan timeout, bool json)
        {
            var c = new HttpClient { Timeout = timeout };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("AzulGrooveMusic-Addons/1.0");
            if (json) c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return c;
        }

        sealed class Release { public string Tag; public Dictionary<string, (string Url, string Sha)> Assets = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase); }

        // O GitHub limita as consultas sem login a 60 por hora por internet. Por isso: guarda a última resposta (com ETag: "304 não mudou" não conta no limite),
        // lembra por 2 minutos na memória e, se o limite estourar, usa a resposta guardada ou avisa a hora em que volta.
        static readonly Dictionary<string, (DateTime At, string Body)> relMemory = new Dictionary<string, (DateTime, string)>(StringComparer.OrdinalIgnoreCase);

        static string RelCachePath(string repo, string ext) =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "release-cache", repo.Replace('/', '_') + ext);

        // Opcional: um token do GitHub (variável de ambiente GITHUB_TOKEN ou arquivo %AppData%\AzulGroove\github-token.txt) sobe o limite para 5000 por hora
        static string GitHubToken()
        {
            try
            {
                string t = Environment.GetEnvironmentVariable("AZULGROOVE_GITHUB_TOKEN") ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN");
                if (string.IsNullOrWhiteSpace(t))
                {
                    string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "github-token.txt");
                    if (File.Exists(f)) t = File.ReadAllText(f);
                }
                t = t?.Trim();
                return string.IsNullOrEmpty(t) || t.Length > 255 || t.Any(char.IsWhiteSpace) ? null : t;
            }
            catch (Exception ex) { AppLog.Write("ERRO Addons", "Ler token do GitHub: " + ex.Message); return null; }
        }

        static async Task<Release> FetchReleaseAsync(string repo, CancellationToken ct)
        {
            string body = null;
            lock (relMemory) { if (relMemory.TryGetValue(repo, out var m) && DateTime.UtcNow - m.At < TimeSpan.FromMinutes(2)) body = m.Body; }

            if (body == null)
            {
                string bodyFile = RelCachePath(repo, ".json"), etagFile = RelCachePath(repo, ".etag");
                string cachedBody = null, etag = null;
                try { if (File.Exists(bodyFile) && File.Exists(etagFile)) { cachedBody = File.ReadAllText(bodyFile, Encoding.UTF8); etag = File.ReadAllText(etagFile).Trim(); } }
                catch (Exception ex) { AppLog.Write("ERRO Addons", "Ler cache do release: " + ex.Message); cachedBody = null; etag = null; }

                using (var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + repo + "/releases/latest"))
                {
                    if (cachedBody != null && !string.IsNullOrEmpty(etag)) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
                    string token = GitHubToken();
                    if (token != null) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                    using (HttpResponseMessage r = await api.SendAsync(req, ct))
                    {
                        if (r.StatusCode == HttpStatusCode.NotModified && cachedBody != null) body = cachedBody;
                        else if (r.StatusCode == HttpStatusCode.NotFound)
                            throw new InvalidOperationException("Não achei nenhum release em github.com/" + repo + " (o repositório não existe ou ainda não publicou um release).");
                        else if (r.StatusCode == HttpStatusCode.Forbidden || (int)r.StatusCode == 429)
                        {
                            DateTime? reset = null;
                            if (r.Headers.TryGetValues("x-ratelimit-reset", out IEnumerable<string> vals) && long.TryParse(vals.FirstOrDefault(), out long epoch))
                                reset = DateTimeOffset.FromUnixTimeSeconds(epoch).LocalDateTime;
                            AppLog.Write("ERRO Addons", repo + ": limite de consultas do GitHub" + (reset.HasValue ? " (volta às " + reset.Value.ToString("HH:mm") + ")" : "") + (cachedBody != null ? "; usando a última resposta guardada" : ""));
                            if (cachedBody == null)
                                throw new InvalidOperationException("O GitHub limitou as consultas (muitas em pouco tempo)." + (reset.HasValue ? " Tente de novo depois das " + reset.Value.ToString("HH:mm") + "." : " Tente de novo em alguns minutos.")
                                    + " Dica: um token do GitHub no arquivo %AppData%\\AzulGroove\\github-token.txt sobe o limite de 60 para 5000 por hora.");
                            body = cachedBody;
                        }
                        else
                        {
                            r.EnsureSuccessStatusCode();
                            body = await r.Content.ReadAsStringAsync(ct);
                            try
                            {
                                string tag = r.Headers.ETag?.ToString();
                                Directory.CreateDirectory(Path.GetDirectoryName(bodyFile));
                                if (!string.IsNullOrEmpty(tag)) { File.WriteAllText(bodyFile, body, new UTF8Encoding(false)); File.WriteAllText(etagFile, tag); }
                            }
                            catch (Exception ex) { AppLog.Write("ERRO Addons", "Guardar cache do release: " + ex.Message); }
                        }
                    }
                }
                lock (relMemory) relMemory[repo] = (DateTime.UtcNow, body);
            }

            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                var rel = new Release();
                JsonElement root = doc.RootElement;
                rel.Tag = root.TryGetProperty("tag_name", out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement a in assets.EnumerateArray())
                    {
                        string name = a.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                        string url = a.TryGetProperty("browser_download_url", out JsonElement u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                        string digest = a.TryGetProperty("digest", out JsonElement d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                        string sha = digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest.Substring(7) : null;
                        if (name != null && url != null) rel.Assets[name] = (url, sha);
                    }
                return rel;
            }
        }

        // Para a loja: baixa o texto de um link https (limite de tamanho igual ao do manifest)
        public static Task<string> FetchTextAsync(string url, CancellationToken ct)
        {
            if (!(Uri.TryCreate(url, UriKind.Absolute, out Uri u) && u.Scheme == Uri.UriSchemeHttps)) throw new InvalidOperationException("O link precisa ser https.");
            return GetTextAsync(url, ct);
        }

        static async Task<string> GetTextAsync(string url, CancellationToken ct)
        {
            using (HttpResponseMessage r = await dl.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                r.EnsureSuccessStatusCode();
                if (r.Content.Headers.ContentLength > MaxManifestBytes) throw new InvalidOperationException("O manifest é grande demais.");
                string text = await r.Content.ReadAsStringAsync(ct);
                if (text.Length > MaxManifestBytes) throw new InvalidOperationException("O manifest é grande demais.");
                return text;
            }
        }

        // manifest.json do release (ou, se o release não tiver, o manifest.json da raiz do repositório)
        static async Task<string> FindManifestAsync(string repo, Release rel, CancellationToken ct)
        {
            var found = rel.Assets.FirstOrDefault(kv => kv.Key.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) || kv.Key.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase));
            if (found.Key != null)
            {
                if (!found.Value.Url.StartsWith("https://github.com/" + repo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("O manifest não é do mesmo repositório.");
                return await GetTextAsync(found.Value.Url, ct);
            }
            try { return await GetTextAsync("https://raw.githubusercontent.com/" + repo + "/HEAD/manifest.json", ct); }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { Trace.WriteLine("manifest da raiz: " + ex.Message); }
            string names = rel.Assets.Count == 0 ? "nenhum arquivo anexado" : string.Join(", ", rel.Assets.Keys);
            throw new InvalidOperationException("O release " + (rel.Tag ?? string.Empty) + " de " + repo + " não tem o manifest.json. Arquivos no release: " + names + ". Anexe o manifest.json e o programa ao release.");
        }

        static bool IsHttp(string u) => Uri.TryCreate(u, UriKind.Absolute, out Uri x) && (x.Scheme == Uri.UriSchemeHttp || x.Scheme == Uri.UriSchemeHttps);

        static void Validate(AddonManifest m, bool fromRepo)
        {
            if (m == null) throw new InvalidOperationException("O manifest está vazio.");
            if (!AddonStore.ValidId(m.Id)) throw new InvalidOperationException("O id do addon é inválido (use letras minúsculas, números e hífen, de 2 a 40 caracteres).");
            if (string.IsNullOrWhiteSpace(m.Nome) || m.Nome.Length > 60) throw new InvalidOperationException("O addon precisa de um nome de até 60 letras.");
            if (!Version.TryParse(m.Versao, out _)) throw new InvalidOperationException("A versão do addon é inválida (use algo como 1.0.0).");
            bool program = string.Equals(m.Tipo, "programa", StringComparison.OrdinalIgnoreCase);
            bool json = string.Equals(m.Tipo, "json", StringComparison.OrdinalIgnoreCase);
            bool theme = string.Equals(m.Tipo, "temas", StringComparison.OrdinalIgnoreCase);
            bool language = string.Equals(m.Tipo, "idiomas", StringComparison.OrdinalIgnoreCase);
            bool queueAddon = string.Equals(m.Tipo, "fila", StringComparison.OrdinalIgnoreCase);
            bool store = string.Equals(m.Tipo, "loja", StringComparison.OrdinalIgnoreCase);
            bool page = string.Equals(m.Tipo, "pagina", StringComparison.OrdinalIgnoreCase);
            ValidateCover(m);
            if (!program && !json && !theme && !language && !queueAddon && !store && !page) throw new InvalidOperationException("O tipo do addon precisa ser \"programa\", \"json\", \"temas\", \"idiomas\", \"fila\", \"loja\" ou \"pagina\".");
            ValidateUsage(m, program);
            if (program)
            {
                if (!fromRepo) throw new InvalidOperationException("Addons do tipo programa só podem ser instalados pelo link do GitHub (o app confere o hash do arquivo) ou por um arquivo do seu computador (Abrir arquivo).");
                if (string.IsNullOrWhiteSpace(m.Executavel) || !ExeRx.IsMatch(m.Executavel)) throw new InvalidOperationException("O nome do programa do addon é inválido.");
                if (m.Argumentos != null && m.Argumentos.Any(a => a == null || a.Length > 80)) throw new InvalidOperationException("Os argumentos do addon são inválidos.");
                if (m.Catalogos != null)
                {
                    if (m.Catalogos.Length > 8) throw new InvalidOperationException("O addon pede catálogos demais (o máximo é 8).");
                    foreach (CatalogSpec c in m.Catalogos)
                    {
                        if (c == null || string.IsNullOrWhiteSpace(c.Id) || !CatIdRx.IsMatch(c.Id)) throw new InvalidOperationException("Um catálogo do addon tem id inválido.");
                        if (string.IsNullOrWhiteSpace(c.Nome) || c.Nome.Length > 60) throw new InvalidOperationException("Um catálogo do addon precisa de um nome de até 60 letras.");
                        if (c.Onde == null || c.Onde.Length == 0 || c.Onde.Any(o => o != "inicio" && o != "recomendados")) throw new InvalidOperationException("O campo \"onde\" de um catálogo deve ser \"inicio\" e/ou \"recomendados\".");
                    }
                }
                if (m.Importar != null && (string.IsNullOrWhiteSpace(m.Importar.Nome) || m.Importar.Nome.Length > 30)) throw new InvalidOperationException("A página de importar do addon precisa de um nome de até 30 letras.");
                ValidateOptions(m);
                if (m.Plataformas != null)
                {
                    if (m.Plataformas.Length > 10) throw new InvalidOperationException("O addon lista plataformas demais (o máximo é 10).");
                    foreach (PlatformSpec p in m.Plataformas)
                        if (p == null || string.IsNullOrWhiteSpace(p.Host) || p.Host.Length > 80 || string.IsNullOrWhiteSpace(p.Nome) || p.Nome.Length > 60 || (p.Sigla != null && p.Sigla.Length > 3))
                            throw new InvalidOperationException("Uma plataforma do addon é inválida (precisa de host e nome; a sigla tem até 3 letras).");
                }
            }
            else if (theme) ValidateThemes(m);
            else if (language) ValidateLanguages(m);
            else if (queueAddon) ValidateQueue(m);
            else if (store) ValidateStore(m);
            else if (page) ValidatePage(m);
            else
            {
                JsonSearchSpec s = m.Buscar;
                if (s == null || string.IsNullOrWhiteSpace(s.Url) || !IsHttp(s.Url.Replace("{q}", "x")) || !s.Url.Contains("{q}"))
                    throw new InvalidOperationException("Addon JSON: falta \"buscar.url\" com o endereço (http/https) e o {q}.");
                if (s.Campos == null || !s.Campos.ContainsKey("titulo") || !s.Campos.ContainsKey("url"))
                    throw new InvalidOperationException("Addon JSON: \"buscar.campos\" precisa ter pelo menos \"titulo\" e \"url\".");
            }
        }

        static readonly Regex ThemeIdRx = new Regex(@"^[a-z0-9][a-z0-9-]{0,29}$", RegexOptions.Compiled);
        static readonly Regex HexRx = new Regex(@"^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

        static void ValidateThemes(AddonManifest m)
        {
            if (m.Temas == null || m.Temas.Length == 0) throw new InvalidOperationException("Addon de temas: falta a lista \"temas\".");
            if (m.Temas.Length > 40) throw new InvalidOperationException("O addon tem temas demais (o máximo é 40).");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (ThemeSpec t in m.Temas)
            {
                if (t == null || string.IsNullOrEmpty(t.Id) || !ThemeIdRx.IsMatch(t.Id)) throw new InvalidOperationException("Um tema do addon tem id inválido (use letras minúsculas, números e hífen, até 30).");
                if (!ids.Add(t.Id)) throw new InvalidOperationException("O id de tema \"" + t.Id + "\" aparece mais de uma vez.");
                if (string.IsNullOrWhiteSpace(t.Nome) || t.Nome.Length > 30) throw new InvalidOperationException("O tema \"" + t.Id + "\" precisa de um nome de até 30 letras.");
                if (t.Cor1 == null || !HexRx.IsMatch(t.Cor1) || t.Cor2 == null || !HexRx.IsMatch(t.Cor2)) throw new InvalidOperationException("O tema \"" + t.Id + "\" precisa de cor1 e cor2 no formato #RRGGBB.");
                if (t.Fundo != null && !HexRx.IsMatch(t.Fundo)) throw new InvalidOperationException("O fundo do tema \"" + t.Id + "\" precisa estar no formato #RRGGBB.");
                if (t.Escuro != null && (double.IsNaN(t.Escuro.Value) || t.Escuro.Value < 0.2 || t.Escuro.Value > 1)) throw new InvalidOperationException("O campo \"escuro\" do tema \"" + t.Id + "\" deve ficar entre 0,2 e 1.");
            }
        }

        static readonly Regex CoverRx = new Regex(@"^data:image/(png|jpeg|webp);base64,[A-Za-z0-9+/]+={0,2}$", RegexOptions.Compiled);

        // Capa do addon: imagem dentro do próprio manifest (nunca baixa nada da internet, então também vale para addons colados como JSON)
        static void ValidateCover(AddonManifest m)
        {
            if (string.IsNullOrWhiteSpace(m.Capa)) return;
            if (m.Capa.Length > 200000) throw new InvalidOperationException("A capa do addon é grande demais (o máximo é uns 150 KB; use uma imagem de 256x256).");
            if (!CoverRx.IsMatch(m.Capa)) throw new InvalidOperationException("A capa do addon precisa ser uma imagem png, jpeg ou webp em base64, no formato data:image/png;base64,...");
        }

        static void ValidateOptions(AddonManifest m)
        {
            if (m.Opcoes != null)
            {
                if (m.Opcoes.Length > 6) throw new InvalidOperationException("O addon pede opções demais (o máximo é 6).");
                foreach (OptionSpec o in m.Opcoes)
                {
                    if (o == null || string.IsNullOrWhiteSpace(o.Id) || !CatIdRx.IsMatch(o.Id)) throw new InvalidOperationException("Uma opção do addon tem id inválido.");
                    if (string.IsNullOrWhiteSpace(o.Nome) || o.Nome.Length > 60) throw new InvalidOperationException("Uma opção do addon precisa de um nome de até 60 letras.");
                    if (o.Descricao != null && o.Descricao.Length > 200) throw new InvalidOperationException("A descrição de uma opção do addon é grande demais.");
                    if (o.Valores == null || o.Valores.Length < 2 || o.Valores.Length > 12) throw new InvalidOperationException("Cada opção do addon precisa de 2 a 12 valores.");
                    foreach (OptionValue v in o.Valores)
                        if (v == null || string.IsNullOrWhiteSpace(v.Valor) || !CatIdRx.IsMatch(v.Valor) || string.IsNullOrWhiteSpace(v.Nome) || v.Nome.Length > 60)
                            throw new InvalidOperationException("Um valor de opção do addon é inválido.");
                    if (o.Tipo != null && !string.Equals(o.Tipo, "escolha", StringComparison.OrdinalIgnoreCase) && !string.Equals(o.Tipo, "multipla", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("O tipo de uma opção do addon só pode ser escolha ou multipla.");
                    if (Addon.IsMulti(o))
                    {
                        string[] pads = (o.Padrao ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                        if (pads.Length == 0 || pads.Any(pd => !o.Valores.Any(v => v.Valor == pd.Trim()))) throw new InvalidOperationException("O padrão de uma opção do addon precisa listar só valores dela (separados por vírgula).");
                    }
                    else if (!o.Valores.Any(v => v.Valor == o.Padrao)) throw new InvalidOperationException("O valor padrão de uma opção do addon precisa ser um dos valores dela.");
                }
            }
        }

        // Addon "fila": só traz opções para a fila inteligente (lote e pré-carregamento); o app usa os outros addons para buscar e baixar
        // Versão do app em execução, só com três números (1.12.0)
        public static Version AppVersion()
        {
            Version v = typeof(AddonInstaller).Assembly.GetName().Version ?? new Version(1, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        // Permissões ("usa"), eventos e versão mínima do app
        static void ValidateUsage(AddonManifest m, bool program)
        {
            if (!string.IsNullOrWhiteSpace(m.AppMin))
            {
                if (!Version.TryParse(m.AppMin.Trim(), out Version min)) throw new InvalidOperationException("O campo \"appMin\" é inválido (use algo como 1.12.0).");
                min = new Version(min.Major, min.Minor, Math.Max(0, min.Build));
                if (min > AppVersion()) throw new InvalidOperationException("Este addon precisa do Azul Groove Music " + min.ToString(3) + " ou mais novo (você tem a " + AppVersion().ToString(3) + "). Atualize o app e tente de novo.");
            }
            string[] usa = m.Usa ?? Array.Empty<string>();
            if (usa.Length > AddonPerms.Known.Length) throw new InvalidOperationException("O addon pede permissões demais.");
            foreach (string u in usa)
                if (u == null || !AddonPerms.Known.Contains(u)) throw new InvalidOperationException("O addon pede uma permissão que este app não conhece: \"" + (u ?? string.Empty) + "\". Permissões válidas: " + string.Join(", ", AddonPerms.Known) + ".");
            string[] ev = m.Eventos ?? Array.Empty<string>();
            if (ev.Length > 0)
            {
                if (!program) throw new InvalidOperationException("Só addons do tipo programa recebem eventos.");
                if (!usa.Contains("eventos")) throw new InvalidOperationException("Para receber eventos o addon precisa declarar a permissão \"eventos\" em \"usa\".");
                if (m.Acoes == null || !m.Acoes.Any(a => string.Equals(a, "evento", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Para receber eventos o addon precisa ter a ação \"evento\" em \"acoes\".");
                foreach (string e in ev)
                    if (e == null || !AddonPerms.KnownEvents.Contains(e)) throw new InvalidOperationException("Evento desconhecido: \"" + (e ?? string.Empty) + "\". Eventos válidos: " + string.Join(", ", AddonPerms.KnownEvents) + ".");
            }
            else if (program && usa.Contains("eventos")) throw new InvalidOperationException("O addon pede a permissão \"eventos\" mas não diz quais em \"eventos\".");
            bool isPage = string.Equals(m.Tipo, "pagina", StringComparison.OrdinalIgnoreCase);
            if (usa.Contains("controle") && !program && !isPage) throw new InvalidOperationException("Só addons do tipo programa ou página podem pedir a permissão \"controle\".");
            if (usa.Contains("avisos") && !program) throw new InvalidOperationException("Só addons do tipo programa podem pedir a permissão \"avisos\".");
            if (program && (usa.Contains("controle") || usa.Contains("avisos")) && !usa.Contains("eventos")) throw new InvalidOperationException("Um programa só dá comandos e avisos em resposta a eventos: declare também a permissão \"eventos\".");
        }

        // Confere um comando do app (nome conhecido e valor no formato certo)
        public static void ValidateCommand(string comando, string valor)
        {
            if (string.IsNullOrWhiteSpace(comando) || !AddonPerms.KnownCommands.Contains(comando)) throw new InvalidOperationException("Comando desconhecido: \"" + (comando ?? string.Empty) + "\". Comandos válidos: " + string.Join(", ", AddonPerms.KnownCommands) + ".");
            if (!AddonPerms.NeedsValue(comando)) return;
            if (string.IsNullOrWhiteSpace(valor) || valor.Length > 100) throw new InvalidOperationException("O comando \"" + comando + "\" precisa de \"valor\" (até 100 letras).");
            if (comando == "buscar") return;
            if (!double.TryParse(valor.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double n)) throw new InvalidOperationException("O valor do comando \"" + comando + "\" precisa ser um número.");
            if (comando == "volume" && (n < 0 || n > 100)) throw new InvalidOperationException("O volume vai de 0 a 100.");
            if (comando == "posicao" && (n < 0 || n > 100)) throw new InvalidOperationException("A posição vai de 0 a 100 (porcentagem da música).");
            if (comando == "pular" && (n < -300 || n > 300)) throw new InvalidOperationException("O pulo vai de -300 a 300 segundos.");
        }

        static readonly string[] PageBlockTypes = { "titulo", "texto", "separador", "link", "buscar", "lista", "comando" };

        static bool HttpsUrl(string u) => !string.IsNullOrWhiteSpace(u) && u.Length <= 500 && Uri.TryCreate(u.Trim(), UriKind.Absolute, out Uri x) && x.Scheme == Uri.UriSchemeHttps;

        static void ValidatePage(AddonManifest m)
        {
            PageSpec pg = m.Pagina;
            if (pg == null) throw new InvalidOperationException("Addon de página: falta o campo \"pagina\".");
            if (string.IsNullOrWhiteSpace(pg.Titulo) || pg.Titulo.Length > 30) throw new InvalidOperationException("A página precisa de um título de até 30 letras.");
            if (pg.Blocos == null || pg.Blocos.Length == 0) throw new InvalidOperationException("A página precisa de pelo menos um bloco.");
            if (pg.Blocos.Length > 60) throw new InvalidOperationException("A página tem blocos demais (o máximo é 60).");
            string[] usa = m.Usa ?? Array.Empty<string>();
            foreach (PageBlock b in pg.Blocos)
            {
                if (b == null || b.Tipo == null || !PageBlockTypes.Contains(b.Tipo)) throw new InvalidOperationException("Um bloco da página tem tipo inválido. Tipos: " + string.Join(", ", PageBlockTypes) + ".");
                if (b.Texto != null && b.Texto.Length > 600) throw new InvalidOperationException("Um texto da página passa de 600 letras.");
                if ((b.Tipo == "titulo" || b.Tipo == "texto" || b.Tipo == "link" || b.Tipo == "buscar" || b.Tipo == "comando") && string.IsNullOrWhiteSpace(b.Texto)) throw new InvalidOperationException("O bloco \"" + b.Tipo + "\" precisa de \"texto\".");
                if (b.Tipo == "link")
                {
                    if (!HttpsUrl(b.Link)) throw new InvalidOperationException("O link de um bloco precisa ser https.");
                    if (!usa.Contains("links")) throw new InvalidOperationException("Para ter links a página precisa declarar a permissão \"links\" em \"usa\".");
                }
                if (b.Tipo == "comando")
                {
                    if (!usa.Contains("controle")) throw new InvalidOperationException("Para ter botões de comando a página precisa declarar a permissão \"controle\" em \"usa\".");
                    ValidateCommand(b.Comando, b.Valor);
                }
                if (b.Tipo == "buscar" && (string.IsNullOrWhiteSpace(b.Buscar) || b.Buscar.Length > 100)) throw new InvalidOperationException("O bloco \"buscar\" precisa de \"buscar\" com até 100 letras.");
                if (b.Tipo == "lista")
                {
                    if (!string.IsNullOrWhiteSpace(b.Fonte))
                    {
                        if (!HttpsUrl(b.Fonte)) throw new InvalidOperationException("A \"fonte\" de uma lista precisa ser um link https.");
                        if (!usa.Contains("internet")) throw new InvalidOperationException("Para baixar uma lista a página precisa declarar a permissão \"internet\" em \"usa\".");
                    }
                    else if (b.Itens == null || b.Itens.Length == 0) throw new InvalidOperationException("Uma lista precisa de \"fonte\" ou de \"itens\".");
                    ValidatePageItems(b.Itens, usa);
                }
            }
        }

        static void ValidatePageItems(PageItem[] items, string[] usa)
        {
            if (items == null) return;
            if (items.Length > 50) throw new InvalidOperationException("Uma lista tem itens demais (o máximo é 50).");
            foreach (PageItem it in items)
            {
                if (it == null || string.IsNullOrWhiteSpace(it.Titulo) || it.Titulo.Length > 100) throw new InvalidOperationException("Cada item de lista precisa de um título de até 100 letras.");
                if (it.Texto != null && it.Texto.Length > 300) throw new InvalidOperationException("O texto de um item passa de 300 letras.");
                if (!string.IsNullOrWhiteSpace(it.Link))
                {
                    if (!HttpsUrl(it.Link)) throw new InvalidOperationException("O link de um item precisa ser https.");
                    if (!usa.Contains("links")) throw new InvalidOperationException("Para ter links a página precisa declarar a permissão \"links\" em \"usa\".");
                }
                if (it.Buscar != null && it.Buscar.Length > 100) throw new InvalidOperationException("A busca de um item passa de 100 letras.");
            }
        }

        static void ValidateStore(AddonManifest m)
        {
            StoreSpec l = m.Loja;
            if (l == null) throw new InvalidOperationException("Addon de loja: falta o campo \"loja\".");
            if (l.Titulo != null && l.Titulo.Length > 60) throw new InvalidOperationException("O título da loja tem no máximo 60 letras.");
            bool hasIndex = !string.IsNullOrWhiteSpace(l.Indice);
            if (hasIndex && !(Uri.TryCreate(l.Indice, UriKind.Absolute, out Uri u) && u.Scheme == Uri.UriSchemeHttps)) throw new InvalidOperationException("O link \"indice\" da loja precisa ser https.");
            if (l.Addons == null) l.Addons = Array.Empty<StoreEntry>();
            if (l.Addons.Length > 200) throw new InvalidOperationException("A loja lista addons demais (o máximo é 200).");
            if (l.Addons.Length == 0 && !hasIndex) throw new InvalidOperationException("Addon de loja: coloque pelo menos um item em \"addons\" ou um link em \"indice\".");
        }

        static void ValidateQueue(AddonManifest m)
        {
            if (m.Opcoes == null || m.Opcoes.Length == 0) throw new InvalidOperationException("Addon de fila: falta a lista \"opcoes\".");
            if (m.Opcoes.Any(o => o != null && Addon.IsMulti(o))) throw new InvalidOperationException("Addon de fila: as opções são de escolha única.");
            ValidateOptions(m);
        }

        static readonly Regex LangCodeRx = new Regex(@"^[a-z]{2,3}(-[a-z0-9]{2,8})?$", RegexOptions.Compiled);

        static void ValidateLanguages(AddonManifest m)
        {
            if (m.Idiomas == null || m.Idiomas.Length == 0) throw new InvalidOperationException("Addon de idiomas: falta a lista \"idiomas\".");
            if (m.Idiomas.Length > 5) throw new InvalidOperationException("O addon tem idiomas demais (o máximo é 5).");
            var codes = new HashSet<string>(StringComparer.Ordinal);
            foreach (LanguageSpec l in m.Idiomas)
            {
                if (l == null || string.IsNullOrEmpty(l.Codigo) || !LangCodeRx.IsMatch(l.Codigo)) throw new InvalidOperationException("Um idioma do addon tem código inválido (use letras minúsculas, como fr, de ou es-mx).");
                if (l.Codigo.StartsWith("pt", StringComparison.Ordinal)) throw new InvalidOperationException("O português já é o idioma base do app: o addon não pode trazer \"" + l.Codigo + "\".");
                if (!codes.Add(l.Codigo)) throw new InvalidOperationException("O idioma \"" + l.Codigo + "\" aparece mais de uma vez.");
                if (string.IsNullOrWhiteSpace(l.Nome) || l.Nome.Length > 30) throw new InvalidOperationException("O idioma \"" + l.Codigo + "\" precisa de um nome de até 30 letras (ex.: Français).");
                if (l.Versao < 1 || l.Versao > 1000000) throw new InvalidOperationException("O idioma \"" + l.Codigo + "\" precisa de uma versão inteira (1, 2, 3...).");
                if (l.Textos == null || l.Textos.Count < 5) throw new InvalidOperationException("O idioma \"" + l.Codigo + "\" precisa de \"textos\" (pelo menos 5 traduções).");
                if (l.Textos.Count > 5000) throw new InvalidOperationException("O idioma \"" + l.Codigo + "\" tem textos demais (o máximo é 5000).");
                foreach (var kv in l.Textos)
                    if (string.IsNullOrEmpty(kv.Key) || kv.Key.Length > 2000 || kv.Value == null || kv.Value.Length > 4000)
                        throw new InvalidOperationException("O idioma \"" + l.Codigo + "\" tem um texto inválido ou grande demais.");
            }
        }

        // Instala a partir de um manifest.json do computador. Se o addon for do tipo "programa", o .exe precisa estar na mesma pasta do manifest.
        // Como não há GitHub para informar o hash, o app calcula o SHA-256 do programa e mostra na confirmação.
        // Pasta onde a pessoa solta o .exe e o .json do addon (o app instala sozinho quando a janela de Addons volta ao foco)
        public static readonly string DropDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "addons-novo");

        // Aceita o manifest .json, o .exe do addon (o .json é procurado na mesma pasta), uma pasta ou um .zip com os dois
        static string ResolveManifestPath(string path, out string tempDir)
        {
            tempDir = null;
            if (Directory.Exists(path)) return FindManifestIn(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".exe") return FindManifestIn(Path.GetDirectoryName(path));
            if (ext == ".zip")
            {
                tempDir = Path.Combine(Path.GetTempPath(), "azul-addon-zip-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                long total = 0;
                using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
                    foreach (var entry in zip.Entries)
                    {
                        string name = entry.Name;   // só o nome do arquivo (sem pastas): evita gravar fora da pasta temporária
                        if (name.Length == 0) continue;
                        string e = Path.GetExtension(name).ToLowerInvariant();
                        if (e != ".json" && e != ".exe") continue;
                        total += entry.Length;
                        if (entry.Length > MaxProgramBytes || total > MaxProgramBytes + 4 * MaxManifestBytes) throw new InvalidOperationException("O .zip do addon é grande demais.");
                        System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, Path.Combine(tempDir, name), true);
                    }
                return FindManifestIn(tempDir);
            }
            return path;
        }

        static string FindManifestIn(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) throw new InvalidOperationException("A pasta do addon não existe.");
            string[] js = Directory.GetFiles(dir, "*.json");
            string pick = js.FirstOrDefault(f => Path.GetFileName(f).Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                ?? js.FirstOrDefault(f => Path.GetFileName(f).EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase))
                ?? (js.Length == 1 ? js[0] : null);
            if (pick == null) throw new InvalidOperationException("Não achei o manifest.json em " + dir + ". Coloque o .json do addon junto com o .exe.");
            return pick;
        }

        public static async Task<AddonInstallOutcome> InstallFromFileAsync(string path, Func<AddonManifest, string, bool, bool> confirm, Action<string> status, CancellationToken ct)
        {
            string tempDir = null;
            try
            {
                path = ResolveManifestPath(path, out tempDir);
                return await InstallFromManifestFileAsync(path, confirm, status, ct);
            }
            finally
            {
                if (tempDir != null) { try { Directory.Delete(tempDir, true); } catch (Exception ex) { AppLog.Write("ERRO Addons", "Apagar pasta temporária do addon: " + ex.Message); } }
            }
        }

        static async Task<AddonInstallOutcome> InstallFromManifestFileAsync(string path, Func<AddonManifest, string, bool, bool> confirm, Action<string> status, CancellationToken ct)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) throw new InvalidOperationException("O arquivo não existe.");
            if (fi.Length > MaxManifestBytes) throw new InvalidOperationException("O arquivo é grande demais para ser um manifest. Escolha o manifest.json do addon.");
            string manifestText = File.ReadAllText(path);
            AddonManifest m;
            try { m = JsonSerializer.Deserialize<AddonManifest>(manifestText, AddonStore.Json); }
            catch (JsonException ex) { throw new InvalidOperationException("O arquivo não é um manifest JSON válido: " + ex.Message); }
            Validate(m, true);

            Addon existing = AddonStore.Find(m.Id);
            bool update = false;
            if (existing != null)
            {
                if (!string.IsNullOrEmpty(existing.State.Repo)) throw new InvalidOperationException("Já existe um addon com o id \"" + m.Id + "\" vindo do GitHub. Remova-o antes de instalar este arquivo.");
                update = true;   // mesmo addon local: o arquivo novo substitui o antigo (as opções escolhidas ficam)
            }

            bool program = string.Equals(m.Tipo, "programa", StringComparison.OrdinalIgnoreCase);
            string exePath = null, sha = null;
            if (program)
            {
                exePath = Path.Combine(fi.DirectoryName ?? string.Empty, m.Executavel);
                if (!File.Exists(exePath)) throw new InvalidOperationException("O programa " + m.Executavel + " precisa estar na mesma pasta do manifest.json (" + fi.DirectoryName + ").");
                if (new FileInfo(exePath).Length > MaxProgramBytes) throw new InvalidOperationException("O programa do addon é grande demais.");
                status?.Invoke("Calculando o hash do programa…");
                using (FileStream fs = File.OpenRead(exePath)) sha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            }

            string origem = "arquivo do seu computador (" + path + ")" + (sha != null ? "\nSHA-256 do programa: " + sha : string.Empty);
            if (!confirm(m, origem, update)) return new AddonInstallOutcome { Addon = existing, Changed = false, Message = "Instalação cancelada." };

            string dir = Path.Combine(AddonStore.Root, m.Id);
            Directory.CreateDirectory(dir);
            if (program)
            {
                string tmp = Path.Combine(dir, m.Executavel + ".new");
                File.Copy(exePath, tmp, true);
                File.Move(tmp, Path.Combine(dir, m.Executavel), true);
            }
            File.WriteAllText(Path.Combine(dir, "manifest.json"), manifestText);
            var state = new AddonState { Enabled = existing?.State.Enabled ?? true, Repo = null, Sha256 = sha, Installed = DateTime.UtcNow.ToString("o"), Config = existing?.State.Config, PersonalOk = existing?.State.PersonalOk ?? false };
            File.WriteAllText(Path.Combine(dir, "addon.json"), JsonSerializer.Serialize(state, AddonStore.Json));
            AddonStore.Reload();
            return new AddonInstallOutcome { Addon = AddonStore.Find(m.Id), Changed = true, Message = (update ? "Atualizado: " : "Instalado: ") + m.Nome + " " + m.Versao };
        }

        // confirm(manifesto, origem, atualizacao) -> true se o usuário aceitou
        public static async Task<AddonInstallOutcome> InstallAsync(string input, Func<AddonManifest, string, bool, bool> confirm, Action<string> status, CancellationToken ct)
        {
            input = (input ?? string.Empty).Trim();
            if (input.Length == 0) throw new InvalidOperationException("Cole o link do GitHub do addon (usuario/repositorio), o JSON dele ou escolha o .exe/.json/.zip do seu computador.");

            // Caminho de um arquivo do computador (vale colar com aspas, como o Windows copia em "Copiar como caminho")
            string asPath = input.Trim('"');
            if (!input.StartsWith("{", StringComparison.Ordinal) && asPath.Length > 3 && Path.IsPathRooted(asPath) && (File.Exists(asPath) || Directory.Exists(asPath)))
                return await InstallFromFileAsync(asPath, confirm, status, ct);

            string manifestText, repo = null;
            Release rel = null;
            if (input.StartsWith("{", StringComparison.Ordinal)) manifestText = input;
            else if (IsHttp(input) && input.IndexOf("//github.com/", StringComparison.OrdinalIgnoreCase) < 0 && input.IndexOf("//www.github.com/", StringComparison.OrdinalIgnoreCase) < 0)
            {
                status?.Invoke("Baixando o manifest…");
                manifestText = await GetTextAsync(input, ct);
            }
            else
            {
                Match rm = RepoRx.Match(input);
                if (!rm.Success) throw new InvalidOperationException("Não entendi. Cole o link do GitHub do addon (usuario/repositorio) ou o JSON dele.");
                repo = rm.Groups[1].Value + "/" + rm.Groups[2].Value;
                status?.Invoke("Procurando o release de " + repo + "…");
                rel = await FetchReleaseAsync(repo, ct);
                manifestText = await FindManifestAsync(repo, rel, ct);
            }

            AddonManifest m;
            try { m = JsonSerializer.Deserialize<AddonManifest>(manifestText, AddonStore.Json); }
            catch (JsonException ex) { throw new InvalidOperationException("O manifest não é um JSON válido: " + ex.Message); }
            Validate(m, repo != null);

            Addon existing = AddonStore.Find(m.Id);
            bool update = false;
            if (existing != null)
            {
                if (!string.Equals(existing.State.Repo ?? string.Empty, repo ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Já existe um addon com o id \"" + m.Id + "\" vindo de outra origem. Remova-o antes de instalar este.");
                update = true;
                if (Version.TryParse(existing.Manifest.Versao, out Version cur) && Version.Parse(m.Versao) <= cur && repo != null)
                    return new AddonInstallOutcome { Addon = existing, Changed = false, Message = m.Nome + " já está na versão mais recente (" + existing.Manifest.Versao + ")." };
            }

            string origem = repo != null ? "github.com/" + repo : (IsHttp(input) ? input : "JSON colado");
            if (!confirm(m, origem, update)) return new AddonInstallOutcome { Addon = existing, Changed = false, Message = "Instalação cancelada." };

            string dir = Path.Combine(AddonStore.Root, m.Id);
            Directory.CreateDirectory(dir);
            string sha = null;
            if (m.Tipo.Equals("programa", StringComparison.OrdinalIgnoreCase))
            {
                (string Url, string Sha) exe;
                if (!rel.Assets.TryGetValue(m.Executavel, out exe)) throw new InvalidOperationException("O release não tem o programa " + m.Executavel + ".");
                if (!exe.Url.StartsWith("https://github.com/" + repo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("O programa não é do mesmo repositório.");
                if (string.IsNullOrEmpty(exe.Sha)) throw new InvalidOperationException("O GitHub não informou o hash (sha256) do programa; por segurança o app não instala sem conferir. Publique o release de novo.");
                status?.Invoke("Baixando " + m.Executavel + "…");
                string tmp = Path.Combine(Path.GetTempPath(), "azul-addon-" + Guid.NewGuid().ToString("N") + ".exe");
                try
                {
                    using (HttpResponseMessage r = await dl.GetAsync(exe.Url, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        r.EnsureSuccessStatusCode();
                        long total = r.Content.Headers.ContentLength ?? -1;
                        if (total > MaxProgramBytes) throw new InvalidOperationException("O programa do addon é grande demais.");
                        using (Stream src = await r.Content.ReadAsStreamAsync(ct))
                        using (FileStream dst = File.Create(tmp))
                        {
                            byte[] buf = new byte[81920]; long done = 0; int n, lastPct = -1;
                            while ((n = await src.ReadAsync(buf, 0, buf.Length, ct)) > 0)
                            {
                                done += n;
                                if (done > MaxProgramBytes) throw new InvalidOperationException("O programa do addon é grande demais.");
                                await dst.WriteAsync(buf, 0, n, ct);
                                if (total > 0) { int pct = (int)(done * 100 / total); if (pct != lastPct) { lastPct = pct; status?.Invoke("Baixando " + m.Executavel + "… " + pct + "%"); } }
                            }
                            if (total > 0 && done != total) throw new IOException("Download incompleto.");
                        }
                    }
                    status?.Invoke("Conferindo o arquivo…");
                    using (FileStream fs = File.OpenRead(tmp)) sha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
                    if (!string.Equals(sha, exe.Sha, StringComparison.OrdinalIgnoreCase)) throw new IOException("O programa baixado não confere com o hash do GitHub. Nada foi instalado.");
                    File.Move(tmp, Path.Combine(dir, m.Executavel), true);
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception ex) { Trace.WriteLine("tmp addon: " + ex.Message); } }
            }

            File.WriteAllText(Path.Combine(dir, "manifest.json"), manifestText);
            var state = new AddonState { Enabled = existing?.State.Enabled ?? true, Repo = repo, Sha256 = sha, Installed = DateTime.UtcNow.ToString("o"), Config = existing?.State.Config };
            File.WriteAllText(Path.Combine(dir, "addon.json"), JsonSerializer.Serialize(state, AddonStore.Json));
            AddonStore.Reload();
            return new AddonInstallOutcome { Addon = AddonStore.Find(m.Id), Changed = true, Message = (update ? "Atualizado: " : "Instalado: ") + m.Nome + " " + m.Versao };
        }
    }

    // Roda as ações de um addon (programa: processo separado, JSON por linha; json: consulta HTTP descrita no manifest)
    static class AddonRunner
    {
        static readonly HttpClient data = CreateData();
        static HttpClient CreateData()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("AzulGrooveMusic-Addons/1.0");
            return c;
        }
        static readonly Regex UnsafeIdRx = new Regex(@"[^A-Za-z0-9_-]", RegexOptions.Compiled);

        static bool IsHttp(string u) => Uri.TryCreate(u, UriKind.Absolute, out Uri x) && (x.Scheme == Uri.UriSchemeHttp || x.Scheme == Uri.UriSchemeHttps);
        static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        // Texto de um valor JSON (string ou número); duração numérica = segundos
        static string Txt(JsonElement v, bool seconds = false)
        {
            if (v.ValueKind == JsonValueKind.String) return v.GetString();
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d))
                return seconds ? FormatDur(d) : d.ToString("0.###", CultureInfo.InvariantCulture);
            return null;
        }

        static string FormatDur(double sec)
        {
            if (sec <= 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return string.Empty;
            var t = TimeSpan.FromSeconds(Math.Round(sec));
            return t.TotalHours >= 1 ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds) : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", t.Minutes, t.Seconds);
        }

        static AddonResult Make(string id, string titulo, string artista, string dur, string capa, string url)
        {
            if (string.IsNullOrWhiteSpace(titulo) || !IsHttp(url)) return null;
            if (string.IsNullOrWhiteSpace(id)) id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).Substring(0, 12).ToLowerInvariant();
            id = UnsafeIdRx.Replace(id.Trim(), "_");
            if (id.Length > 60) id = id.Substring(0, 60);
            return new AddonResult
            {
                Id = id, Titulo = titulo.Trim(), Artista = (artista ?? string.Empty).Trim(), Duracao = (dur ?? string.Empty).Trim(),
                Capa = IsHttp(capa) ? capa : null, Url = url.Trim()
            };
        }

        // ---------- programa ----------
        // Eventos do app para um addon programa (ação "evento"); o programa responde "fim" e sai, como nas outras ações
        // onLine recebe as linhas que não são "erro" nem "fim" (ex.: "comando" e "aviso"); o JSON só vale durante a chamada
        public static Task SendEventAsync(Addon a, Dictionary<string, object> req, Action<JsonElement> onLine = null)
            => RunProgramAsync(a, req, onLine ?? (_ => { }), TimeSpan.FromSeconds(10), CancellationToken.None);

        static async Task RunProgramAsync(Addon a, Dictionary<string, object> req, Action<JsonElement> onEvent, TimeSpan timeout, CancellationToken ct)
        {
            string exe = Path.Combine(a.Dir, a.Manifest.Executavel);
            if (!File.Exists(exe)) throw new FileNotFoundException("O programa do addon não está na pasta: " + a.Manifest.Executavel);
            var utf8 = new UTF8Encoding(false);
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = a.Dir,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8
            };
            foreach (string arg in a.Manifest.Argumentos ?? Array.Empty<string>()) psi.ArgumentList.Add(arg);
            psi.Environment["AZUL_GROOVE_ADDON_DIR"] = a.Dir;
            AppLog.Write("Addons", a.Manifest.Id + ": " + req["acao"]);

            using (var proc = new Process { StartInfo = psi })
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(timeout);
                proc.Start();
                try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception ex) { Trace.WriteLine("addon prioridade: " + ex.Message); }
                using (cts.Token.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch (Exception ex) { Trace.WriteLine("addon kill: " + ex.Message); } }))
                {
                    var err = new StringBuilder();
                    Task errTask = Task.Run(async () =>
                    {
                        string l;
                        while ((l = await proc.StandardError.ReadLineAsync()) != null) lock (err) { if (err.Length < 3000) err.AppendLine(l); }
                    });
                    if (a.HasOptions && !req.ContainsKey("config")) req["config"] = a.ResolvedConfig();   // opções escolhidas em Addons (ex.: fonte de busca)
                    await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(req));
                    proc.StandardInput.Close();

                    string line, erro = null; bool fim = false;
                    while ((line = await proc.StandardOutput.ReadLineAsync()) != null)
                    {
                        line = line.Trim();
                        if (line.Length == 0 || line[0] != '{') continue;
                        try
                        {
                            using (JsonDocument d = JsonDocument.Parse(line))
                            {
                                string tipo = Str(d.RootElement, "tipo");
                                if (tipo == "erro") erro = Str(d.RootElement, "mensagem") ?? "Erro no addon.";
                                else if (tipo == "fim") fim = true;
                                else onEvent(d.RootElement);   // o tratador usa o valor na hora (o JSON some depois)
                            }
                        }
                        catch (JsonException) { }
                    }
                    await proc.WaitForExitAsync(CancellationToken.None);
                    await errTask;
                    ct.ThrowIfCancellationRequested();
                    if (cts.IsCancellationRequested) throw new TimeoutException("O addon demorou demais para responder.");
                    if (erro != null) throw new InvalidOperationException(erro);
                    if (!fim || proc.ExitCode != 0)
                    {
                        string tail; lock (err) tail = err.ToString().Trim();
                        throw new InvalidOperationException("O addon terminou com erro" + (tail.Length > 0 ? ": " + (tail.Length > 300 ? tail.Substring(tail.Length - 300) : tail) : "."));
                    }
                }
            }
        }

        // ---------- json ----------
        static JsonElement Walk(JsonElement e, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return e;
            foreach (string part in path.Split('.'))
            {
                if (e.ValueKind == JsonValueKind.Object)
                {
                    JsonElement next;
                    if (!e.TryGetProperty(part, out next)) return default;
                    e = next;
                }
                else if (e.ValueKind == JsonValueKind.Array && int.TryParse(part, out int i) && i >= 0 && i < e.GetArrayLength()) e = e[i];
                else return default;
            }
            return e;
        }

        static string Field(JsonElement item, Dictionary<string, string> campos, string name, bool seconds = false)
            => campos.TryGetValue(name, out string p) ? Txt(Walk(item, p), seconds) : null;

        static async Task JsonSearchAsync(Addon a, string q, Action<AddonResult> onResult, CancellationToken ct)
        {
            JsonSearchSpec s = a.Manifest.Buscar;
            string url = s.Url.Replace("{q}", Uri.EscapeDataString(q));
            using (HttpResponseMessage r = await data.GetAsync(url, ct))
            {
                r.EnsureSuccessStatusCode();
                using (JsonDocument doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)))
                {
                    JsonElement arr = Walk(doc.RootElement, s.Itens);
                    if (arr.ValueKind != JsonValueKind.Array) return;
                    int n = 0;
                    foreach (JsonElement item in arr.EnumerateArray())
                    {
                        AddonResult res = Make(Field(item, s.Campos, "id"), Field(item, s.Campos, "titulo"), Field(item, s.Campos, "artista"),
                            Field(item, s.Campos, "duracao", true), Field(item, s.Campos, "capa"), Field(item, s.Campos, "url"));
                        if (res != null) { onResult(res); if (++n >= 20) break; }
                    }
                }
            }
        }

        static string ExtFor(HttpResponseMessage r, string url)
        {
            string ct = r.Content.Headers.ContentType?.MediaType ?? string.Empty;
            switch (ct.ToLowerInvariant())
            {
                case "audio/mpeg": case "audio/mp3": return ".mp3";
                case "audio/mp4": case "audio/x-m4a": case "audio/aac": return ".m4a";
                case "audio/ogg": case "application/ogg": return ".ogg";
                case "audio/flac": case "audio/x-flac": return ".flac";
                case "audio/wav": case "audio/x-wav": return ".wav";
            }
            string ext = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
            return ext == ".mp3" || ext == ".m4a" || ext == ".ogg" || ext == ".flac" || ext == ".wav" || ext == ".opus" ? ext : ".mp3";
        }

        static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            s = s.Trim().TrimEnd('.');
            return s.Length > 100 ? s.Substring(0, 100) : (s.Length == 0 ? "faixa" : s);
        }

        static async Task<string> HttpDownloadAsync(string url, string id, string title, string dir, Action<int, string> progress, CancellationToken ct)
        {
            using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("AzulGrooveMusic-Addons/1.0");
                using (HttpResponseMessage r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    r.EnsureSuccessStatusCode();
                    string path = Path.Combine(dir, SafeName(title) + " [" + id + "]" + ExtFor(r, url));
                    string part = path + ".part";
                    long total = r.Content.Headers.ContentLength ?? -1;
                    using (Stream src = await r.Content.ReadAsStreamAsync(ct))
                    using (FileStream dst = File.Create(part))
                    {
                        byte[] buf = new byte[81920]; long done = 0; int n, last = -1;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length, ct)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n, ct);
                            done += n;
                            if (total > 0) { int pct = (int)(done * 100 / total); if (pct != last) { last = pct; progress?.Invoke(pct, null); } }
                        }
                    }
                    File.Move(part, path, true);
                    return path;
                }
            }
        }

        // ---------- ações ----------
        public static async Task SearchAsync(Addon a, string q, Action<AddonResult> onResult, CancellationToken ct)
        {
            if (!a.IsProgram) { await JsonSearchAsync(a, q, onResult, ct); return; }
            await RunProgramAsync(a, new Dictionary<string, object> { { "acao", "buscar" }, { "q", q }, { "limite", 10 } }, ev =>
            {
                if (Str(ev, "tipo") != "resultado") return;
                string dur = ev.TryGetProperty("duracao", out JsonElement dv) ? Txt(dv, true) : null;
                AddonResult r = Make(Str(ev, "id"), Str(ev, "titulo"), Str(ev, "artista"), dur, Str(ev, "capa"), Str(ev, "url"));
                if (r != null) onResult(r);
            }, TimeSpan.FromMinutes(3), ct);
        }

        // Sugestões de pesquisa enquanto o usuário digita (o addon decide de onde vêm: Google, YouTube...)
        public static async Task SuggestAsync(Addon a, string q, Action<string> onText, CancellationToken ct)
        {
            if (!a.IsProgram || !a.Has("sugerir")) return;
            await RunProgramAsync(a, new Dictionary<string, object> { { "acao", "sugerir" }, { "q", q } }, ev =>
            {
                if (Str(ev, "tipo") != "sugestao") return;
                string t = Str(ev, "texto");
                if (!string.IsNullOrWhiteSpace(t) && t.Length <= 120) onText(t.Trim());
            }, TimeSpan.FromSeconds(8), ct);
        }

        // Endereço direto do áudio (para tocar sem baixar). Devolve null se o addon não conseguiu.
        public static async Task<string> ResolveAsync(Addon a, string url, string id, CancellationToken ct)
        {
            if (!a.IsProgram) return IsHttp(url) ? url : null;
            if (!a.Has("resolver")) return null;
            string result = null;
            await RunProgramAsync(a, new Dictionary<string, object> { { "acao", "resolver" }, { "url", url }, { "id", id ?? string.Empty } }, ev =>
            {
                if (result == null && Str(ev, "tipo") == "stream") { string u = Str(ev, "url"); if (IsHttp(u)) result = u; }
            }, TimeSpan.FromSeconds(90), ct);
            return result;
        }

        // Baixa para a pasta "dir" e devolve o caminho do arquivo (ou null)
        public static async Task<string> DownloadAsync(Addon a, string url, string id, string title, int mode, string dir, Action<int, string> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(dir);
            string path = null;
            if (!a.IsProgram) path = await HttpDownloadAsync(url, id, title, dir, progress, ct);
            else
            {
                if (!a.Has("baixar")) throw new InvalidOperationException("Este addon não baixa músicas.");
                await RunProgramAsync(a, new Dictionary<string, object>
                {
                    { "acao", "baixar" }, { "url", url }, { "id", id ?? string.Empty }, { "titulo", title ?? string.Empty },
                    { "modo", mode == 1 ? "video" : "audio" }, { "pasta", dir }
                }, ev =>
                {
                    string tipo = Str(ev, "tipo");
                    if (tipo == "progresso")
                    {
                        int pct = ev.TryGetProperty("pct", out JsonElement p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v) ? v : -1;
                        progress?.Invoke(pct, Str(ev, "texto"));
                    }
                    else if (tipo == "arquivo") path = Str(ev, "caminho") ?? path;
                }, TimeSpan.FromHours(2), ct);
            }
            if (string.IsNullOrEmpty(path)) return null;
            string full = Path.GetFullPath(path), root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return null;   // o arquivo tem que estar na pasta pedida
            return full;
        }

        // Seção de catálogo (ex.: "Em alta"); "sementes" são termos de busca escolhidos pelo app (só nas seções personalizadas)
        public static async Task CatalogAsync(Addon a, string catalogId, int limite, IEnumerable<string> sementes, Action<AddonResult> onResult, CancellationToken ct)
        {
            await RunProgramAsync(a, new Dictionary<string, object>
            {
                { "acao", "catalogo" }, { "id", catalogId }, { "limite", limite }, { "sementes", (sementes ?? Array.Empty<string>()).ToArray() }
            }, ev =>
            {
                if (Str(ev, "tipo") != "resultado") return;
                string dur = ev.TryGetProperty("duracao", out JsonElement dv) ? Txt(dv, true) : null;
                AddonResult r = Make(Str(ev, "id"), Str(ev, "titulo"), Str(ev, "artista"), dur, Str(ev, "capa"), Str(ev, "url"));
                if (r != null) onResult(r);
            }, TimeSpan.FromMinutes(5), ct);
        }

        // Importar links (playlists): o addon baixa para "dir" e devolve as playlists com os arquivos na ordem
        public static async Task<List<(string Nome, List<string> Files)>> ImportAsync(Addon a, List<string> links, int mode, string dir, Action<int, string> progress, Action<string> log, CancellationToken ct)
        {
            Directory.CreateDirectory(dir);
            string root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var lists = new List<(string, List<string>)>();
            await RunProgramAsync(a, new Dictionary<string, object>
            {
                { "acao", "importar" }, { "links", links.ToArray() }, { "modo", mode == 1 ? "video" : "audio" }, { "pasta", dir }
            }, ev =>
            {
                string tipo = Str(ev, "tipo");
                if (tipo == "progresso")
                {
                    int pct = ev.TryGetProperty("pct", out JsonElement pv) && pv.ValueKind == JsonValueKind.Number && pv.TryGetInt32(out int pi) ? pi : -1;
                    progress?.Invoke(pct, Str(ev, "texto"));
                }
                else if (tipo == "log") { string t = Str(ev, "texto"); if (!string.IsNullOrEmpty(t)) log?.Invoke(t); }
                else if (tipo == "playlist")
                {
                    var files = new List<string>();
                    if (ev.TryGetProperty("arquivos", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement f in arr.EnumerateArray())
                        {
                            string path = f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                            if (string.IsNullOrEmpty(path)) continue;
                            string full;
                            try { full = Path.GetFullPath(path); } catch (Exception) { continue; }
                            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full)) files.Add(full);   // só arquivos dentro da pasta de downloads
                        }
                    lists.Add((Str(ev, "nome"), files));
                }
            }, TimeSpan.FromHours(6), ct);
            return lists;
        }

        // "Testar link": o addon só lê a playlist e conta os itens, sem baixar
        public static async Task TestLinkAsync(Addon a, string url, Action<string> log, CancellationToken ct)
        {
            await RunProgramAsync(a, new Dictionary<string, object> { { "acao", "testar" }, { "url", url } }, ev =>
            {
                if (Str(ev, "tipo") == "log") { string t = Str(ev, "texto"); if (!string.IsNullOrEmpty(t)) log?.Invoke(t); }
            }, TimeSpan.FromMinutes(3), ct);
        }

        // Preparar (baixar ferramentas do addon, se ele precisar). Opcional.
        public static async Task PrepareAsync(Addon a, Action<int, string> progress, CancellationToken ct)
        {
            if (!a.IsProgram || !a.Has("preparar")) return;
            await RunProgramAsync(a, new Dictionary<string, object> { { "acao", "preparar" } }, ev =>
            {
                if (Str(ev, "tipo") == "progresso")
                    progress?.Invoke(ev.TryGetProperty("pct", out JsonElement p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v) ? v : -1, Str(ev, "texto"));
            }, TimeSpan.FromMinutes(15), ct);
        }
    }
}
