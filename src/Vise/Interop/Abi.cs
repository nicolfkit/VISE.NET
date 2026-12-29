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

// Borrowed for one HUD callback. Check Size before accessing appended fields.
[StructLayout(LayoutKind.Sequential)]
public unsafe struct DrawApiV1
{
    public uint Size;
    public void* Ctx;
    public float ViewportWidth;
    public float ViewportHeight;
    public delegate* unmanaged[Cdecl]<void*, float, float, float, float, float, float, float, float, float, void> DrawRect;
    public delegate* unmanaged[Cdecl]<void*, float, float, float, float, float, float, float, float, float, float, void> DrawRectOutline;
    public delegate* unmanaged[Cdecl]<void*, float, float, float, float, float, float, float, float, float, void> DrawLine;
    public delegate* unmanaged[Cdecl]<void*, float, float, StrView, float, float, float, float, float, int, void> DrawText;
    public delegate* unmanaged[Cdecl]<void*, StrView, float, float*, float*, void> MeasureText;
    public delegate* unmanaged[Cdecl]<void*, float, float, StrView, float, int, float, float, float, float, int, void> DrawTextPx;
    public delegate* unmanaged[Cdecl]<void*, StrView, float, int, float*, float*, void> MeasureTextPx;
    public delegate* unmanaged[Cdecl]<void*, float, float, float, float, float, float, float, float, float, float, float, float, int, void> DrawRectGradient;
    public delegate* unmanaged[Cdecl]<void*, float, float, float, float, void> PushClipRect;
    public delegate* unmanaged[Cdecl]<void*, void> PopClipRect;
    public delegate* unmanaged[Cdecl]<void*, uint, uint, uint> CreateCanvas;
    public delegate* unmanaged[Cdecl]<void*, uint, byte*, nuint, uint, int> UpdateCanvas;
    public delegate* unmanaged[Cdecl]<void*, uint, float, float, float, float, float, float, float, float, int> DrawCanvas;
    public delegate* unmanaged[Cdecl]<void*, uint, void> DestroyCanvas;
    /// <summary>Optional ABI 1.11 slot. Returns zero when the requested game backdrop is unavailable.</summary>
    public delegate* unmanaged[Cdecl]<void*, uint, float, float, float, float, float, float, float, float, int> DrawGameBackdrop;
}

// third_party/vise/vise.h, ABI 1.11. Preserve every slot, including unused services.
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
    public delegate* unmanaged[Cdecl]<void*, delegate* unmanaged[Cdecl]<void*, DrawApiV1*, void>, void*, Handle*, Status> RegisterHud;
    public delegate* unmanaged[Cdecl]<void*, Handle, Status> UnregisterHud;
    public delegate* unmanaged[Cdecl]<void*, delegate* unmanaged[Cdecl]<void*, uint, int, uint, void>, void*, Handle*, Status> RegisterKey;
    public delegate* unmanaged[Cdecl]<void*, Handle, Status> UnregisterKey;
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
