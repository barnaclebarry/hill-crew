#nullable enable
using System;
using System.Numerics;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Hands;

public sealed partial class Equipment
{
    private Truck cabin;
    private int bench;
    private uint brakeSequence;
    private long pressed, renewed;
    private bool pulling, brakeUnavailable;
    private HumanRig? rider;
    private UnityHumanView.LampSleeve? glove;
    private object? lever;
    internal bool BrakeVisible => glove?.Visible == true;
    internal Vec BrakePalm { get; private set; }
    internal Vec BrakeHandle { get; private set; }

    partial void BindBrake()
    {
        observers.Add(bus.On<CrewState>(s =>
        {
            if (s.Player != bus.Current.Me) return;
            if (s.Mode != Mode.Riding || s.Seat is < 1 or > 3 || s.Home == s.Current ||
                s.Current.Generation == 0) { LeaveCabin(); return; }
            if (s.Current != cabin || s.Seat != bench) LeaveCabin();
            cabin = s.Current;
            bench = s.Seat;
        }));
        observers.Add(bus.On<TruckLost>(m => { if (m.Truck == cabin) LeaveCabin(); }));
        observers.Add(bus.On<MemberLeft>(m =>
        {
            if (m.Player == bus.Current.Me || m.Home == cabin) LeaveCabin();
        }));
        observers.Add(bus.On<BrakeState>(s =>
        {
            var b = s.Value;
            if (s.Player != bus.Current.Me || bench == 0 || b.Truck != cabin || b.Seat != bench ||
                b.Sequence == 0 || (brakeSequence != 0 && unchecked((int)(b.Sequence - brakeSequence)) <= 0)) return;
            brakeSequence = b.Sequence;
            // A confirmed renewal carries a new sequence. It never repeats the reach.
            if (!pulling || Now - renewed >= 350) pressed = Now;
            renewed = Now;
            pulling = b.Held;
            if (!pulling) HideBrake();
        }));
        observers.Add(bus.On<Frame>(f =>
        {
            if (pulling && (f.NowMs - renewed is < 0 or >= 350 || bus.FindTruck(cabin) == null))
            {
                pulling = false;
                HideBrake();
            }
        }));
    }

    private void LeaveCabin()
    {
        cabin = default;
        bench = 0;
        pulling = false;
        HideBrake();
    }

    private void HideBrake()
    {
        if (BrakeVisible && lever != null) Live.Invoke(lever, "SetActive", out _, false);
        glove?.Hide();
        BrakePalm = BrakeHandle = default;
    }

    // Display only after the accepted passenger input and final first-person
    // camera. Steering, brake state and the driver's input remain untouched.
    public void RenderBrake(bool active)
    {
        if (disposed || brakeUnavailable) return;
        if (!active || !pulling || Now - renewed is < 0 or >= 350 || bus.FindTruck(cabin) == null ||
            !FieldEffects.CameraFrame(out var frame)) { HideBrake(); return; }
        try
        {
            rider ??= new HumanRig(bus.Current.Me);
            glove ??= new UnityHumanView.LampSleeve(rider.Jacket, true);
            var handle = rider.PassengerBrake(Now - pressed);
            BrakeHandle = Game(frame.Point(handle.P));
            BrakePalm = Game(frame.Point(V(rider.RightPalm.World)));
            if (GearAssets.Supported)
            {
                assets ??= new GearAssets();
                if (!Live.Alive(lever))
                {
                    lever = assets.Spawn("Handbrake", Handle);
                    var renderer = Live.TypeOf("UnityEngine.MeshRenderer");
                    var mode = Live.TypeOf("UnityEngine.Rendering.ShadowCastingMode");
                    if (mode != null) Live.Set(Live.Component(lever, renderer), "shadowCastingMode", Enum.Parse(mode, "Off"));
                }
                GearAssets.Require(Live.Invoke(Live.Get(lever, "transform"), "SetPositionAndRotation", out _,
                    Live.Vector(BrakeHandle), GearAssets.Rotation(frame.Q * handle.Q)), "brake lever");
                if (!BrakeVisible) GearAssets.Require(Live.Invoke(lever, "SetActive", out _, true), "brake display");
            }
            glove.Draw(rider, frame, FieldWeather.Appearance(bus,bus.Current.Me));
        }
        catch (Exception e)
        {
            ClearBrake();
            brakeUnavailable = true;
            bus.Report("Equipment", "Passenger hand unavailable. " + e.GetBaseException().Message);
        }
    }

    partial void ClearBrake()
    {
        LeaveCabin();
        brakeSequence = 0;
        brakeUnavailable = false;
        glove?.Dispose();
        glove = null;
        rider = null;
        GearAssets.Destroy(lever);
        lever = null;
    }

    // Padded handbrake with a rolled cuff, release button and metal pivot.
    // Local +Z is the lever axis. The centre is the grip contact.
    internal static GearMesh Handle()
    {
        var mesh = new GearMesh();
        static Vector3 At(float z) => new(0,0,z);
        mesh.Rod(0x334049, new(-34,0,-222), new(34,0,-222), 28, 16);
        mesh.Sweep(0x69747a, Vector3.UnitX, 12, (At(-222),21), (At(-118),11), (At(-66),11));
        mesh.Sweep(0x263337, Vector3.UnitX, 16, (At(-82),13), (At(-71),19),
            (At(-56),17), (At(-45),15), (At(63),15), (At(71),12));
        mesh.Rod(0xd96928,At(-70),At(-63),19,16);
        for (int i = -4; i <= 4; ++i)
            mesh.Rod(0x39474a,At(i*12),At(i*12+3),15.8f,16);
        mesh.Rod(0xd96928,At(58),At(66),15.5f,16);
        mesh.Sweep(0xf6c265, Vector3.UnitX, 16, (At(66),10), (At(82),10), (At(85),8));
        return mesh;
    }
}
