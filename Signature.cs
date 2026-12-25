// Controle PC - code secret : cle derivee du code, signature des commandes et des reponses.
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ControlePC
{
    /// Commande envoyee par la page du telephone : cpc1.<heure>.<numero unique>.<commande>.<signature>
    /// La signature (HMAC-SHA256) couvre aussi l'adresse : une commande ne vaut que pour un seul PC.
    public static class Signature
    {
        public const int Iterations = 200000, LongueurMin = 8;
        public const long Ecart = 300;              // secondes tolerees entre l'heure signee et celle de ntfy.sh
        const long AgeMax = 13 * 3600;       // un peu plus que les 12 h de messages gardes par ntfy.sh
        const long AgeMaxBlocage = 84 * 3600;   // bloquer et debloquer : le PC peut etre reste eteint plusieurs jours
        const long Conservation = 90 * 3600; // plus long que le plus grand age accepte, sinon un rejeu passerait

        static readonly Regex Forme = new Regex(
            @"\Acpc1\.([0-9]{9,11})\.([0-9a-f]{32})\.(etat|eteindre|bloquer|debloquer|\+[1-9][0-9]{0,2})\.([0-9a-f]{64})\z");
        static readonly Regex Ordre = new Regex(@"\A(.tat|.teindre|bloquer|d.bloquer|\+\s*[0-9]{1,3})\z");

        /// Le code lui-meme n'est jamais enregistre : seule cette cle l'est.
        public static string Cle(string code, string sel)
        {
            using (var d = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(code.Trim().Normalize()),
                Encoding.UTF8.GetBytes(sel), Iterations, HashAlgorithmName.SHA256))
                return Hexa(d.GetBytes(32));
        }

        public static string Aleatoire(int octets)
        {
            var o = new byte[octets];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(o);
            return Hexa(o);
        }

        static string Hexa(byte[] o) { return BitConverter.ToString(o).Replace("-", "").ToLowerInvariant(); }

        static string Signer(string cle, string texte)
        {
            var k = new byte[cle.Length / 2];
            for (int i = 0; i < k.Length; i++) k[i] = Convert.ToByte(cle.Substring(2 * i, 2), 16);
            using (var h = new HMACSHA256(k)) return Hexa(h.ComputeHash(Encoding.UTF8.GetBytes(texte)));
        }

        /// Comparaison en temps constant.
        static bool Egal(string a, string b)
        {
            int d = a.Length ^ b.Length;
            for (int i = 0; i < a.Length && i < b.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        /// Renvoie la commande si elle est authentique et nouvelle, sinon null.
        /// `refus` donne la raison ; il reste null si le message n'est pas une commande.
        public static string Verifier(Config c, Etat e, Message msg, DateTime utc, out string refus)
        {
            refus = null;
            string t = (msg.texte ?? "").Trim();
            var m = Forme.Match(t);
            if (!m.Success)
            {
                if (Ordre.IsMatch(t.ToLowerInvariant())) refus = "elle n'est pas signée";
                else if (t.StartsWith("cpc1.", StringComparison.Ordinal)) refus = "elle est mal formée";
                return null;
            }
            if (c.cle == null) { refus = "aucun code secret n'est défini sur le PC"; return null; }

            string numero = m.Groups[2].Value, commande = m.Groups[3].Value;
            string attendu = Signer(c.cle, "cpc1|tel|" + c.canal + "|" + m.Groups[1].Value + "|" + numero + "|" + commande);
            if (!Egal(attendu, m.Groups[4].Value)) { refus = "le code est incorrect ou la commande a été modifiée"; return null; }

            long heure = long.Parse(m.Groups[1].Value), now = Regles.Secondes(utc);
            if (e.vus == null) e.vus = new Dictionary<string, long>();
            foreach (var k in new List<string>(e.vus.Keys))
                if (e.vus[k] < now - Conservation) e.vus.Remove(k);
            if (e.vus.ContainsKey(numero)) { refus = "elle a déjà été utilisée"; return null; }
            // Un message copie puis renvoye recoit une nouvelle heure de ntfy.sh, mais garde son heure signee.
            long age = commande.EndsWith("bloquer", StringComparison.Ordinal) ? AgeMaxBlocage : AgeMax;
            if (Math.Abs(heure - msg.heure) > Ecart || heure > now + Ecart || heure < now - age)
            { refus = "elle est trop ancienne, ou l'heure du téléphone est fausse"; return null; }
            e.vus[numero] = heure;
            return commande;
        }

        /// Ajoute une signature a une reponse du PC, pour que le telephone ecarte les fausses reponses.
        public static string Reponse(Config c, string texte)
        {
            if (c.cle == null) return texte;
            string h = Regles.Secondes(DateTime.UtcNow).ToString(), n = Aleatoire(16);
            return texte + "\n#" + h + "." + n + "." + Signer(c.cle, "cpc1|pc|" + c.canal + "|" + h + "|" + n + "|" + texte);
        }
    }
}
