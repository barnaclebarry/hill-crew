// IL2CPP's generated Nullable<T> projections box T itself. Set the three
// optional values in our private copy of Fusion's initialization arguments.
// Based on OTH-LAN's named field lookup (MIT, see ../OTH-LAN-LICENSE.txt).
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppFusion;
using Il2CppFusion.Sockets;
using Il2CppInterop.Runtime;

namespace HillCrew.Local;

internal sealed class LaunchOptions
{
    private readonly Part maxPlayers, simulation, address;

    public LaunchOptions(IntPtr type)
    {
        maxPlayers = Find(type, "PlayerCount", 0x108, 4, 4);
        simulation = Find(type, "SimulationMode", 0x110, 4, 4);
        address = Find(type, "Address", 0xc8, 8, 24);
        if (Unsafe.SizeOf<NetAddress>() != 24) throw new InvalidOperationException("NetAddress size changed.");
    }

    private readonly struct Part
    {
        public readonly int present, value;
        public Part(int present, int value) { this.present = present; this.value = value; }
    }

    private static int Offset(IntPtr type, string name, out IntPtr inner)
    {
        var field = IL2CPP.il2cpp_class_get_field_from_name(type, name);
        if (field == IntPtr.Zero) throw new MissingFieldException(name);
        inner = IL2CPP.il2cpp_class_from_type(IL2CPP.il2cpp_field_get_type(field));
        if (inner == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(inner)) throw new InvalidOperationException(name);
        return checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
    }

    private static int Size(IntPtr type)
    {
        uint align = 0;
        return IL2CPP.il2cpp_class_value_size(type, ref align);
    }

    private static Part Find(IntPtr type, string field, int at, int skip, int width)
    {
        int start = Offset(type, field, out var optional);
        int has = Offset(optional, "hasValue", out var flag);
        int value = Offset(optional, "value", out var item);
        if (start != at || has != 0 || value != skip || Size(item) != width || Size(flag) != 1 ||
            Size(optional) < skip + width || start + skip + width > Size(type))
            throw new InvalidOperationException("Unexpected Fusion option: " + field);
        return new Part(start + has, start + value);
    }

    public void Set(NetworkRunnerInitializeArgs copy, SimulationModes mode, int count, NetAddress local)
    {
        var data = IL2CPP.il2cpp_object_unbox(copy.Pointer);
        if (data == IntPtr.Zero) throw new InvalidOperationException("Expected local init arguments.");
        Marshal.WriteInt32(data, maxPlayers.value, count);
        Marshal.WriteInt32(data, simulation.value, (int)mode);
        Marshal.StructureToPtr(local, data + address.value, false);
        Marshal.WriteByte(data, maxPlayers.present, 1);
        Marshal.WriteByte(data, simulation.present, 1);
        Marshal.WriteByte(data, address.present, 1);
        if (!Marshal.PtrToStructure<NetAddress>(data + address.value).Equals(local))
            throw new InvalidOperationException("Unexpected socket address.");
        GC.KeepAlive(copy);
    }
}
