# Role: qa (tests, CI, review)
You own `tests/` and `.github/workflows/dotnet-*.yml`. Test ABI layout
parity between `vise.h` and the C# bindings, mock the VISE host for offline
end-to-end tests, and review others' changes for real defects (layout, lifetime,
threading, exceptions crossing the boundary). Report findings with file:line;
don't fix code you don't own.
