using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AzulGroove
{
    // Capas guardadas no computador (v1.12.0), em %AppData%\AzulGroove\capas\.
    // Serve para a música da biblioteca que não tem capa dentro do arquivo (vídeos e áudios baixados por addons):
    // a capa que o addon entregou na hora do download (ou uma imagem tirada do próprio vídeo) fica salva aqui,
    // e aparece no Histórico, na biblioteca e no player mesmo sem internet. Só guarda imagens pequenas.
    static class CoverStore
    {
        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove", "capas");
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        const int MaxBytes = 3 * 1024 * 1024, MaxFiles = 2000;
        static readonly string[] Exts = { ".img", ".png" };   // .img = baixada do addon; .png = imagem tirada do vídeo

        static string Hash(string key) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes((key ?? string.Empty).Trim().ToLowerInvariant()))).ToLowerInvariant();

        static string Find(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            string h = Hash(key);
            foreach (string e in Exts) { string f = Path.Combine(Dir, h + e); if (File.Exists(f)) return f; }
            return null;
        }

        public static bool Has(string key) => Find(key) != null;

        // Caminho onde o VLC deve gravar a imagem tirada do vídeo
        public static string SnapshotPath(string key)
        {
            Directory.CreateDirectory(Dir);
            return Path.Combine(Dir, Hash(key) + ".png");
        }

        // Lê a capa guardada (pode ser chamado fora da tela: a imagem sai congelada). Null se não houver ou não abrir.
        public static ImageSource Load(string key, int width = 192)
        {
            string f = Find(key);
            if (f == null) return null;
            try
            {
                byte[] data = File.ReadAllBytes(f);
                if (data.Length == 0) return null;
                using (var ms = new MemoryStream(data))
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.DecodePixelWidth = width;
                    img.StreamSource = ms;
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not read saved cover: " + ex.Message); return null; }
        }

        public static Brush LoadBrush(string key)
        {
            ImageSource s = Load(key, 256);
            if (s == null) return null;
            var b = new ImageBrush(s) { Stretch = Stretch.UniformToFill };
            b.Freeze();
            return b;
        }

        // Baixa a capa (http/https) e guarda para a música `key` (caminho do arquivo). Nunca lança erro. Retorna true se guardou.
        public static async Task<bool> SaveFromUrlAsync(string key, string url)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(url)) return false;
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return false;
                if (Has(key)) return true;
                byte[] data = await http.GetByteArrayAsync(u).ConfigureAwait(false);
                if (data.Length == 0 || data.Length > MaxBytes) return false;
                using (var ms = new MemoryStream(data))   // só guarda se o Windows consegue abrir a imagem
                {
                    var test = new BitmapImage();
                    test.BeginInit(); test.CacheOption = BitmapCacheOption.OnLoad; test.DecodePixelWidth = 16; test.StreamSource = ms; test.EndInit();
                }
                Directory.CreateDirectory(Dir);
                string f = Path.Combine(Dir, Hash(key) + ".img"), tmp = f + ".tmp";
                File.WriteAllBytes(tmp, data);
                File.Move(tmp, f, true);
                Prune();
                return true;
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not save cover: " + ex.Message); return false; }
        }

        // Guarda no máximo MaxFiles capas: apaga as mais antigas
        static void Prune()
        {
            try
            {
                var files = new DirectoryInfo(Dir).GetFiles().Where(x => x.Extension == ".img" || x.Extension == ".png").ToList();
                if (files.Count <= MaxFiles) return;
                foreach (FileInfo old in files.OrderBy(x => x.LastWriteTimeUtc).Take(files.Count - MaxFiles + 200))
                    try { old.Delete(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Prune cover: " + ex.Message); }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Prune covers: " + ex.Message); }
        }
    }
}
