# Distributed NuGet Package License Manifest

This manifest is locked to the `win-x64` dependency graphs in:

- `src/DbcWorkbench.App/obj/project.assets.json`
- `src/DbcWorkbench.Cli/obj/project.assets.json`

Both restored graphs resolved the same 14 NuGet packages listed below. The
application also contains the vendored EasyDbc source identified separately.
This manifest inventories application NuGet dependencies and vendored EasyDbc;
it does not attempt to reclassify files supplied by the self-contained .NET
runtime as NuGet dependencies.

| Package | Version | Relationship | Authors and copyright from nuspec | License evidence from restored package metadata | Distributed text |
| --- | --- | --- | --- | --- | --- |
| EasyUDE | 1.0.0 | Direct via EasyDbc | Wu Qi; `(c) 2024 Wu Qi. Licensed under the MIT License.` | nuspec copyright says MIT; repository commit `3327d2ecf3834ea0039d6a29e16fb12cb0417f8e` | `EasyUDE-LICENSE.txt` |
| NPOI | 2.7.3 | Direct | Tony Qu, NPOI Contributors; `Nissl LLC` | nuspec expression `Apache-2.0`; package `LICENSE` | `Apache-2.0.txt` |
| BouncyCastle.Cryptography | 2.3.1 | Transitive via NPOI | Legion of the Bouncy Castle Inc.; `Copyright (c) 2000-2024` | nuspec expression `MIT`; package `LICENSE.md` | `BouncyCastle.Cryptography-LICENSE.md` |
| Enums.NET | 4.0.1 | Transitive via NPOI | Tyler Brinkley; `Copyright (c) Tyler Brinkley 2016` | nuspec expression `MIT` | `MIT.txt` |
| ExtendedNumerics.BigDecimal | 2025.1001.2.129 | Transitive via NPOI | Adam White, Jan Christoph Bernack, Rick Harker; `Adam White. MIT License.` | nuspec expression `MIT` | `MIT.txt` |
| MathNet.Numerics.Signed | 5.0.0 | Transitive via NPOI | Christoph Ruegg, Marcus Cuda, Jurgen Van Gael; `Copyright Math.NET Project` | nuspec expression `MIT` | `MIT.txt` |
| Microsoft.IO.RecyclableMemoryStream | 3.0.0 | Transitive via NPOI | Microsoft; `(c) Microsoft Corporation. All rights reserved.` | nuspec expression `MIT` | `MIT.txt` |
| SharpZipLib | 1.4.2 | Transitive via NPOI | ICSharpCode; `Copyright (c) 2000-2022 SharpZipLib Contributors` | nuspec expression `MIT` | `MIT.txt` |
| SixLabors.Fonts | 1.0.1 | Transitive via NPOI | Six Labors and contributors; `Copyright (c) Six Labors` | nuspec expression `Apache-2.0` | `Apache-2.0.txt` |
| SixLabors.ImageSharp | 2.1.10 | Transitive via NPOI | Six Labors and contributors; `Copyright (c) Six Labors` | nuspec expression `Apache-2.0` | `Apache-2.0.txt` |
| System.Runtime.CompilerServices.Unsafe | 5.0.0 | Transitive via ImageSharp | Microsoft; `(c) Microsoft Corporation. All rights reserved.` | nuspec expression `MIT`; package `LICENSE.TXT` | `DotNet-LICENSE.txt` |
| System.Security.Cryptography.Pkcs | 8.0.1 | Transitive via NPOI | Microsoft; `(c) Microsoft Corporation. All rights reserved.` | nuspec expression `MIT`; package `LICENSE.TXT` | `DotNet-LICENSE.txt` |
| System.Security.Cryptography.Xml | 8.0.2 | Transitive via NPOI | Microsoft; `(c) Microsoft Corporation. All rights reserved.` | nuspec expression `MIT`; package `LICENSE.TXT` | `DotNet-LICENSE.txt` |
| System.Text.Encoding.CodePages | 9.0.3 | Transitive via EasyUDE and ImageSharp | Microsoft; `(c) Microsoft Corporation. All rights reserved.` | nuspec expression `MIT`; package `LICENSE.TXT` | `DotNet-LICENSE.txt` |

## Vendored Source

| Component | Version | Relationship | License evidence | Distributed text |
| --- | --- | --- | --- | --- |
| EasyDbc | 1.0.10 | Vendored source | `src/Upstream/EasyDbc/LICENSE` and project `MIT` expression | `EasyDbc-LICENSE.txt` |

No restored package listed above contained a `NOTICE` file. Package-specific
license files present in the local cache were preserved where they contain
component-specific copyright text. Packages whose nuspec declares only an SPDX
expression use the corresponding `MIT.txt` or `Apache-2.0.txt` terms together
with the package identity and authorship recorded in this manifest.
