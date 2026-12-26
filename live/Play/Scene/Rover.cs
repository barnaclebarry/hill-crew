#nullable enable
using System;
using System.Windows.Media.Media3D;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;
using static System.MathF;
using static HillCrew.Play.Mesh;

namespace HillCrew.Play;

internal sealed class Rover
{
    internal const uint Teal = 0x199C99, Amber = 0xF9A630;
    private const uint Rubber = 0x242B33, Tread = 0x343D44, Steel = 0x49545C,
        Rim = 0xBCB9A9, Linen = 0xFFF0C7, Seat = 0x84513A, Red = 0xF2523C;
    private static readonly Model3D tire = Tire();
    private readonly MatrixTransform3D chassis = new();
    private readonly MatrixTransform3D[] wheels = new MatrixTransform3D[4];
    private float spin;
    private V? prior;

    internal Model3DGroup Body { get; } = new();

    internal Rover(int index)
    {
        uint color = index == 0 ? Teal : Amber;
        uint shade = index == 0 ? 0x17736Fu : 0xD0712Eu;
        Body.Transform = chassis;
        var m = new Mesh();
        m.Oval(0x84674F, new(.1f, .009f, .02f), 1.22f, 2.31f, 18);
        m.Oval(0x564C46, new(0, .013f, 0), 1.05f, 2.02f, 18);
        void Box(uint paint, float x, float y, float z, float w, float h, float d) =>
            m.Box(paint, new(x, y, z), new(w, h, d));

        Box(Rubber, 0, .56f, 0, 1.46f, .39f, 3.53f);
        Box(shade, 0, .88f, 0, 1.74f, .32f, 3.57f);
        Box(color, 0, 1.12f, -1.03f, 1.84f, .50f, 1.46f);
        Box(Steel, 0, 1.36f, -1.03f, 1.63f, .04f, 1.26f);
        Box(color, 0, 1.15f, 1.34f, 1.8f, .62f, .94f);
        Box(color, 0, 1.50f, 1.34f, 1.51f, .12f, .90f);
        Box(Linen, -.41f, 1.562f, 1.34f, .163f, .008f, .84f);
        Box(Linen, -.56f, 1.562f, 1.34f, .042f, .008f, .84f);
        Box(Rubber, 0, 1.18f, 1.82f, 1.42f, .45f, .06f);
        Box(Steel, 0, 1.38f, .88f, 1.68f, .24f, .17f);
        Box(Steel, 0, 1.51f, .85f, .34f, .09f, .13f);
        Box(Rubber, 0, 1.18f, .33f, .15f, .23f, .80f);
        for (int i = -3; i <= 3; i++) Box(Steel, i * .125f, 1.17f, 1.87f, .048f, .37f, .055f);
        m.Arc(Rubber, new(-.43f, 1.56f, .72f), V.UnitX, new(0, .85f, .53f), .188f, .022f);
        m.Tube(Steel, new(-.6f, 1.56f, .72f), new(-.26f, 1.56f, .72f), .023f);
        m.Tube(Rubber, new(-.43f, 1.56f, .72f), new(-.43f, 1.44f, .92f), .047f);

        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * .868f;
            Box(Steel, 0, .73f, 1.81f * s, 1.87f, .21f, .24f);
            Box(Rubber, 0, .84f, 1.81f * s, 1.9f, .045f, .25f);
            Box(color, x, 1.08f, .33f, .086f, .27f, 1.29f);
            Box(Linen, x, 1.18f, .33f, .092f, .06f, 1.22f);
            Box(Rubber, x, 1.24f, .33f, .094f, .05f, 1.28f);
            Box(Steel, s * .946f, .65f, 0, .18f, .075f, 1.23f);
            Box(Steel, x, 1.4f, -1.07f, .13f, .07f, 1.31f);
            Box(Rubber, x, 1.49f, .74f, .14f, .075f, .12f);
            // Seats use the same x and z anchors as SeatLayout.Standard.
            Box(Seat, .43f * s, 1.21f, .30f, .57f, .12f, .5f);
            Box(Seat, .43f * s, 1.43f, .07f, .55f, .47f, .115f);
            Box(0xA36C42, .43f * s, 1.66f, .07f, .55f, .048f, .12f);
            m.Tube(Steel, new(x, 1.47f, .75f), new(x * 1.18f, 1.7f, .75f), .025f);
            Box(Rubber, x * 1.18f, 1.73f, .75f, .18f, .18f, .10f);
            Box(Rim, x * 1.18f, 1.73f, .69f, .136f, .137f, .03f);
            m.Tube(Rubber, new(x, 1.19f, -.19f), new(x, 2.31f, -.19f), .062f);
            m.Tube(Rubber, new(x, 1.40f, -1.19f), new(x, 2.29f, -.19f), .048f);
            m.Tube(Steel, new(x, 1.47f, .97f), new(x, 2.22f, .80f), .038f);
            m.Tube(Steel, new(.68f * s, 1.21f, 1.80f), new(.68f * s, 1.21f, 1.9f), .171f, 10);
            m.Tube(0xFFF5BE, new(.68f * s, 1.21f, 1.9f), new(.68f * s, 1.21f, 1.93f), .129f, 10);
            Box(shade, x, 1.25f, -1.08f, .113f, .07f, 1.33f);
            Box(Rubber, s * .77f, 1.12f, -1.78f, .225f, .37f, .081f);
            Box(Rim, s * .48f, .71f, -1.932f, .16f, .09f, .041f);
            Box(Rubber, s * .65f, .71f, -1.932f, .13f, .28f, .086f);
            Box(Red, s * .77f, 1.18f, -1.838f, .18f, .18f, .051f);
            Box(Linen, s * .77f, 1.03f, -1.838f, .18f, .082f, .05f);
            Box(Amber, s * .79f, 1.47f, 1.58f, .14f, .083f, .17f);
            for (int e = -1; e <= 1; e += 2)
            {
                float z = 1.23f * e;
                Box(Rubber, x, .98f, z, .40f, .128f, 1.04f);
                Box(shade, x, 1.05f, z, .386f, .067f, 1.02f);
                Box(Rubber, x, .49f, z - .51f, .375f, .55f, .056f);
                m.Oval(0x534338, new(x, .018f, z), .235f, .45f);
                int i = (s + 1) + (e + 1) / 2;
                wheels[i] = new MatrixTransform3D();
                Body.Children.Add(new Model3DGroup { Transform = wheels[i], Children = { tire } });
            }
        }
        m.Tube(Rubber, new(-.87f, 2.31f, -.19f), new(.87f, 2.31f, -.19f), .063f);
        m.Tube(Steel, new(-.87f, 2.22f, .80f), new(.87f, 2.22f, .80f), .047f);
        // Rolled canvas and a strapped emergency kit sit inside the cargo box.
        m.Tube(0x798257, new(-.72f, 1.54f, -.67f), new(.68f, 1.54f, -.67f), .177f, 10);
        foreach (float x in new[] { -.51f, .49f })
            m.Tube(Seat, new(x, 1.54f, -.67f), new(x + .078f, 1.54f, -.67f), .184f, 10);
        Box(0xAC4037, .54f, 1.54f, -1.27f, .42f, .32f, .55f);
        Box(0xD55A43, .54f, 1.654f, -1.27f, .438f, .054f, .57f);
        Box(Linen, .54f, 1.704f, -1.27f, .076f, .018f, .275f);
        Box(Linen, .54f, 1.704f, -1.27f, .26f, .018f, .08f);
        m.Tube(Steel, new(-.18f, 1.39f, -1.29f), new(-.18f, 1.58f, -1.29f), .19f);
        var spare = new MatrixTransform3D(Pose(new(-.18f, 1.56f, -1.29f),
            Q.CreateFromAxisAngle(V.UnitZ, PI / 2), new(.91f)));
        Body.Children.Add(new Model3DGroup { Transform = spare, Children = { tire } });

