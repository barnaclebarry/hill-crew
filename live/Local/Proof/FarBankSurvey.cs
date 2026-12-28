using System;
using System.Collections.Generic;
using HillCrew.Foot;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Optional extension of the existing cabin swim. Evaluate the bearing from
// where the surveyed path actually leaves dry ground, not the spawn point.
// Only the signed controls and paired capsule traces can earn a crossing.
internal sealed class FarBankSurvey
{
    private readonly FarBankPath paths;
    private readonly Vector3 deep,entry,ahead,right;
    private int dry,wet,missing,blocked,steep;
    internal bool Done => paths==null || paths.Done;

    private FarBankPath.Cell Probe(RoofTrial.Rider rider,int mask,Vector3 p)
    {
        const float top=2.10f,reach=14;
        var y=deep.y;
        p.y=y-1.35f;
        bool water=rider.Walker.TryWaterSurface(RoofTrial.World(p),out var level);
        bool hit=Physics.Raycast(new Vector3(p.x,y+top,p.z),Vector3.down,out var f,reach,mask,QueryTriggerInteraction.Ignore);
        if (water && MathF.Abs(level-y)>.08f || !water && (!hit || f.point.y<y))
        { missing++;return default; }
        if (hit && f.rigidbody!=null) {blocked++;return default;}
        // An open ray establishes only a minimum depth. No bottom height is
        // invented or reported as a measured bed when it is out of range.
        float depth=water ? (hit ? MathF.Max(0,level-f.point.y) : reach-top-.08f) : 0;
        if (depth<1.40f)
        {
            if (!hit || f.normal.y<.76f) { steep++;return default; }
            p.y=f.point.y;
            if (!rider.Trail.TryFloor(RoofTrial.World(p),out var floor) ||
                MathF.Abs(floor.Height-p.y)>.04f || MathF.Abs(floor.WaterDepth-depth)>.08f ||
                depth==0 && (!ExitSolver.Walkable(floor) || floor.WaterDepth!=0))
            {blocked++;return default;}
        }
        else p.y=level-1.35f;
        if (!rider.Trail.CanStand(RoofTrial.World(p),ExitSolver.Radius,ExitSolver.Height))
        {blocked++;return default;}
        if (depth==0) dry++; else wet++;
        return new(p.y,depth,true,depth>=3.08f && !rider.Trail.TryFloor(RoofTrial.World(p),out _));
    }

    internal FarBankSurvey(RoofTrial.Rider rider,int mask,Vector3 start,List<Point> waypoints,Vector3 surface)
    {
        deep=surface;
        // Follow the known route backwards for the dry-to-wading boundary.
        // Reject an uncertain baseline rather than projecting a remote shore
        // from the parked vehicle or an unrelated deep detection.
        var here=deep;
        int probes=0;
        for (int i=waypoints.Count-1;i>=-1;i--)
        {
            var to=i>=0 ? new Vector3(waypoints[i].x,waypoints[i].y,waypoints[i].z) : start;
            int count=Mathf.CeilToInt(Vector3.Distance(here,to)/.39f);
            for (int j=1;j<=count;j++)
            {
                if (++probes>180) return;
                var p=Vector3.Lerp(here,to,(float)j/count);
                var tile=Probe(rider,mask,p);
                if (!tile.Clear || tile.Depth>0) continue;
                p.y=tile.Y;
                var v=deep-p;
                v.y=0;
                if (v.magnitude<3 || v.magnitude>60) return;
                entry=p;
                ahead=v.normalized;
                right=new Vector3(ahead.z,0,-ahead.x);
                paths=new FarBankPath(surface.y);
                return;
            }
            here=to;
        }
    }

    internal void Advance(RoofTrial.Rider rider,int mask)
    {
        FarBankPath.Cell Sample(float x,float z) => Probe(rider,mask,deep+ahead*x+right*z);
        for(int n=0;n<156 && !Done;n++) paths.Step(Sample);
    }

    internal object Snapshot()
    {
        if (paths==null) return new {done=true,issue="Missing measured near shore"};
        object route=null;
        if (Done && paths.Best is FarBankPath.Exit e)
        {
            var end=deep+ahead*e.Ahead+right*e.Across;
            end.y=e.Y;
            route=new {point=At(end),distance=e.Distance,angle=e.Heading,open=e.Open,wade=e.Wade};
        }
        return new {done=Done,issue=(string)null,entry=At(entry),route,paths.Samples,paths.Sector,
            paths.Candidates,paths.Blocked,paths.NoDry,paths.NoWidth,paths.Shallow,paths.Abrupt,paths.Reentered,
            paths.EndedDeep,dry,wet,missing,blockedCells=blocked,steep};
    }
}
