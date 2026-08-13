# Third-Party Notices

DBC Workbench includes vendored source and NuGet packages maintained by third parties. The complete license texts and the dependency manifest for the distributed `win-x64` application are installed in the `licenses` directory next to the application.

## EasyDbc

- Upstream project: [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc)
- Vendored path: `src/Upstream/EasyDbc/`
- License: MIT License
- Copyright: `Copyright (c) 2021 Wu Qi`
- Distributed license text: `licenses/EasyDbc-LICENSE.txt`

DBC Workbench is an independent derivative and is not an official upstream EasyDbc product. The vendored source retains the `EasyDbc.*` namespaces and upstream copyright notice.

## EasyUDE 1.0.0

- Project: [ArchieWoo/EasyUDE](https://github.com/ArchieWoo/EasyUDE)
- Package: `EasyUDE` version `1.0.0`
- Author: Wu Qi
- License: MIT License
- Distributed license text: `licenses/EasyUDE-LICENSE.txt`

The restored NuGet package's `.nuspec` identifies Wu Qi as the author, links the project URL above, and states in its copyright metadata that the package is licensed under the MIT License. The package omits the referenced LICENSE file, so the distributed copy combines that recorded copyright metadata with the standard MIT terms.

## NPOI 2.7.3

- Project: [nissl-lab/npoi](https://github.com/nissl-lab/npoi)
- Package: `NPOI` version `2.7.3`
- Authors in package metadata: Tony Qu, NPOI Contributors
- License: Apache License 2.0 (`Apache-2.0`)
- Distributed license text: `licenses/Apache-2.0.txt`

The restored package includes the Apache License 2.0 terms and declares `Apache-2.0` in the NuGet package metadata. The complete Apache License 2.0 text is distributed with the application.

## Transitive NuGet Dependencies

EasyUDE and NPOI bring 12 transitive NuGet dependencies into the current `win-x64` application. Their exact resolved versions, relationship, nuspec authors, license expressions, and applicable distributed license files are recorded in `licenses/PACKAGE-MANIFEST.md`.

The locked manifest was derived from the current GUI and CLI `project.assets.json` files and checked against each package's restored `.nuspec` and packaged LICENSE/NOTICE files. It covers all 14 NuGet packages in both current `win-x64` dependency graphs. No package in that graph contained a NOTICE file.
