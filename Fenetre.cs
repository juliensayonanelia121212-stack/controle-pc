// Controle PC - fenetre de reglage et point d'entree.
using System;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Contrôle PC")]
[assembly: AssemblyProduct("Contrôle PC")]
[assembly: AssemblyDescription("Contrôle parental : horaires, temps d'écran et commandes à distance")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyVersion("2.2.1.0")]

namespace ControlePC
{
    static class Programme
    {
        [STAThread]
        static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            if (mode == "/moteur") { try { Moteur.Executer(); return 0; } catch { return 1; } }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (mode == "/desinstaller") { Fenetre.ConfirmerDesinstallation(null); return 0; }
            Application.Run(new Fenetre());
            return 0;
        }
    }

    public class Fenetre : Form
    {
        static readonly string[] Noms = { "Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi", "Dimanche" };
        static readonly string[] Pages = { "Accueil", "Horaires et temps", "Téléphone", "Prise en main" };
        static readonly Color Bleu = Color.FromArgb(30, 90, 170), Nuit = Color.FromArgb(22, 44, 84), Vert = Color.FromArgb(24, 120, 70),
            Rouge = Color.FromArgb(176, 40, 40), Encre = Color.FromArgb(32, 36, 44), Discret = Color.FromArgb(90, 96, 108);

        readonly Button[] nav = new Button[4];
        readonly Panel[] pages = new Panel[4];
        readonly CheckBox[] jourOk = new CheckBox[7];
        readonly DateTimePicker[] debut = new DateTimePicker[7], fin = new DateTimePicker[7];
        readonly NumericUpDown[] limite = new NumericUpDown[7];
        Panel bandeau, qr, graphe, tel;
        Label etatTitre, etatDetail, usageJour, sansTel, avisMaj, etatCode;
        TextBox adresse, code;
        Button pageTel, enregistrer, bloquer, rallonge, eteindre, commencer, desinstaller;
        System.Windows.Forms.Timer minuterie;
        Config config;
        Etat etat = new Etat();
        bool installe;
        bool[,] modules;

        public Fenetre()
        {
            installe = Installation.EstInstalle();
            config = Stockage.LireConfig() ?? Installation.ReprendreAncien() ?? Config.ParDefaut();
            Construire();
            Remplir();
            Afficher(0);
            Actualiser();
            minuterie = new System.Windows.Forms.Timer { Interval = 5000 };
            minuterie.Tick += delegate { Actualiser(); };
            minuterie.Start();
        }

        public void Afficher(int n)
        {
            for (int i = 0; i < 4; i++)
            {
                pages[i].Visible = i == n;
                nav[i].BackColor = i == n ? Bleu : Nuit;
                nav[i].Font = new Font("Segoe UI", 10F, i == n ? FontStyle.Bold : FontStyle.Regular);
            }
        }

        void Construire()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Contrôle PC";
            Font = new Font("Segoe UI", 9.75F);
            BackColor = Color.White; ForeColor = Encre;
            ClientSize = new Size(860, 560);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }

            var cote = new Panel { Bounds = new Rectangle(0, 0, 190, 560), BackColor = Nuit };
            Texte(cote, "Contrôle PC", 20, 22, 160, 32, 14F, FontStyle.Bold, Color.White);
            for (int i = 0; i < 4; i++)
            {
                int n = i;
                nav[i] = new Button { Text = Pages[i], Bounds = new Rectangle(0, 76 + i * 46, 190, 46), FlatStyle = FlatStyle.Flat,
                    ForeColor = Color.White, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(16, 0, 0, 0) };
                nav[i].FlatAppearance.BorderSize = 0;
                nav[i].Click += delegate { Afficher(n); };
                cote.Controls.Add(nav[i]);
                pages[i] = new Panel { Bounds = new Rectangle(190, 0, 670, 560), BackColor = Color.White };
                Controls.Add(pages[i]);
            }
            Controls.Add(cote);
            PageAccueil(pages[0]); PageHoraires(pages[1]); PageTelephone(pages[2]); PageDistance(pages[3]);
            ResumeLayout(false);
            PerformLayout();
        }

        void PageAccueil(Panel p)
        {
            bandeau = new Panel { Bounds = new Rectangle(0, 0, 670, 96) };
            etatTitre = Texte(bandeau, "", 28, 18, 620, 34, 16F, FontStyle.Bold, Color.White);
            etatDetail = Texte(bandeau, "", 28, 54, 620, 24, 9.75F, FontStyle.Regular, Color.White);
            p.Controls.Add(bandeau);

            bloquer = Bouton(p, "Bloquer", 28, 120, 150, 38, false);
            rallonge = Bouton(p, "+30 min", 190, 120, 150, 38, false);
            eteindre = Bouton(p, "Éteindre", 352, 120, 150, 38, false);
            commencer = Bouton(p, "Régler les horaires", 28, 120, 200, 40, true);
            bloquer.Click += delegate { BasculerBlocage(); };
            rallonge.Click += delegate { DonnerRallonge(); };
            eteindre.Click += delegate
            {
                if (MessageBox.Show(this, "Éteindre le PC dans une minute ? Les applications ouvertes seront fermées.", Text,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK)
                    Essayer(delegate { Outils.Lancer("shutdown.exe", "/s /f /t 60 /c \"Extinction demandée par un parent.\""); });
            };
            commencer.Click += delegate { Afficher(1); };

            Texte(p, "Temps d'utilisation", 28, 186, 400, 26, 12F, FontStyle.Bold, Encre);
            usageJour = Texte(p, "", 28, 214, 610, 24, 9.75F, FontStyle.Regular, Discret);
            graphe = new Panel { Bounds = new Rectangle(28, 246, 614, 240), BackColor = Color.White };
            graphe.Paint += DessinerGraphe;
            p.Controls.Add(graphe);
            desinstaller = Bouton(p, "Désinstaller", 502, 506, 140, 32, false);
            desinstaller.Click += delegate { if (ConfirmerDesinstallation(this)) Close(); };
        }

        void PageHoraires(Panel p)
        {
            Texte(p, "Horaires et temps d'écran", 28, 20, 600, 30, 14F, FontStyle.Bold, Encre);
            Texte(p, "Jour", 28, 62, 110, 20, 9F, FontStyle.Bold, Discret);
            Texte(p, "Plage autorisée", 160, 62, 200, 20, 9F, FontStyle.Bold, Discret);
            Texte(p, "Maximum par jour", 420, 62, 200, 20, 9F, FontStyle.Bold, Discret);
            for (int i = 0; i < 7; i++)
            {
                int y = 88 + i * 40, n = i;
                jourOk[i] = new CheckBox { Text = Noms[i], Bounds = new Rectangle(30, y, 120, 28) };
                debut[i] = Heure(p, 160, y);
                Texte(p, "à", 256, y + 4, 20, 22, 9.75F, FontStyle.Regular, Discret);
                fin[i] = Heure(p, 282, y);
                limite[i] = new NumericUpDown { Bounds = new Rectangle(420, y, 80, 28), Maximum = 1440, Increment = 15 };
                p.Controls.Add(limite[i]);
                Texte(p, "minutes", 508, y + 4, 100, 22, 9.75F, FontStyle.Regular, Discret);
                jourOk[i].CheckedChanged += delegate { debut[n].Enabled = fin[n].Enabled = limite[n].Enabled = jourOk[n].Checked; };
                p.Controls.Add(jourOk[i]);
            }
            Texte(p, "Jour décoché : PC interdit toute la journée. Fin à 23:59 : jusqu'à minuit. Maximum à 0 : sans limite.\n" +
                "Le temps compte dès qu'une session est ouverte et non verrouillée, tous comptes confondus.", 28, 376, 620, 44, 9F, FontStyle.Regular, Discret);
            var recopier = Bouton(p, "Copier lundi sur mardi à vendredi", 28, 428, 260, 32, false);
            recopier.Click += delegate
            {
                for (int i = 1; i < 5; i++)
                {
                    jourOk[i].Checked = jourOk[0].Checked; debut[i].Value = debut[0].Value;
                    fin[i].Value = fin[0].Value; limite[i].Value = limite[0].Value;
                }
            };
            enregistrer = Bouton(p, "", 28, 494, 260, 42, true);
            enregistrer.Click += delegate { Enregistrer(); };
            avisMaj = Texte(p, "Une version de Contrôle PC est déjà installée. Ce bouton la remplace par celle-ci.", 304, 496, 340, 42, 9F, FontStyle.Regular, Discret);
        }

        void PageTelephone(Panel p)
        {
            Texte(p, "Commandes depuis votre téléphone", 28, 20, 600, 30, 14F, FontStyle.Bold, Encre);
            sansTel = Texte(p, "", 28, 66, 600, 44, 9.75F, FontStyle.Regular, Discret);
            tel = new Panel { Bounds = new Rectangle(0, 56, 670, 500), BackColor = Color.White };
            p.Controls.Add(tel);

            Texte(tel, "1. Choisissez le code secret", 28, 4, 400, 24, 10.5F, FontStyle.Bold, Encre);
            code = new TextBox { Bounds = new Rectangle(28, 34, 220, 26), UseSystemPasswordChar = true, MaxLength = 100 };
            tel.Controls.Add(code);
            var poser = Bouton(tel, "Enregistrer le code", 258, 31, 160, 32, false);
            var voir = new CheckBox { Text = "Afficher", Bounds = new Rectangle(430, 34, 100, 26) };
            voir.CheckedChanged += delegate { code.UseSystemPasswordChar = !voir.Checked; };
            tel.Controls.Add(voir);
            poser.Click += delegate { EnregistrerCode(); };
            etatCode = Texte(tel, "", 28, 66, 614, 22, 9F, FontStyle.Regular, Discret);

            Texte(tel, "2. Copiez la page de commande sur le téléphone", 28, 98, 500, 24, 10.5F, FontStyle.Bold, Encre);
            pageTel = Bouton(tel, "Enregistrer la page...", 28, 126, 180, 32, false);
            pageTel.Click += delegate { EnregistrerPage(); };
            Texte(tel, "Envoyez-vous ce fichier, ouvrez-le dans le navigateur du téléphone, puis tapez le code. " +
                "N'envoyez pas le code avec le fichier.", 220, 124, 422, 40, 9F, FontStyle.Regular, Discret);

            qr = new Panel { Bounds = new Rectangle(28, 176, 140, 140), BackColor = Color.White };
            qr.Paint += DessinerQr;
            tel.Controls.Add(qr);
            Texte(tel, "Facultatif : suivre les réponses du PC", 184, 178, 440, 24, 10.5F, FontStyle.Bold, Encre);
            Texte(tel, "Ce QR code ouvre les messages du PC. Les commandes écrites là sont refusées.", 184, 204, 458, 22, 9F, FontStyle.Regular, Discret);
            adresse = new TextBox { Bounds = new Rectangle(186, 234, 440, 26), ReadOnly = true, BackColor = Color.White };
            tel.Controls.Add(adresse);
            var copier = Bouton(tel, "Copier l'adresse", 186, 270, 150, 32, false);
            var nouvelle = Bouton(tel, "Nouvelle adresse", 346, 270, 150, 32, false);
            copier.Click += delegate { try { Clipboard.SetText(adresse.Text); } catch { } };
            nouvelle.Click += delegate { ChangerAdresse(); };
            string[,] cmd = {
                { "etat", "indique si le PC est autorisé et le temps utilisé aujourd'hui" },
                { "+30", "autorise 30 minutes à partir de l'envoi (de 1 à 999)" },
                { "eteindre", "éteint le PC après un avertissement de 2 minutes" },
                { "bloquer", "éteint le PC et l'empêche d'être utilisé" },
                { "debloquer", "lève le blocage" } };
            Texte(tel, "Commandes", 28, 324, 300, 26, 12F, FontStyle.Bold, Encre);
            for (int i = 0; i < 5; i++)
            {
                Texte(tel, cmd[i, 0], 28, 350 + i * 22, 110, 22, 9.75F, FontStyle.Bold, Encre);
                Texte(tel, cmd[i, 1], 142, 350 + i * 22, 500, 22, 9.75F, FontStyle.Regular, Encre);
            }
            Texte(tel, "Sans le bon code, une commande est refusée. Les messages passent par ntfy.sh, un service public : " +
                "leur contenu reste lisible par qui connaît l'adresse.", 28, 462, 614, 36, 8.5F, FontStyle.Regular, Discret);
        }

        void PageDistance(Panel p)
        {
            Texte(p, "Prise en main à distance", 28, 20, 600, 30, 14F, FontStyle.Bold, Encre);
            Texte(p, "Voir l'écran d'un PC et le commander avec la souris et le clavier.", 28, 52, 610, 24, 9.75F, FontStyle.Regular, Discret);
            bool famille = Outils.EditionFamille();
            Outil(p, 0, "Aider quelqu'un ou se faire aider", "Assistance rapide, incluse dans Windows. L'autre personne doit accepter.", "Ouvrir", "ms-quick-assist:");
            Outil(p, 1, "Se connecter à un autre PC", "Bureau à distance. Le PC visé doit être sous Windows Pro.", "Ouvrir", System.IO.Path.Combine(Environment.SystemDirectory, "mstsc.exe"));
            Outil(p, 2, "Autoriser le Bureau à distance vers ce PC", famille
                ? "Impossible ici : ce PC est sous Windows Famille. Utilisez RustDesk."
                : "À activer dans les Paramètres. À utiliser sur le réseau local ou via un VPN.", "Paramètres", "ms-settings:remotedesktop").Enabled = !famille;
            Outil(p, 3, "Accéder à ce PC sans personne devant", "RustDesk, gratuit et open source, à installer sur les deux appareils.", "Site officiel", "https://rustdesk.com");
            Outil(p, 4, "Accéder à ce PC avec un compte Google", "Chrome Remote Desktop, gratuit.", "Site officiel", "https://remotedesktop.google.com");
            Outil(p, 5, "Filtrer les sites et les applications d'un enfant", "Microsoft Family Safety, gratuit, avec un compte Microsoft par enfant.", "Site officiel", "https://family.microsoft.com");
            Texte(p, "Ne donnez jamais un code d'accès à une personne qui vous contacte à l'improviste, même si elle dit être de Microsoft ou de votre banque.",
                28, 500, 614, 40, 9F, FontStyle.Regular, Rouge);
        }

        Button Outil(Panel p, int i, string titre, string detail, string action, string cible)
        {
            int y = 92 + i * 66;
            p.Controls.Add(new Panel { Bounds = new Rectangle(28, y - 6, 614, 1), BackColor = Color.FromArgb(222, 226, 232) });
            Texte(p, titre, 28, y + 2, 470, 24, 10.5F, FontStyle.Bold, Encre);
            Texte(p, detail, 28, y + 27, 480, 24, 9F, FontStyle.Regular, Discret);
            var b = Bouton(p, action, 522, y + 10, 120, 32, false);
            b.Click += delegate { Essayer(delegate { Outils.Ouvrir(cible); }); };
            return b;
        }

        static Label Texte(Control p, string t, int x, int y, int l, int h, float taille, FontStyle s, Color c)
        {
            var r = new Label { Text = t, Bounds = new Rectangle(x, y, l, h), Font = new Font("Segoe UI", taille, s), ForeColor = c, BackColor = Color.Transparent, UseMnemonic = false };
            p.Controls.Add(r);
            return r;
        }

        static Button Bouton(Control p, string t, int x, int y, int l, int h, bool principal)
        {
            var b = new Button { Text = t, Bounds = new Rectangle(x, y, l, h), FlatStyle = FlatStyle.Flat,
                BackColor = principal ? Bleu : Color.White, ForeColor = principal ? Color.White : Encre };
            b.FlatAppearance.BorderColor = principal ? Bleu : Color.FromArgb(180, 186, 196);
            if (principal) b.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
            p.Controls.Add(b);
            return b;
        }

        static DateTimePicker Heure(Panel p, int x, int y)
        {
            var d = new DateTimePicker { Bounds = new Rectangle(x, y, 84, 28), Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true };
            p.Controls.Add(d);
            return d;
        }

        void Remplir()
        {
            for (int i = 0; i < 7; i++)
            {
                debut[i].Value = VersDate(config.jours[i].debut);
                fin[i].Value = VersDate(config.jours[i].fin);
                limite[i].Value = config.jours[i].limite;
                jourOk[i].Checked = config.jours[i].autorise;
                debut[i].Enabled = fin[i].Enabled = limite[i].Enabled = jourOk[i].Checked;
            }
        }

        static DateTime VersDate(string h) { return new DateTime(2000, 1, 1) + TimeSpan.ParseExact(h, "hh\\:mm", CultureInfo.InvariantCulture); }

        void Actualiser()
        {
            installe = Installation.EstInstalle();
            bool maj = Installation.AMettreAJour();
            enregistrer.Text = !installe ? "Installer et activer" : maj ? "Mettre à jour et enregistrer" : "Enregistrer";
            avisMaj.Visible = maj;
            bloquer.Visible = rallonge.Visible = eteindre.Visible = desinstaller.Visible = installe;
            commencer.Visible = !installe;
            bool pret = installe && !Installation.SansCodeSecret();
            tel.Visible = pret; sansTel.Visible = !pret;
            sansTel.Text = (installe ? "Mettez d'abord à jour le contrôle" : "Installez d'abord le contrôle") +
                " depuis la page « Horaires et temps ». Le code secret se choisit ensuite ici.";
            if (!installe)
            {
                bandeau.BackColor = Bleu; etatTitre.Text = "Pas encore installé";
                etatDetail.Text = "Réglez les horaires et le temps d'écran, puis cliquez sur « Installer et activer ».";
                usageJour.Text = "Le suivi commence après l'installation.";
                return;
            }

            string url = Ntfy.Url(config.canal);
            if (adresse.Text != url) { adresse.Text = url; modules = QrCode.Generer(url); qr.Invalidate(); }

            var c = Stockage.LireConfig() ?? config;
            pageTel.Enabled = c.cle != null;
            etatCode.ForeColor = c.cle != null ? Vert : Rouge;
            etatCode.Text = c.cle != null ? "Un code est enregistré. Pour le changer, tapez-en un nouveau."
                : "Aucun code : toutes les commandes du téléphone sont refusées.";
            etat = Stockage.LireEtat();
            var now = DateTime.UtcNow;
            bloquer.Text = etat.bloque ? "Débloquer" : "Bloquer";
            rallonge.Enabled = !etat.bloque;
            var s = Regles.Situation(c, etat, now);
            bandeau.BackColor = Regles.Motif(c, etat, now) == null ? Vert : Rouge;
            etatTitre.Text = s[0]; etatDetail.Text = s[1];
            int l = c.jours[Regles.IndexJour(Regles.HeureLocale(now).DayOfWeek)].limite;
            usageJour.Text = "Aujourd'hui : " + Regles.Duree(Regles.Utilise(etat, now, 0)) + (l == 0 ? ", sans limite." : " sur " + Regles.Duree(l * 60) + ".");
            graphe.Invalidate();
        }

        /// Temps d'utilisation des sept derniers jours.
        void DessinerGraphe(object o, PaintEventArgs a)
        {
            if (!installe) return;
            var g = a.Graphics;
            var now = DateTime.UtcNow;
            int l = graphe.ClientSize.Width, h = graphe.ClientSize.Height, texte = Font.Height + 4, pas = l / 7, large = pas / 2, bas = h - texte;
            int max = 3600;
            for (int i = 0; i < 7; i++) max = Math.Max(max, Regles.Utilise(etat, now, i));
            using (var barre = new SolidBrush(Bleu)) using (var encre = new SolidBrush(Encre)) using (var gris = new SolidBrush(Discret))
            using (var trait = new Pen(Color.FromArgb(200, 205, 214))) using (var centre = new StringFormat { Alignment = StringAlignment.Center })
            {
                for (int i = 0; i < 7; i++)
                {
                    int recul = 6 - i, s = Regles.Utilise(etat, now, recul), x = i * pas;
                    int haut = (int)((long)(bas - texte) * s / max);
                    g.FillRectangle(barre, x + (pas - large) / 2, bas - haut, large, haut);
                    g.DrawString(Regles.Duree(s), Font, encre, new RectangleF(x, bas - haut - texte, pas, texte), centre);
                    string nom = recul == 0 ? "Auj." : Noms[Regles.IndexJour(Regles.HeureLocale(now).AddDays(-recul).DayOfWeek)].Substring(0, 3) + ".";
                    g.DrawString(nom, Font, gris, new RectangleF(x, bas + 3, pas, texte), centre);
                }
                g.DrawLine(trait, 0, bas, l, bas);
            }
        }

        void DessinerQr(object s, PaintEventArgs a)
        {
            if (modules == null) return;
            int n = modules.GetLength(0), px = qr.ClientSize.Width / (n + 4), m = (qr.ClientSize.Width - px * n) / 2;
            for (int l = 0; l < n; l++)
                for (int c = 0; c < n; c++)
                    if (modules[l, c]) a.Graphics.FillRectangle(Brushes.Black, m + c * px, m + l * px, px, px);
        }

        void Enregistrer()
        {
            var actuel = Stockage.LireConfig() ?? config;
            var n = new Config { canal = actuel.canal, sel = actuel.sel, cle = actuel.cle, jours = new Jour[7] };
            for (int i = 0; i < 7; i++)
            {
                n.jours[i] = new Jour(jourOk[i].Checked, debut[i].Value.ToString("HH\\:mm"), fin[i].Value.ToString("HH\\:mm")) { limite = (int)limite[i].Value };
                if (n.jours[i].autorise && string.CompareOrdinal(n.jours[i].debut, n.jours[i].fin) >= 0)
                {
                    MessageBox.Show(this, Noms[i] + " : l'heure de fin doit être après l'heure de début.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            // Eviter qu'un parent se fasse eteindre le PC juste apres avoir clique.
            long r = 0;
            var now = DateTime.UtcNow;
            var e = Stockage.LireEtat(); e.arret = false;
            if (!e.bloque && Regles.Motif(n, e, now) != null)
            {
                var rep = MessageBox.Show(this, "Avec ces horaires, le PC n'est pas autorisé en ce moment : il s'éteindra dans environ 3 minutes.\n\n" +
                    "Accorder une rallonge de 30 minutes ?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (rep == DialogResult.Cancel) return;
                if (rep == DialogResult.Yes) r = Regles.Secondes(now) + 1800;
            }

            bool premiere = !installe;
            if (!Essayer(delegate { Installation.Installer(n, r); })) return;
            config = n;
            Actualiser();
            if (premiere) EnvoyerEnFond("PC : contrôle activé");
            MessageBox.Show(this, premiere
                ? "Contrôle PC est installé.\n\nChoisissez maintenant le code secret dans la page Téléphone. Le programme se retrouve ensuite dans le menu Démarrer."
                : "Les réglages sont enregistrés.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (premiere) Afficher(2);
        }

        void BasculerBlocage()
        {
            bool b = Stockage.LireEtat().bloque;
            if (!b && MessageBox.Show(this, "Bloquer le PC ? Il s'éteindra dans environ 3 minutes, puis à chaque démarrage, jusqu'au déblocage.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            Essayer(delegate { Stockage.ModifierEtat(delegate(Etat e) { e.bloque = !b; e.arret = false; if (!b) e.rallonge = 0; Regles.DecisionLocale(e, DateTime.UtcNow); }); });
            Actualiser();
        }

        void DonnerRallonge()
        {
            Essayer(delegate
            {
                Stockage.ModifierEtat(delegate(Etat e)
                { e.arret = false; e.rallonge = Math.Max(e.rallonge, Regles.Secondes(DateTime.UtcNow)) + 1800; });
            });
            Actualiser();
        }

        void ChangerAdresse()
        {
            if (MessageBox.Show(this, "Créer une nouvelle adresse ? L'ancienne ne commandera plus ce PC et il faudra copier de nouveau la page sur le téléphone. Le code secret ne change pas.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var n = Stockage.LireConfig() ?? config;
            n.canal = Config.NouveauCanal();
            if (!Essayer(delegate { Stockage.EcrireConfig(n); })) return;
            config = n;
            Actualiser();
            EnvoyerEnFond("PC : nouvelle adresse activée");
        }

        void EnregistrerCode()
        {
            string s = code.Text.Trim();
            if (s.Length < Signature.LongueurMin)
            {
                MessageBox.Show(this, "Le code doit contenir au moins " + Signature.LongueurMin + " caractères.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var n = Stockage.LireConfig() ?? config;
            if (n.cle != null && MessageBox.Show(this, "Remplacer le code secret ? L'ancien ne marchera plus et il faudra copier de nouveau la page sur le téléphone.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            if (!Essayer(delegate { n.DefinirCode(s); Stockage.EcrireConfig(n); })) return;
            config = n;
            code.Clear();
            Actualiser();
            MessageBox.Show(this, "Le code secret est enregistré. Enregistrez maintenant la page du téléphone.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void EnregistrerPage()
        {
            var c = Stockage.LireConfig();
            if (c == null || c.cle == null) return;
            using (var d = new SaveFileDialog { FileName = "ControlePC-telephone.html", Filter = "Page web (*.html)|*.html", RestoreDirectory = true })
                if (d.ShowDialog(this) == DialogResult.OK)
                    Essayer(delegate { System.IO.File.WriteAllText(d.FileName, PageDuTelephone(c), new System.Text.UTF8Encoding(false)); });
        }

        /// La page ne contient ni le code ni la cle, seulement l'adresse et le sel.
        public static string PageDuTelephone(Config c)
        {
            using (var f = new System.IO.StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("telephone.html"), System.Text.Encoding.UTF8))
                return f.ReadToEnd().Replace("@@CANAL@@", c.canal).Replace("@@SEL@@", c.sel)
                    .Replace("@@ITERATIONS@@", Signature.Iterations.ToString(CultureInfo.InvariantCulture));
        }

        void EnvoyerEnFond(string m)
        {
            var c = config;
            ThreadPool.QueueUserWorkItem(delegate { Ntfy.Repondre(c, m); });
        }

        bool Essayer(Action a)
        {
            try { Cursor = Cursors.WaitCursor; a(); return true; }
            catch (Exception x) { MessageBox.Show(this, "L'opération a échoué :\n\n" + x.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
            finally { Cursor = Cursors.Default; }
        }

        public static bool ConfirmerDesinstallation(IWin32Window p)
        {
            if (MessageBox.Show(p, "Désinstaller Contrôle PC ? Les horaires ne seront plus appliqués.", "Contrôle PC",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return false;
            try
            {
                Installation.Desinstaller();
                MessageBox.Show(p, "Contrôle PC est désinstallé.", "Contrôle PC", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Installation.EffacerApresFermeture();
                return true;
            }
            catch (Exception x)
            {
                MessageBox.Show(p, "La désinstallation a échoué :\n\n" + x.Message, "Contrôle PC", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }
    }
}
