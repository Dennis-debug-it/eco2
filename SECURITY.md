# Security

## Reporting a vulnerability

Please report security problems privately, not in a public issue: use **Report a vulnerability** on this repository's
Security tab (GitHub private vulnerability reporting). Include what you found, how to reproduce it and what it affects.
Reports are acknowledged within three working days.

## What runs on every change

| Check | Where | Fails the build when |
| --- | --- | --- |
| CodeQL, security-extended queries, for C#, TypeScript and the workflows | `.github/workflows/security.yml` | It finds a new alert at error level |
| Known vulnerable NuGet packages, direct and transitive | same | Any package has a published advisory |
| npm audit | same | A high or critical advisory |
| Dependency review on pull requests | same | A new dependency has a high advisory or a licence the product cannot take (AGPL, GPL-3.0, SSPL) |
| Dependabot | `.github/dependabot.yml` | Proposes weekly updates for NuGet, npm, Docker base images and actions. PDFsharp-MigraDoc stays at 6.2.4 (licence) |

## Repository settings to turn on

These are settings, not files, so a repository admin turns them on under Settings → Code security:

- Dependency graph (dependency review on pull requests is skipped, with a warning, until it is on)
- Dependabot alerts and Dependabot security updates
- Secret scanning and push protection
- Private vulnerability reporting
- Code scanning: the workflow above uploads results; no extra setup is needed
- A rule on `main` that requires the Backend, Frontend and Security checks and a reviewed pull request
