using System;
using System.Linq;
using System.Text.Json;
using HillCrew.Local;
using HillCrew.V1;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private sealed class NarrowTrail : IFootGround
    {
        public int floors,capsules,wide;
        public bool TryFloor(Vec p,out Floor floor)
        {
            floors++;
            floor=new Floor(0,1);
            return p.X==100 && p.Z>917.5f;
        }
        public bool CanStand(Vec p,float radius,float height)
        {
            if (radius>ExitSolver.Radius) { wide++; return false; }
            capsules++;
            return true;
        }
    }

    private static void TraverseSurveyTests()
    {
        Vec home=new(100,0,-80),start=new(100,0,840);
        var blocked=new Surface
        {
            FloorAt=p=>(Math.Sign(p.X-start.X),Math.Sign(p.Z-start.Z)) switch
            {
                (0,1)=>null, (1,1)=>new Floor(0,.5f), (1,0)=>new Floor(0,1,.08f),
                (1,-1)=>new Floor(2,1), (-1,-1)=>new Floor(float.NaN,1),
                (-1,0)=>new Floor(0,1,.8f), _=>new Floor(0,1)
            },
            Clear=_=>false
        };
        var path=new TraversePath();
        for(int i=0;i<8 && path.RecentSurvey(100)==null;i++)
            path.Tick(blocked,home,start,0,1000,100);
        var a=path.RecentSurvey(100);
        Test(a is { id:1,end:"Frontier",edges:8,cells:0,probes:8,clear:0 } && a.rejected.Values.Sum()==8 &&
            a.rejected["Water"]==2 && !path.Ready && path.Arrivals==0,"a closed search earns no movement");
        Test(string.Join(",",a.sectors.Select(s=>s.limit))=="TryFloor,Slope,Water,Rise,Capsule,Invalid,Water,Capsule" &&
            a.sectors.All(s=>s.pathM==null && s.stoppedX!=null && s.stoppedZ!=null),
            "sector order and rejected points come from actual queries");
        Test(path.RecentSurvey(1099)==a && path.RecentSurvey(1100)==null,"bounded survey lifetime");
        var shortPath=new TraversePath();
        shortPath.Tick(blocked,home,start,0,250,100);
        Test(shortPath.RecentSurvey(100)==null,"ordinary distance has no sector survey");

        var ground=new NarrowTrail();
        start=new Vec(100,0,917.5f);
        path=new TraversePath();
        for(int ms=0;ms<500 && !path.Ready;ms+=10) path.Tick(ground,home,start,0,1000,ms);
        var b=path.RecentSurvey(500);
        Test(b is { end:"Target",cells:2,wideChecks:2,wideClear:0 } &&
            b.sectors[0] is { direction:"N",cells:2,x:0,z:1002.5f,pathM:5 } &&
            b.edges==b.cells+b.rejected.Values.Sum() && b.sectors.Sum(s=>s.cells)==b.cells,
            "two connected links report actual length, independently of larger clearance checks");
        Test(ground.floors==b.probes && ground.capsules==b.clear && ground.wide==b.wideChecks &&
            b.clear==34 && path.Arrivals==0,"no extra ground queries or credited arrivals");
        var body=JsonSerializer.Serialize(new {body=new {survey=b}});
        using var parsed=JsonDocument.Parse(body,new JsonDocumentOptions { MaxDepth=5 });
        Test(parsed.RootElement.GetProperty("body").GetProperty("survey").GetProperty("sectors").GetArrayLength()==8 &&
            body.Length<2400,"flat bounded sector payload fits the paired trace");
        for(int ms=2100;ms<2300;ms+=10) path.Tick(ground,home,start,0,1000,ms);
        var c=path.RecentSurvey(2300);
        Test(c.id==2 && c.cells==0 && c.rejected["History"]>0 && c.probes<c.edges &&
            b.cells==2 && b.sectors[0].cells==2,"replanning separates history from physical queries");

        path=new TraversePath();
        var plane=new Surface();
        path.Tick(plane,home,home with {Z=620},0,1000,0);
        Test(path.RecentSurvey(0)==null,"an unfinished plan cannot publish");
        path.Tick(plane,home,home with {Z=620},0,1000,7800);
        Test(path.RecentSurvey(7800)?.end=="TimeCap","budget expiry is distinct from impassable ground");
        path=new TraversePath();
        plane.Clear=p=>MathF.Abs(p.X-100)<300 && p.Z is >300 and <780;
        TraversePath.Survey capped=null;
        for(int ms=0;ms<=4200 && capped==null;ms++)
        {
            path.Tick(plane,home,home with {Z=620},0,1000,ms);
            capped=path.RecentSurvey(ms);
        }
        Test(capped is { end:"EdgeCap",edges:4200 } && capped.cells+capped.rejected.Values.Sum()==4200 &&
            path.Arrivals==0,"attempt budget reports connected and rejected edges without credit");
    }
}
