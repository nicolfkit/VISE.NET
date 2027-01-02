using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vise;
using Vise.Interop;

namespace ViseMenu.Framework;

// GameCalls over vise-menu-native.dll (native/menu_helper), which sits next to ViseMenu.dll.
internal sealed unsafe class NativeGameCalls : GameCalls
{
    private const string FileName = "vise-menu-native.dll";
    private const int AbiVersion = 4, TextBytes = 64;

    [StructLayout(LayoutKind.Sequential)]
    private struct Spawn
    {
        public ulong Model;
        public float X, Y, Z, Heading;
        public int Kind, Dynamic, ForceObject;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Strip
    {
        public int PedIsProtagonist, CollectionReady, RequestPending, KnockedProps;
        public uint Removed, Collection;
        public ulong RequestLow;
        public uint RequestHigh, BasePartsApplied;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public uint WeaponKey, ReceiverKey;
        public NativeHandle Guid, ParentGuid;
        public int HasWeapon, HasGuid, HasParentGuid, HasObject;
        public fixed byte Name[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mod
    {
        public uint Item, Slot, Category;
        public int Owned, Worn, Mounted;
        public fixed byte Name[128];
        public fixed byte CategoryName[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Model
    {
        public ulong Hash;
        public int Known;
        public fixed byte Label[TextBytes];
    }

    private readonly ViseContext _context;
    private nint _library;
    private Exports _f;

    public bool Available { get; private set; }

    private struct Exports
    {
        internal delegate* unmanaged[Cdecl]<int> AbiVersion;
        internal delegate* unmanaged[Cdecl]<HostApiV1*, int> Init;
        internal delegate* unmanaged[Cdecl]<int, void> Shutdown;
        internal delegate* unmanaged[Cdecl]<void> Tick;
        internal delegate* unmanaged[Cdecl]<uint> Capabilities;
        internal delegate* unmanaged[Cdecl]<nint> LastError;
        internal delegate* unmanaged[Cdecl]<Spawn*, ulong*, int> Spawn;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint, int, int, ulong*, int> GiveItem;
        internal delegate* unmanaged[Cdecl]<uint, float, float, float, float, ulong*, int> WeaponObject;
        internal delegate* unmanaged[Cdecl]<ulong, NativeHandle*, int> Poll;
        internal delegate* unmanaged[Cdecl]<ulong, void> Retire;
        internal delegate* unmanaged[Cdecl]<ulong, NativeHandle*, int> EntityHandle;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint, uint, int> WeaponAcquire;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint, int> ResetFlags;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, float, int, int> MoveRate;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, int, int, int, int, int, int> ClearPedLock;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, int, int> SetVisible;
        internal delegate* unmanaged[Cdecl]<int, int> SetClockPaused;
        internal delegate* unmanaged[Cdecl]<long, long*, int> BankCredit;
        internal delegate* unmanaged[Cdecl]<int, int, float, int> FastRun;
        internal delegate* unmanaged[Cdecl]<int> FirstPersonSupported, FirstPersonBusy;
        internal delegate* unmanaged[Cdecl]<int, int, double, void> FirstPersonTick;
        internal delegate* unmanaged[Cdecl]<int, int, int, nint> FirstPersonStatus;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint*, int, int> DressItems, RemoveCategories, OutfitItems;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint, int, Strip*, int> StripOutfit;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint, int> ClearResetFlags, Personality;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, int, int, int> BaseParts;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, Info*, Mod*, int, int> Customizer;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint, int, Attachment*, int, int> Capture;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, int, uint, int, NativeHandle*, int> WeaponGuid;
        internal delegate* unmanaged[Cdecl]<int, NativeHandle*, uint, NativeHandle*, uint*, int*, int> AttachParent;
        internal delegate* unmanaged[Cdecl]<int, NativeHandle*, uint, NativeHandle*, int*, int> FindChild;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, NativeHandle*, uint, uint, int> AttachmentAdd;
        internal delegate* unmanaged[Cdecl]<int, NativeHandle*, int, uint, int> EquipItem;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, int, NativeHandle*, int, int, uint*, int, int> Components;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, byte*, int, int> ReadPlate;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, byte*, byte*, int, int> SetPlate;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint, uint*, int> ModPart;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, uint*, int, uint*, uint*, uint*, int> VehicleMods;
        internal delegate* unmanaged[Cdecl]<uint*, int, int> LightGroups;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, int> RemoveTrackers;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, VehiclePreset*, int, int> VehiclePresets;
        internal delegate* unmanaged[Cdecl]<NativeHandle*, Stance*, int> StanceApply;
        internal delegate* unmanaged[Cdecl]<int> StanceRestore;
        internal delegate* unmanaged[Cdecl]<int, Model*, int, int> LoadedModels;
        internal delegate* unmanaged[Cdecl]<uint, ulong> PickPedModel;
    }

    // The public API has no way to hand the host table to a native library.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_host")]
    private static extern ref HostApiV1* HostOf(ViseContext context);

    // Mods are loaded from memory, so locate the folder through <root>/config/<mod> -> <root>/mods/<mod>.
    internal static GameCalls Create(ViseContext context)
    {
        // Runs during load, where natives cannot be invoked yet. Every later call checks for that.
        if (!OperatingSystem.IsWindows() || !context.HasCapability("natives") ||
            context.GetTargetImage()?.Build != GameMemory.SupportedBuild)
            return new UnavailableGameCalls();
        string config = Path.TrimEndingDirectorySeparator(context.ConfigDirectory);
        string path = Path.GetFullPath(Path.Combine(config, "..", "..", "mods", Path.GetFileName(config), FileName));
        return Load(context, path);
    }

    internal static GameCalls Load(ViseContext context, string path)
    {
        if (!File.Exists(path) || !NativeLibrary.TryLoad(path, out nint library))
        {
            context.Log($"{FileName} is missing or cannot be loaded. Rows that need game calls stay unavailable.",
                LogLevel.Warn);
            return new UnavailableGameCalls();
        }
        try
        {
            var calls = new NativeGameCalls(context, library);
            if (calls._f.AbiVersion() != AbiVersion)
                context.Log($"{FileName} has another ABI version.", LogLevel.Warn);
            else if (calls._f.Init(HostOf(context)) != 1)
                context.Log($"{FileName} cannot use this game. Rows that need game calls stay unavailable.",
                    LogLevel.Warn);
            else
            {
                calls.Available = true;
                return calls;
            }
        }
        // A missing export, or a host field that moved: the menu still works without game calls.
        catch (Exception ex)
        {
            context.Log($"{FileName}: {ex.Message}", LogLevel.Warn);
        }
        NativeLibrary.Free(library);
        return new UnavailableGameCalls();
    }

    private NativeGameCalls(ViseContext context, nint library)
    {
        _context = context;
        _library = library;
        nint E(string name) => NativeLibrary.GetExport(library, "vm_" + name);
        _f.AbiVersion = (delegate* unmanaged[Cdecl]<int>)E("abi_version");
        _f.Init = (delegate* unmanaged[Cdecl]<HostApiV1*, int>)E("init");
        _f.Shutdown = (delegate* unmanaged[Cdecl]<int, void>)E("shutdown");
        _f.Tick = (delegate* unmanaged[Cdecl]<void>)E("tick");
        _f.Capabilities = (delegate* unmanaged[Cdecl]<uint>)E("capabilities");
        _f.LastError = (delegate* unmanaged[Cdecl]<nint>)E("last_error");
        _f.Spawn = (delegate* unmanaged[Cdecl]<Spawn*, ulong*, int>)E("spawn");
        _f.GiveItem = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, int, int, ulong*, int>)E("give_item");
        _f.WeaponObject = (delegate* unmanaged[Cdecl]<uint, float, float, float, float, ulong*, int>)E("weapon_object");
        _f.Poll = (delegate* unmanaged[Cdecl]<ulong, NativeHandle*, int>)E("poll");
        _f.Retire = (delegate* unmanaged[Cdecl]<ulong, void>)E("retire");
        _f.EntityHandle = (delegate* unmanaged[Cdecl]<ulong, NativeHandle*, int>)E("entity_handle");
        _f.WeaponAcquire = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, uint, int>)E("weapon_acquire");
        _f.ResetFlags = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, int>)E("reset_flags");
        _f.MoveRate = (delegate* unmanaged[Cdecl]<NativeHandle*, float, int, int>)E("move_rate");
        _f.ClearPedLock = (delegate* unmanaged[Cdecl]<NativeHandle*, int, int, int, int, int, int>)E("clear_ped_lock");
        _f.SetVisible = (delegate* unmanaged[Cdecl]<NativeHandle*, int, int>)E("set_visible");
        _f.SetClockPaused = (delegate* unmanaged[Cdecl]<int, int>)E("set_clock_paused");
        _f.BankCredit = (delegate* unmanaged[Cdecl]<long, long*, int>)E("bank_credit");
        _f.FastRun = (delegate* unmanaged[Cdecl]<int, int, float, int>)E("fast_run");
        _f.FirstPersonSupported = (delegate* unmanaged[Cdecl]<int>)E("first_person_supported");
        _f.FirstPersonBusy = (delegate* unmanaged[Cdecl]<int>)E("first_person_busy");
        _f.FirstPersonTick = (delegate* unmanaged[Cdecl]<int, int, double, void>)E("first_person_tick");
        _f.FirstPersonStatus = (delegate* unmanaged[Cdecl]<int, int, int, nint>)E("first_person_status");
        _f.DressItems = (delegate* unmanaged[Cdecl]<NativeHandle*, uint*, int, int>)E("dress_items");
        _f.RemoveCategories = (delegate* unmanaged[Cdecl]<NativeHandle*, uint*, int, int>)E("remove_categories");
        _f.OutfitItems = (delegate* unmanaged[Cdecl]<NativeHandle*, uint*, int, int>)E("outfit_items");
        _f.StripOutfit = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, int, Strip*, int>)E("strip_outfit");
        _f.ClearResetFlags = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, int>)E("clear_reset_flags");
        _f.Personality = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, int>)E("personality_override");
        _f.BaseParts = (delegate* unmanaged[Cdecl]<NativeHandle*, int, int, int>)E("ensure_base_parts");
        _f.Customizer = (delegate* unmanaged[Cdecl]<NativeHandle*, Info*, Mod*, int, int>)E("weapon_customizer");
        _f.Capture = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, int, Attachment*, int, int>)E("capture_attachments");
        _f.WeaponGuid = (delegate* unmanaged[Cdecl]<NativeHandle*, int, uint, int, NativeHandle*, int>)E("weapon_guid");
        _f.AttachParent = (delegate* unmanaged[Cdecl]<int, NativeHandle*, uint, NativeHandle*, uint*, int*, int>)E("attach_parent");
        _f.FindChild = (delegate* unmanaged[Cdecl]<int, NativeHandle*, uint, NativeHandle*, int*, int>)E("find_child");
        _f.AttachmentAdd = (delegate* unmanaged[Cdecl]<NativeHandle*, NativeHandle*, uint, uint, int>)E("attachment_add");
        _f.EquipItem = (delegate* unmanaged[Cdecl]<int, NativeHandle*, int, uint, int>)E("equip_item");
        _f.Components = (delegate* unmanaged[Cdecl]<NativeHandle*, int, NativeHandle*, int, int, uint*, int, int>)E("weapon_components");
        _f.ReadPlate = (delegate* unmanaged[Cdecl]<NativeHandle*, byte*, int, int>)E("read_plate");
        _f.SetPlate = (delegate* unmanaged[Cdecl]<NativeHandle*, byte*, byte*, int, int>)E("set_plate");
        _f.ModPart = (delegate* unmanaged[Cdecl]<NativeHandle*, uint, uint*, int>)E("mod_part");
        _f.VehicleMods = (delegate* unmanaged[Cdecl]<NativeHandle*, uint*, int, uint*, uint*, uint*, int>)E("vehicle_mods");
        _f.LightGroups = (delegate* unmanaged[Cdecl]<uint*, int, int>)E("light_groups");
        _f.RemoveTrackers = (delegate* unmanaged[Cdecl]<NativeHandle*, int>)E("remove_trackers");
        _f.VehiclePresets = (delegate* unmanaged[Cdecl]<NativeHandle*, VehiclePreset*, int, int>)E("vehicle_presets");
        _f.StanceApply = (delegate* unmanaged[Cdecl]<NativeHandle*, Stance*, int>)E("stance_apply");
        _f.StanceRestore = (delegate* unmanaged[Cdecl]<int>)E("stance_restore");
        _f.LoadedModels = (delegate* unmanaged[Cdecl]<int, Model*, int, int>)E("loaded_models");
        _f.PickPedModel = (delegate* unmanaged[Cdecl]<uint, ulong>)E("pick_ped_model");
    }

    // The helper calls the host directly, which is only valid inside a tick callback.
    private bool Ready => Available && _library != 0 && _context.CanInvokeNatives;

    public GameCapabilities Capabilities => Ready ? (GameCapabilities)_f.Capabilities() : GameCapabilities.None;
    public string LastError => Ready ? Marshal.PtrToStringUTF8(_f.LastError()) ?? "" : "";

    public void Tick()
    {
        if (Ready) _f.Tick();
    }

    public void Shutdown()
    {
        if (_library == 0) return;
        // Always: patches must come out even where the host refuses natives. The flag keeps the helper away
        // from the host off the script tick and after a quarantine.
        _f.Shutdown(_context.CanInvokeNatives ? 1 : 0);
        Available = false;
        // The helper pins itself if the game may still point into it.
        NativeLibrary.Free(_library);
        _library = 0;
        _f = default;
    }

    public TaskResult Submit(SpawnRequest request, out ulong ticket)
    {
        ticket = 0;
        if (!Ready) return TaskResult.Unavailable;
        var spawn = new Spawn
        {
            Model = request.Model, X = request.Position.X, Y = request.Position.Y, Z = request.Position.Z,
            Heading = request.Heading, Kind = (int)request.Kind, Dynamic = request.Dynamic ? 1 : 0,
            ForceObject = request.ForceObject ? 1 : 0, Flags = request.Flags
        };
        ulong id = 0;
        var result = (TaskResult)_f.Spawn(&spawn, &id);
        ticket = id;
        return result;
    }

    public TaskResult GiveItem(NativeHandle ped, uint item, int count, GiveFit fit, out ulong ticket)
    {
        ticket = 0;
        if (!Ready) return TaskResult.Unavailable;
        ulong id = 0;
        var result = (TaskResult)_f.GiveItem(&ped, item, count, (int)fit, &id);
        ticket = id;
        return result;
    }

    public TaskResult CreateWeaponObject(uint weaponKey, Vector3 position, float heading, out ulong ticket)
    {
        ticket = 0;
        if (!Ready) return TaskResult.Unavailable;
        ulong id = 0;
        var result = (TaskResult)_f.WeaponObject(weaponKey, position.X, position.Y, position.Z, heading, &id);
        ticket = id;
        return result;
    }

    public TaskResult Poll(ulong ticket, out NativeHandle entity)
    {
        entity = default;
        if (!Ready) return TaskResult.Unavailable;
        NativeHandle found = default;
        var result = (TaskResult)_f.Poll(ticket, &found);
        entity = found;
        return result;
    }

    public void Retire(ulong ticket)
    {
        if (Ready) _f.Retire(ticket);
    }

    public bool TryEntityHandle(ulong address, out NativeHandle entity)
    {
        entity = default;
        if (!Ready) return false;
        NativeHandle found = default;
        if ((TaskResult)_f.EntityHandle(address, &found) != TaskResult.Complete) return false;
        entity = found;
        return true;
    }

    public TaskResult AcquireWeapon(NativeHandle ped, uint weaponKey, uint ammo) =>
        Ready ? (TaskResult)_f.WeaponAcquire(&ped, weaponKey, ammo) : TaskResult.Unavailable;

    public TaskResult SetResetFlags(NativeHandle ped, PlayerResetFlags flags) =>
        Ready ? (TaskResult)_f.ResetFlags(&ped, (uint)flags) : TaskResult.Unavailable;

    public TaskResult SetMoveRate(NativeHandle ped, float rate, bool active) =>
        Ready ? (TaskResult)_f.MoveRate(&ped, rate, active ? 1 : 0) : TaskResult.Unavailable;

    public TaskResult ClearPedLock(NativeHandle ped, PedLockKind kind, bool hasOwner = false, int ownerThread = 0,
        int currentThread = 0, bool drainAll = true) =>
        Ready ? (TaskResult)_f.ClearPedLock(&ped, (int)kind, hasOwner ? 1 : 0, ownerThread, currentThread,
            drainAll ? 1 : 0) : TaskResult.Unavailable;

    public TaskResult SetVisible(NativeHandle entity, bool visible) =>
        Ready ? (TaskResult)_f.SetVisible(&entity, visible ? 1 : 0) : TaskResult.Unavailable;

    public TaskResult SetClockPaused(bool paused) =>
        Ready ? (TaskResult)_f.SetClockPaused(paused ? 1 : 0) : TaskResult.Unavailable;

    public BankCredit CreditBank(long amount, out long fits)
    {
        fits = 0;
        if (!Ready) return BankCredit.Unavailable;
        long room = 0;
        var result = (BankCredit)_f.BankCredit(amount, &room);
        fits = room;
        return result;
    }

    public bool FastRun(bool active, bool moving, float multiplier) =>
        Ready && _f.FastRun(active ? 1 : 0, moving ? 1 : 0, multiplier) == 1;

    public bool FirstPersonSupported => Ready && _f.FirstPersonSupported() == 1;
    public bool FirstPersonBusy => Ready && _f.FirstPersonBusy() == 1;

    public void FirstPersonTick(bool on, bool paused, double nowSeconds)
    {
        if (Ready) _f.FirstPersonTick(on ? 1 : 0, paused ? 1 : 0, nowSeconds);
    }

    public string FirstPersonStatus(bool on, bool pausedFreecam, bool pausedVehicle) => Ready
        ? Marshal.PtrToStringUTF8(_f.FirstPersonStatus(on ? 1 : 0, pausedFreecam ? 1 : 0, pausedVehicle ? 1 : 0)) ?? ""
        : "";

    public TaskResult DressItems(NativeHandle ped, ReadOnlySpan<uint> items)
    {
        if (!Ready) return TaskResult.Unavailable;
        fixed (uint* data = items)
            return (TaskResult)_f.DressItems(&ped, data, items.Length);
    }

    public TaskResult RemoveCategories(NativeHandle ped, ReadOnlySpan<uint> categories)
    {
        if (!Ready) return TaskResult.Unavailable;
        fixed (uint* data = categories)
            return (TaskResult)_f.RemoveCategories(&ped, data, categories.Length);
    }

    public TaskResult StripOutfit(NativeHandle ped, uint tag, bool preserveBaseParts, out OutfitStrip result)
    {
        result = default;
        if (!Ready) return TaskResult.Unavailable;
        Strip strip = default;
        var status = (TaskResult)_f.StripOutfit(&ped, tag, preserveBaseParts ? 1 : 0, &strip);
        result = new(strip.PedIsProtagonist != 0, strip.RequestPending != 0, strip.KnockedProps != 0, strip.Removed,
            strip.Collection, strip.RequestLow, strip.RequestHigh, strip.BasePartsApplied);
        return status;
    }

    public uint[]? OutfitItems(NativeHandle ped)
    {
        if (!Ready) return null;
        uint* data = stackalloc uint[64];
        int count = _f.OutfitItems(&ped, data, 64);
        return Copy(data, count);
    }

    private static uint[]? Copy(uint* data, int count) => count < 0 ? null : new Span<uint>(data, count).ToArray();

    public TaskResult ClearResetFlags(NativeHandle ped, PlayerResetFlags flags) =>
        Ready ? (TaskResult)_f.ClearResetFlags(&ped, (uint)flags) : TaskResult.Unavailable;

    public TaskResult OverridePersonality(NativeHandle ped, uint personality) =>
        Ready ? (TaskResult)_f.Personality(&ped, personality) : TaskResult.Unavailable;

    public TaskResult EnsureBaseParts(NativeHandle ped, bool top, bool bottom) =>
        Ready ? (TaskResult)_f.BaseParts(&ped, top ? 1 : 0, bottom ? 1 : 0) : TaskResult.Unavailable;

    private static string Utf8(byte* text, int capacity)
    {
        var span = new ReadOnlySpan<byte>(text, capacity);
        int end = span.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? span : span[..end]);
    }

    public WeaponCustomizer? Customizer(NativeHandle ped)
    {
        if (!Ready) return null;
        var found = new Mod[512];
        Info info = default;
        fixed (Mod* data = found)
        {
            int count = _f.Customizer(&ped, &info, data, found.Length);
            if (count < 0 || info.HasWeapon == 0) return null;
            var mods = new WeaponMod[Math.Min(count, found.Length)];
            for (int i = 0; i < mods.Length; i++)
            {
                Mod* mod = data + i;
                mods[i] = new(mod->Item, mod->Slot, mod->Category, mod->Owned != 0, mod->Worn != 0, mod->Mounted != 0,
                    Utf8(mod->Name, 128), Utf8(mod->CategoryName, 128));
            }
            return new(info.WeaponKey, Utf8(info.Name, 128), info.HasGuid != 0 ? info.Guid : default, mods);
        }
    }

    public Attachment[]? CaptureAttachments(NativeHandle ped, uint weapon, bool active)
    {
        if (!Ready) return null;
        Attachment* data = stackalloc Attachment[16];
        int count = _f.Capture(&ped, weapon, active ? 1 : 0, data, 16);
        return count < 0 ? null : new Span<Attachment>(data, Math.Min(count, 16)).ToArray();
    }

    public NativeHandle? WeaponGuid(NativeHandle ped, int inventory, uint weapon, bool active)
    {
        if (!Ready) return null;
        NativeHandle guid = default;
        return (TaskResult)_f.WeaponGuid(&ped, inventory, weapon, active ? 1 : 0, &guid) == TaskResult.Complete
            ? guid : null;
    }

    public NativeHandle AttachParent(int inventory, NativeHandle weapon, uint item)
    {
        if (!Ready) return weapon;
        NativeHandle parent = default;
        uint receiver = 0;
        int isReceiver = 0;
        return (TaskResult)_f.AttachParent(inventory, &weapon, item, &parent, &receiver, &isReceiver) ==
            TaskResult.Complete ? parent : weapon;
    }

    public (NativeHandle Guid, bool Worn)? FindChild(int inventory, NativeHandle parent, uint item)
    {
        if (!Ready) return null;
        NativeHandle child = default;
        int worn = 0;
        return (TaskResult)_f.FindChild(inventory, &parent, item, &child, &worn) == TaskResult.Complete
            ? (child, worn != 0) : null;
    }

    public bool AddAttachment(NativeHandle ped, NativeHandle parent, uint item, uint slot) =>
        Ready && (TaskResult)_f.AttachmentAdd(&ped, &parent, item, slot) == TaskResult.Complete;

    private const uint AttachReason = 0xE5191663; // VM_ATTACH_REASON

    public bool EquipItem(int inventory, NativeHandle item, bool equip) =>
        Ready && (TaskResult)_f.EquipItem(inventory, &item, equip ? 1 : 0, AttachReason) == TaskResult.Complete;

    public bool WeaponComponents(NativeHandle ped, int inventory, NativeHandle weapon, bool active, bool add,
        ReadOnlySpan<uint> items)
    {
        if (!Ready || items.Length == 0) return false;
        fixed (uint* data = items)
            return (TaskResult)_f.Components(&ped, inventory, &weapon, active ? 1 : 0, add ? 1 : 0, data,
                Math.Min(items.Length, 16)) == TaskResult.Complete;
    }

    public string? ReadPlate(NativeHandle vehicle)
    {
        if (!Ready) return null;
        byte* text = stackalloc byte[TextBytes];
        return (TaskResult)_f.ReadPlate(&vehicle, text, TextBytes) == TaskResult.Complete
            ? Marshal.PtrToStringUTF8((nint)text) : null;
    }

    public string? SetPlate(NativeHandle vehicle, string text)
    {
        if (!Ready) return null;
        byte* applied = stackalloc byte[TextBytes];
        fixed (byte* input = Encoding.UTF8.GetBytes(text + '\0'))
            return (TaskResult)_f.SetPlate(&vehicle, input, applied, TextBytes) == TaskResult.Complete
                ? Marshal.PtrToStringUTF8((nint)applied) : null;
    }

    public uint? ModPart(NativeHandle vehicle, uint category)
    {
        if (!Ready) return null;
        uint part = 0;
        return (TaskResult)_f.ModPart(&vehicle, category, &part) == TaskResult.Complete ? part : null;
    }

    public VehicleModList? VehicleMods(NativeHandle vehicle)
    {
        if (!Ready) return null;
        uint* data = stackalloc uint[256];
        uint style = 0, kit = 0, preset = 0;
        int count = _f.VehicleMods(&vehicle, data, 256, &style, &kit, &preset);
        return Copy(data, count) is { } mods ? new(mods, style, kit, preset) : null;
    }

    public uint[]? LightGroups()
    {
        if (!Ready) return null;
        uint* data = stackalloc uint[64];
        return Copy(data, _f.LightGroups(data, 64));
    }

    public int RemoveTrackers(NativeHandle vehicle) => Ready ? _f.RemoveTrackers(&vehicle) : -1;

    public VehiclePreset[]? VehiclePresets(NativeHandle? vehicle)
    {
        if (!Ready) return null;
        var found = new VehiclePreset[8192];
        NativeHandle target = vehicle ?? default;
        int count;
        fixed (VehiclePreset* data = found)
            count = _f.VehiclePresets(vehicle.HasValue ? &target : null, data, found.Length);
        return count < 0 ? null : found[..count];
    }

    public StanceResult ApplyStance(NativeHandle vehicle, Stance stance) =>
        Ready ? (StanceResult)_f.StanceApply(&vehicle, &stance) : StanceResult.Unavailable;

    public void RestoreStance()
    {
        if (Ready) _f.StanceRestore();
    }

    public LoadedModel[]? LoadedModels(EntityKind kind)
    {
        if (!Ready) return null;
        var found = new Model[512];
        fixed (Model* data = found)
        {
            int count = _f.LoadedModels((int)kind, data, found.Length);
            if (count < 0) return null;
            var models = new LoadedModel[count];
            for (int i = 0; i < count; i++)
                models[i] = new(data[i].Hash, Marshal.PtrToStringUTF8((nint)data[i].Label) ?? "", data[i].Known != 0);
            return models;
        }
    }

    public ulong PickPedModel(uint index) => Ready ? _f.PickPedModel(index) : 0;
}
