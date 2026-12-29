#nullable enable
using System;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Effects;

internal readonly record struct Sky(bool Rain,bool Snow,bool Sand,bool Dust);
internal readonly record struct TireContact(Truck Truck,int Wheel,GroundKind Kind,Vec Origin,float Strength);
internal readonly record struct SprayContact(int Area,Vec Point,bool Covered,AreaWear Before,AreaWear After)
{
    internal static readonly SprayContact Miss=new(-1,default,false,default,default);
}

internal interface IWeatherPort
{
    Sky ReadSky();
    bool Clear(Vec from,Vec to);
    void ReadTires(TruckView owner,Action<TireContact> touch,Action<WheelSpray> throwSpray);
    void Forget(Truck truck) { }
    void Reset();
}

// Surface amounts are independent of the mesh, equipment, camera and
// view lifetime. Integrate in floats and pack only at the network boundary.
internal sealed class Weathering
{
    private struct Layer
    {
        private float mud, sand, snow, water;
        private static float Saturate(float v) => Math.Clamp(v,0,1);
        private static byte Pack(float v) => (byte)MathF.Round(255*Saturate(v));
        internal AreaWear Amount => new(Pack(mud),Pack(sand),Pack(snow),Pack(water));
        internal void Set(AreaWear amount)
        {
            mud=amount.Mud/255f;
            sand=amount.Sand/255f;
            snow=amount.Snow/255f;
            water=amount.Wetness/255f;
        }

        internal void Contact(GroundKind kind,float amount)
        {
            if (!(amount>0 && amount<=1.5f)) return;
            switch (kind)
            {
                case GroundKind.Mud:
                    mud=Saturate(mud+amount);
                    water=Saturate(water+.48f*amount);
                    break;
                case GroundKind.Sand:
                    sand=Saturate(sand+amount);
                    break;
                case GroundKind.Dirt:
                    if (water>.35f) mud=Saturate(mud+.46f*amount);
                    else sand=Saturate(sand+.27f*amount);
                    break;
                case GroundKind.Snow:
                    snow=Saturate(snow+amount);
                    break;
                case GroundKind.ShallowWater:
                    water=Saturate(water+amount);
                    break;
            }
        }

        // Authoring rates per game second. Rain cleans more slowly than
        // immersion. Melt leaves damp cloth, even as new snow stops falling.
        internal void Advance(float seconds,float submerged,Sky sky,bool exposed,bool cold)
        {
            float rain=exposed && sky.Rain ? 1 : 0;
            float wash=seconds*(.063f*rain+.72f*submerged);
            mud=Saturate(mud-wash);
            sand=Saturate(sand-1.35f*wash);
            float melt=MathF.Min(snow,seconds*((cold ? 0 : .035f)+.08f*rain+.94f*submerged));
            snow-=melt;
            float drying=rain>0 || submerged>0 ? 0 : seconds*(cold ? .004f : .016f);
            water=Saturate(water+seconds*(.22f*rain+2.7f*submerged)+.63f*melt-drying);
            if (!exposed || rain>0 || submerged>.1f) return;
            if (sky.Snow) snow=Saturate(snow+.059f*seconds);
            if (sky.Sand || sky.Dust) sand=Saturate(sand+(sky.Sand ? .032f : .009f)*seconds);
        }
    }

    private const int Boots=0, Hands=1, Coat=2, Face=3;
    private readonly Layer[] layers=new Layer[4];
    private static readonly float[] Radius={.11f,.085f,.31f,.14f};
    internal Wear Value => new(layers[Boots].Amount,layers[Hands].Amount,layers[Coat].Amount,layers[Face].Amount);

    internal void Restore(Wear value)
    {
        layers[Boots].Set(value.Boots);
        layers[Hands].Set(value.Hands);
        layers[Coat].Set(value.Coat);
        layers[Face].Set(value.Skin);
    }

    private static Vector3 Point(HumanRig rig,int area,bool left) => area switch
    {
        Boots => V(left ? rig.LeftBoot.World : rig.RightBoot.World)+Vector3.UnitY*.075f,
        Hands => V(left ? rig.LeftPalm.World : rig.RightPalm.World),
        Coat => rig.Joints[(int)Joint.Chest].P,
        _ => rig.Joints[(int)Joint.Head].P
    };

    internal void Step(Footstep step)
    {
        float amount=Math.Clamp(step.Strength,0,1.5f);
        layers[Boots].Contact(step.Kind,.185f*amount);
        layers[Coat].Contact(step.Kind,(step.Landing ? .073f : .018f)*amount);
    }

