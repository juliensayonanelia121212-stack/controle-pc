// Controle PC - regles, stockage et moteur lance chaque minute par le Planificateur de taches.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ControlePC
{
    public class Jour
    {
        public bool autorise { get; set; }
        public string debut { get; set; }
        public string fin { get; set; }
        public int limite { get; set; }   // minutes par jour, 0 = sans limite
        public Jour() { autorise = true; debut = "17:00"; fin = "20:00"; }
        public Jour(bool a, string d, string f) { autorise = a; debut = d; fin = f; }
    }

    public class Config
    {
        public string canal { get; set; }
        public string sel { get; set; }     // melange au code secret, inscrit dans la page du telephone
        public string cle { get; set; }     // cle derivee du code secret ; null = commandes du telephone refusees
        public Jour[] jours { get; set; }   // 0 = lundi ... 6 = dimanche

        public static Config ParDefaut()
        {
            var c = new Config { canal = NouveauCanal(), jours = new Jour[7] };
            for (int i = 0; i < 7; i++)
                c.jours[i] = i < 5 ? new Jour(true, "17:00", "20:00") : new Jour(true, "10:00", "21:00");
            return c;
        }

        public static string NouveauCanal()
        {
            return "pc-" + Signature.Aleatoire(12);
        }

        public void DefinirCode(string code)
        {
            sel = Signature.Aleatoire(16);
            cle = Signature.Cle(code, sel);
        }

        public bool Valide()
        {
            if (canal == null || !Regex.IsMatch(canal, @"^[A-Za-z0-9_-]{8,40}$")) return false;
            // Une cle abimee ne doit pas arreter les horaires : elle vaut absence de code.
            if (sel == null || cle == null || !Regex.IsMatch(sel, "^[0-9a-f]{32}$") || !Regex.IsMatch(cle, "^[0-9a-f]{64}$")) sel = cle = null;
            if (jours == null || jours.Length != 7) return false;
            foreach (var j in jours)
                if (j == null || !HeureValide(j.debut) || !HeureValide(j.fin) || j.limite < 0 || j.limite > 1440) return false;
            return true;
        }

        static bool HeureValide(string h) { return h != null && Regex.IsMatch(h, @"^([01]\d|2[0-3]):[0-5]\d$"); }
    }

    public class Etat
    {
        public string dernier { get; set; }   // dernier message ntfy traite
        public long ordre { get; set; }       // heure d'envoi du dernier message traite : rien d'anterieur n'est rejoue
        public List<string> memeSeconde { get; set; } // messages deja traites envoyes a cette seconde
        public bool absence { get; set; }     // le PC est reste eteint trop longtemps, a signaler au parent
        public long rallonge { get; set; }    // autorise jusqu'a cet instant (secondes Unix)
        public bool bloque { get; set; }
        public bool arret { get; set; }       // extinction demandee, valable pour l'execution en cours
        public long passage { get; set; }     // dernier passage du moteur
        public Dictionary<string, long> vus { get; set; }    // numeros des commandes deja acceptees et leur heure
        public Dictionary<string, int> usage { get; set; }   // secondes d'utilisation par jour (aaaa-mm-jj)
        public Etat() { dernier = ""; usage = new Dictionary<string, int>(); }
    }

    public class Message
    {
        public string id, texte;
        public long heure;
    }

    /// Regles pures, sans acces au disque ni au reseau.
    public static class Regles
    {
        static readonly DateTime Epoque = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static long Secondes(DateTime utc) { return (long)Math.Floor((utc - Epoque).TotalSeconds); }

        /// Heure francaise, meme si le fuseau du PC est modifie.
        public static DateTime HeureLocale(DateTime utc)
        {
            TimeZoneInfo z;
            try { z = TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time"); }
            catch { z = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"); }
            return TimeZoneInfo.ConvertTimeFromUtc(utc, z);
        }

        public static int IndexJour(DayOfWeek d) { return ((int)d + 6) % 7; }

        public static bool DansPlage(Config c, DateTime utc)
        {
            var ici = HeureLocale(utc);
            var j = c.jours[IndexJour(ici.DayOfWeek)];
            if (!j.autorise) return false;
            string hm = ici.ToString("HH\\:mm");
            if (string.CompareOrdinal(hm, j.debut) < 0) return false;
            return j.fin == "23:59" || string.CompareOrdinal(hm, j.fin) < 0;   // 23:59 = jusqu'a minuit
        }

        /// Raison d'eteindre le PC maintenant, ou null.
        public static string Motif(Config c, Etat e, DateTime utc)
        {
            if (e.bloque) return "PC bloqué par un parent";
            if (e.arret) return "Extinction demandée par un parent";
            if (Secondes(utc) < e.rallonge) return null;
            if (!DansPlage(c, utc)) return "Hors des horaires autorisés";
            int reste = Reste(c, e, utc);
            return reste == 0 ? "Temps d'écran du jour épuisé" : null;
        }

        static string Cle(DateTime local) { return local.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); }

        /// Secondes utilisees le jour situe `recul` jours avant aujourd'hui.
        public static int Utilise(Etat e, DateTime utc, int recul)
        {
            int s;
            return e.usage != null && e.usage.TryGetValue(Cle(HeureLocale(utc).AddDays(-recul)), out s) ? s : 0;
        }

        /// Secondes restantes aujourd'hui, ou -1 sans limite.
        public static int Reste(Config c, Etat e, DateTime utc)
        {
            int l = c.jours[IndexJour(HeureLocale(utc).DayOfWeek)].limite;
            return l == 0 ? -1 : Math.Max(0, l * 60 - Utilise(e, utc, 0));
        }

        /// Ajoute le temps ecoule depuis le dernier passage si une session etait active.
        public static void Compter(Etat e, DateTime utc, bool actif)
        {
            if (e.usage == null) e.usage = new Dictionary<string, int>();
            long now = Secondes(utc), ecart = now - e.passage;
            e.passage = now;
            if (!actif || ecart <= 0) return;
            // Au-dela de 3 minutes, le PC etait eteint ou en veille : une seule minute compte.
            e.usage[Cle(HeureLocale(utc))] = Utilise(e, utc, 0) + (ecart > 180 ? 60 : (int)ecart);
            string vieux = Cle(HeureLocale(utc).AddDays(-14));
            foreach (var k in new List<string>(e.usage.Keys))
                if (string.CompareOrdinal(k, vieux) < 0) e.usage.Remove(k);
        }

        public static string Duree(int s)
        {
            int m = s / 60;
            return m < 60 ? m + " min" : m / 60 + " h" + (m % 60 == 0 ? "" : " " + (m % 60).ToString("00"));
        }

        /// Situation en deux textes : titre et detail.
        public static string[] Situation(Config c, Etat e, DateTime utc)
        {
            string m = Motif(c, e, utc);
            if (m != null) return new[] { m, "Le PC s'éteint après un avertissement de 2 minutes." };
            if (e.rallonge > Secondes(utc))
                return new[] { "Rallonge en cours", "Jusqu'à " + HeureLocale(Epoque.AddSeconds(e.rallonge)).ToString("HH\\:mm") + "." };
            string f = c.jours[IndexJour(HeureLocale(utc).DayOfWeek)].fin;
            int r = Reste(c, e, utc);
            return new[] { "Utilisation autorisée", "Jusqu'à " + (f == "23:59" ? "minuit" : f) +
                (r < 0 ? "." : ". Temps d'écran restant : " + Duree(r) + ".") };
        }

        // ntfy.sh efface un message 12 h apres sa livraison. La page du telephone envoie donc bloquer et debloquer
        // avec une livraison differee de 72 h (le maximum) : l'ordre est lisible tout de suite, et pendant 84 h.
        public const long Differe = 72 * 3600, Garde = Differe + 12 * 3600;
        static readonly Regex Blocage = new Regex(@"\A\s*cpc1\.([0-9]{9,11})\.[0-9a-f]{32}\.(de)?bloquer\.");

        /// Vrai si ntfy annonce une livraison 72 h apres l'heure signee.
        public static bool Durable(Message m)
        {
            var r = Blocage.Match(m.texte ?? "");
            return r.Success && Math.Abs(m.heure - Differe - long.Parse(r.Groups[1].Value)) <= Signature.Ecart;
        }

        /// Remplace l'heure de livraison d'un ordre durable par son heure d'envoi, celle de ntfy.
        public static Message Normaliser(Message m)
        { return Durable(m) ? new Message { id = m.id, heure = m.heure - Differe, texte = m.texte } : m; }

        /// Messages pas encore traites, dans l'ordre d'envoi.
        static List<Message> Nouveaux(Etat e, List<Message> msgs)
        {
            var l = msgs.OrderBy(m => m.heure).ToList();
            if (e.ordre == 0 && !string.IsNullOrEmpty(e.dernier))
            {
                // Etat enregistre avant la version 2.2, qui ne notait que l'identifiant.
                int i = l.FindIndex(m => m.id == e.dernier);
                return i < 0 ? l : l.GetRange(i + 1, l.Count - i - 1);
            }
            return l.Where(m => m.heure > e.ordre || (m.heure == e.ordre && (e.memeSeconde == null || !e.memeSeconde.Contains(m.id)))).ToList();
        }

        /// Une decision prise sur le PC l'emporte sur les ordres envoyes avant elle.
        /// Marge de 5 minutes : l'horloge du PC peut avancer sur celle de ntfy.
        public static void DecisionLocale(Etat e, DateTime utc)
        {
            long t = Secondes(utc) - 300;
            if (t > e.ordre) { e.ordre = t; e.memeSeconde = null; }
        }

        /// Applique les messages non encore traites. Renvoie les reponses a publier.
        public static List<string> Appliquer(Config c, Etat e, List<Message> msgs, DateTime utc)
        {
            bool demande = false;
            string refuse = null;
            var rep = new List<string>();
            long now = Secondes(utc);
            msgs = Nouveaux(e, msgs);
            for (int i = 0; i < msgs.Count; i++)
            {
                e.dernier = msgs[i].id;
                if (msgs[i].heure != e.ordre || e.memeSeconde == null) e.memeSeconde = new List<string>();
                e.ordre = msgs[i].heure; e.memeSeconde.Add(e.dernier);
                string raison, t = Signature.Verifier(c, e, msgs[i], utc, out raison);
                if (raison != null && now - msgs[i].heure < 180) refuse = raison;
                if (t == null) continue;
                if (t == "eteindre")
                {
                    // Un ordre ancien ne doit pas eteindre un PC rallume depuis.
                    if (now - msgs[i].heure < 180) { e.arret = true; e.rallonge = 0; }
                }
                else if (t == "etat") { if (now - msgs[i].heure < 180) demande = true; }
                else if (t == "bloquer") { e.bloque = true; e.rallonge = 0; }
                else if (t == "debloquer")
                {
                    e.bloque = false; e.arret = false;
                    rep.Add("PC : déblocage pris en compte");
                }
                else
                {
                    int min = int.Parse(t.Substring(1));
                    long fin = msgs[i].heure + 60L * min;
                    if (fin > now)
                    {
                        e.arret = false; e.rallonge = fin;
                        rep.Add(e.bloque
                            ? "PC : rallonge notée, mais le PC est bloqué. Envoyez debloquer."
                            : "PC : rallonge de " + min + " min prise en compte");
                    }
                }
            }
            if (demande)
            {
                var s = Situation(c, e, utc);
                rep.Add("PC : " + s[0] + ". " + s[1] + " Utilisé aujourd'hui : " + Duree(Utilise(e, utc, 0)) + ".");
            }
            if (refuse != null) rep.Add("PC : commande refusée, car " + refuse + ".");   // une seule reponse par passage
            return rep;
        }

        public static List<Message> LireJson(string brut)
        {
            var l = new List<Message>();
            var js = new JavaScriptSerializer();
            foreach (var ligne in brut.Split('\n'))
            {
                if (ligne.Trim().Length == 0) continue;
                var d = js.Deserialize<Dictionary<string, object>>(ligne);
                object ev, txt;
                if (!d.TryGetValue("event", out ev) || !"message".Equals(ev)) continue;
                d.TryGetValue("message", out txt);
                l.Add(new Message { id = Convert.ToString(d["id"]), heure = Convert.ToInt64(d["time"]), texte = txt as string });
            }
            return l;
        }
    }

    /// Fichiers de donnees, lisibles uniquement par SYSTEM et les administrateurs.
    public static class Stockage
    {
        public static string Donnees = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ControlePC", "Donnees");

        static string Fichier(string n) { return Path.Combine(Donnees, n); }

        public static Config LireConfig()
        {
            try
            {
                var c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(Fichier("config.json")));
                return c != null && c.Valide() ? c : null;
            }
            catch { return null; }
        }

        public static void EcrireConfig(Config c) { Ecrire("config.json", new JavaScriptSerializer().Serialize(c)); }

        public static Etat LireEtat()
        {
            try { return new JavaScriptSerializer().Deserialize<Etat>(File.ReadAllText(Fichier("etat.json"))) ?? new Etat(); }
            catch { return new Etat(); }
        }

        /// Lecture-modification-ecriture protegee : la fenetre et le moteur peuvent agir en meme temps.
        public static Etat ModifierEtat(Action<Etat> modif)
        {
            using (Verrou())
            {
                var e = LireEtat();
                modif(e);
                Ecrire("etat.json", new JavaScriptSerializer().Serialize(e));
                return e;
            }
        }

        static FileStream Verrou()
        {
            for (int i = 0; ; i++)
            {
                try { return new FileStream(Fichier("verrou"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { if (i >= 50) throw; Thread.Sleep(100); }
            }
        }

        static void Ecrire(string nom, string texte)
        {
            string f = Fichier(nom), tmp = f + ".tmp";
            File.WriteAllText(tmp, texte, new UTF8Encoding(false));
            if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
        }
    }

    public static class Ntfy
    {
        public static string Url(string canal) { return "https://ntfy.sh/" + canal; }

        static HttpWebRequest Requete(string url, int ms)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.Timeout = ms; r.ReadWriteTimeout = ms; r.UserAgent = "ControlePC";
            return r;
        }

        /// Ordres encore conserves par ntfy, ou null sans connexion.
        public static List<Message> Lire(string canal)
        {
            try
            {
                // Avec sched=1, ntfy montre aussi les messages pas encore livres : seuls bloquer et debloquer
                // sont pris avant leur livraison.
                var l = Telecharger(canal, "&sched=1").FindAll(Regles.Durable);
                l.AddRange(Telecharger(canal, "").FindAll(m => !Regles.Durable(m)));
                return l.ConvertAll(Regles.Normaliser);
            }
            catch { return null; }
        }

        static List<Message> Telecharger(string canal, string option)
        {
            using (var rep = Requete(Url(canal) + "/json?poll=1&since=12h" + option, 15000).GetResponse())
            using (var s = new StreamReader(rep.GetResponseStream(), Encoding.UTF8))
                return Regles.LireJson(s.ReadToEnd());
        }

        /// Publie une reponse signee du PC.
        public static bool Repondre(Config c, string texte) { return Envoyer(c.canal, Signature.Reponse(c, texte)); }

        static bool Envoyer(string canal, string texte)
        {
            try
            {
                var r = Requete(Url(canal), 10000);
                r.Method = "POST";
                var o = Encoding.UTF8.GetBytes(texte);
                using (var s = r.GetRequestStream()) s.Write(o, 0, o.Length);
                using (r.GetResponse()) { }
                return true;
            }
            catch { return false; }
        }
    }

    public static class Moteur
    {
        const int Delai = 120;   // secondes d'avertissement avant extinction

        public static void Executer()
        {
            var c = Stockage.LireConfig();
            if (c == null) return;
            Stockage.ModifierEtat(delegate(Etat e)
            {
                e.arret = false;
                if (e.passage > 0 && Regles.Secondes(DateTime.UtcNow) - e.passage > Regles.Garde) e.absence = true;
                Regles.Compter(e, DateTime.UtcNow, Sessions.Active());
            });

            string raison = Verifier(c);
            if (raison == null) return;

            Ntfy.Repondre(c, "PC : extinction dans 2 min (" + raison + ")");
            Outils.Lancer("shutdown.exe", "/s /f /t " + Delai + " /c \"" + raison +
                ". Enregistrez votre travail : le PC s'éteint dans 2 minutes.\"");
            Thread.Sleep((Delai - 20) * 1000);

            // Derniere verification : un parent a pu debloquer, rallonger ou changer les horaires.
            c = Stockage.LireConfig() ?? c;
            raison = Verifier(c);
            Outils.Lancer("shutdown.exe", "/a");
            if (raison != null) Outils.Lancer("shutdown.exe", "/s /f /t 0");
            else Ntfy.Repondre(c, "PC : extinction annulée");
        }

        static string Verifier(Config c)
        {
            var msgs = Ntfy.Lire(c.canal);
            var rep = new List<string>();
            var etat = Stockage.LireEtat();
            if (msgs != null && msgs.Count > 0)
                etat = Stockage.ModifierEtat(delegate(Etat e) { rep = Regles.Appliquer(c, e, msgs, DateTime.UtcNow); });
            if (msgs != null && etat.absence)
            {
                rep.Add("PC : rallumé après plus de 3 jours et demi. Un ordre envoyé avant a pu être perdu, renvoyez-le si besoin.");
                etat = Stockage.ModifierEtat(delegate(Etat e) { e.absence = false; });
            }
            foreach (var m in rep) Ntfy.Repondre(c, m);
            return Regles.Motif(c, etat, DateTime.UtcNow);
        }
    }

    /// Detecte si quelqu'un utilise le PC : session active, ouverte et non verrouillee.
    public static class Sessions
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Info { public int Id; public IntPtr Nom; public int Etat; }

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "WTSEnumerateSessionsW", SetLastError = true)]
        static extern bool Enumerer(IntPtr serveur, int reserve, int version, out IntPtr infos, out int nombre);
        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
        static extern bool Interroger(IntPtr serveur, int session, int classe, out IntPtr tampon, out int octets);
        [DllImport("wtsapi32.dll", EntryPoint = "WTSFreeMemory")]
        static extern void Liberer(IntPtr m);

        const int InfoEx = 25;   // WTSSessionInfoEx

        public static bool Active()
        {
            try
            {
                IntPtr p; int n;
                if (!Enumerer(IntPtr.Zero, 0, 1, out p, out n)) throw new InvalidOperationException();
                try
                {
                    int pas = Marshal.SizeOf(typeof(Info));
                    for (int i = 0; i < n; i++)
                    {
                        var s = (Info)Marshal.PtrToStructure(new IntPtr(p.ToInt64() + (long)i * pas), typeof(Info));
                        if (s.Etat == 0 && Utilisee(s.Id)) return true;   // 0 = WTSActive
                    }
                    return false;
                }
                finally { Liberer(p); }
            }
            catch { return Process.GetProcessesByName("explorer").Length > 0; }
        }

        static bool Utilisee(int id)
        {
            IntPtr b; int o;
            if (!Interroger(IntPtr.Zero, id, InfoEx, out b, out o)) return false;
            try
            {
                // WTSINFOEXW : Level @0, SessionId @8, SessionState @12, SessionFlags @16, WinStationName[33] @20, UserName[21] @86
                if (o < 128) return false;
                bool verrouillee = Marshal.ReadInt32(b, 16) == 0;
                return !verrouillee && Marshal.ReadInt16(b, 86) != 0;
            }
            finally { Liberer(b); }
        }
    }

    public static class Outils
    {
        /// Lance un outil de System32 sans fenetre et renvoie son code de sortie.
        public static int Lancer(string exe, string args)
        {
            var p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
            { UseShellExecute = false, CreateNoWindow = true };
            using (var x = Process.Start(p)) { x.WaitForExit(); return x.ExitCode; }
        }

        /// Ouvre une adresse ou un programme via l'Explorateur, donc sans les droits administrateur de cette fenetre.
        public static void Ouvrir(string cible)
        {
            string w = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            using (Process.Start(new ProcessStartInfo(Path.Combine(w, "explorer.exe"), "\"" + cible + "\"") { UseShellExecute = false })) { }
        }

        /// Les editions Famille (Core...) ne peuvent pas etre controlees par le Bureau a distance.
        public static bool EditionFamille()
        {
            var v = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", "") as string;
            return v != null && v.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
        }
    }
}
