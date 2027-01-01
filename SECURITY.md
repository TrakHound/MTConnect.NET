# Security Policy

## Reporting a Vulnerability

Please do not report security vulnerabilities in public GitHub issues, discussions, or pull requests.

**Preferred: GitHub private vulnerability reporting.** [Report a vulnerability](https://github.com/TrakHound/MTConnect.NET/security/advisories/new) from this repository's **Security** tab. The report stays private between you and the maintainers.

**Alternative: email.** If you can't use GitHub, write to [security@trakhound.com](mailto:security@trakhound.com).

### What to Include

- The affected package, application, or module (for example, `MTConnect.NET-HTTP` or the MTConnect Agent) and its version
- The type of vulnerability and its potential impact
- Steps to reproduce it, or a proof of concept
- Any relevant configuration, with passwords, keys, and other secrets removed
- Any fix or workaround you know of

## What to Expect

- We aim to acknowledge your report within 5 business days.
- We will let you know whether we can confirm the issue, and keep you updated while we work on a fix.
- Once a fix is available, we will publish a security advisory where appropriate, and credit you unless you prefer to remain anonymous.

Please give us a reasonable opportunity to release a fix before disclosing the issue publicly.

## Supported Versions

Security fixes are made in the latest release of the current major version.

| Version | Supported |
| ------- | --------- |
| 7.x (latest release) | Yes |
| < 7.0 | No |

## Scope

This policy covers the code in this repository, including the MTConnect.NET libraries, agents, adapters, and modules, along with the NuGet packages, installers, and Docker images that TrakHound publishes from it.

For a vulnerability in a third-party dependency, please report it to that project. If it affects MTConnect.NET, let us know as well so we can update.
