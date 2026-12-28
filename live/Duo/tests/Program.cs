#nullable enable
using System.Collections.Generic;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using HillCrew.Lab;

static class Program
{
    private static int port;

    private static int TestPort()
    {
        var reservation = new TcpListener(IPAddress.Loopback,0);
        try
        {
            reservation.Start();
            return ((IPEndPoint)reservation.LocalEndpoint).Port;
        }
        finally { reservation.Stop(); }
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new Exception("Duo link assertion failed");
    }

    private static void Reject<T>(Action test) where T : Exception
    {
        try { test(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    private static void Wait(DuoLink link)
    {
        var watch = Stopwatch.StartNew();
        while (!link.Ready)
        {
            link.Poll();
            if (watch.ElapsedMilliseconds > 8_000) throw new TimeoutException();
            Thread.Sleep(2);
        }
    }

    private static void Play(DuoLink link,int me)
    {
        Wait(link);
        int other = 3 - me;
        Check(link.HostId == 1 && link.Peers.Count == 2 && link.PeerId != link.LocalId);
        Reject<InvalidOperationException>(() => link.Send(me,new byte[1],false));
        Reject<InvalidDataException>(() => link.Send(other,new byte[257],false));
        Reject<InvalidOperationException>(() => link.Exchange(2));
        var data = new byte[] {(byte)me};
        link.Send(other,data,true);
        data[0] += 10;
        link.Send(other,data,false);
        Check(link.Sent == 0);
        link.Exchange(1);
        Check(link.TryReceive(out int peer,out var packet,out bool pose) && !pose && peer == other &&
              packet[0] == other + 10);
        Check(link.TryReceive(out peer,out packet,out pose) && pose && peer == other && packet[0] == other);
        Reject<InvalidOperationException>(() => link.Exchange(1));

        link.Mute = true;
        link.Send(other,data,true);
        link.Send(other,data,false);
        link.Exchange(2);
        Check(link.Dropped == 2 && !link.TryReceive(out _,out _,out _));
        link.Mute = false;
        link.DropPoses = true;
        link.Send(other,data,true);
        link.Send(other,data,false);
        link.Exchange(3);
        Check(link.Dropped == 3 && link.TryReceive(out _,out _,out pose) && !pose);
        link.DropPoses = false;

        var full = new byte[256];
        for (int i = 0; i < 128; i++)
        {
            full[255] = (byte)i;
            link.Send(other,full,false);
        }
        Reject<InvalidOperationException>(() => link.Send(other,data,false));
        link.Exchange(4);
        for (int i = 0; i < 128; i++)
            Check(link.TryReceive(out _,out packet,out pose) && !pose && packet[255] == i);
        Check(!link.TryReceive(out _,out _,out _));
        Check(link.Sent == 131 && link.Received == 131 && link.SentPoses == 1 && link.ReceivedPoses == 1);
        string digest = link.SentDigest;
        link.Exchange(5);
        Check(digest.Length == 64 && digest == link.SentDigest && digest != link.ReceivedDigest);
        Reject<InvalidOperationException>(() => link.Cab(me,null));
        Reject<InvalidOperationException>(() => link.Cab(other,3f));
        Check(link.Cab(1,me == 1 ? 2.5f : null) == 2.5f);
        Reject<InvalidOperationException>(() => link.Cab(1,me == 1 ? 2.5f : null));
        link.Exchange(6);
        Check(link.Cab(2,me == 2 ? 5.5f : null) == 5.5f && digest == link.SentDigest);
    }

    private static string Route(DuoLink link,int me,bool blocked)
    {
        Wait(link);
        UnityEngine.Physics.GroundHeight = () => UnityEngine.BoxCollider.Top;
        if (blocked) UnityEngine.Physics.UseTestCurbs();
        var down = new HashSet<string>();
        var checks = new List<string>();
        var trip = new DuoTrip(me,link,(name,value) => Check(value ? down.Add(name) : down.Remove(name)),
            down.Contains,(id,ok,detail) =>
            {
                if (!ok) throw new Exception($"P{me} failed {id} {detail}");
                checks.Add(id + "=" + detail);
            },blocked);
        foreach (var ignored in trip.Run()) { }
        link.Exchange(trip.Tick+1);
        Check(down.Count == 0 && checks.Count == (blocked?78:54) && trip.Tick == (blocked?1214:980) &&
            link.Sent > link.SentPoses && link.SentPoses > 0 && link.Dropped > 0);
        if (blocked)
        {
            UnityEngine.Physics.Exterior=null;
            UnityEngine.Physics.OverlapBank=null;
        }
        return string.Join(" ",checks);
    }

    private static string Evaluate(DuoLink link, int me, string run, string mode)
    {
        if (mode is "route" or "blocked") return Route(link, me, mode=="blocked");
        if (mode == "manual")
        {
            Wait(link);
            return ManualTests.Run(link, me, run);
        }
        Play(link, me);
        return "";
    }

    private static void Pair(int me,string run,string mode = "wire")
    {
        using var link = new DuoLink(me,run,port);
        link.Poll();
        if (me == 2) Thread.Sleep(2200); // Exercise a refused connection before host startup.
        var start = new ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=false, RedirectStandardOutput=true};
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add((3 - me).ToString());
        start.ArgumentList.Add(run);
        start.ArgumentList.Add(port.ToString());
        start.ArgumentList.Add(mode);
        using var child = Process.Start(start)!;
        try
        {
            var output = child.StandardOutput.ReadToEndAsync();
            string checks = Evaluate(link, me, run, mode);
            Check(child.WaitForExit(8000) && child.ExitCode == 0);
            Check(output.GetAwaiter().GetResult().Trim() ==
                $"{link.PeerId} {link.LocalId} {link.ReceivedDigest} {link.SentDigest} {checks}".TrimEnd());
            if (mode == "route") Console.WriteLine("ROUTE " + checks);
            if (mode == "blocked") Console.WriteLine("BLOCKED " + checks);
        }
        finally
        {
            if (!child.HasExited) child.Kill();
        }
    }

    private static void Invalid(string run,string? badPrefix,byte[]? frame)
    {
        using var host = new DuoLink(1,run,port);
        host.Poll();
        using var fake = new TcpClient();
        fake.Connect(IPAddress.Loopback,port);
        var wire = fake.GetStream();
        host.Poll();
        var id = badPrefix ?? "HCD1" + run + Guid.NewGuid().ToString("N");
        wire.Write(new byte[] {2,0,0,0,0,68,0});
        wire.Write(Encoding.ASCII.GetBytes(id));
        if (badPrefix != null) Reject<InvalidDataException>(() => Wait(host));
        else
        {
            Wait(host);
            wire.Write(frame!);
            fake.Client.Shutdown(SocketShutdown.Send);
            if (frame!.Length < 7) Reject<EndOfStreamException>(() => host.Exchange(1));
            else Reject<InvalidDataException>(() => host.Exchange(1));
        }
        Check(!host.Ready && host.Received == 0 && !host.TryReceive(out _,out _,out _));
    }

    public static void Main(string[] args)
    {
        if (args.Length == 4)
        {
            int me = int.Parse(args[0]);
            using var link = new DuoLink(me,args[1],int.Parse(args[2]));
            string checks = Evaluate(link, me, args[1], args[3]);
            Console.WriteLine($"{link.LocalId} {link.PeerId} {link.SentDigest} {link.ReceivedDigest} {checks}");
            return;
        }
        Check(args.Length == 0);
        port = TestPort();
        string run = Guid.NewGuid().ToString("N");
        Reject<ArgumentOutOfRangeException>(() => new DuoLink(0,run));
        Reject<ArgumentException>(() => new DuoLink(1,new string('A',32)));
        Pair(1,run);
        Pair(2,run);
        Invalid(run,"HCD1" + Guid.NewGuid().ToString("N") + run,null);
        Invalid(run,null,new byte[] {1,1,0,0,0,0,0}); // reflected role
        Invalid(run,null,new byte[] {2,2,0,0,0,0,0}); // skipped step
        Invalid(run,null,new byte[] {2,1,0,0,0,255,255});
        Invalid(run,null,new byte[] {2,1,0,0,0,4,0,2,1,0,0}); // unknown channel
        Invalid(run,null,new byte[] {2,1,0,0,0,3,0,1,1,0}); // missing payload
        Invalid(run,null,new byte[] {2,1,0}); // disconnect mid-header
        RigTests.Run();
        UnityEngine.Physics.GroundHeight = () => UnityEngine.BoxCollider.Top;
        WorldTests.Run();
        DriveTests.Run();
        PlayRigTests.Run();
        Pair(1,Guid.NewGuid().ToString("N"),"route");
        Pair(1,Guid.NewGuid().ToString("N"),"blocked");
        ManualTests.Inputs();
        Pair(1,Guid.NewGuid().ToString("N"),"manual");
        Console.WriteLine("PASS manual pair, control validation, cab travel, seats, clip, motor, detach and round resets");
        Console.WriteLine("PASS Duo loopback subprocesses, launch orders, traffic, drops, digests and malformed frames");
    }
}
