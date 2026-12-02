# Code signing policy / Política de firma de código

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

*Firma de código gratuita proporcionada por SignPath.io, certificado de SignPath Foundation.*

> Status: application submitted to the SignPath Foundation open-source program. Until it is approved, releases are published unsigned.

## Scope
The signed artifact is the Windows executable `BlockIT.exe` published in this repository's [Releases](https://github.com/carbo2022/BlockIT-FirewApp/releases).
- Product name: `BlockIT FirewApp`
- Product/file version: the `<Version>` value of `src/BlockIT/BlockIT.csproj`, identical to the release tag (`vX.Y.Z`).

## Build
- Every release binary is built from the public source code of this repository by GitHub Actions on GitHub-hosted `windows-latest` runners ([workflow](.github/workflows/build.yml)).
- No binaries are built or signed on developer machines.
- The project contains no third-party binaries. It only depends on the .NET Framework 4.8 (part of Windows).

## Team roles
| Role | Members |
|------|---------|
| Committers and reviewers | [@carbo2022](https://github.com/carbo2022) |
| Approvers | [@carbo2022](https://github.com/carbo2022) |

- Every signing request is manually approved by an approver in SignPath.
- All team members use multi-factor authentication for GitHub and SignPath.
- Contributions from people outside the team are reviewed by a reviewer before they are merged.

## Privacy
This program will not transfer any information to other networked systems unless the user requests it, with these exceptions, which can be disabled in the program:
- **Update check**: queries `api.github.com` for the latest release of this repository and downloads the new `BlockIT.exe` from GitHub. It can be disabled in *Ajustes → Al abrir BlockIT, avisar si hay una versión nueva*. The update is only downloaded and installed when the user accepts it. GitHub's [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) applies to these requests.
- **Reverse DNS** of remote IP addresses in the *Conexiones activas* tab, using the DNS servers configured in Windows. It can be disabled with the *Resolver nombres (DNS)* checkbox.

BlockIT does not collect any personal or usage data.

## System changes
BlockIT asks for confirmation before it changes system settings: the outbound policy of the Windows Firewall (protected mode), the auditing of Windows Filtering Platform connections (monitoring modes) and the scheduled task to start with Windows. *Ajustes → Restaurar Windows* reverts all of them. Uninstall instructions are in the [README](README.md#desinstalar).
