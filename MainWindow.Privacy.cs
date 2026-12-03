using System;
using System.IO;

namespace AzulGroove
{
    public partial class MainWindow
    {
        bool oldAccountCleaned;

        // A conta (login e nuvem) foi removida: o app não envia mais nada seu para servidor nenhum do projeto.
        // Quem chegou a entrar na versão anterior ainda tem o token e a foto guardados aqui: apaga na primeira vez.
        void RemoveOldAccountFiles()
        {
            if (oldAccountCleaned) return;
            oldAccountCleaned = true;
            try
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzulGroove");
                foreach (string name in new[] { "account.json", "account.json.tmp", "avatar.img", "avatar.img.tmp" })
                {
                    string f = System.IO.Path.Combine(dir, name);
                    if (File.Exists(f)) File.Delete(f);
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Could not remove old account files: " + ex.Message); }
        }
    }
}