    internal void Advance(HumanRig? actor,bool cabin,Sky sky,ISurfaceProbe? ground,IWeatherPort port,float dt)
    {
        bool outside=!cabin && actor != null && !actor.Seated;
        bool cold=outside && sky.Snow;
        bool precipitation=outside && (sky.Rain || sky.Snow || sky.Sand || sky.Dust);
        for (int i=0;i<layers.Length;++i)
        {
            float immersion=0;
            bool exposed=false;
            if (outside)
            {
                var rig=actor!;
                int sides=i<=Hands ? 2 : 1;
                for (int j=0;j<sides;++j)
                {
                    var at=Point(rig,i,j==0);
                    if (precipitation && !exposed)
                        exposed=port.Clear(Game(at),Game(at+Vector3.UnitY*14));
                    if (rig.Water != WaterMotion.Dry)
                    {
                        float fraction=(rig.SurfaceY-at.Y+Radius[i])/(2*Radius[i]);
                        immersion=MathF.Max(immersion,Math.Clamp(fraction,0,1));
                    }
                    // A dry support is independent of the graphics settings.
                    // Falling riders can contact the surface with upper joints.
                    if (ground == null || rig.Water==WaterMotion.Swimming ||
                        !rig.Falling && (rig.Airborne || i>=Coat)) continue;
                    var joint=at;
                    if (i==Boots) joint.Y-=.075f;
                    if (i==Hands && !rig.Falling && at.Y>rig.Pelvis.World.Y+.1f) continue;
                    if (!ground.TrySurface(Game(joint),out var surface)) continue;
                    cold |= surface.Kind==GroundKind.Snow;
                    if (surface.Depth>0) immersion=MathF.Max(immersion,Math.Clamp(surface.Depth/(2*Radius[i]),0,1));
                    else layers[i].Contact(surface.Kind,dt*(rig.Falling ? .38f : .06f)/sides);
                }
            }
            layers[i].Advance(dt,immersion,sky,exposed,cold);
        }
    }

    // A spinning tyre can touch a nearby boot or glove even if graphics
    // settings suppress particles. This is a short contact, never a plume.
    internal void Tire(HumanRig actor,TireContact tire,IWeatherPort port)
    {
        for (int i=Boots;i<=Hands;++i)
        for (int j=0;j<2;++j)
        {
            var p=Game(Point(actor,i,j==0));
            if (FootMath.DistanceSquared(tire.Origin,p)>.50f*.50f || !port.Clear(tire.Origin,p)) continue;
            layers[i].Contact(tire.Kind,.095f*tire.Strength);
            break;
        }
    }

    internal bool Spray(HumanRig actor,WheelSpray spray,IWeatherPort port,out SprayContact contact)
    {
        contact=SprayContact.Miss;
        var velocity=V(spray.Velocity);
        float speed=velocity.Length();
        if (speed is not (>=.35f and <=75) || spray.Strength is not (>0 and <=1) ||
            !FootMath.Valid(spray.Origin)) return false;
        var direction=velocity/speed;
        float range=MathF.Min(6,speed*.52f+.3f);
        bool touched=false;
        for (int i=0;i<layers.Length;++i)
        for (int j=0;j<(i<=Hands ? 2 : 1);++j)
        {
            var target=Point(actor,i,j==0);
            var delta=target-V(spray.Origin);
            float distance=Vector3.Dot(direction,delta);
            if (distance<=0 || distance>=range) continue;
            float width=Radius[i]+.135f+distance*.28f;
            float offset=(delta-direction*distance).Length();
            if (!(offset<width)) continue;
            var point=Game(target);
            var before=layers[i].Amount;
            if (!port.Clear(spray.Origin,point))
            {
                if (contact.Area<0) contact=new(i,point,true,before,before);
                continue;
            }
            float dose=.57f*spray.Strength*(1-distance/range)*(1-offset/width);
            // Airborne gravel dust shares the sand layer. Steps, a nearby
            // tyre and the road underfoot do not create this light residue.
            if (spray.Kind==GroundKind.Gravel) layers[i].Contact(GroundKind.Sand,.16f*dose);
            else layers[i].Contact(spray.Kind,dose);
            var after=layers[i].Amount;
            // Keep one attributable region per wheel report. Prefer the
            // coat when changed, otherwise preserve the first real delta.
            if (!touched || before!=after && (contact.Before==contact.After || i==Coat))
                contact=new(i,point,false,before,after);
            touched=true;
            break;
        }
        return touched;
    }
}
