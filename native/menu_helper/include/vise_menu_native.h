/* VISE Menu game-call helper: a flat C API over upstream VISE Menu's guarded runtime (MIT).
 * Call every function on the script tick that owns `host`. Nothing here is thread safe.
 * Before vm_init succeeds, and on any process that is not game build 1.0.2.1, every call
 * reports unavailable and touches no game code or memory. */
#ifndef VISE_MENU_NATIVE_H
#define VISE_MENU_NATIVE_H

#include <stdint.h>

#include "vise.h"

#ifdef __cplusplus
extern "C" {
#endif

#define VM_ABI_VERSION 4
#ifdef VM_BUILDING
#define VM_API __declspec(dllexport)
#else
#define VM_API __declspec(dllimport)
#endif

/* Task and action results, in the order of the managed TaskResult enum. */
enum { VM_UNAVAILABLE = 0, VM_RETRY = 1, VM_PENDING = 2, VM_COMPLETE = 3, VM_REFUSED = 4, VM_FAILED = 5 };
/* vm_capabilities bits. */
enum { VM_CAP_TASKS = 1, VM_CAP_WEAPON = 2, VM_CAP_PLATE = 4, VM_CAP_STANCE = 8, VM_CAP_FIRST_PERSON = 16,
       VM_CAP_ATTACHMENTS = 32 };
enum { VM_SPAWN_PED = 0, VM_SPAWN_VEHICLE = 1, VM_SPAWN_OBJECT = 2 };
/* vm_spawn_request.flags with VM_SPAWN_VEHICLE: model holds a vehicle preset hash. */
enum { VM_SPAWN_PRESET_HASH = 1 };
/* The vm_equip_item reason for weapon attachments. */
#define VM_ATTACH_REASON 0xE5191663u

typedef struct vm_handle { uint64_t lo, hi; } vm_handle;
/* An inventory item GUID, 16 bytes as the inventory and weapon natives use it. */
typedef vm_handle vm_guid;

typedef struct vm_attachment { uint32_t item, slot; } vm_attachment;
/* Names are UTF-8 and NUL-terminated. */
typedef struct vm_weapon_info {
    uint32_t weapon_key, receiver_key;
    vm_guid weapon_guid, attach_parent_guid;
    int32_t has_weapon, has_guid, has_attach_parent_guid, has_object;
    char name[128];
} vm_weapon_info;
typedef struct vm_weapon_mod {
    uint32_t item, slot, category;
    int32_t owned, worn, mounted;
    char name[128], category_name[128];
} vm_weapon_mod;

typedef struct vm_spawn_request {
    uint64_t model;
    float x, y, z, heading;
    int32_t kind;
    int32_t dynamic;
    int32_t force_object;
    uint32_t flags;
} vm_spawn_request;

typedef struct vm_strip_result {
    int32_t ped_is_protagonist, collection_ready, request_pending, knocked_props;
    uint32_t removed, collection;
    uint64_t request_lo;
    uint32_t request_hi;
    uint32_t base_parts_applied;
} vm_strip_result;

typedef struct vm_vehicle_preset { uint32_t preset, make_item; } vm_vehicle_preset;
typedef struct vm_model { uint64_t hash; int32_t known; char label[64]; } vm_model;

typedef struct vm_stance {
    int32_t front_height_mm, rear_height_mm;
    float front_camber_deg, rear_camber_deg;
    int32_t front_track_mm, rear_track_mm;
} vm_stance;

VM_API int32_t vm_abi_version(void);
/* Returns 1 when the host's target image passes the version gate, else 0. */
VM_API int32_t vm_init(const vise_host_api_v1 *host);
/* Restores every patch, stance change and first-person hook, retires open tasks and drops the host.
 * Those restores are memory writes and happen even where the host is gone or refuses natives.
 * on_script_tick: nonzero only where natives may be invoked. With 0 the host table is not touched,
 * so it may already be destroyed. */
VM_API void vm_shutdown(int32_t on_script_tick);
/* Once per tick: finishes retired tasks and deletes what they created. */
VM_API void vm_tick(void);
VM_API uint32_t vm_capabilities(void);
VM_API int32_t vm_retired_pending(void);
/* Why the last submit failed, or "". */
VM_API const char *vm_last_error(void);

/* Async tasks. Submits return VM_PENDING with a ticket, VM_RETRY, VM_FAILED or VM_UNAVAILABLE.
 * vm_poll returns VM_PENDING until the task ends; any other result frees the ticket. VM_UNAVAILABLE retires the task. */
VM_API int32_t vm_spawn(const vm_spawn_request *request, uint64_t *ticket);
/* fit: 0 keep, 1 swap and drop, 2 swap and remove, 3 store. */
VM_API int32_t vm_give_item(const vm_handle *ped, uint32_t item, int32_t count, int32_t fit, uint64_t *ticket);
VM_API int32_t vm_weapon_object(uint32_t key, float x, float y, float z, float heading, uint64_t *ticket);
VM_API int32_t vm_poll(uint64_t ticket, vm_handle *entity);
VM_API void vm_retire(uint64_t ticket);
/* Script handle of a ped, vehicle or object pool entry. */
VM_API int32_t vm_entity_handle(uint64_t address, vm_handle *entity);

VM_API int32_t vm_weapon_acquire(const vm_handle *ped, uint32_t weapon_key, uint32_t ammo);

/* Player. flags: 1 explosive ammo, 2 fire ammo, 4 explosive melee, 8 super jump; lasts one tick. */
VM_API int32_t vm_reset_flags(const vm_handle *ped, uint32_t flags);
VM_API int32_t vm_clear_reset_flags(const vm_handle *ped, uint32_t flags);
/* Overrides the ped's personality, for NPC morphs. The caller restores it. */
VM_API int32_t vm_personality_override(const vm_handle *ped, uint32_t personality);
VM_API int32_t vm_move_rate(const vm_handle *ped, float rate, int32_t active);
/* kind: 0 freeze, 2 collision. Releases stale script locks on the ped. */
VM_API int32_t vm_clear_ped_lock(const vm_handle *ped, int32_t kind, int32_t has_owner, int32_t owner_tid,
                                 int32_t current_tid, int32_t drain_all);
VM_API int32_t vm_set_visible(const vm_handle *entity, int32_t visible);
VM_API int32_t vm_set_clock_paused(int32_t paused);
/* Returns upstream's BankCreditStatus (0 = submitted), or -1 when unavailable. */
VM_API int32_t vm_bank_credit(int64_t amount, int64_t *fits);
/* Fast Run physics hooks, installed on first use. Returns 1 while the hooks are installed. */
VM_API int32_t vm_fast_run(int32_t active, int32_t moving, float multiplier);

/* Native first-person camera patch. Tick every frame while on, and until not busy after. */
VM_API int32_t vm_first_person_supported(void);
VM_API void vm_first_person_tick(int32_t want_on, int32_t paused, double now_seconds);
VM_API int32_t vm_first_person_busy(void);
VM_API const char *vm_first_person_status(int32_t want_on, int32_t paused_freecam, int32_t paused_vehicle);

/* Wardrobe. */
VM_API int32_t vm_dress_items(const vm_handle *ped, const uint32_t *items, int32_t count);
VM_API int32_t vm_remove_categories(const vm_handle *ped, const uint32_t *categories, int32_t count);
/* With request_pending set: wait for HAS_OUTFIT_REQUEST_LOADED, APPLY_OUTFIT_REQUEST_TO_PED, then
 * RELEASE_OUTFIT_COLLECTION. preserve_base_parts keeps or adds the modeled anatomy items. */
VM_API int32_t vm_strip_outfit(const vm_handle *ped, uint32_t tag, int32_t preserve_base_parts,
                               vm_strip_result *result);
/* Adds the missing modeled anatomy items. VM_FAILED when none were missing or it could not. */
VM_API int32_t vm_ensure_base_parts(const vm_handle *ped, int32_t need_top, int32_t need_bottom);
/* The functions returning a count give -1 when unavailable. */
VM_API int32_t vm_outfit_items(const vm_handle *ped, uint32_t *items, int32_t capacity);

/* Weapon attachments. inventory is INVENTORY_GET_INVENTORY_ID_FROM_PED's result. */
/* The held weapon and its compatible attachments, for a customizer. Returns the number copied to mods,
 * or -1. Pass a capacity of 512. */
VM_API int32_t vm_weapon_customizer(const vm_handle *ped, vm_weapon_info *info, vm_weapon_mod *mods,
                                    int32_t capacity);
/* The attachments on one of the ped's weapons, at most 16. Returns the number copied, or -1. */
VM_API int32_t vm_capture_attachments(const vm_handle *ped, uint32_t weapon_key, int32_t is_active,
                                      vm_attachment *attachments, int32_t capacity);
VM_API int32_t vm_weapon_guid(const vm_handle *ped, int32_t inventory, uint32_t weapon_key, int32_t is_active,
                              vm_guid *guid);
/* The GUID under which this weapon's attachment `item` belongs: a receiver child, else the weapon. */
VM_API int32_t vm_attach_parent(int32_t inventory, const vm_guid *weapon, uint32_t item, vm_guid *parent,
                                uint32_t *receiver_item, int32_t *is_receiver);
VM_API int32_t vm_find_child(int32_t inventory, const vm_guid *parent, uint32_t item, vm_guid *child,
                             int32_t *worn);
/* VM_COMPLETE: the add transaction was submitted and the item arrives later. Submit and equip at most
 * four a tick between them: the game's transaction pool is small. */
VM_API int32_t vm_attachment_add(const vm_handle *ped, const vm_guid *parent, uint32_t item, uint32_t slot);
/* VM_COMPLETE only for a valid transaction. */
VM_API int32_t vm_equip_item(int32_t inventory, const vm_guid *item, int32_t equip, uint32_t reason);
/* Mounts (add != 0) or removes components on the live weapon object, at most 16. */
VM_API int32_t vm_weapon_components(const vm_handle *ped, int32_t inventory, const vm_guid *weapon,
                                    int32_t is_active, int32_t add, const uint32_t *hashes, int32_t count);

/* Vehicle. */
VM_API int32_t vm_read_plate(const vm_handle *vehicle, char *text, int32_t capacity);
/* text is NUL-terminated; applied receives the sanitized text actually written. */
VM_API int32_t vm_set_plate(const vm_handle *vehicle, const char *text, char *applied, int32_t capacity);
VM_API int32_t vm_mod_part(const vm_handle *vehicle, uint32_t category, uint32_t *part);
/* kit and preset are the game's applied factory state, 0 when it has none. */
VM_API int32_t vm_vehicle_mods(const vm_handle *vehicle, uint32_t *mods, int32_t capacity, uint32_t *plate_style,
                               uint32_t *kit, uint32_t *preset);
VM_API int32_t vm_light_groups(uint32_t *groups, int32_t capacity);
/* Removes trackers, then clears theft and alarm state. Returns how many were detected. */
VM_API int32_t vm_remove_trackers(const vm_handle *vehicle);
/* vehicle may be NULL for the whole loaded catalog. */
VM_API int32_t vm_vehicle_presets(const vm_handle *vehicle, vm_vehicle_preset *presets, int32_t capacity);
/* Returns upstream's StanceApplyResult (0 applied, 1 no change, 2 unsupported, ...), or -1. */
VM_API int32_t vm_stance_apply(const vm_handle *vehicle, const vm_stance *stance);
VM_API int32_t vm_stance_restore(void);

/* Loaded model lists. kind: VM_SPAWN_PED, or VM_SPAWN_OBJECT for human-scale props. */
VM_API int32_t vm_loaded_models(int32_t kind, vm_model *models, int32_t capacity);
VM_API uint64_t vm_pick_ped_model(uint32_t index);

#ifdef __cplusplus
}
#endif
#endif
