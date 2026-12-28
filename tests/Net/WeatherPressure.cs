#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;
using Il2Cpp;
using JoofOTHFramework;
using Envelope=HillCrew.Net.HillNetTransport.Envelope;

namespace NetworkTests;
internal static partial class Program
{
    private static void WeatherPressure(HillNetTransport bridge,Runner runner)
    {
        uint serial=0;
        Vec speed=new(0,2,3),up=new(0,1,0),forward=new(0,0,1);
        WheelSpray Tire(Truck truck,int wheel)=>new(truck,wheel,GroundKind.Mud,new(wheel,0,0),speed,.8f);
        foreach(bool riding in new[]{false,true})
        {
            var load=new Pressure(bridge);
            load.Run(riding ? "wet grips, dirt and spray" : "four muddy 4x4s",(player,t)=>{
                load.Engines(player,t);
                if(!riding || player==2)
                {
                    if(t%250==0)
                        for(int wheel=0;wheel<4;wheel++)
                            load.Send(new SpraySeen(player,Tire(new((uint)(100+player),1),wheel),++serial),0);
                    return;
                }
                if(t%250==0)
                {
                    AreaWear area=new((byte)(t/250),0,0,5);
                    load.Send(new WearState(player,new Wear(area,area,area,area),false));
                }
                if(t%100!=0) return;
                load.Send(new Pose(player,new(1,2,t*.005f),0,0,false) {
                    Support=new RideContact(A,new(0,1,0),up),
                    Grip=new GripContact(A,GripPart.RoofRack,new(.3f,2,0),forward)
                });
            },riding ? 250 : 180);
        }
        var fall=new Pressure(bridge);
        fall.Run("three simultaneous ejections",(player,t)=>{
            fall.Engines(player,t);
            if(player==2 || t%100!=0) return;
            Vec point=new(player,1,0);
            if(t==0) fall.Send(new FallStart(player,1,A,FallCause.Impact,point,0,point,speed,default),0);
            else if(t<3000) fall.Send(new FallSample(player,1,(uint)t/20,point,speed,up,forward,4,false),50);
            else if(t==3000) fall.Send(new FallRecovery(player,1,150,point,0,false),0);
            else fall.Send(new Pose(player,point,0,1,false));
        },140);

        // Authority still sees the four separate wheel samples and the
        // original contact cadence. A client never accepts another client's
        // source reports as if they were authorized spray.
        bridge.ClearInbox();
        runner.LocalPlayer=new(1);
        runner.IsServer=false;
        runner.GameMode="Client";
        Check(bridge.HostId==1 && bridge.Peers.Contains(1),"client for tire reports");
        for(int t=0;t<10000;t+=250)
        {
            for(int i=0;i<4;i++) bridge.SendPacket(1,new Wire.Packet(19,822,++serial,Tire(A,i)),t);
            bridge.SendPacket(1,new Wire.Packet(19,822,++serial,new Wear()),t);
            bridge.FlushDue(t);
        }
        Check(HillNet.Sent.Count==40 && HillNet.Sent.All(x=>x.channel==Group),"one report per four fresh tires plus clothing");
        var report=HillNet.Sent[0].message;
        HillNet.Handlers[Group].DynamicInvoke(runner,new Player(0),report);
        Check(!bridge.TryReceive(out _,out _,out _),"reject authority presenting owner reports");
        HillNet.Sent.Clear();
        runner.LocalPlayer=new(0);
        runner.IsServer=true;
        runner.GameMode="Host";
        Check(bridge.HostId==1 && bridge.Peers.Contains(2),"host for tire reports");
        HillNet.Handlers[Group].DynamicInvoke(runner,new Player(1),report);
        for(int i=0;i<5;i++)
            Check(bridge.TryReceive(out int player,out byte[] bytes,out bool pose) && player==2 && !pose &&
                Wire.TryDecode(bytes,out var packet) &&
                (i==4 ? packet.Value is Wear : packet.Value is WheelSpray wheel && wheel==Tire(A,i)),
                "host receives original wheel and clothing measurements");
        bridge.SendPacket(2,new Wire.Packet(19,822,++serial,new WearState(3,default,true)),0);
        Check(HillNet.Sent.Single().channel==Single,"initial wear snapshot is immediate");
        HillNet.Sent.Clear();
    }
}
