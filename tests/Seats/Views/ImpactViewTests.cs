#nullable enable
using System;
using HillCrew.Seats;
using HillCrew.V1;
using V=System.Numerics.Vector3;

internal static partial class Spec
{
    private static void ImpactViewTests()
    {
        static float Clear(V p,V n,float length) => length;
        static bool Matches(ViewPose pose) => pose.Impact?.Position is Vec p &&
            pose.Position==new V(p.X,p.Y,p.Z);
        foreach (int rate in new[]{30,60,120})
        foreach (bool cabinBed in new[]{false,true})
        {
            float dt=1f/rate;
            var view=new WalkingView();
            view.Exit(132);
            view.Read(Play,default);
            view.Read(Play,new(0,130,0,false,false));
            float aim=view.Pitch,zoom=view.Distance;
            var eye=new Vec(2,cabinBed ? .77f : 1.55f,1);
            var initial=view.Place(eye,dt,Clear,bedSeated:cabinBed);
            var centre=new Vec(2,1.31f,1);
            var release=view.Place(centre,dt,Clear,fallen:true);
            Check(initial.Impact==null && Matches(release) &&
                V.Distance(initial.Position,release.Position)<.15f && view.FirstPerson &&
                release.Yaw==132,"a thrown rider eases away from either previous eye height");
            for (int frame=1;frame<=rate;frame++)
            {
                centre=new(2,.68f+MathF.Sin(frame*dt*45)*.05f,1+frame*dt);
                var follow=view.Place(centre,dt,Clear,fallen:true);
                var duplicate=view.Place(centre,0,Clear,fallen:true);
                Check(Matches(follow) && Matches(duplicate) &&
                    follow.Yaw==132 && MathF.Abs(follow.Pitch-aim)<31 &&
                    V.Distance(follow.Position,duplicate.Position)<.0001f &&
                    MathF.Abs(follow.Pitch-duplicate.Pitch)<.0001f,
                    "the tumble never turns the camera or advances twice in a render frame");
            }
            view.Read(Play,default);
            var settled=view.Place(centre,dt,Clear,fallen:true);
            Check(!view.Heading.FirstPerson && view.FirstPerson && settled.Pitch==12 &&
                V.Distance(settled.Position,new(centre.X,centre.Y,centre.Z))>3 && view.Distance==zoom,
                "show the entire rider at a steady follow angle without changing preferred view or zoom");
            var tip=view.Place(centre,dt,(_,_,length)=>MathF.Min(.23f,length),fallen:true);
            view.Read(Play,default);
            Check(Matches(tip) && view.Heading.FirstPerson &&
                V.Distance(tip.Position,new(centre.X,centre.Y-.15f,centre.Z))<=.2301f,
                "a wall can collapse the boom immediately and restore the eye cutaway");
            var landing=centre with {Y=cabinBed ? 1.06f : 1.55f};
            var resumed=tip;
            int finishes=0;
            for (int frame=0;frame<rate;frame++)
            {
                view.Read(Play,default);
                resumed=view.Place(landing,dt,Clear,crouched:cabinBed);
                if (resumed.Impact is { Position:null }) finishes++;
                Check(finishes==0 ? Matches(resumed) : resumed.Impact?.Position==null,
                    "current lens drives the cutaway for the whole overlapping get-up");
            }
            Check(finishes==1 && resumed.Impact==null &&
                view.Heading.FirstPerson && resumed.Yaw==132 && resumed.Pitch==aim && view.Distance==zoom &&
                V.Distance(resumed.Position,new(landing.X,landing.Y,landing.Z))<.0001f,
                "get-up restores the saved first person aim at standing or crouched eye");
            view.Read(Play with {Toggle=true},default);
            view.Read(Play,new(0,0,120,false,false));
            zoom=view.Distance;
            for (int frame=0;frame<rate;frame++) view.Place(centre,dt,Clear,fallen:true);
            for (int frame=0;frame<rate;frame++)
            {
                resumed=view.Place(landing,dt,Clear,waterline:landing.Y-.2f);
                Check(resumed.Impact?.Position==null && resumed.Position.Y>=landing.Y-.081f,
                    "third person keeps the visible rider above the real surface during swimming recovery");
            }
            Check(!view.FirstPerson && view.Distance==zoom && resumed.Yaw==132 && resumed.Pitch==aim,
                "third person keeps its saved orbit and zoom after a water landing");
            view.Place(centre,.1f,Clear,fallen:true);
            view.Exit(-37);
            Check(view.Place(eye,dt,Clear).Position==new V(eye.X,eye.Y,eye.Z) && view.FirstPerson &&
                view.Yaw==-37 && view.Pitch==0,"a new trip never inherits an old fall");
        }
    }
}
