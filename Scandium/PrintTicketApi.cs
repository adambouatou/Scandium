using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Xml.Linq;

namespace Scandium;

/// <summary>Une valeur possible d'une option d'imprimante (ex. "Agrafe en haut a gauche").</summary>
internal sealed record PtOption(string Name, string Display);

/// <summary>Une option d'imprimante annoncee par le pilote (agrafage, perforation, bac de sortie, economie de toner...).</summary>
internal sealed class PtFeature
{
    public string Name = "";
    public string Display = "";
    public List<PtOption> Options = new();
    /// <summary>Index de la valeur actuelle dans Options, -1 si le pilote n'en declare pas.</summary>
    public int Selected = -1;
    public string Key => PrintTicketApi.LocalName(Name);
}

/// <summary>
/// Options PROPRES a l'imprimante, telles que les declare son pilote (Windows "Print Schema", prntvpt.dll).
/// C'est la meme source que la boite "Preferences" de l'imprimante : on obtient donc toutes les options, quelle que soit l'imprimante.
/// Principe : DEVMODE -> PrintTicket (XML) -> on lit les capacites + les valeurs -> on modifie une valeur -> le pilote valide -> DEVMODE.
/// </summary>
internal static class PrintTicketApi
{
    private const int ScopeJob = 3;                 // kPTJobScope : tout (travail, document, page)
    private const int BaseUserDefaultDevMode = 1;   // kUserDefaultDevmode

    [DllImport("prntvpt.dll", CharSet = CharSet.Unicode)]
    private static extern int PTOpenProvider(string printerName, int version, out IntPtr provider);
    [DllImport("prntvpt.dll")]
    private static extern int PTCloseProvider(IntPtr provider);
    [DllImport("prntvpt.dll")]
    private static extern int PTReleaseMemory(IntPtr buffer);
    [DllImport("prntvpt.dll")]
    private static extern int PTGetPrintCapabilities(IntPtr provider, IStream? ticket, IStream caps, [MarshalAs(UnmanagedType.BStr)] out string? error);
    [DllImport("prntvpt.dll")]
    private static extern int PTConvertDevModeToPrintTicket(IntPtr provider, int cbDevMode, byte[] devMode, int scope, IStream ticket);
    [DllImport("prntvpt.dll")]
    private static extern int PTConvertPrintTicketToDevMode(IntPtr provider, IStream ticket, int baseType, int scope, out int cbDevMode, out IntPtr devMode, [MarshalAs(UnmanagedType.BStr)] out string? error);
    [DllImport("prntvpt.dll")]
    private static extern int PTMergeAndValidatePrintTicket(IntPtr provider, IStream baseTicket, IStream? deltaTicket, int scope, IStream result, [MarshalAs(UnmanagedType.BStr)] out string? error);
    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(IntPtr hGlobal, [MarshalAs(UnmanagedType.Bool)] bool deleteOnRelease, out IStream stream);

