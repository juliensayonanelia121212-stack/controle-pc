// Generateur de QR code minimal : version 3, correction L, 53 octets au maximum.
using System;
using System.Text;

namespace ControlePC
{
    public static class QrCode
    {
        const int N = 29, Donnees = 55, Correction = 15;

        public static bool[,] Generer(string texte)
        {
            var t = Encoding.ASCII.GetBytes(texte);
            if (t.Length > 53) throw new ArgumentException("Texte trop long");

            // Bits : mode octet (0100), longueur sur 8 bits, donnees, fin, remplissage
            var cw = new byte[Donnees + Correction];
            int pos = 0;
            Action<int, int> ajouter = delegate(int v, int n)
            {
                for (int i = n - 1; i >= 0; i--, pos++)
                    if (((v >> i) & 1) != 0) cw[pos >> 3] |= (byte)(0x80 >> (pos & 7));
            };
            ajouter(4, 4); ajouter(t.Length, 8);
            foreach (var b in t) ajouter(b, 8);
            pos = Math.Min(pos + 4, Donnees * 8);
            pos = (pos + 7) / 8 * 8;
            for (int k = 0; pos < Donnees * 8; k++) ajouter(k % 2 == 0 ? 0xEC : 0x11, 8);
            ReedSolomon(cw);

            var m = new bool[N, N]; var f = new bool[N, N];   // f = module reserve
            Action<int, int, bool> fixe = delegate(int l, int c, bool v)
            { if (l >= 0 && c >= 0 && l < N && c < N) { m[l, c] = v; f[l, c] = true; } };

            for (int i = 0; i < N; i++) { fixe(6, i, i % 2 == 0); fixe(i, 6, i % 2 == 0); }
            foreach (var o in new[] { new[] { 3, 3 }, new[] { 3, N - 4 }, new[] { N - 4, 3 } })
                for (int l = -4; l <= 4; l++)
                    for (int c = -4; c <= 4; c++)
                    { int d = Math.Max(Math.Abs(l), Math.Abs(c)); fixe(o[0] + l, o[1] + c, d != 2 && d != 4); }
            for (int l = -2; l <= 2; l++)
                for (int c = -2; c <= 2; c++)
                    fixe(22 + l, 22 + c, Math.Max(Math.Abs(l), Math.Abs(c)) != 1);

            // Format : correction L, masque 0
            const int fmt = 0x77C4;
            for (int i = 0; i < 15; i++)
            {
                bool b = ((fmt >> i) & 1) != 0;
                if (i < 6) fixe(i, 8, b); else if (i < 8) fixe(i + 1, 8, b); else fixe(N - 15 + i, 8, b);
                if (i < 8) fixe(8, N - 1 - i, b); else if (i == 8) fixe(8, 7, b); else fixe(8, 14 - i, b);
            }
            fixe(N - 8, 8, true);

            int bit = 0; bool haut = true;
            for (int c = N - 1; c > 0; c -= 2, haut = !haut)
            {
                if (c == 6) c--;
                for (int k = 0; k < N; k++)
                    for (int dc = 0; dc < 2; dc++)
                    {
                        int l = haut ? N - 1 - k : k, cc = c - dc;
                        if (f[l, cc]) continue;
                        bool v = bit < cw.Length * 8 && (cw[bit >> 3] & (0x80 >> (bit & 7))) != 0;
                        bit++;
                        m[l, cc] = v ^ ((l + cc) % 2 == 0);
                    }
            }
            return m;
        }

        static int Mul(int a, int b)
        {
            int r = 0;
            for (; b != 0; b >>= 1) { if ((b & 1) != 0) r ^= a; a <<= 1; if ((a & 256) != 0) a ^= 0x11D; }
            return r;
        }

        static void ReedSolomon(byte[] cw)
        {
            var g = new int[Correction + 1]; g[0] = 1;   // g[0] = coefficient de plus haut degre
            for (int i = 0, a = 1; i < Correction; i++, a = Mul(a, 2))
                for (int j = i + 1; j > 0; j--) g[j] ^= Mul(g[j - 1], a);
            var r = new int[cw.Length];
            for (int i = 0; i < Donnees; i++) r[i] = cw[i];
            for (int i = 0; i < Donnees; i++)
            {
                int q = r[i];
                for (int j = 0; j <= Correction; j++) r[i + j] ^= Mul(g[j], q);
            }
            for (int i = 0; i < Correction; i++) cw[Donnees + i] = (byte)r[Donnees + i];
        }
    }
}
