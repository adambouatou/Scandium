// =============================================================================
//  AppData.cs - reglages, historique des fichiers et favoris (fichier JSON)
//  %LOCALAPPDATA%\Scandium\data.json
//  Equivalent de SumatraPDF-settings.txt : etat de lecture par fichier, liste des
//  fichiers recents / "frequemment lus", favoris, session precedente.
// =============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Scandium;

internal enum ColorMode { Normal, Inverted, Sepia }

internal sealed class AppSettings
{
    public bool RememberState { get; set; } = true;          // reprendre la lecture de chaque fichier
    public bool RestoreSession { get; set; } = true;         // rouvrir les onglets au demarrage
    public DisplayChoice DefaultDisplay { get; set; } = DisplayChoice.Automatic;   // comme SumatraPDF : "Automatique" par defaut
    public int WheelNotchesPerPage { get; set; } = 1;        // page par page, page entiere visible : crans de molette par page (SumatraPDF : 3)
    public double DefaultZoom { get; set; } = Z.FitPage;     // pourcentage ou mode Z.Fit*
    public string Language { get; set; } = "Auto";            // Auto (langue de Windows) / fr / en / es / de
    public string Theme { get; set; } = "System";            // System / Light / Dark
    public bool OpenInNewTab { get; set; } = true;           // un fichier ouvert depuis l'application s'ouvre dans un nouvel onglet (sinon : dans une nouvelle fenêtre)
    public bool ShowHome { get; set; } = true;               // "+" / Ctrl+T ouvre la page d'accueil (sinon : sélecteur de fichier)
    public bool ShowRecent { get; set; } = true;             // section "Récemment ouverts"
    public bool ShowFavoritesHome { get; set; } = true;      // section "Favoris"
    public bool ShowToolbar { get; set; } = true;
    public bool ShowMenuBar { get; set; }                    // barre de menus classique (Fichier, Affichage, ...) au-dessus de la barre d'outils
    public List<string> HiddenToolbarItems { get; set; } = new();   // boutons de la barre d'outils masques (identifiants de ToolbarLayout)
    public bool ShowSidebar { get; set; } = true;
    public double SidebarWidth { get; set; } = 280;
    public bool ShowScrollbars { get; set; } = true;
    public bool ShowLinks { get; set; }
    public ColorMode Colors { get; set; } = ColorMode.Normal;
    public List<string> Session { get; set; } = new();        // onglets ouverts a la fermeture
    public List<string> SessionPending { get; set; } = new(); // onglets des fenetres deja fermees pendant que d'autres restaient ouvertes
    public string? LastPrinter { get; set; }                  // derniere imprimante utilisee
}

/// <summary>Ce qui est memorise pour chaque fichier ouvert.</summary>
internal sealed class FileRecord
{
    public string Path { get; set; } = "";
    public int OpenCount { get; set; }
    public DateTime LastOpenedUtc { get; set; } = DateTime.UtcNow;
    public bool Pinned { get; set; }
    public int PageCount { get; set; }

    // Etat de lecture
    public int Page { get; set; } = 1;
    public double ScrollX { get; set; } = -1;      // position du coin de la vue sur la page (fraction), -1 = marge visible
    public double ScrollY { get; set; } = -1;
    public double Zoom { get; set; } = Z.FitPage;
    public int Rotation { get; set; }
    public PageArrangement Layout { get; set; } = PageArrangement.Single;
    public bool Continuous { get; set; } = true;
    public bool R2L { get; set; }
}

internal sealed class FavoriteEntry
{
    public string Path { get; set; } = "";
    public int Page { get; set; }
    public string Name { get; set; } = "";
    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;     // pour fusionner avec les autres fenetres
}

internal sealed class AppData
{
    public AppSettings Settings { get; set; } = new();
    public List<FileRecord> Files { get; set; } = new();
    public List<FavoriteEntry> Favorites { get; set; } = new();

