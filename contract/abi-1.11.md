# VISE 1.2.0 (ABI 1.11)

Upstream release `v1.2.0` (tag, commit bfa75e3b). `third_party/vise/vise.h` is already updated.

## Compatibility rule
VISE.NET 0.5.0 runs on VISE 1.1.0 (ABI 1.10) and 1.2.0 (ABI 1.11).
- The bridge plugin and `vise-menu-native` require host minor >= 10 and report
  `abi_minor = 10` in their plugin info. Do not require or report `VISE_ABI_MINOR`
  (now 11): a 1.10 core would refuse the plugin. Check `vise_host_compatible` too.
- The managed host check stays `AbiMinor >= 10`. The table the bridge hands to
  managed code must not claim more than the real host offers.
- Every 1.11 feature is gated on the table size
  (`draw->size >= offsetof(draw_game_backdrop) + sizeof(void*)`) and a non-null pointer.

## Public API
`draw_game_backdrop` follows `destroy_canvas` in `vise_draw_api_v1`.

```csharp
namespace Vise;
public enum BackdropPreset { Settings = 0, AlertPalms = 1, Fence = 2, Pool = 3, Flamingos = 4 }
// on HudFrame
public void GameBackdrop(float x, float y, float width, float height,
    BackdropPreset preset = BackdropPreset.Settings, SettingColor? tint = null,
    SettingColor? fallback = null);
```
Coordinates and tint behave like `HudFrame.Canvas`. HUD frames replay later on the
overlay thread, so there is no return value: if the call is absent or returns 0,
draw `fallback` as a filled rect when given, else nothing.
