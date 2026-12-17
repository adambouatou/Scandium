# Security policy

## Reporting a vulnerability

Please **do not open a public issue** for a security problem.
Use GitHub's private reporting: *Security → Report a vulnerability* on this repository.
Describe the problem, the version (Settings → About) and, if possible, a PDF that triggers it (never send confidential documents).

You can expect an answer within a few days. Fixes are published as a new release.

## Notes about the installer

- `Scandium-Setup.exe` installs a **self-signed** certificate (`Scandium.cer`) only into `LocalMachine\TrustedPeople`, never into Trusted Root authorities, then installs the MSIX package.
- The certificate's private key is **not** published and is never committed (`*.pfx` is git-ignored). Each CI build creates its own throw-away key.
- Verify what you run: the build is done by the public workflow `.github/workflows/build.yml` on GitHub-hosted runners.
- PDF parsing is done by MuPDF, a C library. Opening untrusted PDFs carries the usual risks; keep Scandium up to date.
