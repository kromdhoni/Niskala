# NISKALA Dependency Audit Report

**Date:** 2026-12-09
**Scope:** All projects in `Niskala.sln`
**Tool:** `dotnet list package --vulnerable`

## Summary

| Check | Result |
|-------|--------|
| Vulnerable packages | **None found** |
| Total packages | 10 unique packages across all projects |
| License compliance | All permissive (MIT / Apache-2.0 / LGPLv2.1+) |

## Vulnerability Scan

`dotnet list package --vulnerable` was run against all 11 projects in the solution. **No vulnerable packages were reported** for any project:

- Niskala.Domain — clean
- Niskala.Application — clean
- Niskala.Security — clean
- Niskala.Storage — clean
- Niskala.Media — clean
- Niskala.Desktop — clean
- Niskala.UnitTests — clean
- Niskala.IntegrationTests — clean
- Niskala.SecurityTests — clean
- Niskala.PerformanceTests — clean
- Niskala.Tools — clean

## Package Inventory

| Package | Version | License | Project(s) | Purpose |
|---------|---------|---------|------------|---------|
| Konscious.Security.Cryptography.Argon2 | 1.3.1 | MIT | Niskala.Security | Argon2id key derivation |
| Microsoft.Data.Sqlite | 11.0.1 | MIT | Niskala.Storage | SQLite database engine |
| LibVLCSharp | 3.9.0 | MIT | Niskala.Media, Niskala.Desktop | LibVLC media player bindings |
| VideoLAN.LibVLC.Windows | 3.0.21 | LGPLv2.1+ | Niskala.Media | LibVLC native binaries (Windows) |
| System.Drawing.Common | 11.0.1 | MIT | Niskala.Desktop | GDI+ graphics (thumbnails) |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | Niskala.Desktop | MVVM framework (ObservableObject, RelayCommand) |
| Microsoft.Extensions.DependencyInjection | 11.0.0 | MIT | Niskala.Desktop | DI container |
| Serilog | 4.4.2 | Apache-2.0 | Niskala.Desktop | Structured logging |
| Serilog.Sinks.File | 8.0.0 | Apache-2.0 | Niskala.Desktop | File log sink |

### Test-only packages

| Package | Version | License | Purpose |
|---------|---------|---------|---------|
| coverlet.collector | 6.0.4 | MIT | Code coverage collection |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT | Test SDK |
| xunit | 2.9.3 | MIT | Unit test framework |
| xunit.runner.visualstudio | 3.1.4 | MIT | VS test adapter |

## Notes

- **LibVLCSharp / VideoLAN.LibVLC.Windows** are licensed under LGPLv2.1+. This is a strong copyleft license that requires the library to be replaceable by end users. The application dynamically links to these libraries (native DLL loading), which satisfies LGPL dynamic linking requirements. Source code for LibVLC is available from VideoLAN.
- No GPL, AGPL, or other viral licenses are present.
- No packages with known vulnerabilities were detected via the NuGet vulnerability database.

## Recommendation

Proceed with release. No dependency-level blockers identified.
