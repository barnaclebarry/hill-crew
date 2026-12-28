using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    private RideContact pendingDeck;
    private Truck deck;
    private Vector3 deckUp, deckBase;
    private Quaternion truckRotation, footTilt;
    private float balance;
    internal bool OnDeck => deck.Generation != 0;

    // A support is valid only for this Walk call. Keep the actor root and
    // camera in the world frame. Only the boots use the moving contact.
    public void SetDeck(RideContact contact, Vec worldNormal, Vec truckAngles)
    {
        pendingDeck = default;
        if (contact.Truck.Generation == 0 || !FootMath.Valid(contact.LocalPoint) ||
            !FootMath.Valid(truckAngles) || !FootMath.Valid(worldNormal)) return;
        var up = V(worldNormal);
        var local = V(contact.LocalNormal);
        if (up.Y < .57f || up.LengthSquared() is not (> .90f and < 1.10f) ||
            local.LengthSquared() is not (> .90f and < 1.10f)) return;
        truckRotation = Turn(truckAngles.X, truckAngles.Y, truckAngles.Z);
        deckUp = Vector3.Normalize(up);
        if (Vector3.Dot(Vector3.Transform(Vector3.Normalize(local), truckRotation), deckUp) < .995f) return;
        pendingDeck = contact;
    }

    private static Quaternion FromUp(Vector3 normal)
    {
        // A rolled vehicle can support a person on a local side or underside.
        if (normal.Y < -.99999f) return Turn(180);
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitY, normal), 1 + normal.Y));
    }

    private Link DeckRoot(Pose pose, Link root, float dt)
    {
        var contact = pendingDeck;
        pendingDeck = default;
        bool supported = contact.Truck.Generation != 0 && contact == pose.Support &&
            !Airborne && !OnLedge && pose.Water == WaterMotion.Dry;
        Truck next = supported ? contact.Truck : default;
        if (deck != next) shuffle = default;
        deck = next;
        balance = Ease(balance, supported ? 1 : 0, 14, dt);
        if (!supported) return root;

        // Unroll the support plane into a level, vehicle-local frame.
        // This lets the same two independent foot anchors handle a quick
        // crouch, a moving roof and ordinary ground without adding the
        // truck's velocity to the footstep cycle.
        var level = Quaternion.Conjugate(FromUp(Vector3.Normalize(V(contact.LocalNormal))));
        var plane = FromUp(deckUp);
        footTilt = Quaternion.Conjugate(root.Q) * plane * root.Q;
        deckBase = root.P;
        return new(Vector3.Transform(V(contact.LocalPoint), level),
            Quaternion.Normalize(level * Quaternion.Conjugate(truckRotation) * plane * root.Q));
    }

    private Link DeckFoot(Link foot, float rise) =>
        new(Vector3.Transform(foot.P - rise * Vector3.UnitY, footTilt), footTilt * foot.Q);

    private void Balance(ref float hipY, ref float tilt, ref float roll)
    {
        if (balance < .001f) return;
        // Soft knees and a little weight uphill. Do not roll the horizon.
        hipY -= .032f * balance * (1 - .6f * Crouch);
        tilt += 4 * balance;
        if (!OnDeck) return;
        var slope = Vector3.Transform(Vector3.UnitY, footTilt);
        roll += 11 * slope.X * balance;
        tilt -= 11 * slope.Z * balance;
    }
}