    // ------------------------------------------------------------------ flux COM
    private static IStream NewStream(byte[]? content = null)
    {
        Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(IntPtr.Zero, true, out IStream s));
        if (content != null && content.Length > 0) { s.Write(content, content.Length, IntPtr.Zero); Rewind(s); }
        return s;
    }

    private static void Rewind(IStream s) => s.Seek(0, 0, IntPtr.Zero);

    private static byte[] ReadAll(IStream s)
    {
        s.Stat(out STATSTG st, 1);                       // STATFLAG_NONAME
        int size = (int)Math.Min(st.cbSize, int.MaxValue);
        Rewind(s);
        var buf = new byte[size];
        if (size > 0) s.Read(buf, size, IntPtr.Zero);
        return buf;
    }

    private static XDocument LoadXml(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return XDocument.Load(ms);
    }

    private static byte[] ToBytes(XDocument doc) => new UTF8Encoding(false).GetBytes(doc.ToString(SaveOptions.DisableFormatting));

    // ------------------------------------------------------------------ API
    /// <summary>Liste les options de l'imprimante (avec la valeur courante d'apres ce DEVMODE). Liste vide si indisponible.</summary>
    public static List<PtFeature> Query(string printer, byte[] devMode)
    {
        IntPtr h = IntPtr.Zero;
        try
        {
            if (PTOpenProvider(printer, 1, out h) < 0 || h == IntPtr.Zero) return new();
            IStream ticket = NewStream();
            if (PTConvertDevModeToPrintTicket(h, devMode.Length, devMode, ScopeJob, ticket) < 0) return new();
            Rewind(ticket);
            IStream caps = NewStream();
            if (PTGetPrintCapabilities(h, ticket, caps, out _) < 0) return new();
            return Parse(LoadXml(ReadAll(caps)), LoadXml(ReadAll(ticket)));
        }
        catch (Exception) { return new(); }
        finally { if (h != IntPtr.Zero) PTCloseProvider(h); }
    }

    /// <summary>Change UNE option et renvoie le DEVMODE valide par le pilote (qui peut ajuster d'autres options en conflit). Null si impossible.</summary>
    public static byte[]? SetOption(string printer, byte[] devMode, string featureName, string optionName)
    {
        IntPtr h = IntPtr.Zero;
        try
        {
            if (PTOpenProvider(printer, 1, out h) < 0 || h == IntPtr.Zero) return null;
            IStream ticket = NewStream();
            if (PTConvertDevModeToPrintTicket(h, devMode.Length, devMode, ScopeJob, ticket) < 0) return null;
            XDocument doc = LoadXml(ReadAll(ticket));
            if (!ApplyOption(doc, featureName, optionName)) return null;

            Rewind(ticket);
            IStream delta = NewStream(ToBytes(doc));
            IStream merged = NewStream();
            if (PTMergeAndValidatePrintTicket(h, ticket, delta, ScopeJob, merged, out _) < 0) return null;
            Rewind(merged);
            if (PTConvertPrintTicketToDevMode(h, merged, BaseUserDefaultDevMode, ScopeJob, out int cb, out IntPtr ptr, out _) < 0 || ptr == IntPtr.Zero || cb <= 0)
                return null;
            try
            {
                var result = new byte[cb];
                Marshal.Copy(ptr, result, 0, cb);
                return result;
            }
            finally { PTReleaseMemory(ptr); }
        }
        catch (Exception) { return null; }
        finally { if (h != IntPtr.Zero) PTCloseProvider(h); }
    }

    /// <summary>
    /// Impose orientation / recto-verso / couleur par le PrintTicket (la voie officielle des pilotes modernes) : certains pilotes
    /// ignorent le DEVMODE classique ou y mettent leur propre reglage (ex. recto verso par defaut). Renvoie le DEVMODE corrige, ou null si rien a faire.
    /// </summary>
    public static byte[]? Enforce(string printer, byte[] devMode, bool? landscape, PrintDuplex? duplex, bool? color)
    {
        var wanted = new List<(string[] Features, string[] Options)>();
        if (landscape != null) wanted.Add((new[] { "PageOrientation" }, new[] { landscape == true ? "Landscape" : "Portrait" }));
        if (duplex != null)
            wanted.Add((new[] { "JobDuplexAllDocumentsContiguously", "DocumentDuplex" },
                        new[] { duplex == PrintDuplex.LongEdge ? "TwoSidedLongEdge" : duplex == PrintDuplex.ShortEdge ? "TwoSidedShortEdge" : "OneSided" }));
        if (color != null) wanted.Add((new[] { "PageOutputColor" }, color == true ? new[] { "Color" } : new[] { "Monochrome", "Grayscale" }));
        if (wanted.Count == 0) return null;

        IntPtr h = IntPtr.Zero;
        try
        {
            if (PTOpenProvider(printer, 1, out h) < 0 || h == IntPtr.Zero) return null;
            IStream ticket = NewStream();
            if (PTConvertDevModeToPrintTicket(h, devMode.Length, devMode, ScopeJob, ticket) < 0) return null;
            Rewind(ticket);
            IStream capsStream = NewStream();
            if (PTGetPrintCapabilities(h, ticket, capsStream, out _) < 0) return null;
            XDocument caps = LoadXml(ReadAll(capsStream));
            XDocument doc = LoadXml(ReadAll(ticket));

            bool any = false;
            foreach ((string[] features, string[] options) in wanted)
            {
                XElement? f = caps.Descendants().FirstOrDefault(x => x.Name.LocalName == "Feature" && Attr(x, "name") is { } n && features.Contains(LocalName(n)));
                if (f == null) continue;
                foreach (string opt in options)
                {
                    string? full = f.Elements().Where(x => x.Name.LocalName == "Option").Select(x => Attr(x, "name"))
                                    .FirstOrDefault(n => n != null && LocalName(n).Equals(opt, StringComparison.OrdinalIgnoreCase));
                    if (full == null) continue;
                    any |= ApplyOption(doc, Attr(f, "name")!, full);
                    break;
                }
            }
            if (!any) return null;

            Rewind(ticket);
            IStream delta = NewStream(ToBytes(doc));
            IStream merged = NewStream();
            if (PTMergeAndValidatePrintTicket(h, ticket, delta, ScopeJob, merged, out _) < 0) return null;
            Rewind(merged);
            if (PTConvertPrintTicketToDevMode(h, merged, BaseUserDefaultDevMode, ScopeJob, out int cb, out IntPtr ptr, out _) < 0 || ptr == IntPtr.Zero || cb <= 0)
                return null;
            try
            {
                var result = new byte[cb];
                Marshal.Copy(ptr, result, 0, cb);
                return result;
            }
            finally { PTReleaseMemory(ptr); }
        }
        catch (Exception) { return null; }
        finally { if (h != IntPtr.Zero) PTCloseProvider(h); }
    }

    // ------------------------------------------------------------------ XML (testable sans imprimante)
    public static string LocalName(string qname)
    {
        int i = qname.IndexOf(':');
        return i >= 0 ? qname[(i + 1)..] : qname;
    }

    private static string? Attr(XElement e, string name) => (string?)e.Attribute(name);

    private static string? DisplayOf(XElement e)
    {
        foreach (XElement p in e.Elements().Where(x => x.Name.LocalName == "Property" && LocalName(Attr(x, "name") ?? "") == "DisplayName"))
        {
            string? v = p.Elements().FirstOrDefault(x => x.Name.LocalName == "Value")?.Value;
            if (!string.IsNullOrWhiteSpace(v)) return v!.Trim();
        }
        return null;
    }

    /// <summary>Options a deux ou plus de valeurs, avec leur valeur actuelle lue dans le ticket.</summary>
    public static List<PtFeature> Parse(XDocument caps, XDocument ticket)
    {
        var current = new Dictionary<string, string>();
        foreach (XElement f in ticket.Descendants().Where(x => x.Name.LocalName == "Feature"))
        {
            string? n = Attr(f, "name");
            string? o = f.Elements().FirstOrDefault(x => x.Name.LocalName == "Option") is { } opt ? Attr(opt, "name") : null;
            if (n != null && o != null) current[n] = o;
        }

        var list = new List<PtFeature>();
        var seen = new HashSet<string>();
        foreach (XElement f in caps.Descendants().Where(x => x.Name.LocalName == "Feature"))
        {
            string? name = Attr(f, "name");
            if (name == null || !seen.Add(name)) continue;
            // PickMany (choix multiples) : non gere ici
            string? selType = f.Elements().Where(x => x.Name.LocalName == "Property" && LocalName(Attr(x, "name") ?? "") == "SelectionType")
                               .Select(x => x.Elements().FirstOrDefault(y => y.Name.LocalName == "Value")?.Value).FirstOrDefault();
            if (selType != null && LocalName(selType.Trim()).Equals("PickMany", StringComparison.OrdinalIgnoreCase)) continue;

            var feat = new PtFeature { Name = name };
            feat.Display = Friendly.Contains(LocalName(name)) ? Humanize(name) : DisplayOf(f) ?? Humanize(name);
            foreach (XElement o in f.Elements().Where(x => x.Name.LocalName == "Option"))
            {
                string? on = Attr(o, "name");
                if (on == null) continue;
                feat.Options.Add(new PtOption(on, DisplayOf(o) ?? Humanize(on)));
            }
            if (feat.Options.Count < 2) continue;
            if (current.TryGetValue(name, out string? cur)) feat.Selected = feat.Options.FindIndex(x => x.Name == cur);
            list.Add(feat);
        }
        return list;
    }

    /// <summary>Remplace la valeur d'une option dans le ticket (en gardant les espaces de noms du pilote). False si l'option n'existe pas.</summary>
    public static bool ApplyOption(XDocument ticket, string featureName, string optionName)
    {
        XElement? root = ticket.Root;
        if (root == null) return false;
        XNamespace psf = root.Name.Namespace;
        XElement? feat = root.Descendants().FirstOrDefault(x => x.Name.LocalName == "Feature" && Attr(x, "name") == featureName);
        if (feat == null)
        {
            feat = new XElement(psf + "Feature", new XAttribute("name", featureName));
            root.Add(feat);
        }
        feat.Elements().Where(x => x.Name.LocalName == "Option").Remove();
        feat.Add(new XElement(psf + "Option", new XAttribute("name", optionName)));
        return true;
    }

    private static readonly Dictionary<string, string> French = new(StringComparer.OrdinalIgnoreCase)
    {
        ["JobStapleAllDocuments"] = L.T("Agrafage"), ["JobHolePunch"] = L.T("Perforation"), ["JobHolePunchAllDocuments"] = L.T("Perforation"),
        ["JobOutputBin"] = L.T("Bac de sortie"), ["PageOutputBin"] = L.T("Bac de sortie"), ["JobFoldAllDocuments"] = L.T("Pliage"),
        ["PageOutputQuality"] = L.T("Qualité de sortie"), ["PageResolution"] = L.T("Résolution"), ["PageMediaType"] = L.T("Type de papier"),
        ["PageInputBin"] = L.T("Bac d'entrée"), ["JobInputBin"] = L.T("Bac d'entrée"), ["PageBorderless"] = L.T("Impression sans bordure"),
        ["PageOutputColor"] = L.T("Couleur"), ["PageOrientation"] = L.T("Orientation"), ["PageMediaSize"] = L.T("Format du papier"),
        ["JobDuplexAllDocumentsContiguously"] = L.T("Recto verso"), ["DocumentDuplex"] = L.T("Recto verso"), ["JobBindAllDocuments"] = L.T("Reliure"),
        ["JobPageOrderAllDocuments"] = L.T("Ordre des pages"), ["PageScaling"] = L.T("Mise à l'échelle"), ["PagePhotoPrintingIntent"] = L.T("Impression photo"),
        ["PageTrueTypeFontMode"] = L.T("Polices TrueType"), ["PageICMRenderingIntent"] = L.T("Rendu des couleurs"), ["PageColorManagement"] = L.T("Gestion des couleurs"),
        ["DocumentNUp"] = L.T("Pages par feuille"), ["JobNUpAllDocumentsContiguously"] = L.T("Pages par feuille"),
        ["None"] = L.T("Aucun"), ["Auto"] = L.T("Automatique"), ["AutoSelect"] = L.T("Sélection automatique"), ["Standard"] = L.T("Standard"), ["Normal"] = L.T("Normal"),
        ["Draft"] = L.T("Brouillon"), ["High"] = L.T("Élevée"), ["Best"] = L.T("Meilleure"), ["Photographic"] = L.T("Photo"), ["Plain"] = L.T("Papier ordinaire"),
        ["OneSided"] = L.T("Recto seul"), ["TwoSidedLongEdge"] = L.T("Recto verso (bord long)"), ["TwoSidedShortEdge"] = L.T("Recto verso (bord court)"),
        ["Monochrome"] = L.T("Noir et blanc"), ["Color"] = L.T("Couleur"), ["Grayscale"] = L.T("Niveaux de gris"),
        ["Portrait"] = L.T("Portrait"), ["Landscape"] = L.T("Paysage"),
        ["StapleTopLeft"] = L.T("Agrafe en haut à gauche"), ["StapleTopRight"] = L.T("Agrafe en haut à droite"),
        ["StapleBottomLeft"] = L.T("Agrafe en bas à gauche"), ["StapleBottomRight"] = L.T("Agrafe en bas à droite"),
        ["StapleDualLeft"] = L.T("Deux agrafes à gauche"), ["StapleDualTop"] = L.T("Deux agrafes en haut"), ["StapleDualRight"] = L.T("Deux agrafes à droite"),
        ["StapleDualBottom"] = L.T("Deux agrafes en bas"), ["SaddleStitch"] = L.T("Piqûre à cheval"),
        ["Off"] = L.T("Désactivé"), ["On"] = L.T("Activé"), ["Enabled"] = L.T("Activé"), ["Disabled"] = L.T("Désactivé"),
        ["Left"] = L.T("Gauche"), ["Right"] = L.T("Droite"), ["Top"] = L.T("Haut"), ["Bottom"] = L.T("Bas")
    };

    /// <summary>Options comprehensibles par tout le monde (agrafage, perforation, bac de sortie...). Les options techniques ou propres au constructeur ne sont pas proposees.</summary>
    private static readonly HashSet<string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        "JobStapleAllDocuments", "JobHolePunch", "JobHolePunchAllDocuments", "JobOutputBin", "PageOutputBin",
        "JobFoldAllDocuments", "JobBindAllDocuments", "PageBorderless", "PageOutputQuality", "JobPageOrderAllDocuments", "PagePhotoPrintingIntent"
    };
    public static bool IsFriendly(string key) => Friendly.Contains(key);

    /// <summary>Nom lisible quand le pilote ne fournit pas de nom : "JobStapleAllDocuments" -> "Agrafage" ou "Job Staple All Documents".</summary>
    public static string Humanize(string qname)
    {
        string n = LocalName(qname);
        if (French.TryGetValue(n, out string? fr)) return fr;
        var sb = new StringBuilder();
        for (int i = 0; i < n.Length; i++)
        {
            char c = n[i];
            if (i > 0 && (char.IsUpper(c) && !char.IsUpper(n[i - 1]) || char.IsDigit(c) && !char.IsDigit(n[i - 1]))) sb.Append(' ');
            sb.Append(c == '_' ? ' ' : c);
        }
        return sb.ToString();
    }
}
