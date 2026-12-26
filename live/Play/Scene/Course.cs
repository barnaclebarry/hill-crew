#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;
using static System.MathF;
using static HillCrew.Play.Mesh;

namespace HillCrew.Play;

// Each window owns its view and all mutable geometry. Neither camera changes simulation state.
internal sealed class Course : Grid
{
    private readonly PerspectiveCamera camera = new() { NearPlaneDistance = .85, FarPlaneDistance = 173 };
    private readonly Model3DGroup world = new();
    private readonly Model3DGroup[] edges = new Model3DGroup[4];
    private readonly Rover[] trucks = { new(0), new(1) };
    private readonly CrewView[] people = { new(), new() };
    private readonly Rope[] ropes = { new(), new() };
    private readonly Model3DGroup pins = new();
    private readonly Model3DGroup indicators = new();
    private readonly MatrixTransform3D marker = new();
    private static readonly Model3D crown = Alpine.Treetop();
    private readonly Model3D[] marks = { MakeMark(0), MakeMark(1) };
    private Model3DGroup[] trees = Array.Empty<Model3DGroup>();
    private Pin[] targets = Array.Empty<Pin>();
    private ViewFrame? current;
    private Point last;
    private V center;
    private bool centered;
    private float lift;
    private const float DefaultPitch = 15.6f, DefaultDistance = 9.6f;
    private float distance = DefaultDistance, pitch = DefaultPitch;
    public float CameraYaw { get; private set; }

