// =============================================================================
//  EngineTests.cs  -  tests du MOTEUR (MuPdfNative.dll) avec de vrais PDF generes par le test lui-meme :
//  ouverture, rendu, PDF corrompu / vide / tronque, PDF protege par mot de passe, tres gros PDF,
//  fichier supprime pendant qu'il est ouvert, copie temporaire (annotations d'un onglet deplace), memoire rendue a la fermeture.
//  S'execute sur Windows (x64) : dotnet run --project tests/EngineTests.csproj -c Release
// =============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Scandium;

static class EngineTests
{
    static int fails, total;
    static void True(string name, bool cond, string detail = "")
    {
        total++;
        if (!cond) { fails++; Console.WriteLine($"  ECHEC {name} {detail}"); }
    }

    // ------------------------------------------------------------------ generation de PDF
    sealed class Pdf
    {
        readonly MemoryStream _ms = new();
        readonly List<long> _offsets = new();
        public Pdf() { W("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n"); }
        public void W(string s) { byte[] b = Encoding.Latin1.GetBytes(s); _ms.Write(b, 0, b.Length); }
        public void Raw(byte[] b) { _ms.Write(b, 0, b.Length); }
        public void BeginObj(int n) { while (_offsets.Count < n) _offsets.Add(0); _offsets[n - 1] = _ms.Position; W($"{n} 0 obj\n"); }
        public void EndObj() => W("\nendobj\n");
        public byte[] Finish(string trailerExtra)
        {
            long xref = _ms.Position;
            W($"xref\n0 {_offsets.Count + 1}\n0000000000 65535 f \n");
            foreach (long o in _offsets) W($"{o:D10} 00000 n \n");
            W($"trailer\n<< /Size {_offsets.Count + 1} /Root 1 0 R {trailerExtra} >>\nstartxref\n{xref}\n%%EOF\n");
            return _ms.ToArray();
        }
    }

