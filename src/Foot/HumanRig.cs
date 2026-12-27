using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Foot
{
    public enum Shape { Block, Round }
    public readonly record struct Piece(Shape Shape, Vector3 Center, Quaternion Rotation, Vector3 Size, uint Rgb,
        bool ObstructsEye = false);

    // Original articulated trail crew. Each piece has a stable slot in the render array.
    // The standing origin is the ground under the feet. A seat anchor is the pelvis.
    public sealed class HumanRig
    {
        private const uint Skin=0xCE8F65, Dark=0x252633, Denim=0x33485F, Sole=0x282523;
        private const uint Leather=0x7A462C, Cream=0xFCE3AE, Hair=0x482E25;
        private const float Rad=MathF.PI/180;
        private static readonly uint[] Jackets={0xD45032,0x14928F,0xDF9623,0x8564C8,0x668D3E,0x3E6AC2};
        private readonly Piece[] parts=new Piece[42];
        private int count;
        private float phase, time, reaching, gait, load, tuck;

        public int Player { get; }
        public uint Jacket { get; }
        public ReadOnlySpan<Piece> Pieces => parts.AsSpan(0,count);
        public Vec Hand { get; private set; }
        public bool Seated { get; private set; }
        public bool Carrying { get; private set; }
        public bool Airborne { get; private set; }

        public HumanRig(int player)
        {
            Player=player;
            Jacket=Jackets[(uint)player%Jackets.Length];
        }

        public void Reach() => reaching=.4f;

        public void Walk(Pose pose, float dt) => Walk(pose,dt,default,false);

        internal void Walk(Pose pose,float dt,Vec travel,bool airborne)
        {
            Airborne=airborne;
            Draw(pose.Position,new Vec(0,pose.Yaw,0),false,false,pose.SpeedMps,pose.Carrying,dt,travel);
        }

        public void Sit(SeatPose seat, float dt)
        {
            Airborne=false;
            Draw(seat.World,seat.EulerDegrees,true,seat.Seat==0,0,false,dt,default);
        }

        private readonly record struct Joint(Vector3 Point, Quaternion Turn)
        {
            public Joint At(float x,float y,float z,float pitch=0,float yaw=0,float roll=0) =>
                new(Point+Vector3.Transform(new Vector3(x,y,z),Turn),
                    Turn*Quaternion.CreateFromYawPitchRoll(yaw*Rad,pitch*Rad,roll*Rad));
        }

        private void Part(Joint joint, float width,float height,float depth,uint color,Shape shape=Shape.Block,
            bool obstructsEye=false)
        {
            parts[count++]=new Piece(shape,joint.Point,joint.Turn,new Vector3(width,height,depth),color,obstructsEye);
        }

        // Solve the two rigid links to the ankle. The stance foot stays on the
        // ground while the swing foot clears it, including at the start of a sprint.
        private static (float thigh,float knee) Leg(float forward,float down)
        {
            const float upper=.414f, lower=.396f;
            float d=Math.Clamp(MathF.Sqrt(forward*forward+down*down),.2f,upper+lower);
            float high=(upper*upper+d*d-lower*lower)/(2*upper*d);
            float low=(d*d-upper*upper-lower*lower)/(2*upper*lower);
            return ((MathF.Atan2(forward,down)+MathF.Acos(Math.Clamp(high,-1,1)))/Rad,
                MathF.Acos(Math.Clamp(low,-1,1))/Rad);
        }

        private void Draw(Vec pos,Vec euler,bool seated,bool driver,float speed,bool carrying,float elapsed,Vec travel)
        {
            count=0;
            float dt=FootMath.Delta(elapsed);
            Seated=seated;
            Carrying=!seated && carrying;
            time=(time+dt*2.5f)%MathF.Tau;
            // Local and remote rigs use actual travel in the frame of the body.
            // Walking backwards reverses the stride without turning the torso.
            float distance=MathF.Sqrt(travel.X*travel.X+travel.Z*travel.Z);
            float along=1, across=0;
            if (distance>1e-5f)
            {
                float yaw=(euler.Y%360)*Rad;
                along=(travel.Z*MathF.Cos(yaw)+travel.X*MathF.Sin(yaw))/distance;
                across=(travel.X*MathF.Cos(yaw)-travel.Z*MathF.Sin(yaw))/distance;
            }
            float run=Math.Clamp((speed-2.15f)/3.25f,0,1);
            float stride=.206f+.078f*run;
            if (!Airborne) phase=(phase+dt*speed*MathF.Tau/(1.36f+1.1f*run))%MathF.Tau;
            gait=seated ? 0 : gait + ((Airborne ? 0 : MathF.Min(1,speed/1.8f))-gait)*MathF.Min(dt*18,1);
            tuck=Airborne ? MathF.Min(1,tuck+dt*10) : 0;
            load=seated ? 0 : load + ((carrying ? 1 : 0)-load)*MathF.Min(dt*18,1);
            reaching=seated ? 0 : MathF.Max(0,reaching-dt);
            float lean=speed*2.1f*along;
            float swing=MathF.Sin(phase)*gait;
            float bob=(.023f*MathF.Abs(MathF.Cos(phase))-.034f)*gait;
            // Lower the pelvis just enough for the long sprint stride to reach
            // the planted sole without stretching the rigid thigh and shin.
            float reachZ=swing*stride*along;
            float reachX=.085f*(MathF.Abs(across)*gait+across*swing);
            bob=MathF.Min(bob,MathF.Sqrt(.809f*.809f-reachZ*reachZ-reachX*reachX)-.8045f);
            var root=new Joint(new Vector3(pos.X,pos.Y,pos.Z),
                Quaternion.CreateFromYawPitchRoll(euler.Y*Rad,euler.X*Rad,euler.Z*Rad));
            var waist=root.At(.018f*swing,seated ? 0 : .925f+bob,0);
            var chest=waist.At(0,.04f,0,seated ? -6 : lean,-swing*6,-speed*across);
            var head=chest.At(0,.595f+MathF.Sin(time)*.008f,.017f,-lean*.65f,swing*4);
            Part(waist,.343f,.18f,.225f,Denim);
            Part(waist.At(0,.066f,0),.356f,.065f,.233f,Leather);
            Part(waist.At(0,.067f,.12f),.073f,.052f,.012f,Cream);
            // Only the torso and head can intersect the local eye. The arms, gloves,
            // waist and legs remain visible when looking down.
            void Upper(Joint joint,float w,float h,float d,uint color,Shape shape=Shape.Block) =>
                Part(joint,w,h,d,color,shape,true);
            Upper(chest.At(0,.256f,0),.408f,.42f,.25f,Jacket);
            Upper(chest.At(0,.256f,.126f),.016f,.418f,.008f,Dark);
            Upper(chest.At(-.098f,.29f,.127f),.131f,.107f,.018f,Denim);
            Upper(chest.At(-.098f,.335f,.14f),.136f,.025f,.014f,Cream);
            Upper(chest.At(0,.466f,0),.258f,.092f,.246f,Dark,Shape.Round);
            Upper(head,.262f,.278f,.254f,Skin,Shape.Round);
            Upper(head.At(0,.028f,-.065f),.275f,.255f,.175f,Hair,Shape.Round);
            Upper(head.At(0,.112f,.003f),.297f,.16f,.293f,Jacket,Shape.Round);
            Upper(head.At(0,.073f,.13f),.285f,.026f,.127f,Dark);
            Upper(head.At(0,.122f,.142f),.065f,.048f,.012f,Cream);
            Upper(head.At(0,-.026f,.124f),.041f,.047f,.048f,Skin,Shape.Round);
            Upper(head.At(0,-.07f,.11f),.063f,.012f,.014f,Hair);
            for(int side=-1;side<=1;side+=2)
            {
                Upper(head.At(.056f*side,.01f,.116f),.027f,.041f,.016f,Dark,Shape.Round);
                Upper(head.At(.128f*side,-.018f,-.008f),.04f,.075f,.05f,Skin,Shape.Round);
                float step=side*swing*along;
                float clearance=MathF.Max(0,MathF.Cos(phase)*side)*gait*(.085f+speed*.022f)
                    +tuck*(.15f+side*.055f);
                float down=.8045f+bob-clearance;
                float roll=MathF.Atan2(side*reachX,down)/Rad;
                var (bend,kneeBend)=seated ? (85f,81f) :
                    Leg(step*stride+tuck*(.03f+side*.08f),MathF.Sqrt(down*down+reachX*reachX));
                var hip=waist.At(.092f*side,0,0,roll:roll).At(0,0,0,-bend);
                var knee=hip.At(0,-.414f,0,kneeBend);
                var ankle=knee.At(0,-.396f,0,bend-kneeBend).At(0,0,0,roll:-roll);
                Part(hip.At(0,-.195f,0),.151f,.437f,.182f,Denim);
                Part(knee.At(0,-.19f,0),.129f,.411f,.146f,Denim);
                Part(ankle.At(0,-.018f,.042f),.151f,.15f,.255f,Leather);
                Part(ankle.At(0,-.097f,.042f),.158f,.047f,.268f,Sole);

                float hold=side==1 ? load : 0;
                float reach=side==1 ? MathF.Sin(reaching*MathF.PI/.4f) : 0;
                float upper=seated ? (driver ? 43 : 12) :
                    (4-(29+run*12)*step+tuck*(11-side*16))*(1-hold)+hold*32+reach*24;
                float fore=seated ? (driver ? 53 : 71) :
                    14+hold*55+reach*(35-hold*45)+(run*22+tuck*14)*(1-hold);
                var shoulder=chest.At(.231f*side,.387f,0,-upper,0,side*(seated ? 1 : 6));
                var elbow=shoulder.At(0,-.292f,0,-fore);
                var glove=elbow.At(0,-.295f,0);
                Part(shoulder.At(0,-.107f,0),.152f,.356f,.168f,Jacket,Shape.Round);
                Part(elbow.At(0,-.1f,0),.124f,.292f,.138f,Jacket);
                Part(elbow.At(0,-.21f,0),.132f,.048f,.149f,Cream);
                Part(glove,.13f,.158f,.14f,Leather,Shape.Round);
                if (side==1) Hand=new Vec(glove.Point.X,glove.Point.Y,glove.Point.Z);
            }
        }
    }
}
