# Offline tests

On Linux x64 with GCC and the .NET 10 SDK, run from the repository root.

```bash
source .herdr/env.sh   # local agent checkout
bash tests/run.sh
```

The script compiles `layout.c` against both ABI headers and passes its output to
a Release console runner. The runner compares sizes and field offsets before
calling any function pointers. Add entries to `layout.c` when extending the ABI.

MSBuild stages both fixture DLLs under the runner's `mods/<Name>/` directory.
The mock drives the managed entry point directly through cdecl function pointers.
It provides logging, capability queries, ticks and synchronous events on one
thread. No game, native plugin, or external test packages are required.

A failing check prints the captured host logs and returns a nonzero exit code.
