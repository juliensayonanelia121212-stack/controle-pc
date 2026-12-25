// Controle PC - installation, mise a jour et desinstallation.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ControlePC
{
    public static class Installation
    {
        const string Tache = "ControlePC";
        const string CleDesinstallation = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ControlePC";

        static readonly string Dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ControlePC");
        static readonly string Exe = Path.Combine(Dossier, "ControlePC.exe");
        static readonly string Raccourci = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Contrôle PC.lnk");
        // Ancienne version en scripts PowerShell
        static readonly string Ancien = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ControlePC");

        static string ExeCourant { get { return Assembly.GetExecutingAssembly().Location; } }

        public static bool EstInstalle() { return File.Exists(Exe) && Stockage.LireConfig() != null; }

        /// Vrai si une autre copie que le programme installe est ouverte : l'enregistrement mettra a jour.
        public static bool AMettreAJour()
        { return EstInstalle() && !string.Equals(Path.GetFullPath(ExeCourant), Exe, StringComparison.OrdinalIgnoreCase); }

        /// Vrai si le programme installe est anterieur a la 2.1 : il ignorerait le code secret.
        public static bool SansCodeSecret()
        {
            try { return AssemblyName.GetAssemblyName(Exe).Version < new Version(2, 1); }
            catch { return true; }
        }

        public static void Installer(Config c, long rallonge)
        {
            Directory.CreateDirectory(Dossier);
            CreerDossierProtege(Stockage.Donnees);

            // Arrete une execution en cours pour pouvoir remplacer le programme.
            bool copie = !string.Equals(Path.GetFullPath(ExeCourant), Exe, StringComparison.OrdinalIgnoreCase);
            if (copie)
            {
                Outils.Lancer("schtasks.exe", "/End /TN " + Tache);
                Outils.Lancer("shutdown.exe", "/a");
                var octets = File.ReadAllBytes(ExeCourant);
                for (int i = 0; ; i++)
                {
                    try { File.WriteAllBytes(Exe, octets); break; }
                    catch (IOException) { if (i >= 20) throw; Thread.Sleep(250); }
                }
            }

            Stockage.EcrireConfig(c);
            if (rallonge > 0) Stockage.ModifierEtat(delegate(Etat e) { e.rallonge = rallonge; });
            CreerTache();
            CreerRaccourci();
            InscrireProgramme();
            if (AncienFiable()) try { Directory.Delete(Ancien, true); } catch { }
        }

        public static void Desinstaller()
        {
            Outils.Lancer("schtasks.exe", "/End /TN " + Tache);
            Outils.Lancer("schtasks.exe", "/Delete /F /TN " + Tache);
            Outils.Lancer("shutdown.exe", "/a");
            try { File.Delete(Raccourci); } catch { }
            Registry.LocalMachine.DeleteSubKeyTree(CleDesinstallation, false);
            if (Directory.Exists(Stockage.Donnees)) Directory.Delete(Stockage.Donnees, true);
        }

        /// Le programme ne peut pas s'effacer lui-meme : cmd le fait juste apres sa fermeture.
        public static void EffacerApresFermeture()
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + Dossier + "\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
        }

        /// Reprend le canal et les horaires de la version PowerShell, si elle est installee.
        public static Config ReprendreAncien()
        {
            try
            {
                if (!AncienFiable()) return null;
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(Path.Combine(Ancien, "config.json")));
                var c = Config.ParDefaut();
                c.canal = (string)d["canal"];
                var s = (System.Collections.ArrayList)d["semaine"];
                var w = (System.Collections.ArrayList)d["weekend"];
                for (int i = 0; i < 7; i++)
                {
                    var p = i < 5 ? s : w;
                    c.jours[i] = new Jour(true, (string)p[0], (string)p[1]);
                }
                return c.Valide() ? c : null;
            }
            catch { return null; }
        }

        /// Tout utilisateur peut creer un dossier dans ProgramData : on n'utilise que celui d'un administrateur.
        static bool AncienFiable()
        {
            try
            {
                var o = (SecurityIdentifier)Directory.GetAccessControl(Ancien).GetOwner(typeof(SecurityIdentifier));
                return o.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || o.IsWellKnown(WellKnownSidType.LocalSystemSid);
            }
            catch { return false; }
        }

        static void CreerDossierProtege(string d)
        {
            var s = new DirectorySecurity();
            s.SetAccessRuleProtection(true, false);
            foreach (var t in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(t, null), FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(d);
            Directory.SetAccessControl(d, s);
        }

        public static string XmlTache(string exe, DateTime debut)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
"<RegistrationInfo><Description>Contrôle parental : horaires et extinction à distance</Description></RegistrationInfo>" +
"<Triggers><TimeTrigger><Repetition><Interval>PT1M</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>" +
"<StartBoundary>" + debut.ToString("yyyy-MM-dd'T'HH':'mm':'ss") + "</StartBoundary><Enabled>true</Enabled></TimeTrigger></Triggers>" +
"<Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
"<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
"<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
"<StartWhenAvailable>true</StartWhenAvailable><Enabled>true</Enabled><ExecutionTimeLimit>PT10M</ExecutionTimeLimit></Settings>" +
"<Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape("\"" + exe + "\"") +
"</Command><Arguments>/moteur</Arguments></Exec></Actions></Task>";
        }

        static void CreerTache()
        {
            string f = Path.Combine(Stockage.Donnees, "tache.xml");
            File.WriteAllText(f, XmlTache(Exe, DateTime.Now.AddMinutes(1)), Encoding.Unicode);
            try
            {
                int code = Outils.Lancer("schtasks.exe", "/Create /F /TN " + Tache + " /XML \"" + f + "\"");
                if (code != 0) throw new Exception("La tâche planifiée n'a pas pu être créée (code " + code + ").");
            }
            finally { File.Delete(f); }
        }

        static void CreerRaccourci()
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic l = shell.CreateShortcut(Raccourci);
                l.TargetPath = Exe;
                l.Description = "Horaires du PC et contrôle à distance";
                l.Save();
            }
            catch { }   // le raccourci est un confort, pas une condition
        }

        static void InscrireProgramme()
        {
            using (var k = Registry.LocalMachine.CreateSubKey(CleDesinstallation))
            {
                k.SetValue("DisplayName", "Contrôle PC");
                k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dossier);
                k.SetValue("UninstallString", "\"" + Exe + "\" /desinstaller");
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
            }
        }
    }
}
