# Role: managed (C# API)
You own `src/` and `samples/`. Build the P/Invoke / function pointer
bindings over the VISE ABI (exact struct layout, size tags, status codes,
calling convention) and an idiomatic C# mod API on top. No exception may cross
into native code. Keep delegates and unmanaged memory lifetimes explicit, and
respect VISE's threading and fiber rules. Windows-only checks: list them under "Needs from others".
