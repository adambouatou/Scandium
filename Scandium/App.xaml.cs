using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;

namespace Scandium;

/// <summary>Point d'entree : lit la ligne de commande puis cree et affiche la fenetre principale.</summary>
public partial class App : Application
{
    private Window? _window;
    private bool _started;          // la fenetre est affichee : une erreur ulterieure ne doit pas fermer l'application

    static App()
    {
        // Erreurs hors interface (threads de fond, demarrage) : journal + message.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Show(L.T("Erreur fatale"), e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { CrashLog.Write(L.T("Tâche en erreur"), e.Exception); e.SetObserved(); };
    }

    /// <summary>Options de la ligne de commande (fichiers a ouvrir, -page, -zoom, -view...).</summary>
    internal static StartupOptions Startup { get; private set; } = new();

    public App()
    {
        Program.Trace("App : debut");
        AppData loaded = AppData.Load();          // choisit la langue de l'interface avant que le moindre texte soit cree
        // Theme choisi dans les Parametres : Sombre / Clair = theme Windows correspondant, applique a TOUTE l'application (menus, infobulles,
        // dialogues). Ce reglage n'est possible que dans le constructeur (d'ou le bouton "Redemarrer"). "System" suit Windows.
        try
        {
            string theme = loaded.Settings.Theme;
            if (theme == "Dark") RequestedTheme = ApplicationTheme.Dark;
            else if (theme == "Light") RequestedTheme = ApplicationTheme.Light;
        }
        catch (Exception ex) { Program.Trace("Theme : " + ex.Message); }
        // (Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride est refuse aux applications non empaquetees : il levait une
        //  exception a chaque demarrage, sans aucun effet. Il est donc retire.)
        Program.Trace("App : langue ok, InitializeComponent");
        InitializeComponent();
        Program.Trace("App : InitializeComponent ok");
        // Erreurs dans l'interface (clic, evenement...) : message clair, et on continue si le demarrage est termine.
        UnhandledException += (_, e) =>
        {
            CrashLog.Show(L.T("Erreur dans l'interface"), e.Exception);
            e.Handled = _started;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Program.Trace("OnLaunched : debut");
        try
        {
            Startup = StartupOptions.Parse(Environment.GetCommandLineArgs().Skip(1));
            // Fichier lancé depuis l'Explorateur : un paquet MSIX le reçoit parfois comme « activation de fichier » et non en ligne de commande.
            try
            {
                var act = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
                if (act.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.File
                    && act.Data is Windows.ApplicationModel.Activation.IFileActivatedEventArgs fa)
                    foreach (Windows.Storage.IStorageItem f in fa.Files)
                        if (!string.IsNullOrEmpty(f.Path) && !Startup.Files.Contains(f.Path, StringComparer.OrdinalIgnoreCase))
                        {
                            Startup.Files.Add(f.Path);
                            Program.Trace("OnLaunched : fichier recu par activation : " + f.Path);
                        }
            }
            catch (Exception ex) { Program.Trace("OnLaunched : activation de fichier illisible : " + ex.Message); }
            Program.Trace("OnLaunched : creation de MainWindow");
            _window = new MainWindow();
            Program.Trace("OnLaunched : MainWindow creee, Activate");
            _window.Activate();
            _started = true;
            Program.MarkReady();
            Program.Trace("OnLaunched : fenetre affichee");
        }
        catch (Exception ex)
        {
            Program.Trace("ERREUR OnLaunched : " + ex);
            CrashLog.Show(L.T("Impossible de démarrer la fenêtre principale"), ex);
            Environment.Exit(1);
        }
    }
}
