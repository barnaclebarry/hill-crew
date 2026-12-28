using System;
using System.IO;
using System.Numerics;
using HillCrew.Effects;
using HillCrew.Hands;
using HillCrew.Hooks;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;
using V = System.Numerics.Vector3;

namespace HillCrew.Foot.Studio;

internal sealed partial class Plate
{
    // Pose the two right hands for the cover. Keep the cuff on the solved
    // forearm and rotate the fingers, grip and hanging strap together.
    private static void Gesture(Link[] pose, bool hook)
    {
        var shoulder = pose[(int)Joint.ShoulderR];
        var old = pose[(int)Joint.WristR];
        V hand = Limit(shoulder.P, hook ? new(-.200f,1.260f,-.414f) : new(.309f,.968f,-.25f), .566f);
        var turn = hook ? Turn(roll:5, yaw:21) * old.Q : Turn(-26, -11, -104);
        var delta = turn * Quaternion.Conjugate(old.Q);
        var elbow = Bend(shoulder.P, hand, new(-.32f,-.85f,-.2f), .302f, .288f);
        pose[(int)Joint.ShoulderR] = new(shoulder.P, Aim(elbow - shoulder.P, shoulder.Q));
        pose[(int)Joint.ElbowR] = new(elbow, Aim(hand - elbow, turn));
        pose[(int)Joint.WristR] = new(hand, turn);
        for (int i = (int)Joint.ThumbR; i <= (int)Joint.Grip; ++i)
            pose[i] = new(hand + Vector3.Transform(pose[i].P - old.P, delta), delta * pose[i].Q);
    }

    private void Clothes(HumanRig rig, Link[] pose, bool eye)
    {
        var suit = new TrailMesh(rig.Jacket);
        for (int part = eye ? 1 : 0; part < suit.Skins.Length; ++part)
        {
            var src = suit.Skins[part];
            var skin = new Vertex[src.Data.Count];
            for (int i = 0; i < skin.Length; ++i)
            {
                var v = src.Data[i];
                int a = (int)v.W.A, b = (int)v.W.B;
                V p = Vector3.Lerp(pose[a].Point(v.P - Bind[a]), pose[b].Point(v.P - Bind[b]), v.W.Blend);
                V n = Vector3.Lerp(Vector3.Transform(v.Normal, pose[a].Q),
                    Vector3.Transform(v.Normal, pose[b].Q), v.W.Blend);
                skin[i] = new(p, Vector3.Normalize(n));
            }
            for (int i = 0; i < src.Faces.Count; i += 3)
            {
                int a = src.Faces[i];
                faces.Add(new(skin[a], skin[src.Faces[i+1]], skin[src.Faces[i+2]], suit.Palette[src.Data[a].Dye]));
            }
        }
    }

    private void Cable(int id, V socket, V eyelet)
    {
        var line = new HookLine(new(id, Game(eyelet)), new(new(1,1), 1, Game(socket), 10), default, HookProblem.NoAnchor);
        var path = new Vec[CableDrape.Count];
        var cable = new CableDrape();
        for (int i = 0; i < 30; ++i) cable.Update(line, Game(eyelet), 20 * i, path, _ => 0);
        var braid = new GearMesh();
        for (int i = 1; i < path.Length; ++i)
            braid.Rod(0xEE752D, Skeleton.V(path[i-1]) * 1000, Skeleton.V(path[i]) * 1000, 8.5f, 10);
        Mesh(braid, new(Vector3.Zero, Quaternion.Identity));
    }