    public Course()
    {
        ClipToBounds = true;
        Background = new LinearGradientBrush(Rgb(0x77BCCB), Rgb(0xFFE8B9), 90);
        world.Children.Add(new AmbientLight(Rgb(0x99A6BC)));
        world.Children.Add(new DirectionalLight(Rgb(0xFFE3B6), new Vector3D(.78, -1, -.54)));
        world.Children.Add(Alpine.Ground);
        for (int i = 0; i < 4; i++)
        {
            edges[i] = new Model3DGroup { Children = { Alpine.Border[i] } };
            world.Children.Add(edges[i]);
        }
        world.Children.Add(pins);
        for (int i = 0; i < 2; i++)
        {
            world.Children.Add(trucks[i].Body);
            world.Children.Add(people[i].Body);
            world.Children.Add(ropes[i].Line);
        }
        indicators.Transform = marker;
        world.Children.Add(indicators);
        var viewport = new Viewport3D { IsHitTestVisible = false, Camera = camera };
        viewport.Children.Add(new ModelVisual3D { Content = world });
        Children.Add(viewport);
        SizeChanged += (_, _) => Reframe();
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            last = e.GetPosition(this);
            CaptureMouse();
            e.Handled = true;
        };
        MouseUp += (_, _) => ReleaseMouseCapture();
        MouseMove += (_, e) =>
        {
            if (!IsMouseCaptured) return;
            if (e.LeftButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed)
            {
                ReleaseMouseCapture();
                return;
            }
            Point next = e.GetPosition(this);
            CameraYaw = (CameraYaw + (float)(next.X - last.X) * .28f + 360) % 360;
            pitch = Math.Clamp(pitch + (float)(next.Y - last.Y) * .23f, 12f, 78f);
            last = next;
            Reframe();
        };
        MouseWheel += (_, e) =>
        {
            distance = Math.Clamp(distance * Pow(.88f, e.Delta / 120f), 4.1f, 18);
            Reframe();
            e.Handled = true;
        };
    }

    public void ResetCamera()
    {
        CameraYaw = 0;
        pitch = DefaultPitch;
        distance = DefaultDistance;
        centered = false;
        if (current != null) FocusPlayer(current);
        Reframe();
    }

    public void Update(ViewFrame data)
    {
        current = data;
        if (!targets.AsSpan().SequenceEqual(data.Targets)) SetAnchors(data.Targets);
        for (int i = 0; i < 2; i++)
        {
            trucks[i].Move(data.Trucks[i]);
            people[i].Move(data.People[i]);
            ropes[i].Move(data.Trucks[i], data.People, data.Targets);
        }
        FocusPlayer(data);
        Reframe();
    }

    private void SetAnchors(Pin[] points)
    {
        pins.Children.Clear();
        targets = (Pin[])points.Clone();
        trees = new Model3DGroup[targets.Length];
        for (int i = 0; i < targets.Length; i++)
        {
            var p = points[i].Position;
            var group = new Model3DGroup { Transform = new TranslateTransform3D(p.X, 0, -p.Z) };
            group.Children.Add(Alpine.Anchor(points[i].Portable, p.Y));
            if (!points[i].Portable) group.Children.Add(crown);
            trees[i] = group;
            pins.Children.Add(group);
        }
    }

    private static Model3D MakeMark(int index)
    {
        var m = new Mesh();
        uint paint = index == 0 ? Rover.Teal : Rover.Amber;
        for (int i = 0; i < 4; i++)
        {
            m.Arc(0xFFF4CD, V.Zero, V.UnitX, V.UnitZ, .99f, .031f, 9 + 90 * i, 81 + 90 * i, 10);
            m.Arc(paint, V.Zero, V.UnitX, V.UnitZ, 1.05f, .044f, 9 + 90 * i, 81 + 90 * i, 10);
        }
        m.Tri(paint, new(-.13f, 0, 1.14f), new(.13f, 0, 1.14f), new(0, 0, 1.32f), V.UnitY);
        return m.Finish();
    }

    private void FocusPlayer(ViewFrame frame)
    {
        int index = frame.Player - 1;
        var person = frame.People[index];
        bool walking = person.Mode == 1;
        var cab = frame.Trucks[person.Truck is 1 or 2 ? person.Truck - 1 : index];
        V here = walking ? At(person.Position) : new(cab.X, 0, cab.Z);
        here.Y = .045f;
        if (indicators.Children.Count == 0 || indicators.Children[0] != marks[index])
        {
            indicators.Children.Clear();
            indicators.Children.Add(marks[index]);
        }
        V scale = walking ? new(.58f, 1, .58f) : new(1.27f, 1, 2.29f);
        marker.Matrix = Pose(here, Turn(walking ? person.Yaw : cab.Yaw), scale);
        // Bias towards the other crew member while the pair are close together.
        var other = frame.Trucks[1 - index];
        V near = new V(other.X, here.Y, other.Z) - here;
        float weight = Math.Clamp(1 - near.Length() / 9, 0, 1);
        V aim = here + V.UnitY * 1.03f + near * (weight * (walking ? .12f : .34f));
        float rise = walking ? 10 : 0;
        lift = centered ? lift + (rise - lift) * .23f : rise;
        center = centered ? V.Lerp(center, aim, .24f) : aim;
        centered = true;
    }

    private void Reframe()
    {
        if (!centered) return;
        float aspect = Math.Clamp((float)(ActualWidth / Max(1, (float)ActualHeight)), .4f, 5);
        camera.FieldOfView = 2 * Atan(Max(.661f, .377f * aspect)) / Rad;
        V forward = V.Transform(V.UnitZ, Turn(CameraYaw));
        float elevation = Min(pitch + lift, 82) * Rad;
        V direction = forward * Cos(elevation) - V.UnitY * Sin(elevation);
        V look = center + forward * .48f;
        V eye = look - direction * distance;
        camera.Position = Point(eye);
        camera.LookDirection = new Vector3D(direction.X, direction.Y, -direction.Z);
        camera.UpDirection = new Vector3D(0, 1, 0);

        // Cut away near-side scenery when the camera orbits outside the clearing.
        for (int i = 0; i < 4; i++)
        {
            V n = V.Transform(V.UnitZ, Turn(i * 90));
            bool show = V.Dot(eye, n) < 15.25f;
            if (show && edges[i].Children.Count == 0) edges[i].Children.Add(Alpine.Border[i]);
            if (!show && edges[i].Children.Count != 0) edges[i].Children.Clear();
        }
        for (int i = 0; i < targets.Length; i++)
        {
            if (targets[i].Portable) continue;
            V offset = At(targets[i].Position) - look;
            bool show = V.Dot(offset, forward) > -.36f || Abs(V.Dot(offset, V.Cross(V.UnitY, forward))) > 2.5f;
            var group = trees[i];
            if (show && group.Children.Count == 1) group.Children.Add(crown);
            if (!show && group.Children.Count == 2) group.Children.RemoveAt(1);
        }
    }
}

