#nullable enable
using System;
using System.IO;
using HillCrew.V1;

namespace HillCrew.Net;

// Fixed message whitelist. All lengths and reads are bounded before decoding.
// Do not serialize local references or local monotonic clock values.
internal static partial class Wire
{
    // v12 adds rider impacts, individual wear and vehicle spray.
    public const byte Version = 12;
    public const int MaxBytes = 256;
    internal enum Phase : byte { Challenge, Reply, Ready, Probe, KeepAlive }
    internal readonly record struct Hello(Phase Phase, long Token = 0);
    // A consistency check can retire an exact stroke. It never starts or renews one.
    internal readonly record struct Audit(Control Expected, bool Retired = false);
    // Keep v4 wire numbers stable. The retired prompt occupied tag 2.
    private enum Tag : byte { Hello, Request, Decision = 3, State, Control, Motor, Cable, Pose, Left, Audit, Activity, Outdoor }
    internal readonly record struct Packet(uint Epoch, long Session, uint Sequence, object Value);

    // Portable placement belongs to the local stock tool. Only clipping the
    // resulting registered anchor is a shared hook action.
    internal static bool Supported(ActionKind kind) => kind is ActionKind.Board or ActionKind.Exit or
        ActionKind.ReturnHome or ActionKind.TakeHook or ActionKind.CancelHook or ActionKind.Clip or
        ActionKind.ReelIn or ActionKind.PayOut or ActionKind.Stop or ActionKind.Revoke or ActionKind.Detach;

    public static byte[] Encode(Packet packet)
    {
        using var stream = new MemoryStream(96);
        using var w = new BinaryWriter(stream);
        void TruckId(Truck key) { w.Write(key.NetworkId); w.Write(key.Generation); }
        void Point(Vec p) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        void Stroke(Control c)
        {
            TruckId(c.Truck); w.Write(c.Cable); w.Write(c.Grant); w.Write(c.Operator);
        }
        void RequestData(Request r)
        {
            var i = r.Intent;
            w.Write(r.Sender); w.Write(r.Sequence); w.Write((byte)i.Kind);
            TruckId(i.Truck); w.Write(i.Seat); w.Write(i.Target.Socket); w.Write((byte)i.Target.Kind);
            Point(i.Target.World); w.Write(i.Target.ObjectId);
            TruckId(i.Target.Destination); w.Write(i.Target.DestinationSocket); Point(i.Target.DestinationLocal);
            w.Write(i.Ref); w.Write(i.Cable);
        }

        w.Write(Version); w.Write(packet.Epoch); w.Write(packet.Session); w.Write(packet.Sequence);
        switch (packet.Value)
        {
            case Hello hello: w.Write((byte)Tag.Hello); w.Write((byte)hello.Phase); w.Write(hello.Token); break;
            case Request r: w.Write((byte)Tag.Request); RequestData(r); break;
            case Decision d:
                w.Write((byte)Tag.Decision); RequestData(d.Request); w.Write(d.Accepted); w.Write(d.Reason); break;
            case CrewState s:
                w.Write((byte)Tag.State); w.Write(s.Player); w.Write((byte)s.Mode); TruckId(s.Home);
                TruckId(s.Current); w.Write(s.Seat); Point(s.Position); break;
            case MemberLeft left: w.Write((byte)Tag.Left); w.Write(left.Player); TruckId(left.Home); break;
            case Control c: w.Write((byte)Tag.Control); Stroke(c); break;
            case Audit a: w.Write((byte)Tag.Audit); Stroke(a.Expected); w.Write(a.Retired); break;
            case DriveWinch m:
                w.Write((byte)Tag.Motor); TruckId(m.Truck); w.Write(m.Cable); w.Write(m.Grant); w.Write((byte)m.Direction); break;
            case WinchReadback a:
                w.Write((byte)Tag.Cable); TruckId(a.Truck); w.Write(a.Cable); w.Write(a.Attached);
                w.Write(a.LengthM); w.Write(a.NormalizedTension); w.Write(a.Stalled); w.Write(a.Slipping); break;
            case Pose p:
                w.Write((byte)Tag.Pose); w.Write(p.Player); Point(p.Position);
                w.Write(p.Yaw); w.Write(p.SpeedMps); w.Write(p.Carrying); w.Write(p.Crouched);
                w.Write(p.Support!=default);
                if(p.Support!=default)
                {
                    TruckId(p.Support.Truck); Point(p.Support.LocalPoint); Point(p.Support.LocalNormal);
                }
                w.Write((byte)p.Water);
                if(p.Water!=WaterMotion.Dry) w.Write(p.SurfaceY);
                if(p.Water==WaterMotion.Swimming) { w.Write(p.Stroke); Point(p.SwimDirection); }
                // Five low bits cover every exterior state. A dry ordinary
                // pose must stay below 48 bytes at the existing 10 Hz ceiling.
                w.Write((byte)((int)p.Grip.Part | (p.BedSeated ? 8 : 0) | (p.Hanging ? 16 : 0)));
                if(p.Grip.Part!=GripPart.None)
                {
                    TruckId(p.Grip.Truck); Point(p.Grip.LocalPoint); Point(p.Grip.LocalNormal);
                }
                break;
            case FallStart or FallSample or FallRecovery or FallDeclined or Wear or WearState or WheelSpray or SpraySeen:
                WriteOutdoor(w,packet.Value);
                break;
            default: WriteActivity(w,packet.Value); break;
        }
        if (stream.Length > MaxBytes) throw new ArgumentException("Oversized network message");
        return stream.ToArray();
    }

