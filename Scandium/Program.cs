using System;
using System.Linq;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Scandium;

/// <summary>
/// Point d'entree ecrit a la main (au lieu de celui genere par XAML) : TOUTE erreur de demarrage est ecrite dans
/// %LOCALAPPDATA%\Scandium\crash.log et affichee, au lieu d'un simple "code 0xe0434352".
/// </summary>
public static class Program
{
    /// <summary>
    /// Journal de demarrage MINIMAL (startup.log) : aucune dependance vers le reste de l'application, donc il fonctionne meme si
    /// une classe de l'application plante a l'initialisation. Chaque etape y est notee : la derniere ligne dit jusqu'ou on est alle.
    /// </summary>
    internal static void Trace(string text)
    {
        try
        {
            string dir = System.IO.Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? System.IO.Path.GetTempPath(), "Scandium");
            System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, "startup.log");
            if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length > 256 * 1024) System.IO.File.Delete(file);
            System.IO.File.AppendAllText(file, $"[{DateTime.Now:HH:mm:ss.fff}] {Environment.ProcessId}: {text}\r\n");
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Point d'entree MINIMAL : il ne touche a aucun type WinUI. Tout le demarrage est dans Run (compilee seulement a son premier appel) :
    /// si Windows n'a pas encore fini d'analyser les fichiers qu'une compilation vient d'ecrire (antivirus / SmartScreen), le chargement d'une
    /// bibliotheque echoue AU MOMENT de l'appel de Run. L'erreur est alors notee dans startup.log et le demarrage est REESSAYE apres une courte
    /// attente, au lieu de tuer le processus (code 0xe0434352) avant la moindre ligne de journal.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        Trace("Main : debut");
        // Fichiers lancés depuis l'Explorateur : on les confie à la fenêtre déjà ouverte AVANT de créer la moindre interface.
        try { if (TryForwardToLeader(args)) return 0; }
        catch (Exception ex) { Trace("Redirection vers la fenêtre existante impossible : " + ex.Message); }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Trace("Fin du processus, code " + Environment.ExitCode);
        const int attempts = 5;
        for (int attempt = 1; ; attempt++)
        {
            try { return Run(args); }
            catch (Exception ex) when (attempt < attempts && IsLoadFailure(ex))
            {
                Trace($"Chargement impossible (essai {attempt}/{attempts}), nouvel essai dans 1,5 s : {ex.GetType().Name} - {ex.Message}");
                Thread.Sleep(1500);
            }
            catch (Exception ex)
            {
                Trace("ERREUR de demarrage : " + ex);
                try { CrashLog.Show("Impossible de demarrer l'application", ex); } catch (Exception) { }
                return 1;
            }
        }
    }

    /// <summary>Echec de chargement d'un fichier (verrouille, incomplet, en cours d'analyse...) : un nouvel essai peut reussir.</summary>
    private static bool IsLoadFailure(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
            if (e is System.IO.FileLoadException or System.IO.FileNotFoundException or System.IO.IOException or BadImageFormatException or TypeLoadException or TypeInitializationException)
                return true;
        return false;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args)
    {
        try
        {
            CrashLog.Write("Demarrage", null);
            // Meme une exception "geree" juste avant un plantage est notee (la derniere ligne du journal est la bonne piste).
            AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
            {
                if (_ready || _inFirstChance) return;           // l'ecriture du journal peut elle-meme lever (et rattraper) une exception : pas de boucle
                _inFirstChance = true;
                try { CrashLog.Write("Exception pendant le demarrage : " + e.Exception.GetType().Name + " - " + e.Exception.Message + "\r\n" + Environment.StackTrace, e.Exception); }
                finally { _inFirstChance = false; }
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                Trace("UnhandledException : " + e.ExceptionObject);
                CrashLog.Show("Erreur fatale (demarrage)", e.ExceptionObject as Exception);
            };
            Trace("Main : gestionnaires installes");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Trace("Main : ComWrappers ok, Application.Start");
            Application.Start(callbackParams =>
            {
                try
                {
                    Trace("Application.Start : rappel");
                    var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                    SynchronizationContext.SetSynchronizationContext(context);
                    Trace("Application.Start : creation de App");
                    new App();
                    Trace("Application.Start : App creee");
                }
                catch (Exception ex)
                {
                    // Une exception qui sort de ce rappel traverse du code natif : le processus meurt (0xe0434352) sans rien dire. On l'attrape ici.
                    Trace("ERREUR dans le rappel de demarrage : " + ex);
                    CrashLog.Show("Impossible de demarrer l'application (App)", ex);
                    Environment.Exit(1);
                }
            });
            Trace("Main : Application.Start termine");
            return 0;
        }
        catch (Exception ex)
        {
            Trace("ERREUR dans Main : " + ex);
            CrashLog.Show("Impossible de demarrer l'application", ex);
            return 1;
        }
    }

    // ---- une seule fenêtre « leader » reçoit les fichiers lancés depuis l'Explorateur ------------------------------
    // Sélectionner N fichiers lance N processus à la fois. Chacun, AVANT de créer sa fenêtre : prend un verrou nommé bref, regarde s'il existe
    // déjà un leader (un processus qui tient le mutex « Leader » jusqu'à sa fin) ; s'il y en a un et que l'option « Ouvrir dans un nouvel
    // onglet » est active, il écrit ses fichiers dans la file d'attente et s'arrête aussitôt (quelques millisecondes, aucune fenêtre).
    // Sinon il devient lui-même leader (premier arrivé) ou ouvre simplement sa propre fenêtre (option désactivée).
    internal static bool IsLeader { get; private set; }
    private static Mutex? _leaderMutex;

    internal static string QueueFilePath =>
        System.IO.Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? System.IO.Path.GetTempPath(), "Scandium", "open-queue.txt");

    private static bool TryForwardToLeader(string[] args)
    {
        StartupOptions o = StartupOptions.Parse(args);
        var files = o.Files.Where(System.IO.File.Exists).Select(System.IO.Path.GetFullPath).ToList();
        try   // activation de fichier d'un paquet MSIX (au lieu de la ligne de commande)
        {
            var act = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (act.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.File
                && act.Data is Windows.ApplicationModel.Activation.IFileActivatedEventArgs fa)
                foreach (Windows.Storage.IStorageItem f in fa.Files)
                    if (!string.IsNullOrEmpty(f.Path) && System.IO.File.Exists(f.Path)) files.Add(System.IO.Path.GetFullPath(f.Path));
        }
        catch (Exception ex) { Trace("Activation de fichier illisible : " + ex.Message); }
        files = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ActivationFiles = files;

        bool wantForward = files.Count > 0 && o.WindowPos == null && AppData.Load().Settings.OpenInNewTab;
        using var gate = new Mutex(false, @"Local\Scandium.StartupLock");
        bool locked = false;
        try { locked = gate.WaitOne(15000); } catch (AbandonedMutexException) { locked = true; }
        try
        {
            _leaderMutex = new Mutex(true, @"Local\Scandium.Leader", out bool created);
            if (created) { IsLeader = true; Trace("Leader : cette instance recoit les fichiers de l'Explorateur"); return false; }
            _leaderMutex.Dispose(); _leaderMutex = null;
            if (!wantForward) return false;
            foreach (string f in files) if (!EnqueueOpen(f)) return false;       // échec d'écriture : cette instance ouvre sa propre fenêtre
            Trace($"Redirection : {files.Count} fichier(s) confie(s) a la fenetre existante");
            return true;
        }
        finally { if (locked) { try { gate.ReleaseMutex(); } catch (Exception) { } } }
    }

    /// <summary>Fichiers reçus au lancement (ligne de commande ou activation de fichier), lus avant le démarrage de l'interface.</summary>
    internal static System.Collections.Generic.List<string> ActivationFiles { get; private set; } = new();

    internal static bool EnqueueOpen(string path)
    {
        string line = DateTime.UtcNow.Ticks + "\t" + path + "\n";
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(QueueFilePath)!);
        for (int attempt = 0; attempt < 200; attempt++)
        {
            try
            {
                using var fs = new System.IO.FileStream(QueueFilePath, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.None);
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(line);
                fs.Write(bytes, 0, bytes.Length);
                return true;
            }
            catch (System.IO.IOException) { Thread.Sleep(15 + attempt % 7 * 10); }
            catch (Exception) { return false; }
        }
        return false;
    }

    [ThreadStatic] private static bool _inFirstChance;
    private static volatile bool _ready;
    /// <summary>Appelee quand la fenetre est affichee : on arrete de noter les exceptions "normales".</summary>
    internal static void MarkReady() => _ready = true;
}
