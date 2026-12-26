#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;

// Compiled directly by both ends. A desktop view never loads game, loader or plugin binaries.
namespace HillCrew.Play;

internal readonly record struct Spot(float X, float Y, float Z);
internal sealed record Piece(bool Round, Spot Center, Spot Size, float Qx, float Qy, float Qz, float Qw, uint Color);
internal sealed record Cab(float X, float Z, float Yaw, float Speed, Spot Socket, int Carrier, int Anchor, float Length);
internal sealed record Person(int Mode, int Truck, Spot Position, float Yaw, Spot Hand, Piece[] Parts);
internal sealed record Pin(bool Portable, Spot Position);
internal sealed record ViewFrame(int Player, Cab[] Trucks, Person[] People, Pin[] Targets);
internal sealed record Panel(string Run, int Tick, int Round, int Sent, int Received, ViewFrame View,
    string[] Hints, string Prompt, int Pickup, bool Clip, int[] Operators, int[] Motors);

[Flags]
internal enum Button
{
    W = 1, A = 2, S = 4, D = 8, Shift = 16, Ctrl = 32, E = 64, J = 128, G = 256, C = 512,
    B = 1024, R = 2048, Y = 4096, N = 8192, X = 16384, V = 32768, Home = 65536,
    In = 1 << 17, Out = 1 << 18, Stop = 1 << 19, Help = 1 << 20, Reset = 1 << 21,
    Clear = 1 << 22
}

internal readonly record struct Pad(Button Keys, float Yaw)
{
    internal const int PacketSize = 28;
    internal const int MaxFrame = 65536;
    internal bool Has(Button key) => key != 0 && (Keys & key) == key;
    internal int Axis(Button positive, Button negative) => (Has(positive) ? 1 : 0) - (Has(negative) ? 1 : 0);

    internal bool Pressed(string name) => Has(name switch
    {
        "leftCtrlKey" => Button.Ctrl, "eKey" => Button.E, "jKey" => Button.J, "gKey" => Button.G,
        "cKey" => Button.C, "bKey" => Button.B, "rKey" => Button.R, "yKey" => Button.Y,
        "nKey" => Button.N, "xKey" => Button.X, "vKey" => Button.V, "homeKey" => Button.Home,
        "leftBracketKey" => Button.In, "rightBracketKey" => Button.Out,
        "backslashKey" => Button.Stop, "f9Key" => Button.Help, _ => 0
    });

    internal byte[] Encode(Guid run, int player)
    {
        byte[] data = new byte[PacketSize];
        run.TryWriteBytes(data);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), player);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(20), (int)Keys);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(24), Yaw);
        return data;
    }

    internal static Pad Read(ReadOnlySpan<byte> data, Guid run, int player)
    {
        if (data.Length != PacketSize || new Guid(data[..16]) != run || player is not (1 or 2)
            || BinaryPrimitives.ReadInt32LittleEndian(data[16..]) != player)
            throw new InvalidDataException("Unexpected local player input");
        var keys = (Button)BinaryPrimitives.ReadInt32LittleEndian(data[20..]);
        float yaw = BinaryPrimitives.ReadSingleLittleEndian(data[24..]);
        if ((uint)keys >= 1 << 23 || ((keys & Button.Clear) != 0 && keys != Button.Clear)
            || !float.IsFinite(yaw) || MathF.Abs(yaw) > 360)
            throw new InvalidDataException("Invalid local controls");
        return new Pad(keys, yaw);
    }
}
