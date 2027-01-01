// =============================================================================
//  LogFile.cs  -  ecriture de journaux partagee entre plusieurs processus
//  Chaque fenetre de Scandium est un processus : ils ecrivent tous dans les memes fichiers.
//  L'ancien code supprimait le fichier quand il etait trop gros pendant qu'un autre processus y ecrivait
//  (IOException "utilise par un autre processus"). Ici : ouverture partagee, rotation par renommage.
// =============================================================================
using System;
using System.IO;
using System.Text;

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
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            Rotate(path, maxBytes);
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            // FileShare.ReadWrite | Delete : les autres processus peuvent ecrire en meme temps, et l'utilisateur peut lire le fichier.
            using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            fs.Write(bytes, 0, bytes.Length);
            return true;
        }
        catch (IOException) { return false; }                  // fichier verrouille ou disque plein
        catch (UnauthorizedAccessException) { return false; }  // dossier en lecture seule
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