    private void Crew(int id, V foot, float yaw, V? line = null, V? reach = null, bool crouch = false,
        bool remote = false, bool first = false, float speed = 0, V? torch = null)
    {
        var human = new HumanRig(id);
        var motion = new HandMotion();
        var pose = new Pose(id, Game(foot), yaw, speed, line.HasValue) { Crouched = crouch };
        HandPose hand = default;
        for (int i = 0; i < 63; ++i)
        {
            if (i == 51 && reach is V target) human.Reach(Game(target));
            hand = motion.Sample(pose, 0, first, 1/60f, remote, Panel.Out, Direction.Out, Direction.Out, false, 1000*i/60);
            human.SetCarryDisplay(hand.CarryDisplay);
            human.SetEquipment(hand.Raised, new(hand.Center, hand.Rotation), hand.ThumbPad, hand.IndexPad);
            if (torch is V aim) human.SetLamp(Game(Vector3.Normalize(aim)), 1, 0, false, 0, 0);
            human.Walk(pose, 1/60f);
        }
        var bones = human.Joints.ToArray();
        if (!first && (line.HasValue || reach.HasValue)) Gesture(bones, line.HasValue);
        Clothes(human, bones, first);
        if (foot.Y < .1f && !first)
        {
            contact.Add((Skeleton.V(human.LeftBoot.World), new(.28f,1,.24f)));
            contact.Add((Skeleton.V(human.RightBoot.World), new(.28f,1,.24f)));
        }
        var grip = bones[(int)Joint.Grip];
        if (line is V socket)
        {
            var tool = new Link(grip.P, HandSpace.HookRotation(grip.Q, hand));
            Mesh(RecoveryKit.Create(GearPart.Hook), tool);
            Mesh(RecoveryKit.Create(GearPart.Gate), new(tool.Point(HandSpace.Hinge), tool.Q * HandSpace.GateRotation(hand)));
            Cable(id, socket, tool.Point(HandSpace.Swivel));
        }
        if (remote)
        {
            var body = new Link(grip.Point(-HandSpace.Grip), grip.Q);
            for (var part = GearPart.Case; part <= GearPart.Pilot; ++part)
            {
                var geometry = RecoveryKit.Create(part);
                if (part == GearPart.Pilot)
                    for (int j = 0; j < geometry.Tints.Count; ++j) geometry.Tints[j] = 0x178BFFF;
                Mesh(geometry, body, RecoveryKit.Stroke(part, hand));
            }
        }
        if (torch.HasValue)
        {
            var mount = human.LampDisplay;
            var link = new Link(Skeleton.V(mount.World), mount.Rotation);
            Mesh(LampKit.Casing(), link);
            Mesh(LampKit.Button(), link);
            Mesh(LampKit.Lens(), link);
            lamp = link.Point(0, 0, LampKit.LensZ);
            beam = Vector3.Transform(Vector3.UnitZ, link.Q);
        }
    }

    private static void Main(string[] args)
    {
        const int factor = 2;
        var folder = Directory.CreateDirectory(args.Length == 0 ? "artifacts/illustrations" : args[0]);
        void Save(string name, Plate scene)
        {
            var page = new ProofFrame(scene.w / factor, scene.h / factor);
            page.Paste(scene.Paint(), 0, 0, factor);
            // Seven bits per channel preserve the printed palette and make
            // the five inline illustrations cheaper to load on a phone.
            for (int i = 0; i < page.Rgb.Length; ++i) page.Rgb[i] &= 0xfe;
            page.Write(Path.Combine(folder.FullName, name + ".png"));
            Console.WriteLine($"{name}  {page.Width} x {page.Height}  {scene.faces.Count} triangles");
        }
        const uint lake = 0x307275, rust = 0xA74E29, cream = 0xD7BA89, slate = 0x313843;
        var hero = new Plate(1440 * factor, 592 * factor, new(0, 1.19f, -2.90f), new(0, 1.055f, 0), 48);
        hero.Track();
        V near = hero.Truck(new(new(-3.42f, 0, 1.45f), Turn(0, 132, 0)), rust, cream);
        hero.Truck(new(new(3.95f, 0, 2.17f), Turn(0, -117, 0)), lake, slate);
        hero.Crew(0, new(-.47f, 0, .04f), 140, near, speed:1.73f);
        hero.Crew(1, new(.79f, 0, .055f), -133, reach:new(.046f,.98f,-.324f), crouch:true);
        Save("rescue", hero);

        Plate Panel(V eye, V aim, float fov, bool night = false) =>
            new(672 * factor, 372 * factor, eye, aim, fov, night);
        var hook = Panel(new(.012f, 1.566f, .106f), new(.192f, 1.438f, .433f), 42);
        hook.macro = true;
        hook.Crew(0, default, 0, new V(-1.45f, .61f, .95f), first:true);
        Save("hook", hook);

        var remote = Panel(new(.116f, 1.56f, .061f), new(.16f, 1.427f, .38f), 33);
        remote.macro = true;
        remote.Crew(1, default, 0, remote:true, first:true);
        Save("winch", remote);

        var night = Panel(new(0, 1.29f, -2.69f), new(0, .97f, 0), 43, true);
        night.Track();
        night.Truck(new(new(2.8f, 0, 2.8f), Turn(0, -140, 0)), rust, cream);
        night.Crew(2, new(-.88f, 0, 0), 104, torch:new(1,-.31f,.46f));
        Save("light", night);

        var roof = Panel(new(0, 1.35f, -4.82f), new(0, 1.454f, 0), 46);
        roof.Track();
        roof.Truck(new(new(0,0,0), Turn(0, 131, 0)), lake, cream);
        roof.Crew(0, new(-.08f,1.91f,0), 137, crouch:true);
        Save("roof", roof);
    }
}