    /// <summary>PDF de <paramref name="pages"/> pages A4 avec une ligne de texte chacune. Si enc != null, les flux sont chiffres (RC4 40 bits).</summary>
    static byte[] BuildPdf(int pages, Func<int, byte[], byte[]>? encryptStream = null, string trailerExtra = "", string? encryptDictObj = null)
    {
        var p = new Pdf();
        int fontObj = 3, firstPage = 4;
        p.BeginObj(1); p.W("<< /Type /Catalog /Pages 2 0 R >>"); p.EndObj();
        var kids = string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{firstPage + i * 2} 0 R"));
        p.BeginObj(2); p.W($"<< /Type /Pages /Kids [{kids}] /Count {pages} >>"); p.EndObj();
        p.BeginObj(fontObj); p.W("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"); p.EndObj();
        for (int i = 0; i < pages; i++)
        {
            int po = firstPage + i * 2, co = po + 1;
            p.BeginObj(po);
            p.W($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 {fontObj} 0 R >> >> /Contents {co} 0 R >>");
            p.EndObj();
            byte[] content = Encoding.Latin1.GetBytes($"BT /F1 24 Tf 72 720 Td (Page {i + 1} sur {pages}) Tj ET 0.2 0.4 0.8 rg 72 600 200 60 re f");
            if (encryptStream != null) content = encryptStream(co, content);
            p.BeginObj(co);
            p.W($"<< /Length {content.Length} >>\nstream\n"); p.Raw(content); p.W("\nendstream");
            p.EndObj();
        }
        if (encryptDictObj != null) { p.BeginObj(firstPage + pages * 2); p.W(encryptDictObj); p.EndObj(); }
        return p.Finish(trailerExtra);
    }

    // ---- chiffrement RC4 40 bits (PDF 1.4, revision 2), comme les PDF « proteges » les plus simples
    static readonly byte[] PadStr = { 0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08, 0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A };

    static byte[] Rc4(byte[] key, byte[] data)
    {
        var s = Enumerable.Range(0, 256).Select(x => (byte)x).ToArray();
        int j = 0;
        for (int i = 0; i < 256; i++) { j = (j + s[i] + key[i % key.Length]) & 255; (s[i], s[j]) = (s[j], s[i]); }
        var o = new byte[data.Length];
        int a = 0, b = 0;
        for (int k = 0; k < data.Length; k++)
        {
            a = (a + 1) & 255; b = (b + s[a]) & 255; (s[a], s[b]) = (s[b], s[a]);
            o[k] = (byte)(data[k] ^ s[(s[a] + s[b]) & 255]);
        }
        return o;
    }

    static byte[] PadPassword(string pw)
    {
        byte[] b = Encoding.Latin1.GetBytes(pw), o = new byte[32];
        int n = Math.Min(32, b.Length);
        Array.Copy(b, o, n); Array.Copy(PadStr, 0, o, n, 32 - n);
        return o;
    }

    static string Hex(byte[] b) => "<" + Convert.ToHexString(b) + ">";

    static byte[] BuildEncryptedPdf(string userPw, string ownerPw)
    {
        byte[] id = Enumerable.Range(1, 16).Select(x => (byte)(x * 7)).ToArray();
        const int perms = -4;
        byte[] ownerKey = MD5.HashData(PadPassword(ownerPw)).Take(5).ToArray();
        byte[] o = Rc4(ownerKey, PadPassword(userPw));
        byte[] input = PadPassword(userPw).Concat(o).Concat(BitConverter.GetBytes(perms)).Concat(id).ToArray();
        byte[] key = MD5.HashData(input).Take(5).ToArray();
        byte[] u = Rc4(key, PadStr);
        byte[] Enc(int objNum, byte[] data)
        {
            byte[] k = MD5.HashData(key.Concat(new[] { (byte)objNum, (byte)(objNum >> 8), (byte)(objNum >> 16), (byte)0, (byte)0 }).ToArray()).Take(10).ToArray();
            return Rc4(k, data);
        }
        int encObj = 4 + 2;                                                    // 1 page : objets 1..5 puis le dictionnaire de chiffrement
        string dict = $"<< /Filter /Standard /V 1 /R 2 /O {Hex(o)} /U {Hex(u)} /P {perms} >>";
        return BuildPdf(1, Enc, $"/Encrypt {encObj} 0 R /ID [{Hex(id)} {Hex(id)}]", dict);
    }

    static long PrivateMb() { using var p = Process.GetCurrentProcess(); p.Refresh(); return p.PrivateMemorySize64 / 1048576; }

    static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "scandium_engine_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Console.WriteLine("E1. Ouverture et rendu d'un PDF normal");
            string normal = Path.Combine(dir, "normal.pdf");
            File.WriteAllBytes(normal, BuildPdf(3));
            True("ouverture", PdfDocument.TryOpen(normal, null, out PdfDocument? doc, out OpenStatus st) && st == OpenStatus.Ok && doc != null);
            if (doc != null)
            {
                True("3 pages", doc.PageCount == 3);
                var (w, h) = doc.GetPageSize(0);
                True("page A4 (595 x 842 points)", Math.Abs(w - 595) < 1 && Math.Abs(h - 842) < 1, $"{w}x{h}");
                using (NativeDib d = doc.RenderDib(0, 1f, 1f, 0))
                    True("rendu : image de la taille de la page", Math.Abs(d.Width - 595) <= 2 && Math.Abs(d.Height - 842) <= 2, $"{d.Width}x{d.Height}");
                using (NativeDib? r = doc.RenderRegionAsync(1, 2f, 0, 0, 0, 400, 300, 0, null).GetAwaiter().GetResult())
                    True("rendu d'une zone a 200 % (400 x 300)", r != null && r.Width == 400 && r.Height == 300);
                using (NativeDib rot = doc.RenderDib(2, 1f, 1f, 90))
                    True("rotation 90 : largeur et hauteur echangees", Math.Abs(rot.Width - 842) <= 2 && Math.Abs(rot.Height - 595) <= 2);
                True("toutes les tailles de pages", doc.GetAllPageSizes().Length == 3);
                True("sommaire absent : liste vide", doc.GetOutline().Count == 0);
                doc.Dispose();
                True("document ferme : appel refuse proprement (pas de plantage)", Throws(() => doc.GetPageSize(0)));
            }
            True("fichier libere apres fermeture (suppression possible)", TryDelete(normal));

            Console.WriteLine("\nE2. Fichiers illisibles : refus propre, jamais de plantage");
            string garbage = Path.Combine(dir, "garbage.pdf");
            File.WriteAllBytes(garbage, Enumerable.Range(0, 2048).Select(i => (byte)((i * 131 + 17) & 255)).ToArray());
            True("octets quelconques : refuse", !PdfDocument.TryOpen(garbage, null, out PdfDocument? g1, out OpenStatus sg) && g1 == null && sg == OpenStatus.Error);
            string empty = Path.Combine(dir, "empty.pdf"); File.WriteAllBytes(empty, Array.Empty<byte>());
            True("fichier vide : refuse", !PdfDocument.TryOpen(empty, null, out PdfDocument? g2, out _) && g2 == null);
            True("fichier absent : refuse", !PdfDocument.TryOpen(Path.Combine(dir, "absent.pdf"), null, out PdfDocument? g3, out _) && g3 == null);
            True("dossier a la place d'un fichier : refuse", !PdfDocument.TryOpen(dir, null, out PdfDocument? g4, out _) && g4 == null);
            True("en-tete PDF seul : refuse", WriteAndTryOpen(dir, "header.pdf", Encoding.ASCII.GetBytes("%PDF-1.4\n")) == false);
            byte[] full = BuildPdf(3);
            bool noCrash = true;
            foreach (double frac in new[] { 0.3, 0.6, 0.9 })
            {
                try
                {
                    string cut = Path.Combine(dir, $"cut{frac}.pdf");
                    File.WriteAllBytes(cut, full.Take((int)(full.Length * frac)).ToArray());
                    if (PdfDocument.TryOpen(cut, null, out PdfDocument? t, out _) && t != null)
                    {
                        for (int i = 0; i < t.PageCount; i++) { try { using NativeDib d = t.RenderDib(i, 0.5f, 0.5f, 0); } catch (InvalidOperationException) { /* page perdue : erreur signalee, pas de plantage */ } }
                        t.Dispose();
                    }
                }
                catch (Exception e) when (e is not AccessViolationException) { noCrash = false; Console.WriteLine("   exception inattendue : " + e.GetType().Name + " " + e.Message); }
            }
            True("PDF tronque (30 %, 60 %, 90 %) : reparation ou refus, sans exception inattendue", noCrash);

            Console.WriteLine("\nE3. PDF protege par mot de passe");
            string locked = Path.Combine(dir, "locked.pdf");
            File.WriteAllBytes(locked, BuildEncryptedPdf("secret", "proprietaire"));
            True("sans mot de passe : « mot de passe requis »", !PdfDocument.TryOpen(locked, null, out PdfDocument? l0, out OpenStatus s0) && l0 == null && s0 == OpenStatus.PasswordRequired, s0.ToString());
            True("mauvais mot de passe : « incorrect »", !PdfDocument.TryOpen(locked, "faux", out PdfDocument? l1, out OpenStatus s1) && l1 == null && s1 == OpenStatus.WrongPassword, s1.ToString());
            bool okPw = PdfDocument.TryOpen(locked, "secret", out PdfDocument? l2, out OpenStatus s2);
            True("bon mot de passe : ouvert", okPw && l2 != null && s2 == OpenStatus.Ok && l2.PageCount == 1, s2.ToString());
            if (l2 != null)
            {
                using (NativeDib d = l2.RenderDib(0, 1f, 1f, 0)) True("page lisible apres deverrouillage", d.Width > 500);
                l2.Dispose();
            }

            Console.WriteLine("\nE4. Tres gros document (3000 pages)");
            string big = Path.Combine(dir, "big.pdf");
            File.WriteAllBytes(big, BuildPdf(3000));
            long before = PrivateMb();
            var sw = Stopwatch.StartNew();
            bool okBig = PdfDocument.TryOpen(big, null, out PdfDocument? bd, out _);
            True("ouverture", okBig && bd != null);
            if (bd != null)
            {
                True("3000 pages", bd.PageCount == 3000);
                True("ouverture en moins de 10 s", sw.Elapsed.TotalSeconds < 10, $"{sw.Elapsed.TotalSeconds:0.0} s");
                True("tailles de toutes les pages", bd.GetAllPageSizes().Length == 3000);
                foreach (int pg in new[] { 0, 1500, 2999 })
                    using (NativeDib d = bd.RenderDib(pg, 1f, 1f, 0)) True($"rendu page {pg + 1}", d.Width > 500);
                for (int i = 0; i < 300; i++) { using NativeDib d = bd.RenderDib(i * 10, 1f, 1f, 0); }
                long during = PrivateMb();
                bd.TrimEngineMemory();
                bd.Dispose();
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long after = PrivateMb();
                Console.WriteLine($"   memoire privee : avant {before} Mo, pendant {during} Mo, apres fermeture {after} Mo");
                True("la memoire est rendue a la fermeture (moins de 80 Mo de plus qu'avant)", after - before < 80, $"avant {before}, apres {after}");
                True("gros fichier libere apres fermeture", TryDelete(big));
            }

            Console.WriteLine("\nE5. Fichier supprime pendant qu'il est ouvert");
            string doomed = Path.Combine(dir, "doomed.pdf");
            File.WriteAllBytes(doomed, BuildPdf(5));
            if (PdfDocument.TryOpen(doomed, null, out PdfDocument? dd, out _) && dd != null)
            {
                using (NativeDib d = dd.RenderDib(0, 1f, 1f, 0)) True("page 1 rendue avant la suppression", d.Width > 500);
                bool deleted = TryDelete(doomed);
                Console.WriteLine(deleted ? "   le fichier a pu etre supprime pendant l'ouverture" : "   Windows refuse de supprimer un fichier ouvert");
                bool survived = true;
                try { using NativeDib d = dd.RenderDib(3, 1f, 1f, 0); }
                catch (InvalidOperationException) { survived = true; }            // erreur signalee proprement : acceptable
                catch (Exception e) when (e is not AccessViolationException) { survived = false; Console.WriteLine("   exception inattendue : " + e.GetType().Name); }
                True("rendu apres suppression : page rendue ou erreur signalee, sans plantage", survived);
                dd.Dispose();
                True("apres fermeture le fichier n'est plus verrouille", !File.Exists(doomed) || TryDelete(doomed));
            }
            else True("ouverture du fichier a supprimer", false);

            Console.WriteLine("\nE6. Copie temporaire (annotations d'un onglet deplace vers une autre fenetre)");
            string src = Path.Combine(dir, "src.pdf"), copy = Path.Combine(dir, "copy.pdf");
            File.WriteAllBytes(src, BuildPdf(4));
            if (PdfDocument.TryOpen(src, null, out PdfDocument? sd, out _) && sd != null)
            {
                bool saved = sd.Save(copy, incremental: false);
                True("copie ecrite", saved && File.Exists(copy) && new FileInfo(copy).Length > 200);
                sd.Dispose();
                True("la copie s'ouvre avec le meme nombre de pages", PdfDocument.TryOpen(copy, null, out PdfDocument? cd, out _) && cd != null && cd.PageCount == 4);
                if (PdfDocument.TryOpen(copy, null, out PdfDocument? cd2, out _) && cd2 != null)
                {
                    True("enregistrer la copie SUR le fichier d'origine (tout reecrire)", cd2.Save(src, incremental: false));
                    cd2.Dispose();
                }
                True("l'original enregistre reste lisible", PdfDocument.TryOpen(src, null, out PdfDocument? od, out _) && od != null && od.PageCount == 4);
                if (PdfDocument.TryOpen(src, null, out PdfDocument? od2, out _) && od2 != null) od2.Dispose();
            }
            else True("ouverture de la source", false);

            Console.WriteLine("\nE7. Plusieurs documents a la fois (10 onglets) puis fermeture");
            long mem0 = PrivateMb();
            var docs = new List<PdfDocument>();
            for (int i = 0; i < 10; i++)
            {
                string f = Path.Combine(dir, $"tab{i}.pdf");
                File.WriteAllBytes(f, BuildPdf(200));
                if (PdfDocument.TryOpen(f, null, out PdfDocument? td, out _) && td != null)
                {
                    for (int pg = 0; pg < 20; pg++) { using NativeDib d = td.RenderDib(pg, 1.5f, 1.5f, 0); }
                    docs.Add(td);
                }
            }
            True("10 documents ouverts", docs.Count == 10);
            long mem10 = PrivateMb();
            foreach (PdfDocument d in docs) d.TrimEngineMemory();                 // ce que fait l'application quand on quitte un onglet
            long memTrim = PrivateMb();
            foreach (PdfDocument d in docs) d.Dispose();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memEnd = PrivateMb();
            Console.WriteLine($"   memoire privee : depart {mem0} Mo, 10 onglets {mem10} Mo, onglets allegés {memTrim} Mo, tout ferme {memEnd} Mo");
            True("allegement des onglets inactifs : la memoire ne remonte pas", memTrim <= mem10 + 5, $"{mem10} -> {memTrim}");
            True("tout ferme : memoire revenue pres du depart (moins de 60 Mo de plus)", memEnd - mem0 < 60, $"depart {mem0}, fin {memEnd}");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        Console.WriteLine($"\n{total - fails}/{total} verifications du moteur reussies");
        return fails == 0 ? 0 : 1;
    }

    static bool Throws(Action a)
    {
        try { a(); return false; }
        catch (ObjectDisposedException) { return true; }
        catch (InvalidOperationException) { return true; }
    }

    static bool TryDelete(string path)
    {
        try { File.Delete(path); return !File.Exists(path); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static bool WriteAndTryOpen(string dir, string name, byte[] data)
    {
        string p = Path.Combine(dir, name);
        File.WriteAllBytes(p, data);
        bool ok = PdfDocument.TryOpen(p, null, out PdfDocument? d, out _);
        d?.Dispose();
        return ok;
    }
}
