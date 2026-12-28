using System;
using System.Collections.Generic;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;

// The brake drift is a regression stimulus, not a stock timing trace.
// No seat replies are injected. E, boarding and recovery go through both plugins.
public static partial class Client
{
    private static int departures, brakeChanges, returns;
    private static bool changeBrake;

    private static void SetSeatFixture(string name,bool value)
    {
        var home=Truck(3-driver);
        switch(name)
        {
            case "seat/watch":
                Session.Host.Bus.On<Intent>(i=>
                {
                    if(i.Kind==ActionKind.ReturnHome) ++returns;
                    if(i.Kind is not (ActionKind.Exit or ActionKind.Board)) return;
                    ++departures;
                    if(!changeBrake) return;
                    // Dispatch is after positive local readback and before
                    // the host's assignment, even on the local host bus.
                    if(i.Truck.NetworkId!=100+me ||
                        home.vehicleBase.vehicleInput.handbrakeState!=VehicleInput.Brake.ExternallyEngaged)
                        throw new Exception("No confirmed home brake before departure");
                    home.vehicleBase.vehicleInput.handbrakeState=VehicleInput.Brake.AutoHandbrake;
                    ++brakeChanges;
                    changeBrake=false;
                });
                break;
            case "seat/change": changeBrake=value; break;
            case "seat/blocked": Physics.Obstacle=value; break;
            case "seat/away":
                home.vehicleBase.transform.position=new Vector3(value ? 1100 : 3.1f,.5f,0);
                home.rigidbody.linearVelocity=new Vector3(value ? 3 : 0,0,0);
                break;
            case "seat/lost": home.Object.IsValid=!value; break;
            default: throw new ArgumentException(name);
        }
    }
}

internal static partial class Program
{
    private static void CheckSeatTransitions(int driver)
    {
        var queue=new Queue<Msg>();
        int frame=0, before=count;
        using var host=new Instance(1,driver,(to,ch,data)=>queue.Enqueue(new Msg(1,to,ch,data)));
        using var guest=new Instance(2,driver,(to,ch,data)=>queue.Enqueue(new Msg(2,to,ch,data)));
        var rider=driver==1 ? guest : host;
        var other=driver==1 ? host : guest;
        void Tick(int n=1)
        {
            while(n-- > 0)
            {
                while(queue.TryDequeue(out var m)) (m.To==1 ? host : guest).Receive(m.From,m.Channel,m.Payload);
                host.Step(++frame);
                guest.Step(frame);
            }
        }
        void Check(bool ok,string phase)
        {
            if(!ok) throw new Exception($"P{3-driver} seating, frame {frame}, {phase}. " +
                $"{rider.Read("actor")} / {rider.Read("mode")} / {rider.Read("parked")} / {rider.Read("lease")}. {rider.Read("log")}");
            ++count;
        }
        void Tap(string key,bool chord=false)
        {
            rider.Key("leftCtrlKey",chord);
            rider.Key(key+"Key",true); Tick();
            rider.Key(key+"Key",false);
            rider.Key("leftCtrlKey",false);
        }
        void Blur(bool value)
        {
            rider.Key("focus",!value);
            rider.Key("blur",value);
        }
        bool Protected() => rider.Read("mode")=="UIWithCameraZoomAndOrbit" &&
            rider.Read("axes")=="parked" && rider.Read("parked")=="ExternallyEngaged" &&
            other.Read("parked")=="AutoHandbrake";
        bool Restored() => rider.Read("mode")=="drive" && rider.Read("axes")=="stock" &&
            rider.Read("parked")=="AutoHandbrake" && rider.Read("actor")=="Driving";

        Tick(12);
        rider.Key("seat/watch",true);
        // The guest sees an open door. The host's clearance check disagrees.
        // A host leaving its own truck sees the obstruction before requesting.
        host.Key("seat/blocked",true);
        Tap("e"); Tick(10);
        int denied=driver==1 ? 1 : 0;
        Check(Restored() && rider.Read("lease")==$"{denied}/0/0","blocked door rolls back once");
        host.Key("seat/blocked",false);
        Tick(48);
        rider.Key("seat/change",true);
        Tap("e"); Tick();
        if(rider==guest)
            Check(rider.Read("mode")=="UIWithCameraZoomAndOrbit" && rider.Read("actor")=="Driving" &&
                rider.Read("axes")=="parked","lease while delivery pending");
        Blur(true); Tick(16);
        Check(rider.Read("actor")=="Walking" && Protected() && other.Read("rider")=="walk" &&
            rider.Read("lease")==$"{denied+1}/1/0","accepted exit keeps the lease across focus loss");
        Blur(false); Tick(12);
        Tap("j",true); Tick(8);
        Check(rider.Read("actor")=="Riding" && other.Read("rider")=="seat" && Protected(),"board");
        foreach(var peer in new[]{guest,host}) peer.Key("seat/away",true);
        Tick(22);
        Tap("e"); Tick(12);
        Check(rider.Read("actor")=="Walking" && Protected() && other.Read("rider")=="walk" &&
            rider.Read("lease")==$"{denied+3}/1/0","exit while distant home is moving");
        foreach(var peer in new[]{guest,host}) peer.Key("seat/away",false);
        Tick(8); Tap("home",true); Tick(12);
        Check(Restored() && rider.Read("lease")==$"{denied+3}/1/1","only manual recovery");
        Tap("e"); Tick(10);
        Check(Protected() && rider.Read("actor")=="Walking","next trip works");
        rider.Key("seat/lost",true);
        Tick(2);
        Check(rider.Read("mode")=="inactive","invalid local home still ends the session");
        rider.Key("seat/lost",false);
        Tick(260); // Includes the existing five-second connection timeout.
        Check(Restored(),"recover when the home truck returns");
        Console.WriteLine($"PASS P{3-driver} seat transitions, {count-before} linked checks");
    }
}
