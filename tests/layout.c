#include <stddef.h>
#include <stdio.h>
#include "vise.h"
#include "vise_dotnet_boot.h"

/* Use the contract's managed names as keys, with values from the C compiler. */
#define SIZE(type) printf(#type " %zu\n", sizeof(type))
#define FIELD(type, field, name) printf(#type "." #name " %zu\n", offsetof(type, field))

typedef vise_str_view_t StrView;
typedef vise_handle_t Handle;
typedef vise_native_ctx_v1 NativeCtxV1;
typedef vise_target_image_info_v1 TargetImageInfoV1;
typedef vise_draw_api_v1 DrawApiV1;
typedef vise_host_api_v1 HostApiV1;
typedef vise_dotnet_boot_v1 BootV1;
typedef vise_dotnet_managed_v1 ManagedV1;

int main(void)
{
    SIZE(StrView);
    FIELD(StrView, data, Data);
    FIELD(StrView, len, Len);

    SIZE(Handle);
    FIELD(Handle, id, Id);
    FIELD(Handle, generation, Generation);

    SIZE(NativeCtxV1);
    FIELD(NativeCtxV1, size, Size);
    FIELD(NativeCtxV1, arg_count, ArgCount);
    FIELD(NativeCtxV1, return_count, ReturnCount);
    FIELD(NativeCtxV1, flags, Flags);
    FIELD(NativeCtxV1, args, Args);
    FIELD(NativeCtxV1, returns, Returns);

    SIZE(TargetImageInfoV1);
    FIELD(TargetImageInfoV1, size, Size);
    FIELD(TargetImageInfoV1, coff_timestamp, CoffTimestamp);
    FIELD(TargetImageInfoV1, base_address, BaseAddress);
    FIELD(TargetImageInfoV1, image_size, ImageSize);
    FIELD(TargetImageInfoV1, build, Build);

    SIZE(DrawApiV1);
    FIELD(DrawApiV1, size, Size);
    FIELD(DrawApiV1, ctx, Ctx);
    FIELD(DrawApiV1, viewport_width, ViewportWidth);
    FIELD(DrawApiV1, viewport_height, ViewportHeight);
    FIELD(DrawApiV1, draw_rect, DrawRect);
    FIELD(DrawApiV1, draw_rect_outline, DrawRectOutline);
    FIELD(DrawApiV1, draw_line, DrawLine);
    FIELD(DrawApiV1, draw_text, DrawText);
    FIELD(DrawApiV1, measure_text, MeasureText);
    FIELD(DrawApiV1, draw_text_px, DrawTextPx);
    FIELD(DrawApiV1, measure_text_px, MeasureTextPx);
    FIELD(DrawApiV1, draw_rect_gradient, DrawRectGradient);
    FIELD(DrawApiV1, push_clip_rect, PushClipRect);
    FIELD(DrawApiV1, pop_clip_rect, PopClipRect);
    FIELD(DrawApiV1, create_canvas, CreateCanvas);
    FIELD(DrawApiV1, update_canvas, UpdateCanvas);
    FIELD(DrawApiV1, draw_canvas, DrawCanvas);
    FIELD(DrawApiV1, destroy_canvas, DestroyCanvas);
    FIELD(DrawApiV1, draw_game_backdrop, DrawGameBackdrop);

    SIZE(HostApiV1);
    FIELD(HostApiV1, size, Size);
    FIELD(HostApiV1, abi_major, AbiMajor);
    FIELD(HostApiV1, abi_minor, AbiMinor);
    FIELD(HostApiV1, ctx, Ctx);
    FIELD(HostApiV1, log, Log);
    FIELD(HostApiV1, register_tick, RegisterTick);
    FIELD(HostApiV1, unregister_tick, UnregisterTick);
    FIELD(HostApiV1, query_capability, QueryCapability);
    FIELD(HostApiV1, register_ui, RegisterUi);
    FIELD(HostApiV1, unregister_ui, UnregisterUi);
    FIELD(HostApiV1, invoke_native, InvokeNative);
    FIELD(HostApiV1, invoke_interface, InvokeInterface);
    FIELD(HostApiV1, resolve_native_name, ResolveNativeName);
    FIELD(HostApiV1, is_menu_open, IsMenuOpen);
    FIELD(HostApiV1, target_image, TargetImage);
    FIELD(HostApiV1, subscribe_event, SubscribeEvent);
    FIELD(HostApiV1, unsubscribe_event, UnsubscribeEvent);
    FIELD(HostApiV1, emit_event, EmitEvent);
    FIELD(HostApiV1, register_script, RegisterScript);
    FIELD(HostApiV1, unregister_script, UnregisterScript);
    FIELD(HostApiV1, script_wait, ScriptWait);
    FIELD(HostApiV1, register_hud, RegisterHud);
    FIELD(HostApiV1, unregister_hud, UnregisterHud);
    FIELD(HostApiV1, register_key, RegisterKey);
    FIELD(HostApiV1, unregister_key, UnregisterKey);
    FIELD(HostApiV1, register_pause_entry, RegisterPauseEntry);
    FIELD(HostApiV1, unregister_pause_entry, UnregisterPauseEntry);
    FIELD(HostApiV1, set_pause_page_active, SetPausePageActive);
    FIELD(HostApiV1, return_to_pause_entry, ReturnToPauseEntry);
    FIELD(HostApiV1, register_hook, RegisterHook);
    FIELD(HostApiV1, unregister_hook, UnregisterHook);
    FIELD(HostApiV1, read_log, ReadLog);

    SIZE(BootV1);
    FIELD(BootV1, size, Size);
    FIELD(BootV1, version, Version);
    FIELD(BootV1, host, Host);
    FIELD(BootV1, host_dir, HostDir);
    FIELD(BootV1, mods_dir, ModsDir);

    SIZE(ManagedV1);
    FIELD(ManagedV1, size, Size);
    FIELD(ManagedV1, reserved, Reserved);
    FIELD(ManagedV1, shutdown, Shutdown);
    return 0;
}
