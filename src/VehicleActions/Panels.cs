using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

internal readonly record struct Panel(TruckView Vehicle, Vec Eye, Vec Contact, Vec Normal)
{
    internal static Vec Origin(Pose pose) => pose.Position with { Y=pose.Position.Y+(pose.Crouched ? 1.06f : 1.55f) };
    internal float Reach => InteractionTarget.Distance(Eye, Contact);
    internal bool Nearby(Vec feet) => Reach <= 3.5f && InteractionTarget.Distance(feet,Contact) <= 3.5f &&
        InteractionTarget.Distance(Vehicle.Position,Contact) <= 6 && Vehicle.Truck.Generation > 0;
}

// Both an aimed camera and the actor's eyes must reach the same solid panel.
// While the stock picker owns the camera, verify the original aim from the eyes.
internal sealed class Panels
{
    private readonly ICrew bus;
    internal readonly Dictionary<Truck, TruckView> Trucks = new();
    private readonly Type physics = Live.TypeOf("UnityEngine.Physics");
    private readonly Type hitType = Live.TypeOf("UnityEngine.RaycastHit");
    private readonly Type triggers = Live.TypeOf("UnityEngine.QueryTriggerInteraction");

    internal Panels(ICrew bus) => this.bus = bus;

    private bool Cast(Vec from, Vec direction, float max, out object hit)
    {
        hit = null;
        if (physics == null || hitType == null || triggers == null) return false;
        object[] args = { Live.Vector(from), Live.Vector(direction), Activator.CreateInstance(hitType),
            max, ~(1 << 2), Enum.Parse(triggers, "Ignore") };
        if (!Live.Invoke(physics, "Raycast", out var result, args) || result is not true) return false;
        hit = args[2];
        return Live.Alive(Live.Get(hit, "rigidbody")) && Live.Get(Live.Get(hit,"collider"),"isTrigger") is false;
    }

    internal bool Find(Pose pose, Panel? previous, out Panel panel)
    {
        panel = default;
        try
        {
            Vec toward;
            object first=null;
            if (previous.HasValue) toward = previous.Value.Contact;
            else if (!InteractionTarget.Look(out var camera,out var forward) ||
                !Cast(camera, forward, 24f, out first) ||
                !Live.TryPosition(Live.Get(first,"point"),out toward)) return false;
            var eye = Panel.Origin(pose);
            float length = InteractionTarget.Distance(eye,toward);
            if (!(length > .02f && length <= 3.5f)) return false;
            var dir = new Vec((toward.X-eye.X)/length,(toward.Y-eye.Y)/length,(toward.Z-eye.Z)/length);
            if (!Cast(eye, dir, length+.10f, out var hit) ||
                !Live.TryPosition(Live.Get(hit,"point"),out var contact) ||
                !Live.TryPosition(Live.Get(hit,"normal"),out var normal) ||
                InteractionTarget.Distance(contact,toward) > .14f) return false;
            var body = Live.Get(hit,"rigidbody");
            if (first!=null && !Live.Same(body,Live.Get(first,"rigidbody"))) return false;
            foreach (var (key,view) in Trucks)
            {
                if (!Live.Same(body,Live.Get(bus.FindTruck(key),"cachedRigidbody"))) continue;
                panel = new Panel(view,eye,contact,normal);
                return (!previous.HasValue || previous.Value.Vehicle.Truck == key) && panel.Nearby(pose.Position);
            }
        }
        catch (Exception) { return false; }
        return false;
    }
}