        // Rear race plate and striped recovery eye at the real socket.
        Box(shade, 0, 1.33f, -1.773f, 1.64f, .071f, .072f);
        Box(Rim, 0, 1.38f, -1.779f, .34f, .042f, .072f);
        Box(Linen, 0, 1.12f, -1.777f, .60f, .35f, .058f);
        int mask = index == 0 ? 0b0000110 : 0b1011011;
        for (int i = 0; i < 7; i++)
        {
            float dx = i is 1 or 2 ? .059f : i is 4 or 5 ? -.059f : 0;
            float dy = i switch { 0 => .105f, 1 or 5 => .053f, 2 or 4 => -.053f, 3 => -.105f, _ => 0 };
            if (i < 6) Digit(-.096f);
            if ((mask & (1 << i)) != 0) Digit(.096f);
            void Digit(float off) => Box(Rubber, dx + off, 1.12f + dy, -1.813f,
                dx == 0 ? .15f : .037f, dx == 0 ? .036f : .11f, .023f);
        }
        Box(Rubber, .98f, .95f, .4f, .18f, .215f, .265f);
        m.Arc(0xFF5828, new(1.10f, .95f, .40f), V.UnitY, V.UnitZ, .102f, .038f);
        Body.Children.Add(m.Finish());
    }

    private static Model3D Tire()
    {
        var m = new Mesh();
        m.Tube(Rubber, new(-.187f, 0, 0), new(.187f, 0, 0), .408f, 16);
        m.Tube(Steel, new(-.19f, 0, 0), new(.19f, 0, 0), .278f, 14);
        m.Tube(Rim, new(-.20f, 0, 0), new(.20f, 0, 0), .221f, 12);
        m.Tube(Steel, new(-.215f, 0, 0), new(.215f, 0, 0), .111f);
        for (int i = 0; i < 16; i++)
        {
            var rot = Q.CreateFromAxisAngle(V.UnitX, i * PI / 8);
            m.Box(Tread, V.Transform(new(0, .414f, 0), rot), new(.357f, .058f, .119f), rot);
            if ((i & 1) == 0)
            {
                V p = V.Transform(new(0, .162f, 0), rot);
                m.Tube(Rubber, p - .203f * V.UnitX, p + .203f * V.UnitX, .030f, 5);
            }
        }
        return m.Finish();
    }

    internal void Move(Cab truck)
    {
        V p = new(truck.X, 0, truck.Z);
        Q heading = Turn(truck.Yaw);
        chassis.Matrix = Pose(p, heading, V.One);
        if (prior is V old) spin = (spin + V.Dot(p - old, V.Transform(V.UnitZ, heading)) / .443f) % Tau;
        prior = p;
        var roll = Q.CreateFromAxisAngle(V.UnitX, spin);
        for (int i = 0; i < 4; i++)
            wheels[i].Matrix = Pose(new(i < 2 ? -.868f : .868f, .44f, i % 2 == 0 ? -1.23f : 1.23f), roll, V.One);
    }
}
