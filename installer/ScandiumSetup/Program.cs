using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace ScandiumSetup;

/// <summary>
/// Scandium-Setup.exe : installe, met à jour ou désinstalle Scandium en un double-clic.
/// Contient le paquet MSIX (Scandium.msix) et son certificat (Scandium.cer).
/// </summary>
internal static class Program
{
    private const string PackageName = "Scandium";
    private const string OldPackageName = "Scandium.PdfReader";      // versions 0.1.0 and 0.1.1 used this identity
    private const string Title = "Scandium";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private const uint MB_OK = 0x0, MB_OKCANCEL = 0x1, MB_YESNOCANCEL = 0x3, MB_ICONERROR = 0x10, MB_ICONQUESTION = 0x20, MB_ICONINFORMATION = 0x40;
    private const int IDOK = 1, IDCANCEL = 2, IDYES = 6, IDNO = 7;

    private static int Main()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "ScandiumSetup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Version? installed = GetInstalledVersion();
            if (installed == null)
            {
                int r = MessageBoxW(IntPtr.Zero,
                    "Install Scandium?\n\nThe setup adds the Scandium certificate to \"Trusted People\" on this PC, then installs the app.",
                    Title, MB_OKCANCEL | MB_ICONQUESTION);
                if (r != IDOK) return 0;
                Install(tmp);
                return 0;
            }

            int choice = MessageBoxW(IntPtr.Zero,
                $"Scandium {installed} is already installed.\n\nYes = install / update (your settings are kept)\nNo = uninstall\nCancel = quit",
                Title, MB_YESNOCANCEL | MB_ICONQUESTION);
            if (choice == IDYES) Install(tmp);
            else if (choice == IDNO) Uninstall();
            return 0;
        }
        catch (Exception ex)
        {
            MessageBoxW(IntPtr.Zero, "Something went wrong:\n\n" + ex.Message, Title, MB_OK | MB_ICONERROR);
            return 1;
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception) { }
        }
    }

    private static void Install(string tmp)
    {
        Directory.CreateDirectory(tmp);
        // Le certificat est lu directement depuis les ressources du programme (en memoire) : aucun fichier .cer sur le disque
        // qu'un autre processus pourrait remplacer entre l'extraction et l'import dans "Trusted People".
        using var cert = new X509Certificate2(ReadResource("Scandium.cer"));
        string msix = Extract("Scandium.msix", Path.Combine(tmp, "Scandium.msix"));

        using (var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine))
        {
            store.Open(OpenFlags.ReadWrite);
            store.Add(cert);
        }

        // Le paquet extrait doit etre signe par CE certificat : sinon on s'arrete avant l'installation.
        (int sigCode, string sigOut) = RunPowerShell($"(Get-AuthenticodeSignature -FilePath '{msix.Replace("'", "''")}').SignerCertificate.Thumbprint");
        if (sigCode != 0 || !string.Equals(sigOut.Trim(), cert.Thumbprint, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The package signature does not match the Scandium certificate. Installation cancelled.");

        // Anciennes versions (0.1.0 / 0.1.1) : autre identité de paquet, à retirer avant (leurs réglages sont dans le paquet).
        RunPowerShell($"Get-AppxPackage -Name {OldPackageName} | Remove-AppxPackage");

        (int code, string output) = RunPowerShell($"Add-AppxPackage -Path '{msix.Replace("'", "''")}' -ForceUpdateFromAnyVersion -ErrorAction Stop");
        if (code != 0)
        {
            string hint = output.Contains("0x80073CFB") || output.Contains("conflicts", StringComparison.OrdinalIgnoreCase)
                ? "\n\nA different Scandium package is installed. Uninstall it first (run this setup again and choose No)."
                : "";
            throw new InvalidOperationException(Shorten(output) + hint);
        }
        MessageBoxW(IntPtr.Zero, "Scandium is installed.\n\nLook for \"Scandium\" in the Start menu.", Title, MB_OK | MB_ICONINFORMATION);
    }

    private static void Uninstall()
    {
        (int code, string output) = RunPowerShell($"Get-AppxPackage -Name {PackageName} | Remove-AppxPackage -ErrorAction Stop; Get-AppxPackage -Name {OldPackageName} | Remove-AppxPackage");
        if (code != 0) throw new InvalidOperationException(Shorten(output));

        // On retire aussi le certificat Scandium que cet assistant avait approuvé.
        try
        {
            using var ours = new X509Certificate2(ReadResource("Scandium.cer"));
            using (var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadWrite);
                foreach (X509Certificate2 c in store.Certificates.Find(X509FindType.FindByThumbprint, ours.Thumbprint, false)) store.Remove(c);
            }
        }
        catch (Exception) { /* le certificat reste : sans importance */ }

        MessageBoxW(IntPtr.Zero, "Scandium has been uninstalled.", Title, MB_OK | MB_ICONINFORMATION);
    }

    private static Version? GetInstalledVersion()
    {
        (int code, string output) = RunPowerShell($"(Get-AppxPackage -Name {PackageName},{OldPackageName} | Select-Object -First 1).Version");
        string text = output.Trim();
        return code == 0 && Version.TryParse(text, out Version? v) ? v : null;
    }

    private static byte[] ReadResource(string resource)
    {
        using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (s == null) throw new FileNotFoundException("Resource missing from the setup: " + resource);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static string Extract(string resource, string destination)
    {
        using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (s == null) throw new FileNotFoundException("Resource missing from the setup: " + resource);
        using FileStream f = File.Create(destination);
        s.CopyTo(f);
        return destination;
    }

    private static (int Code, string Output) RunPowerShell(string command)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(command);
        using Process p = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start PowerShell.");
        string err = p.StandardError.ReadToEndAsync().GetAwaiter().GetResult();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output + (err.Length > 0 ? "\n" + err : ""));
    }

    private static string Shorten(string text)
    {
        text = text.Trim();
        return text.Length <= 900 ? text : text.Substring(0, 900) + "…";
    }
}
