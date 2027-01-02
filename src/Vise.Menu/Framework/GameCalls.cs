using System.Numerics;
using Vise;

namespace ViseMenu.Framework;

internal enum EntityKind { Ped, Vehicle, Object }
internal readonly record struct SpawnRequest(EntityKind Kind, ulong Model, Vector3 Position, float Heading = 0,
    bool Dynamic = true, bool ForceObject = false, uint Flags = 0);
// Values match vise_menu_native.h.
internal enum TaskResult { Unavailable, Retry, Pending, Complete, Refused, Failed }

[Flags]
internal enum GameCapabilities { None = 0, Tasks = 1, WeaponAcquire = 2, Plate = 4, Stance = 8, FirstPerson = 16, Attachments = 32 }
internal enum GiveFit { Keep, SwapDrop, SwapRemove, Store }
[Flags]
internal enum PlayerResetFlags { None = 0, ExplosiveAmmo = 1, FireAmmo = 2, ExplosiveMelee = 4, SuperJump = 8 }
internal enum PedLockKind { Freeze = 0, Collision = 2 }
internal enum BankCredit { Unavailable = -1, Submitted, Unsupported, NotReady, InvalidAmount, AccountFull, Refused, Faulted }
internal enum StanceResult
{
    Unavailable = -1, Applied, NoChange, Unsupported, NotFourWheel, NativeLoweredYield, VerificationFailed, WriteFailed
}

// Offsets from stock. Heights and track widths in millimetres, camber in degrees.
internal readonly record struct Stance(int FrontHeightMm, int RearHeightMm, float FrontCamberDeg, float RearCamberDeg,
    int FrontTrackMm, int RearTrackMm);
// With RequestPending: wait for HAS_OUTFIT_REQUEST_LOADED(RequestLow, RequestHigh), then
// APPLY_OUTFIT_REQUEST_TO_PED, then RELEASE_OUTFIT_COLLECTION(Collection).
internal readonly record struct OutfitStrip(bool PedIsProtagonist, bool RequestPending, bool KnockedProps, uint Removed,
    uint Collection, ulong RequestLow, uint RequestHigh, uint BasePartsApplied = 0);
internal readonly record struct Attachment(uint Item, uint Slot);
// A compatible attachment of the held weapon.
internal sealed record WeaponMod(uint Item, uint Slot, uint Category, bool Owned, bool Worn, bool Mounted, string Name,
    string CategoryName)
{
    internal bool Active => Worn || Mounted;
}
// Guid is default when the inventory has none for the weapon.
internal sealed record WeaponCustomizer(uint Key, string Name, NativeHandle Guid, WeaponMod[] Mods);
// Kit and Preset are the game's applied factory state, 0 when it reports none.
internal sealed record VehicleModList(uint[] Mods, uint PlateStyle, uint Kit = 0, uint Preset = 0);
internal readonly record struct VehiclePreset(uint Preset, uint MakeItem);
internal readonly record struct LoadedModel(ulong Hash, string Label, bool Known);

// Calls that need guarded game code. Every member reports unavailable (false, null, -1 or
// Unavailable) without the native helper or on another game build. Script tick only.
// Tickets are opaque. Poll keeps returning Pending until the task ends and any other result frees the
// ticket. Retire abandons a ticket; whatever it still creates is deleted.
internal interface GameCalls
{
    bool Available { get; }
    TaskResult Submit(SpawnRequest request, out ulong ticket);
    TaskResult Poll(ulong ticket, out NativeHandle entity);
    void Retire(ulong ticket);
    bool TryEntityHandle(ulong address, out NativeHandle entity);

    GameCapabilities Capabilities => GameCapabilities.None;
    string LastError => "";
    void Tick() { }
    void Shutdown() { }

    // Tasks. A finished give-item task polls Complete with no entity.
    TaskResult GiveItem(NativeHandle ped, uint item, int count, GiveFit fit, out ulong ticket)
    {
        ticket = 0;
        return TaskResult.Unavailable;
    }
    TaskResult CreateWeaponObject(uint weaponKey, Vector3 position, float heading, out ulong ticket)
    {
        ticket = 0;
        return TaskResult.Unavailable;
    }
    TaskResult AcquireWeapon(NativeHandle ped, uint weaponKey, uint ammo) => TaskResult.Unavailable;