    public static bool TryDecode(byte[] bytes, out Packet packet)
    {
        packet = default;
        if (bytes is not { Length: >= 18 and <= MaxBytes } || bytes[0] != Version) return false;
        using var rd = new BinaryReader(new MemoryStream(bytes, false));
        uint UInt() => rd.ReadUInt32();
        int Int() => rd.ReadInt32();
        float Float() => rd.ReadSingle();
        Truck TruckId() => new(UInt(),UInt());
        Vec Point() => new(Float(),Float(),Float());
        Pose ReadPose()
        {
            bool Bit() => rd.ReadByte() switch { 0=>false, 1=>true, _=>throw new FormatException() };
            var pose=new Pose(Int(),Point(),Float(),Float(),Bit()){Crouched=Bit()};
            if(Bit()) pose=pose with {Support=new RideContact(TruckId(),Point(),Point())};
            var water=(WaterMotion)rd.ReadByte();
            if(water>WaterMotion.Swimming) throw new FormatException();
            if(water!=WaterMotion.Dry) pose=pose with {Water=water,SurfaceY=Float()};
            if(water==WaterMotion.Swimming) pose=pose with {Stroke=Float(),SwimDirection=Point()};
            byte exterior=rd.ReadByte();
            pose=pose with {BedSeated=(exterior&8)!=0,Hanging=(exterior&16)!=0};
            var part=(GripPart)(exterior&7);
            if(exterior>=32 || part>GripPart.RoofEdge || pose.Hanging && part==GripPart.None ||
               part==GripPart.RoofEdge && (!pose.Hanging || pose.Crouched || pose.BedSeated ||
                   pose.Carrying || pose.Water!=WaterMotion.Dry || pose.Support!=default))
                throw new FormatException();
            if(part!=GripPart.None) pose=pose with {Grip=new GripContact(TruckId(),part,Point(),Point())};
            return pose;
        }
        try
        {
            rd.ReadByte();
            uint epoch = UInt();
            long session = rd.ReadInt64();
            uint sequence = UInt();
            Request RequestData() => new(epoch, Int(), UInt(), new Intent((ActionKind)rd.ReadByte(), TruckId(),
                Int(), new Target(Int(),(TargetKind)rd.ReadByte(),Point(),UInt())
                {
                    Destination = TruckId(), DestinationSocket = Int(), DestinationLocal = Point()
                }, UInt(), UInt()));
            Control Stroke() => new(TruckId(),UInt(),UInt(),Int());
            object? value = (Tag)rd.ReadByte() switch
            {
                Tag.Hello => new Hello((Phase)rd.ReadByte(),rd.ReadInt64()),
                Tag.Request => RequestData(),
                Tag.Decision => new Decision(RequestData(),rd.ReadBoolean(),rd.ReadString()),
                Tag.State => new CrewState(Int(),(Mode)rd.ReadByte(),TruckId(),TruckId(),Int(),Point()),
                Tag.Left => new MemberLeft(Int(),TruckId()),
                Tag.Control => Stroke(),
                Tag.Audit => new Audit(Stroke(),rd.ReadBoolean()),
                Tag.Motor => new DriveWinch(TruckId(),UInt(),UInt(),(Direction)rd.ReadByte(),0),
                Tag.Cable => new WinchReadback(TruckId(),UInt(),rd.ReadBoolean(),Float(),Float(),rd.ReadBoolean(),rd.ReadBoolean()),
                Tag.Pose => ReadPose(),
                Tag.Outdoor => ReadOutdoor(rd),
                Tag.Activity => ReadActivity(rd),
                _ => null
            };
            if (value == null || rd.BaseStream.Position != bytes.Length || session == 0 || sequence == 0 ||
                value is Request r && !Supported(r.Intent.Kind) ||
                value is Decision d && !Supported(d.Request.Intent.Kind)) return false;
            packet = new Packet(epoch, session, sequence, value);
            return true;
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException) { return false; }
    }
}
