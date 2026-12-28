#nullable enable
using System;
using System.IO;
using HillCrew.V1;

namespace HillCrew.Net;

internal static partial class Wire
{
    // Fall samples include the last fixed step. Keep that sample on the
    // ordered command stream so recovery can never overtake its evidence.
    private enum Outdoor : byte { Release, Motion, Landing, Cancel, Dye, Appearance, Spray, Droplets }

    private static void WriteOutdoor(BinaryWriter w,object value)
    {
        void Key(Truck x) { w.Write(x.NetworkId); w.Write(x.Generation); }
        void Point(Vec p) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        void Head(Outdoor kind,int player,uint id) { w.Write((byte)kind); w.Write(player); w.Write(id); }
        void Area(AreaWear a) { w.Write(a.Mud); w.Write(a.Sand); w.Write(a.Snow); w.Write(a.Wetness); }
        void Dye(Wear v) { Area(v.Boots); Area(v.Hands); Area(v.Coat); Area(v.Skin); }
        void Spray(WheelSpray v)
        {
            Key(v.Truck); w.Write((byte)v.Wheel); w.Write((byte)v.Kind);
            Point(v.Origin); Point(v.Velocity); w.Write(v.Strength);
        }
        w.Write((byte)Tag.Outdoor);
        switch(value)
        {
            case FallStart f:
                Head(Outdoor.Release,f.Player,f.Id); Key(f.Truck); w.Write((byte)f.Cause);
                Point(f.Feet); w.Write(f.Yaw); Point(f.Contact); Point(f.Velocity); Point(f.AngularVelocity);
                break;
            case FallSample f:
                Head(Outdoor.Motion,f.Player,f.Id); w.Write(f.Step); Point(f.Pelvis);
                Point(f.Velocity); Point(f.Up); Point(f.Forward); w.Write(f.MaxSpeed); w.Write(f.Supported);
                break;
            case FallRecovery f:
                Head(Outdoor.Landing,f.Player,f.Id); w.Write(f.Step); Point(f.Feet); w.Write(f.Yaw);
                w.Write(f.Crouched); w.Write(f.Support!=default);
                if (f.Support!=default)
                {
                    Key(f.Support.Truck); Point(f.Support.LocalPoint); Point(f.Support.LocalNormal);
                }
                w.Write(f.Swimming); w.Write(f.SurfaceY);
                break;
            case FallDeclined f: Head(Outdoor.Cancel,f.Player,f.Id); Point(f.LastAccepted); break;
            case Wear v: w.Write((byte)Outdoor.Dye); Dye(v); break;
            case WearState v: w.Write((byte)Outdoor.Appearance); w.Write(v.Player); Dye(v.Value); w.Write(v.Snapshot); break;
            case WheelSpray v: w.Write((byte)Outdoor.Spray); Spray(v); break;
            case SpraySeen v: Head(Outdoor.Droplets,v.Player,v.Sequence); Spray(v.Value); break;
            default: throw new ArgumentException("Unsupported outdoor message");
        }
    }

    private static object? ReadOutdoor(BinaryReader r)
    {
        uint U() => r.ReadUInt32();
        int P() => r.ReadInt32();
        float F() => r.ReadSingle() is var v && float.IsFinite(v) ? v : throw new FormatException();
        bool Flag() => r.ReadByte() switch { 0=>false, 1=>true, _=>throw new FormatException() };
        Vec Point() => new(F(),F(),F());
        Truck Key() => new(U(),U());
        AreaWear Area() => new(r.ReadByte(),r.ReadByte(),r.ReadByte(),r.ReadByte());
        Wear Dye() => new(Area(),Area(),Area(),Area());
        WheelSpray Spray() => new(Key(),r.ReadByte(),(GroundKind)r.ReadByte(),Point(),Point(),F());
        SpraySeen Droplets(int player,uint seq) => new(player,Spray(),seq);
        FallRecovery Land() => new(P(),U(),U(),Point(),F(),Flag())
        {
            Support=Flag() ? new RideContact(Key(),Point(),Point()) : default,
            Swimming=Flag(), SurfaceY=F()
        };
        return (Outdoor)r.ReadByte() switch
        {
            Outdoor.Release=>new FallStart(P(),U(),Key(),(FallCause)r.ReadByte(),Point(),F(),Point(),Point(),Point()),
            Outdoor.Motion=>new FallSample(P(),U(),U(),Point(),Point(),Point(),Point(),F(),Flag()),
            Outdoor.Landing=>Land(),
            Outdoor.Cancel=>new FallDeclined(P(),U(),Point()),
            Outdoor.Dye=>Dye(),
            Outdoor.Appearance=>new WearState(P(),Dye(),Flag()),
            Outdoor.Spray=>Spray(),
            Outdoor.Droplets=>Droplets(P(),U()),
            _=>null
        };
    }
}
