using System.Runtime.InteropServices;
using System.Text;

namespace Vise.Interop;

public enum Status
{
    Ok = 0,
    InvalidArg = 1,
    AbiMismatch = 2,
    NotSupported = 3,
    AlreadyRegistered = 4,
    OutOfMemory = 5,
    NotFound = 6,
    Unavailable = 7,
    Internal = 8
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct StrView
{
    public byte* Data;
    public nuint Len;

    internal StrView(byte* data, int length)
    {
        Data = data;
        Len = (nuint)length;
    }

    public override readonly string ToString() =>
        Len == 0 ? string.Empty : Encoding.UTF8.GetString(Data, checked((int)Len));
}

[StructLayout(LayoutKind.Sequential)]
public struct Handle
{
    public uint Id;
    public uint Generation;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeCtxV1
{
    public const int MaxArgs = 32;
    public const int MaxReturns = 4;

    public uint Size;
    public uint ArgCount;
    public uint ReturnCount;
    public uint Flags;
    public fixed ulong Args[MaxArgs];
    public fixed ulong Returns[MaxReturns];
}

[StructLayout(LayoutKind.Sequential)]
public struct TargetImageInfoV1
{
    public uint Size;
    public uint CoffTimestamp;
    public ulong BaseAddress;
    public ulong ImageSize;
    public StrView Build;
}

// third_party/vise/vise.h, ABI 1.10. Preserve every slot, including unused services.
[StructLayout(LayoutKind.Sequential)]
public unsafe struct HostApiV1
{
    public uint Size;
    public ushort AbiMajor;
    public ushort AbiMinor;
    public void* Ctx;
    public delegate* unmanaged[Cdecl]<void*, LogLevel, StrView, void> Log;
    public delegate* unmanaged[Cdecl]<void*, delegate* unmanaged[Cdecl]<void*, double, void>, void*, Handle*, Status> RegisterTick;
    public delegate* unmanaged[Cdecl]<void*, Handle, Status> UnregisterTick;
    public delegate* unmanaged[Cdecl]<void*, StrView, int*, Status> QueryCapability;
    public nint RegisterUi;
    public nint UnregisterUi;
    public delegate* unmanaged[Cdecl]<void*, ulong, NativeCtxV1*, Status> InvokeNative;
    public nint InvokeInterface;
    public delegate* unmanaged[Cdecl]<void*, StrView, ulong*, Status> ResolveNativeName;
    public nint IsMenuOpen;
    public delegate* unmanaged[Cdecl]<void*, TargetImageInfoV1*, Status> TargetImage;
    public delegate* unmanaged[Cdecl]<void*, StrView, delegate* unmanaged[Cdecl]<void*, StrView, StrView, void>, void*, Handle*, Status> SubscribeEvent;
    public delegate* unmanaged[Cdecl]<void*, Handle, Status> UnsubscribeEvent;
    public delegate* unmanaged[Cdecl]<void*, StrView, StrView, uint, Status> EmitEvent;
    public nint RegisterScript;
    public nint UnregisterScript;
    public nint ScriptWait;
    public nint RegisterHud;
    public nint UnregisterHud;
    public nint RegisterKey;
    public nint UnregisterKey;
    public nint RegisterPauseEntry;
    public nint UnregisterPauseEntry;
    public nint SetPausePageActive;
    public nint ReturnToPauseEntry;
    public nint RegisterHook;
    public nint UnregisterHook;
    public nint ReadLog;
}

// contract/vise_dotnet_boot.h
[StructLayout(LayoutKind.Sequential)]
public unsafe struct BootV1
{
    public uint Size;
    public uint Version;
    public HostApiV1* Host;
    public StrView HostDir;
    public StrView ModsDir;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct ManagedV1
{
    public uint Size;
    public uint Reserved;
    public delegate* unmanaged[Cdecl]<void> Shutdown;
}
