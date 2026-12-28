#nullable enable
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static void ManualSelection()
    {
        var auth = new CrewAuthority(1, (_,_) => {});
        auth.Observe(new TruckView(A,1,default,0));
        auth.Observe(new TruckView(B,2,new Vec(2,0,0),0));
        uint seq = 0;
        bool Submit(Intent intent,int from=2) => auth.Submit(from,new(1,from,++seq,intent),seq);
        var tree = new Target(1,TargetKind.Tree,new Vec(11,0,0));
        var point = new Intent(ActionKind.Clip,A,Target:tree,Ref:1);
        var physical = point with {Ref=0};
        var hook = new Intent(ActionKind.TakeHook,A,Target:new Target(1,TargetKind.None,default));
        Check(!Submit(point),"picker is a walking action");
        auth.Observe(new ExitCheck(B,0,true,new Vec(1,0,0)));
        Check(Submit(new Intent(ActionKind.Exit,B)), "walk to select");
        Check(!Submit(physical),"physical clip requires carry and reach");
        Check(Submit(point),"stock picker beyond hand reach reaches truck owner for final validation");
        Check(Submit(point with {Target=tree with {Kind=TargetKind.Portable,ObjectId=83}}),"portable picker identity");
        Check(!Submit(point with {Target=tree with {ObjectId=83}}),"tree rejects portable id");
        Check(!Submit(point with {Target=tree with {Kind=TargetKind.Portable}}),"portable needs id");
        Check(!Submit(point with {Target=tree with {World=new Vec(float.NaN,0,0)}}),"finite world point");
        Check(!Submit(point with {Truck=A with {Generation=99}}),"stale generation");
        Check(!Submit(point with {Target=tree with {Socket=129}}),"invalid socket");
        Check(!Submit(point with {Cable=1}) && !Submit(point with {Seat=1}) &&
              !Submit(point with {Ref=2}) && !Submit(hook with {Ref=1}),"reject unused fields");
        var target = new Target(1,TargetKind.Vehicle,new Vec(2,0,0))
        {
            Destination = B, DestinationSocket = 3, DestinationLocal = new Vec(-.875f,.438f,0)
        };
        var tow = point with { Target = target };
        Check(Submit(tow),"Q can select a live truck");
        Check(Submit(point with {Target=tree with {Kind=TargetKind.World}}),"stock world anchor");
        Check(!Submit(tow with {Target=target with {Destination=A}}) &&
              !Submit(tow with {Target=target with {Destination=B with {Generation=2}}}) &&
              !Submit(tow with {Target=target with {Destination=default}}),"no self or stale tow");
        Check(!Submit(tow with {Target=target with {DestinationSocket=0}}) &&
              !Submit(tow with {Target=target with {DestinationSocket=129}}) &&
              !Submit(tow with {Target=target with {DestinationLocal=new Vec(0,float.NaN,0)}}),
              "destination slot and local position required");
        Check(!Submit(tow with {Target=target with {Kind=TargetKind.Tree}}) &&
              !Submit(tow with {Target=target with {ObjectId=5}}) &&
              !Submit(hook with {Target=hook.Target with {Destination=B}}),"no mixed anchor identities");
        Check(!Submit(tow with {Ref=0}),"E tow needs a hook");
        Check(Submit(hook),"hand pickup");
        Check(!Submit(tow with {Ref=0,Target=target with {World=tree.World}}),"E tow needs hand reach");
        Check(Submit(tow with {Ref=0}),"carry to another truck");
        Check(!Submit(physical),"a carry still requires hand reach");
        Check(Submit(point),"select from the carried socket");
        Check(!Submit(point with {Truck=B}) && !Submit(point with {Target=tree with {Socket=2}}),
            "cannot switch a carried hook");
        auth.Observe(new ExitCheck(A,0,true,default));
        Check(Submit(new Intent(ActionKind.Exit,A),1) && !Submit(point,1),
            "cannot take the other person's loose hook");
        Check(auth.Observe(1,Cable) && !Submit(point),"no second attachment");
        var towRequest = new Request(1,2,1,tow);
        foreach (var value in new object[]{towRequest,new Decision(towRequest,true,"")})
        {
            var bytes = Wire.Encode(new Wire.Packet(1,123,1,value));
            Check(Wire.TryDecode(bytes,out var packet) && value.Equals(packet.Value),"tow identity survives broadcast");
            Check(!Wire.TryDecode(bytes[..^1],out _),"truncated tow rejected");
            bytes[0]=6;
            Check(!Wire.TryDecode(bytes,out _),"older wire rejected");
        }
        var req = new Request(1,2,1,point);
        var payload=Wire.Encode(new Wire.Packet(1,123,1,req));
        Check(Wire.TryDecode(payload,out var decoded) && decoded.Value is Request r && r==req,"point mode survives wire");
    }
}