    // Player. Reset flags and move rate last one tick: set them again every tick.
    TaskResult SetResetFlags(NativeHandle ped, PlayerResetFlags flags) => TaskResult.Unavailable;
    TaskResult SetMoveRate(NativeHandle ped, float rate, bool active) => TaskResult.Unavailable;
    TaskResult ClearPedLock(NativeHandle ped, PedLockKind kind, bool hasOwner = false, int ownerThread = 0,
        int currentThread = 0, bool drainAll = true) => TaskResult.Unavailable;
    TaskResult SetVisible(NativeHandle entity, bool visible) => TaskResult.Unavailable;
    TaskResult SetClockPaused(bool paused) => TaskResult.Unavailable;
    BankCredit CreditBank(long amount, out long fits)
    {
        fits = 0;
        return BankCredit.Unavailable;
    }
    // Call every tick while Fast Run is on, and once with active false afterwards. True while hooked.
    bool FastRun(bool active, bool moving, float multiplier) => false;

    // Tick every frame while on, then until FirstPersonBusy is false.
    bool FirstPersonSupported => false;
    bool FirstPersonBusy => false;
    void FirstPersonTick(bool on, bool paused, double nowSeconds) { }
    string FirstPersonStatus(bool on, bool pausedFreecam, bool pausedVehicle) => "";

    // Wardrobe.
    TaskResult DressItems(NativeHandle ped, ReadOnlySpan<uint> items) => TaskResult.Unavailable;
    TaskResult RemoveCategories(NativeHandle ped, ReadOnlySpan<uint> categories) => TaskResult.Unavailable;
    TaskResult StripOutfit(NativeHandle ped, uint tag, bool preserveBaseParts, out OutfitStrip result)
    {
        result = default;
        return TaskResult.Unavailable;
    }
    uint[]? OutfitItems(NativeHandle ped) => null;

    TaskResult ClearResetFlags(NativeHandle ped, PlayerResetFlags flags) => TaskResult.Unavailable;
    // The caller restores the personality it replaced.
    TaskResult OverridePersonality(NativeHandle ped, uint personality) => TaskResult.Unavailable;
    TaskResult EnsureBaseParts(NativeHandle ped, bool top, bool bottom) => TaskResult.Unavailable;

    // Weapon attachments. inventory is the ped's inventory id. Adds and equips are transactions: submit at
    // most four a tick between them.
    WeaponCustomizer? Customizer(NativeHandle ped) => null;
    Attachment[]? CaptureAttachments(NativeHandle ped, uint weapon, bool active) => null;
    NativeHandle? WeaponGuid(NativeHandle ped, int inventory, uint weapon, bool active) => null;
    // Where an item belongs: a receiver child, else the weapon itself.
    NativeHandle AttachParent(int inventory, NativeHandle weapon, uint item) => weapon;
    (NativeHandle Guid, bool Worn)? FindChild(int inventory, NativeHandle parent, uint item) => null;
    bool AddAttachment(NativeHandle ped, NativeHandle parent, uint item, uint slot) => false;
    bool EquipItem(int inventory, NativeHandle item, bool equip) => false;
    bool WeaponComponents(NativeHandle ped, int inventory, NativeHandle weapon, bool active, bool add,
        ReadOnlySpan<uint> items) => false;

    // Vehicle.
    string? ReadPlate(NativeHandle vehicle) => null;
    // The sanitized text that was written, or null.
    string? SetPlate(NativeHandle vehicle, string text) => null;
    uint? ModPart(NativeHandle vehicle, uint category) => null;
    VehicleModList? VehicleMods(NativeHandle vehicle) => null;
    uint[]? LightGroups() => null;
    // Also clears theft and alarm state. The number of trackers detected, or -1.
    int RemoveTrackers(NativeHandle vehicle) => -1;
    // A null vehicle lists the whole loaded catalog.
    VehiclePreset[]? VehiclePresets(NativeHandle? vehicle) => null;
    // One vehicle at a time: applying to another restores the previous one.
    StanceResult ApplyStance(NativeHandle vehicle, Stance stance) => StanceResult.Unavailable;
    void RestoreStance() { }

    // Loaded models. Ped models, or human-scale props for EntityKind.Object.
    LoadedModel[]? LoadedModels(EntityKind kind) => null;
    ulong PickPedModel(uint index) => 0;
}

internal sealed class UnavailableGameCalls : GameCalls
{
    public bool Available => false;
    public TaskResult Submit(SpawnRequest request, out ulong ticket)
    {
        ticket = 0;
        return TaskResult.Unavailable;
    }
    public TaskResult Poll(ulong ticket, out NativeHandle entity)
    {
        entity = default;
        return TaskResult.Unavailable;
    }
    public void Retire(ulong ticket) { }
    public bool TryEntityHandle(ulong address, out NativeHandle entity)
    {
        entity = default;
        return false;
    }
}
