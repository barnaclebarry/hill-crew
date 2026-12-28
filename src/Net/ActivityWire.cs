#nullable enable
using System;
using System.IO;
using HillCrew.V1;

namespace HillCrew.Net;

internal static partial class Wire
{
    // Each local input and its host response have distinct tags. Never
    // transmit a Unity instance, personal identity, file or audio payload.
    private enum Event : byte
    {
        Engine=64,
        Lamp=0, Light, Step, Heard, Door, Push, Applied, Tool, Grant, Ignition, Accepted, Select, Radio,
        TrailObservation, TrailNotice, BrakeInput, BrakeResponse
    }

    private static void WriteActivity(BinaryWriter w,object value)
    {
        void Key(Truck t) { w.Write(t.NetworkId); w.Write(t.Generation); }
        void Point(Vec v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        void Head(Event kind,int player,uint seq) { w.Write((byte)kind); w.Write(player); w.Write(seq); }
        void Lamp(LampAim v) { w.Write(v.On); Point(v.Direction); }
        void Step(Footstep v) { w.Write((byte)v.Kind); Point(v.World); w.Write(v.Strength); w.Write(v.Left); w.Write(v.Landing); }
        void Push(Shove v) { Key(v.Truck); Point(v.Contact); Point(v.Direction); w.Write(v.Active); }
        void Tool(ToolUse v) { Key(v.Inventory); Key(v.Target); w.Write(v.Item); Point(v.Origin); Point(v.Contact); w.Write(v.Attempt); }
        void Radio(RadioChoice v) { Key(v.Truck); w.Write(v.Album); w.Write(v.Track); w.Write(v.Playing); w.Write(v.Restart); }
        void Lever(BrakeHold v) { Key(v.Truck); w.Write(v.Seat); w.Write(v.Sequence); w.Write(v.Held); }
        void Trail(TrailSignal v)
        {
            Key(v.Truck); w.Write(v.Trail); w.Write(v.Attempt); w.Write((byte)v.Step);
            w.Write(v.Index); w.Write(v.Count); w.Write(v.ElapsedMs);
        }
        w.Write((byte)Tag.Activity);
        switch (value)
        {
            case LampAim l: w.Write((byte)Event.Lamp); Lamp(l); break;
            case LampState s: w.Write((byte)Event.Light); w.Write(s.Player); Lamp(s.Value); w.Write(s.Snapshot); break;
            case Footstep f: w.Write((byte)Event.Step); Step(f); break;
            case StepHeard h: Head(Event.Heard,h.Player,h.Sequence); Step(h.Value); break;
            case DoorClosed d: Head(Event.Door,d.Player,d.Sequence); Key(d.Truck); w.Write(d.Seat); w.Write(d.Entering); break;
            case Shove p: w.Write((byte)Event.Push); Push(p); break;
            case ShoveApplied a: Head(Event.Applied,a.Player,a.Sequence); Push(a.Value); break;
            case ToolUse u: w.Write((byte)Event.Tool); Tool(u); break;
            case ToolGrant g: Head(Event.Grant,g.Player,g.Sequence); Tool(g.Value); break;
            case EngineReading e:
                w.Write((byte)Event.Engine); Key(e.Truck); w.Write(e.Serial); w.Write(e.Started); w.Write(e.Starting); break;
            case IgnitionRequest i: w.Write((byte)Event.Ignition); Key(i.Truck); break;
            case IgnitionAccepted i: Head(Event.Accepted,i.Player,i.Sequence); Key(i.Truck); break;
            case RadioChoice r: w.Write((byte)Event.Select); Radio(r); break;
            case RadioState s: Head(Event.Radio,s.Player,s.Sequence); Radio(s.Value); w.Write(s.Snapshot); break;
            case BrakeHold b: w.Write((byte)Event.BrakeInput); Lever(b); break;
            case BrakeState b: w.Write((byte)Event.BrakeResponse); w.Write(b.Player); Lever(b.Value); break;
            case TrailSignal t: w.Write((byte)Event.TrailObservation); Trail(t); break;
            case TrailState t: Head(Event.TrailNotice,t.Driver,t.Sequence); Trail(t.Value); w.Write(t.Snapshot); break;
            default: throw new ArgumentException("Unsupported network message");
        }
    }

    private static object? ReadActivity(BinaryReader r)
    {
        int Int() => r.ReadInt32();
        uint UInt() => r.ReadUInt32();
        float Real() => r.ReadSingle() is var v && float.IsFinite(v) ? v : throw new FormatException();
        bool Flag() => r.ReadByte() switch { 0 => false, 1 => true, _ => throw new FormatException() };
        Vec Point() => new(Real(),Real(),Real());
        Truck Key() => new(UInt(),UInt());
        LampAim Lamp() => new(Flag(),Point());
        Footstep Step() => new((GroundKind)r.ReadByte(),Point(),Real(),Flag(),Flag());
        Shove Push() => new(Key(),Point(),Point(),Flag());
        ToolUse Tool() => new(Key(),Key(),UInt(),Point(),Point()) { Attempt=UInt() };
        RadioChoice Radio() => new(Key(),Int(),Int(),Flag(),Flag());
        BrakeHold Lever() => new(Key(),Int(),UInt(),Flag());
        TrailSignal Trail() => new(Key(),UInt(),UInt(),(TrailStep)r.ReadByte(),Int(),Int(),Int());
        DoorClosed Door(int actor,uint seq) => new(actor,Key(),Int(),Flag(),seq);
        StepHeard Heard(int actor,uint seq) => new(actor,Step(),seq);
        return (Event)r.ReadByte() switch
        {
            Event.Lamp => Lamp(), Event.Light => new LampState(Int(),Lamp(),Flag()),
            Event.Step => Step(), Event.Heard => Heard(Int(),UInt()),
            Event.Door => Door(Int(),UInt()),
            Event.Push => Push(), Event.Applied => new ShoveApplied(Int(),UInt(),Push()),
            Event.Tool => Tool(), Event.Grant => new ToolGrant(Int(),UInt(),Tool()),
            Event.Engine => new EngineReading(Key(),UInt(),Flag(),Flag()),
            Event.Ignition => new IgnitionRequest(Key()), Event.Accepted => new IgnitionAccepted(Int(),UInt(),Key()),
            Event.Select => Radio(), Event.Radio => new RadioState(Int(),UInt(),Radio(),Flag()),
            Event.BrakeInput => Lever(), Event.BrakeResponse => new BrakeState(Int(),Lever()),
            Event.TrailObservation => Trail(), Event.TrailNotice => new TrailState(Int(),UInt(),Trail(),Flag()),
            _ => null
        };
    }
}
