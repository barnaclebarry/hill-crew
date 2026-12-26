using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppFusion;
using Il2CppFusion.Sockets;
using Il2CppInterop.Runtime;

namespace JoofOTHFramework;

// Fusion's ReliableKey is a 16-byte message label (four integers).
// The generated Windows fixed-buffer projection for this build has size 1.
// Keep the original IL2CPP result intact from construction through delivery.
internal static unsafe class WindowsSend
{
    private static readonly IntPtr Key = Method(typeof(ReliableKey), "FromInts", 4);
    private static readonly IntPtr ToPlayer = Method(typeof(NetworkRunner), "SendReliableDataToPlayer", 3);
    private static readonly IntPtr ToServer = Method(typeof(NetworkRunner), "SendReliableDataToServer", 2);

    private static IntPtr Method(Type owner, string name, int count)
    {
        MethodInfo match = null;
        foreach (var method in owner.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (method.Name != name || method.GetParameters().Length != count) continue;
            if (match != null) throw new AmbiguousMatchException(name);
            match = method;
        }
        if (match == null) throw new MissingMethodException(owner.Name, name);
        var field = Il2CppInterop.Common.Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(match);
        if (field?.GetValue(null) is not IntPtr value || value == IntPtr.Zero) throw new InvalidOperationException(name);
        return value;
    }

    static WindowsSend()
    {
        uint align = 0;
        var type = Il2CppClassPointerStore<ReliableKey>.NativeClassPtr;
        if (type == IntPtr.Zero || IL2CPP.il2cpp_class_value_size(type, ref align) != 16 ||
            Unsafe.SizeOf<PlayerRef>() != 4 || !Environment.Is64BitProcess)
            throw new NotSupportedException("Unexpected reliable message layout.");
    }

    public static void Send(NetworkRunner runner, PlayerRef? destination, int channel, int version, Il2CppSystem.ReadOnlySpan<byte> bytes)
    {
        int zero = 0;
        void** args = stackalloc void*[4];
        args[0] = &channel;
        args[1] = &version;
        args[2] = args[3] = &zero;
        IntPtr error = IntPtr.Zero;
        var boxed = IL2CPP.il2cpp_runtime_invoke(Key, IntPtr.Zero, args, ref error);
        Il2CppException.RaiseExceptionIfNecessary(error);
        if (boxed == IntPtr.Zero) throw new InvalidOperationException("No reliable key.");
        var label = IL2CPP.il2cpp_object_unbox(boxed);
        if (label == IntPtr.Zero || Marshal.ReadInt32(label) != channel || Marshal.ReadInt32(label, 4) != version)
            throw new InvalidOperationException("Reliable message label mismatch.");
        var target = destination.GetValueOrDefault();
        int n = 0;
        if (destination.HasValue) args[n++] = &target;
        args[n++] = (void*)label;
        args[n] = (void*)IL2CPP.il2cpp_object_unbox(bytes.Pointer);
        IL2CPP.il2cpp_runtime_invoke(destination.HasValue ? ToPlayer : ToServer, runner.Pointer, args, ref error);
        GC.KeepAlive(bytes);
        GC.KeepAlive(runner);
        Il2CppException.RaiseExceptionIfNecessary(error);
    }
}
