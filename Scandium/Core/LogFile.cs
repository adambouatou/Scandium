// =============================================================================
//  LogFile.cs  -  ecriture de journaux partagee entre plusieurs processus
//  Chaque fenetre de Scandium est un processus : ils ecrivent tous dans les memes fichiers.
//  L'ancien code supprimait le fichier quand il etait trop gros pendant qu'un autre processus y ecrivait
//  (IOException "utilise par un autre processus"). Ici : ouverture partagee, rotation par renommage.
// =============================================================================
using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Scandium;

public static class LogFile
{
    /// <summary>
    /// Ajoute du texte a la fin du fichier. Renvoie false si l'ecriture est impossible (disque plein, droits...) : un journal ne doit
    /// jamais faire planter l'application, mais l'appelant sait si la ligne a ete ecrite.
    /// Au-dela de <paramref name="maxBytes"/>, le fichier devient « .old » (l'ancien « .old » est remplace) et un nouveau demarre.
    /// </summary>
    public static bool Append(string path, string text, long maxBytes)
    {
        // Sous Windows, FileMode.Append note la fin du fichier A L'OUVERTURE puis ecrit a cette position : deux processus qui ecrivent
        // en meme temps s'ecrasent mutuellement (des lignes disparaissent). Un mutex nomme rend « lire la fin + ecrire » indivisible.
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToLowerInvariant())), 0, 8);
        Mutex? gate = null;
        bool locked = false;
        try
        {
            gate = new Mutex(false, "Local\\Scandium.Log." + key);
            try { locked = gate.WaitOne(3000); }
            catch (AbandonedMutexException) { locked = true; }   // un autre processus est mort en ecrivant : le fichier reste utilisable
            if (!locked) return false;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            Rotate(path, maxBytes);
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            // FileShare.ReadWrite | Delete : l'utilisateur peut lire le fichier pendant l'ecriture.
            using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            fs.Write(bytes, 0, bytes.Length);
            return true;
        }
        catch (IOException) { return false; }                  // fichier verrouille ou disque plein
        catch (UnauthorizedAccessException) { return false; }  // dossier en lecture seule
        finally
        {
            if (locked) gate!.ReleaseMutex();
            gate?.Dispose();
        }
    }

    private static void Rotate(string path, long maxBytes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= maxBytes) return;
            File.Move(path, path + ".old", overwrite: true);
        }
        catch (IOException) { /* un autre processus vient de faire la meme rotation : rien a faire */ }
        catch (UnauthorizedAccessException) { /* fichier ouvert sans FileShare.Delete par un outil externe : on continue d'ecrire dedans */ }
    }
}