    // ---------------------------------------------------------------------
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private const int MaxFiles = 300;

    [JsonIgnore] private Dictionary<string, string>? _settingsBaseline;     // reglages tels qu'a notre dernier chargement / enregistrement
    [JsonIgnore] public string FilePath { get; private set; } = "";
    [JsonIgnore] public DateTime LoadedUtc { get; private set; } = DateTime.UtcNow;     // pour fusionner avec les autres fenetres

    public static AppData Load(string? overrideFolder = null)
    {
        string dir = overrideFolder ?? AppPaths.DataDir;
        string file = System.IO.Path.Combine(dir, "data.json");

        AppData data = new();
        try
        {
            if (File.Exists(file))
                data = JsonSerializer.Deserialize<AppData>(File.ReadAllText(file), Json) ?? new AppData();
        }
        catch (Exception)
        {
            data = new AppData();       // fichier illisible : on repart de zero (jamais d'exception)
            try { File.Copy(file, file + ".corrupt", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // mais on garde l'ancien fichier : le prochain enregistrement l'ecraserait
        }
        data.FilePath = file;
        data.LoadedUtc = DateTime.UtcNow;
        data.Settings ??= new AppSettings();
        data.Files ??= new List<FileRecord>();
        data.Favorites ??= new List<FavoriteEntry>();
        data.Settings.HiddenToolbarItems ??= new List<string>();      // un "null" dans le fichier ne doit jamais faire planter
        data.Settings.Session ??= new List<string>();
        data.Settings.SessionPending ??= new List<string>();
        data.Settings.ShowScrollbars = true;          // reglages retires de la page Parametres : valeurs par defaut imposees
        data.Settings.WheelNotchesPerPage = 1;
        data._settingsBaseline = SnapshotSettings(data.Settings);
        if (overrideFolder == null) L.Set(data.Settings.Language);     // la langue doit etre connue avant de construire l'interface (pas pour une lecture "secondaire")
        return data;
    }

    public void Save()
    {
        try
        {
            // On garde les fichiers epingles et les plus recents.
            if (Files.Count > MaxFiles)
            {
                Files = Files.OrderByDescending(f => f.Pinned).ThenByDescending(f => f.LastOpenedUtc)
                             .Take(MaxFiles).ToList();
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            MergeFromOtherWindows();
            string tmp = FilePath + "." + Environment.ProcessId + ".tmp";      // un nom par fenetre : pas de collision
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
            LoadedUtc = DateTime.UtcNow;
            _settingsBaseline = SnapshotSettings(Settings);
        }
        catch (Exception)
        {
            // Dossier en lecture seule, disque plein : ce ne sont que des preferences.
        }
    }

    private static Dictionary<string, string> SnapshotSettings(AppSettings s)
    {
        var d = new Dictionary<string, string>();
        foreach (var p in typeof(AppSettings).GetProperties())
            if (p.CanRead && p.CanWrite) d[p.Name] = JsonSerializer.Serialize(p.GetValue(s), p.PropertyType, Json);
        return d;
    }

    /// <summary>
    /// Un reglage modifie dans une AUTRE fenetre (donc different du fichier ET inchange chez nous depuis notre chargement)
    /// est conserve : sinon la derniere fenetre a enregistrer effacerait les reglages de toutes les autres.
    /// </summary>
    private void AdoptOtherWindowsSettings(AppSettings? diskSettings)
    {
        if (diskSettings == null || _settingsBaseline == null) return;
        Dictionary<string, string> theirs = SnapshotSettings(diskSettings);
        Dictionary<string, string> ours = SnapshotSettings(Settings);
        foreach (var p in typeof(AppSettings).GetProperties())
        {
            if (!p.CanRead || !p.CanWrite) continue;
            string n = p.Name;
            if (!_settingsBaseline.TryGetValue(n, out string? b) || !theirs.TryGetValue(n, out string? t)) continue;
            if (ours[n] == b && t != b)
            {
                try { p.SetValue(Settings, JsonSerializer.Deserialize(t, p.PropertyType, Json)); } catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) { }   // reglage illisible : la valeur par defaut reste
            }
        }
    }

    /// <summary>
    /// Plusieurs fenetres = plusieurs processus qui ecrivent le meme fichier. Avant d'ecrire, on reprend les fichiers
    /// ouverts par une autre fenetre depuis notre chargement, pour ne pas les effacer.
    /// </summary>
    private void MergeFromOtherWindows()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            AppData? disk = JsonSerializer.Deserialize<AppData>(File.ReadAllText(FilePath), Json);
            if (disk?.Files == null) return;
            AdoptOtherWindowsSettings(disk.Settings);
            foreach (FileRecord r in disk.Files)
                if (r.LastOpenedUtc > LoadedUtc && Find(r.Path) == null) Files.Add(r);
            if (disk.Favorites != null)
                foreach (FavoriteEntry f in disk.Favorites)
                    if (f.AddedUtc > LoadedUtc && FindFavorite(f.Path, f.Page) == null) Favorites.Add(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { /* fichier en cours d'ecriture par l'autre fenetre : on ecrit quand meme le notre */ }
    }

    // ---------------------------------------------------------------------
    //  Historique
    // ---------------------------------------------------------------------
    public FileRecord? Find(string path) =>
        Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));

