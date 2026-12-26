/* Boundary between vise-dotnet.asi (native) and Vise.Host.dll (managed).
 *
 * Native loads <runner>/dotnet/host/Vise.Host.runtimeconfig.json and resolves
 *   type   "Vise.Host.Entry, Vise.Host"
 *   method "Initialize"   ([UnmanagedCallersOnly], cdecl)
 * as a vise_dotnet_initialize_fn via load_assembly_and_get_function_pointer with
 * UNMANAGEDCALLERSONLY_METHOD. It calls it once, from vise_plugin_init.
 *
 * Managed code registers its own tick/event callbacks through boot->host, which
 * is a native-made copy of VISE's table. Everything is passed through untouched
 * except subscribe_event / unsubscribe_event: VISE can deliver an event on a
 * script fiber, where CoreCLR must never be entered, so native interposes. An
 * event arriving off the tick thread's own stack is copied and delivered on a
 * later tick by a native tick callback; all others are delivered directly. The native side calls
 * managed->shutdown() once from vise_plugin_shutdown (same host table).
 */
#ifndef VISE_DOTNET_BOOT_H
#define VISE_DOTNET_BOOT_H

#include "vise.h"

#define VISE_DOTNET_BOOT_VERSION 1u

typedef struct vise_dotnet_boot_v1 {
    uint32_t size;                  /* sizeof(vise_dotnet_boot_v1) */
    uint32_t version;               /* VISE_DOTNET_BOOT_VERSION */
    const vise_host_api_v1 *host;   /* native's copy; valid until shutdown returns */
    vise_str_view_t host_dir;       /* UTF-8 <runner>/dotnet/host, borrowed */
    vise_str_view_t mods_dir;       /* UTF-8 <runner>/dotnet/mods, borrowed */
} vise_dotnet_boot_v1;

typedef struct vise_dotnet_managed_v1 {
    uint32_t size;                  /* set by native before the call */
    uint32_t reserved;              /* 0 */
    void (VISE_CALL *shutdown)(void); /* set by managed on VISE_OK; never throws */
} vise_dotnet_managed_v1;

/* On any result but VISE_OK, managed has already released its registrations. */
typedef vise_status_t (VISE_CALL *vise_dotnet_initialize_fn)(
    const vise_dotnet_boot_v1 *boot,
    vise_dotnet_managed_v1 *managed);

#endif
