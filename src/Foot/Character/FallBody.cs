using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

// Position constraints join the same 15 masses used to load the truck.
// Work near zero to retain joint precision far from the world's origin.
// Only contact sweeps cross the Unity boundary. No actor collider pushes
// the chassis a second time and no guessed plane replaces a missed query.
internal sealed class FallBody
{
    internal readonly HumanRig Rig;
    internal readonly uint Id;
    private const int Hip = 0, Rib = 1, Head = 2, Left = 3, Right = 9;
    private static readonly int[] Core = { Hip, Rib, Left, Right, Left+3, Right+3 };
    private static readonly float[] Radius =
    {
        .110f, .148f, .152f,
        .092f, .070f, .082f, .080f, .082f, .095f,
        .092f, .070f, .082f, .080f, .082f, .095f
    };

    private readonly record struct Particle(Vector3 P,Vector3 Velocity);
    private struct Wall
    {
        internal Vector3 Normal, Point, Speed, Edge;
        internal bool Hit => Normal != default;
    }

    private readonly Particle[] state = new Particle[Radius.Length];
    private readonly Particle[] backup = new Particle[Radius.Length];
    private readonly Vector3[] coreRest = new Vector3[Core.Length];
    private readonly Vector3[] at = new Vector3[Radius.Length];
    private readonly Wall[] contact = new Wall[Radius.Length];
    private readonly Link[] initial;
    private readonly Quaternion rest;
    private Vector3 origin;
    private uint step, authority;
    private bool supported;

    internal FallBody(HumanRig rig,FallStart start)
    {
        Rig = rig;
        Id = start.Id;
        initial = rig.Joints.ToArray();
        origin = V(start.Feet);
        for (int i = 0; i < state.Length; ++i)
        {
            var point = initial[(int)BodyMass.Nodes[i]].P;
            // The measured contact velocity already includes chassis spin.
            // Only rotate the displacement from the contact to this joint.
            var v = V(start.Velocity) + Vector3.Cross(V(start.AngularVelocity),point-V(start.Contact));
            at[i] = point - origin;
            state[i] = new(at[i], Limit(Vector3.Zero,v,i == Hip ? 125 : 160));
        }
        rest = Rotation();
        var centre = Centre();
        for (int i = 0; i < Core.Length; ++i)
            coreRest[i] = Vector3.Transform(at[Core[i]]-centre,Quaternion.Conjugate(rest));
    }

    private static Vector3 Unit(Vector3 value,Vector3 fallback) =>
        value.LengthSquared() > 1e-10f ? Vector3.Normalize(value) : fallback;