    public FileRecord GetOrCreate(string path)
    {
        FileRecord? r = Find(path);
        if (r == null)
        {
            r = new FileRecord { Path = path };
            Files.Add(r);
        }
        return r;
    }

    public void MarkOpened(string path)
    {
        FileRecord r = GetOrCreate(path);
        r.OpenCount++;
        r.LastOpenedUtc = DateTime.UtcNow;
    }

    // File.Exists sur un partage reseau hors ligne peut bloquer plusieurs secondes : le resultat est garde 20 s
    // (la page d'accueil est reconstruite a chaque changement d'onglet ou de theme).
    private static readonly Dictionary<string, (bool Exists, DateTime At)> ExistsCache = new(StringComparer.OrdinalIgnoreCase);

    private static bool ExistsCached(string path)
    {
        lock (ExistsCache)
        {
            if (ExistsCache.TryGetValue(path, out var c) && (DateTime.UtcNow - c.At).TotalSeconds < 20) return c.Exists;
            bool e = File.Exists(path);
            ExistsCache[path] = (e, DateTime.UtcNow);
            return e;
        }
    }

    public IEnumerable<FileRecord> Recent(int max) =>
        Files.Where(f => ExistsCached(f.Path)).OrderByDescending(f => f.LastOpenedUtc).Take(max);

    public void Forget(string path) => Files.RemoveAll(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------------
    //  Favoris
    // ---------------------------------------------------------------------
    public FavoriteEntry? FindFavorite(string path, int page) =>
        Favorites.FirstOrDefault(f => f.Page == page && string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ajoute le favori s'il n'existe pas, le retire sinon. Renvoie true s'il a ete ajoute.</summary>
    public bool ToggleFavorite(string path, int page, string name)
    {
        FavoriteEntry? existing = FindFavorite(path, page);
        if (existing != null)
        {
            Favorites.Remove(existing);
            return false;
        }
        Favorites.Add(new FavoriteEntry { Path = path, Page = page, Name = name });
        return true;
    }
}


/// <summary>Dossier des donnees de l'application (%LOCALAPPDATA%\Scandium). L'ancien dossier "FluentPdfReader" est renomme au premier acces.</summary>
internal static class AppPaths
{
    public static string DataDir { get; } = Resolve();

    private static string Resolve()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string dir = System.IO.Path.Combine(root, "Scandium"), old = System.IO.Path.Combine(root, "FluentPdfReader");
        try { if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* autre fenetre en train de le faire, dossier verrouille... : on repart simplement d'un dossier neuf */ }
        return dir;
    }
}