internal sealed class CrewView
{
    private static readonly MeshGeometry3D cube = Primitive(false), ball = Primitive(true);
    private readonly Model3DGroup actor = new();
    private readonly MatrixTransform3D shadow = new();
    internal Model3DGroup Body { get; } = new();
    internal CrewView()
    {
        var m = new Mesh();
        m.Oval(0x8D704F, new(.16f, .019f, .10f), .40f, .30f);
        Body.Children.Add(new Model3DGroup { Transform = shadow, Children = { m.Finish() } });
        Body.Children.Add(actor);
    }

    internal void Move(Person p)
    {
        shadow.Matrix = Pose(At(p.Position) with { Y = p.Mode == 1 ? 0 : -1 }, Q.Identity, V.One);
        while (actor.Children.Count > p.Parts.Length) actor.Children.RemoveAt(actor.Children.Count - 1);
        for (int j = 0; j < p.Parts.Length; j++)
        {
            var b = p.Parts[j];
            if (actor.Children.Count == j)
                actor.Children.Add(new GeometryModel3D { Transform = new MatrixTransform3D() });
            var piece = (GeometryModel3D)actor.Children[j];
            var geometry = b.Round ? ball : cube;
            var color = ColorOf(b.Color);
            if (piece.Geometry != geometry) piece.Geometry = geometry;
            if (piece.Material != color) piece.Material = color;
            ((MatrixTransform3D)piece.Transform).Matrix = Pose(At(b.Center), new Q(b.Qx, b.Qy, b.Qz, b.Qw), At(b.Size));
        }
    }
}

internal sealed class Rope
{
    private const int Count = 12;
    private readonly MatrixTransform3D[] parts = new MatrixTransform3D[Count];
    private readonly MatrixTransform3D end = new();
    private readonly Model3DGroup rig = new();
    internal Model3DGroup Line { get; } = new();

    internal Rope()
    {
        var m = new Mesh();
        m.Tube(0xFF5425, V.Zero, V.UnitY, .036f, 6);
        m.Tube(0x522F26, V.Zero, V.UnitY * .23f, .039f, 6);
        var segment = m.Finish();
        for (int i = 0; i < Count; i++)
        {
            parts[i] = new MatrixTransform3D();
            rig.Children.Add(new Model3DGroup { Transform = parts[i], Children = { segment } });
        }
        var hook = new Mesh();
        hook.Arc(0xFFAF21, V.Zero, V.UnitX, V.UnitY, .10f, .037f, 65, 347);
        hook.Tube(0x42404B, new(0, .09f, 0), new(0, .18f, 0), .057f);
        rig.Children.Add(new Model3DGroup { Transform = end, Children = { hook.Finish() } });
    }

    internal void Move(Cab truck, Person[] people, Pin[] targets)
    {
        V start = At(truck.Socket);
        V finish;
        if (truck.Carrier is 1 or 2) finish = At(people[truck.Carrier - 1].Hand);
        else if (truck.Anchor > 0 && truck.Anchor <= targets.Length) finish = At(targets[truck.Anchor - 1].Position);
        else { if (Line.Children.Count != 0) Line.Children.Clear(); return; }
        if (Line.Children.Count == 0) Line.Children.Add(rig);
        end.Matrix = Pose(finish, Q.Identity, V.One);
        float gap = V.Distance(start, finish);
        float sag = truck.Carrier != 0 ? gap * .12f : Sqrt(Max(0, truck.Length * truck.Length - gap * gap)) * .4f;
        V prior = start;
        for (int i = 0; i < Count; i++)
        {
            float t = (i + 1f) / Count;
            V pos = V.Lerp(start, finish, t);
            pos.Y = Max(.06f, pos.Y - 4 * t * (1 - t) * sag);
            V axis = pos - prior;
            float length = axis.Length();
            V n = length > 1e-6f ? axis / length : V.UnitY;
            Q q = n.Y < -.9999f ? Q.CreateFromAxisAngle(V.UnitX, PI) :
                Q.Normalize(new Q(V.Cross(V.UnitY, n), 1 + n.Y));
            parts[i].Matrix = Pose(prior, q, new(1, length + .007f, 1));
            prior = pos;
        }
    }
}
