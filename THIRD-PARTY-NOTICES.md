# Third-party components

This repository contains a self-contained copy of the local ABTool engine and a modified
CUE4Parse dependency so that a fresh clone can be built.

## CUE4Parse

- Upstream: <https://github.com/FabianFG/CUE4Parse>
- Imported baseline commit: `9537d2c` (local checkout branch `master`)
- Imported directories: `CUE4Parse/CUE4Parse`, `CUE4Parse/CUE4Parse-Conversion`,
  plus the upstream build properties, `LICENSE`, `NOTICE`, and `README.md`.
- Local modifications from the working tree are included in the imported copy and
  recorded in `patches/CUE4Parse-local-changes.patch`.
- Upstream license and notice text: `CUE4Parse/LICENSE`, `CUE4Parse/NOTICE`.

CUE4Parse's native CMake project and test/example projects are not required by ABTool and
are not included. The projects build with `CUE4PARSE_SKIP_NATIVE=true`.

## ABTool engine

`ABTool/Program.cs` is the original ABTool engine used by the GUI's ABI/ABM legacy page.
The two native compression libraries `ABTool/zlib-ng2.dll` and
`ABTool/oodle-data-shared.dll` come from the local ABTool working directory and are
required for offline decompression.

No separate license file is added to ABTool's own code by this repository packaging.