    // Unity axes in a System.Numerics row-vector matrix.
    private static Quaternion Frame(Vector3 up,Vector3 forward)
    {
        up = Unit(up,Vector3.UnitY);
        var side = Unit(Vector3.Cross(up,forward),
            Unit(Vector3.Cross(up,Vector3.UnitX),Vector3.UnitZ));
        forward = Vector3.Cross(side,up);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(
            side.X,side.Y,side.Z,0, up.X,up.Y,up.Z,0,
            forward.X,forward.Y,forward.Z,0, 0,0,0,1)));
    }

    private Quaternion Rotation()
    {
        var up = at[Rib]-at[Hip];
        var side = at[Right]-at[Left] + .5f*(at[Right+3]-at[Left+3]);
        return Frame(up,Vector3.Cross(side,up));
    }

    private Vector3 Centre()
    {
        var sum = Vector3.Zero;
        float kg = 0;
        foreach (int i in Core)
        {
            sum += at[i]*BodyMass.Kilograms[i];
            kg += BodyMass.Kilograms[i];
        }
        return sum/kg;
    }

    internal FallSample Sample()
    {
        float max = 0;
        foreach (var p in state) max = MathF.Max(max,p.Velocity.LengthSquared());
        var q = Rotation();
        return new(Rig.Player,Id,step,Game(origin+state[Hip].P),Game(state[Hip].Velocity),
            Game(Vector3.Transform(Vector3.UnitY,q)),Game(Vector3.Transform(Vector3.UnitZ,q)),
            MathF.Min(160,MathF.Sqrt(max)),supported);
    }

    internal void Correct(FallSample sample)
    {
        // The observer's predicted counter can be ahead of the sender.
        // Compare only successive authoritative samples.
        if (sample.Step <= authority) return;
        authority = sample.Step;
        var delta = Frame(V(sample.Up),V(sample.Forward))*Quaternion.Conjugate(Rotation());
        origin = V(sample.Pelvis);
        var root = state[Hip];
        for (int i = 0; i < state.Length; ++i)
        {
            at[i] = Vector3.Transform(state[i].P-root.P,delta);
            var v = V(sample.Velocity)+Vector3.Transform(state[i].Velocity-root.Velocity,delta);
            state[i] = new(at[i],Limit(Vector3.Zero,v,i == Hip ? 125 : 160));
        }
        supported = sample.Supported;
        Publish();
    }

    private void Publish(float seconds = 0) =>
        Rig.FallPose(initial,at,origin,Rotation()*Quaternion.Conjugate(rest),
            contact[Left+5].Normal,contact[Right+5].Normal,seconds);

    internal bool Step(IFallWorld world,float dt)
    {
        var gravity = V(world.Gravity);
        if (!(gravity.LengthSquared() <= 2500)) return false;
        bool support = supported;
        Array.Copy(state,backup,state.Length);
        // Do not multiply a large interval by a single impulse. Each short
        // step gets its own sweep and the same acceleration in world units.
        int steps = Math.Max(1,(int)MathF.Ceiling(dt/.02001f));
        bool complete = false;
        try
        {
            for (int i = 0; i < steps; ++i)
                if (!Advance(world,gravity,dt/steps)) return false;
            complete = true;
        }
        finally
        {
            // A failed or throwing query cannot leave a partially integrated
            // state behind the last accepted transform and step counter.
            if (!complete)
            {
                Array.Copy(backup,state,state.Length);
                for (int j = 0; j < state.Length; ++j) at[j] = state[j].P;
                supported = support;
            }
        }
        ++step;
        Publish(dt);
        return true;
    }

    private bool Sweep(IFallWorld world,int i,Vector3 target,out Vector3 safe)
    {
        safe = target;
        var from = origin+state[i].P;
        var motion = target-state[i].P;
        if (!world.Sweep(Game(from),Game(motion),Radius[i],out var allowed,out var normal,out var velocity) ||
            !FootMath.Valid(allowed)) return false;
        if (normal == default) return true;
        if (V(normal).LengthSquared() is not (> .9f and < 1.1f) || !FootMath.Valid(velocity)) return false;
        safe = V(allowed)-origin;
        var n = Vector3.Normalize(V(normal));
        // Keep the tangential part of the remaining displacement. Stopping
        // both axes here would glue a body to the world above a moving deck
        // and produce a spurious landing on a steep bank.
        var remainder = target-safe;
        var slide = remainder-Vector3.Dot(remainder,n)*n;
        var edgeNormal = Vector3.Zero;
        if (slide.LengthSquared() > 1e-6f)
        {
            if (!world.Sweep(allowed,Game(slide),Radius[i],out var edge,out var side,out _) ||
                !FootMath.Valid(edge)) return false;
            if (side != default)
            {
                if (V(side).LengthSquared() is not (> .9f and < 1.1f)) return false;
                edgeNormal = Vector3.Normalize(V(side));
                safe = V(edge)-origin;
            }
            else safe += slide;
        }
        contact[i] = new Wall { Point = safe, Normal = n, Speed = V(velocity), Edge = edgeNormal };
        return true;
    }

    private bool Advance(IFallWorld world,Vector3 gravity,float dt)
    {
        Array.Clear(contact);
        for (int i = 0; i < state.Length; ++i)
        {
            var p = state[i];
            var next = p.P + (p.Velocity+gravity*dt)*dt;
            if (!Sweep(world,i,next,out var hit)) return false;
            at[i] = hit;
        }
        // The final four projections prioritise link length and collision
        // clearance over hinge bias when a joint hits an obstacle.
        for (int k = 0; k < 16; ++k) Project(k < 12);
        supported = false;
        // Joint correction can move a free point through a nearby obstacle.
        // Check the actual displaced segment, never just its ballistic end.
        // A limb pinched at a seam can still shorten after a second
        // collision. Keep the ordinary two-pass budget unless a link
        // remains distorted. Recheck every adjustment against the world.
        const int lastPass = 7;
        for (int pass = 0; pass <= lastPass; ++pass)
        {
            bool blocked = false;
            for (int i = 0; i < state.Length; ++i)
            {
                var original = state[i].P+(state[i].Velocity+gravity*dt)*dt;
                var tested = contact[i].Hit ? contact[i].Point : original;
                var before = at[i];
                if (Vector3.DistanceSquared(before,tested) <= 1e-6f)
                {
                    // Reuse the swept point, not a fresh unswept offset.
                    // Tiny corrections can accumulate along a wall.
                    at[i] = tested;
                    continue;
                }
                if (!Sweep(world,i,before,out at[i])) return false;
                blocked |= Vector3.DistanceSquared(before,at[i]) > 4e-6f;
            }
            if (pass == lastPass || (pass != 0 || !blocked) && !Distorted()) break;
            int iterations = pass == 0 ? 8 : 16;
            for (int k = 0; k < iterations; ++k) Project(false);
        }
        var mean = Vector3.Zero;
        for (int i = 0; i < state.Length; ++i)
            mean += (at[i]-state[i].P)*(BodyMass.Kilograms[i]/BodyMass.Total/dt);
        float drag = 1-MathF.Exp(-1.7f*dt);
        for (int i = 0; i < state.Length; ++i)
        {
            var old = state[i];
            var v = Vector3.Lerp((at[i]-old.P)/dt,mean,drag);
            var wall = contact[i];
            if (wall.Hit)
            {
                var n = wall.Normal;
                var relative = v-wall.Speed;
                float impact = MathF.Max(0,-Vector3.Dot(old.Velocity+gravity*dt-wall.Speed,n));
                float lift = Vector3.Dot(relative,n);
                var tangent = relative-lift*n;
                float slip = MathF.Max(0,1-.62f*impact/MathF.Max(.00001f,tangent.Length()));
                v = wall.Speed + tangent*slip + MathF.Max(0,lift)*n;
                supported |= n.Y >= .62f && lift < .35f;
            }
            if (!float.IsFinite(v.LengthSquared())) return false;
            state[i] = new(at[i],Limit(Vector3.Zero,v,i == Hip ? 125 : 160));
        }
        return true;
    }

    private static float Upper(bool leg) => leg ? .424f : .302f;
    private static float Lower(bool leg) => leg ? .401f : .288f;

    private bool Distorted()
    {
        // Two 2 mm contact skins per joint, still below the ordinary
        // 12 mm landing budget. Never reapply the hinge bias here.
        const float slack = .008f;
        for (int arm = Left; arm <= Right; arm += 6)
            if (Outside(arm,false) || Outside(arm+3,true)) return true;
        return false;

        bool Outside(int i,bool leg) =>
            MathF.Abs(Vector3.Distance(at[i],at[i+1])-Upper(leg)) > slack ||
            MathF.Abs(Vector3.Distance(at[i+1],at[i+2])-Lower(leg)) > slack;
    }

    private void Span(int a,int b,float min,float max)
    {
        var d = at[b]-at[a];
        float distance = d.Length();
        if (distance >= min && distance <= max) return;
        var delta = Unit(d,Vector3.UnitY)*(distance-Math.Clamp(distance,min,max));
        float f = BodyMass.Kilograms[a]/(BodyMass.Kilograms[a]+BodyMass.Kilograms[b]);
        at[a] += (1-f)*delta;
        at[b] -= f*delta;
    }

    private void Limb(int start,Vector3 pole,bool leg,bool bias)
    {
        int joint = start+1, end = start+2;
        // Prevent hyperextension and a complete fold at either hinge.
        Span(start,end,leg ? .211f : .150f,leg ? .824f : .589f);
        Span(start,joint,Upper(leg),Upper(leg));
        Span(joint,end,Lower(leg),Lower(leg));
        if (!bias) return;
        var axis = Unit(at[end]-at[start],-Vector3.UnitY);
        pole -= axis*Vector3.Dot(pole,axis);
        if (pole.LengthSquared() < .04f) return;
        pole = Vector3.Normalize(pole);
        // Keep a knee from bending backward or an elbow from folding
        // forwards. The two neighbouring masses take the opposite reaction.
        float reverse = Vector3.Dot(at[joint]-at[start],pole);
        if (reverse >= 0) return;
        float f = BodyMass.Kilograms[joint] /
            (BodyMass.Kilograms[start]+BodyMass.Kilograms[joint]+BodyMass.Kilograms[end]);
        var correction = -reverse*pole*.55f;
        at[joint] += (1-f)*correction;
        at[start] -= f*correction;
        at[end] -= f*correction;
    }

    private void Clearance(int arm,int sign,Vector3 up,Vector3 side,Vector3 front)
    {
        int thigh = arm+3, knee = thigh+1;
        // A thigh can flex in front of the pelvis and abduct outboard,
        // but cannot fold behind the hips or open into a complete split.
        var leg = at[knee]-at[thigh];
        float width = Vector3.Dot(leg,side)*sign;
        var shift = side*(sign*(Math.Clamp(width,-.075f,.297f)-width))
            + front*MathF.Max(0,-.19f-Vector3.Dot(leg,front))
            - up*MathF.Max(0,Vector3.Dot(leg,up)-.237f);
        at[knee] += shift*.35f;
        at[thigh] -= shift*(.35f*BodyMass.Kilograms[knee]/BodyMass.Kilograms[thigh]);

        // Keep the forearms outside the coat. When trapped against a
        // surface, let the arm slide towards its free side.
        for (int i = arm+1; i <= arm+2; ++i)
        {
            var core = at[Hip]+up*Math.Clamp(Vector3.Dot(at[i]-at[Hip],up),-.047f,.41f);
            var away = at[i]-core;
            float widthLimit = i == arm+1 ? .225f : .232f;
            float gap = widthLimit-away.Length();
            if (gap <= 0) continue;
            var direction = Unit(away,side*sign);
            if (contact[i].Hit && Vector3.Dot(direction,contact[i].Normal) < -.25f)
                direction = Unit(direction+side*sign,side*sign);
            var adjust = direction*(gap*.8f);
            at[i] += adjust;
            at[Hip] -= adjust*(BodyMass.Kilograms[i]/BodyMass.Kilograms[Hip]);
        }
        Span(arm+1,Head,.215f,float.MaxValue);
        Span(arm+2,Head,.228f,float.MaxValue);
    }

    private void Project(bool bias)
    {
        // Keep the shape of the released shoulder girdle, trunk and hips.
        var q = Rotation();
        var centre = Centre();
        for (int j = 0; j < Core.Length; ++j)
            at[Core[j]] = centre+Vector3.Transform(coreRest[j],q);
        var up = Vector3.Transform(Vector3.UnitY,q);
        var side = Vector3.Transform(Vector3.UnitX,q);
        var front = Vector3.Transform(Vector3.UnitZ,q);
        Span(Rib,Head,.350f,.365f);
        var neck = at[Head]-at[Rib];
        var radial = neck-up*Vector3.Dot(neck,up);
        // 36 degree cone around the upper spine.
        if (Vector3.Dot(neck,up) < .283f)
        {
            var correction = (up*.287f + Unit(radial,front)*.204f - neck)*.8f;
            at[Head] += correction;
            at[Rib] -= correction*(BodyMass.Kilograms[Head]/BodyMass.Kilograms[Rib]);
        }
        if (bias)
        {
            Clearance(Left,-1,up,side,front);
            Clearance(Right,1,up,side,front);
        }
        Limb(Left,-front-.54f*side,false,bias);
        Limb(Right,-front+.54f*side,false,bias);
        Limb(Left+3,front-.18f*side,true,bias);
        Limb(Right+3,front+.18f*side,true,bias);
        Span(Left+4,Right+4,.167f,float.MaxValue);
        Span(Left+5,Right+5,.159f,float.MaxValue);
        for (int i = 0; i < contact.Length; ++i)
        {
            var w = contact[i];
            if (!w.Hit) continue;
            float depth = Vector3.Dot(w.Point-at[i],w.Normal);
            if (depth > 0) at[i] += w.Normal*depth;
            // Preserve the second plane actually hit by the slide.
            // Otherwise the next iteration can push a bent knee back
            // through the bank while keeping it above the ground.
            float second = Vector3.Dot(w.Point-at[i],w.Edge);
            if (second > 0) at[i] += w.Edge*second;
        }
    }
}
