using System;
using HillCrew.V1;
using Q=System.Numerics.Quaternion;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private static void DeckTraction(int hz)
    {
        // Cabin run, first three seconds. The standing contact drifted
        // (+.0719,+.0273) m on a 9.97 degree roof, with no movement input.
        // Project that drift into the controller, then add yaw and pitch.
        foreach (float sign in new[]{-1f,1f})
        {
            float dt=1f/hz;
            var motor=new FootMotor();
            var deck=new MovingDeck {Origin=new Vec(-1059.58f,162.08f,-433.44f)};
            const float roll=9.97f*MathF.PI/180;
            deck.Attitude=Q.CreateFromYawPitchRoll(-.024f,0,sign*roll);
            var point=new Vec(.1177f,0,.0195f);
            var at=deck.World(point);
            motor.Start(2,at,0);
            deck.SetBody(true,at);
            motor.Step(dt,default,false,deck,deck);
            var anchor=motor.Pose.Support;
            int losses=0;
            motor.Released=_=>losses++;
            for(int i=1;i<=hz*6;i++)
            {
                float t=MathF.Max(0,i*dt-3);
                deck.Attitude=Q.CreateFromYawPitchRoll(-.024f+t*.5f,sign*.28f*MathF.Sin(3*t),sign*roll);
                deck.Origin=deck.Origin with {Z=-433.44f-3.58f*t};
                deck.Velocity=new(0,0,t>0 ? -3.58f : 0);
                motor.Follow(deck,deck,true);
                // A sub-mm correction by the controller between queries
                // cannot become a new player-requested stride every frame.
                var offset=DeckPoint.Subtract(deck.World(new(sign*.0719f*dt/3,0,.0273f*dt/3)),deck.Origin);
                deck.Feet=DeckPoint.Add(deck.Feet,offset);
                motor.Step(dt,default,false,deck,deck);
                if (i%hz==0)
                    Test(motor.Pose.Support.Truck==T1 && losses==0 && motor.Grounded &&
                        FootMath.DistanceSquared(deck.Feet,deck.World(anchor.LocalPoint))<.003f*.003f,
                        $"stationary rider drifts {hz}Hz at {i/hz}s: {motor.Pose.Support.LocalPoint}");
            }
            // A real low-speed stick step can be much shorter than the
            // jitter clamp at 120 Hz and must not get pulled backwards.
            var prior=motor.Pose.Support.LocalPoint;
            for (int i=0;i<hz;i++) motor.Step(dt,new WalkAxes(.11f,0,85),false,deck,deck);
            Test(losses==0 && FootMath.DistanceSquared(motor.Pose.Support.LocalPoint,prior)>.04f,
                "slow oblique walking remains independent of moving support");
            var priorStride=motor.Pose.Support.LocalPoint;
            deck.Feet=deck.World(priorStride with {X=priorStride.X+.04f});
            motor.Step(dt,default,false,deck,deck);
            var actual=motor.Pose.Support.LocalPoint;
            Test(actual.X-priorStride.X>.03f,"a larger physical displacement reanchors to the actual contact");
            deck.Present=false;
            motor.Follow(deck,deck,true);
            Test(losses==1 && motor.Pose.Support==default,"an unmeasured roof cannot keep its standing anchor");
        }
    }
}
