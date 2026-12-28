#Requires -Version 7.2
# No client, native assembly, process handle, profile or HillCrew data required.
$ErrorActionPreference='Stop'
$source=Get-Content -LiteralPath "$PSScriptRoot/../FleetDeparture.cs" -Raw
Add-Type -TypeDefinition ($source + @'

public static class DepartureReplay
{
    private sealed class Replay : FleetDeparture
    {
        public int Released, Requests, Quits, Polls;
        public bool Match=true, Ready, Fault, Throw;
        public string Reason="";
        internal Replay(string run,string role,int size) : base(run,role,size,111) { }
        protected override bool Verified(bool requested) => Match;
        protected override void Neutral() => Released++;
        protected override void Request()
        {
            Requests++;
            if (Throw || Released!=1) throw new InvalidOperationException();
        }
        protected override Result Read()
        {
            Polls++;
            return Fault ? Result.Failed : Ready ? Result.Drained : Result.Waiting;
        }
        protected override void Quit(string reason) { Quits++; Reason=reason; }
    }

    public static int Run(string path)
    {
        int checks=0;
        void Check(bool ok,string name)
        {
            if (!ok) throw new InvalidOperationException("Fleet departure "+name);
            checks++;
        }
        string FileOf(string file)=>Path.Combine(path,file);
        void Write(string file,string value)=>File.WriteAllText(FileOf(file),value);
        Replay New(string role="Host",int size=3,bool stop=true)
        {
            File.Delete(FileOf("Host.stop"));
            File.Delete(FileOf("stop"));
            Write("live",Path.GetFileName(path)+"\n");
            Write("fleet",size.ToString());
            Write("mode.txt","Controls");
            Write("watch","");
            Write("Guest.pid","222");
            Write("Guest.stop","end");
            Write(role+".pid","111\n");
            if (stop) Write(role+".stop","end");
            return new Replay(path,role,size);
        }
        foreach (int size in new[]{3,4})
        foreach (string role in new[]{"Host","Guest","Third","Fourth"}[..size])
        {
            var d=New(role,size);
            d.Start(100,9000);
            d.Start(101,10000);
            Check(d.Released==1 && d.Requests==0 && d.Quits==0,"neutral once "+role);
            d.Poll(116);
            d.Poll(132);
            Check(d.Requests==1 && d.Polls==1 && d.Quits==0,"await callback "+role);
            d.Ready=true;
            d.Poll(148);
            Check(d.Quits==0 && d.Polls==2,"post-shutdown frame "+role);
            d.Poll(164);
            d.Poll(180);
            d.Start(200,10000);
            Check(d.Requests==1 && d.Quits==1 && d.Reason=="runner drained","done "+role);
        }

        var f=New(stop:false);
        f.Start(100,9000,222);
        f.Poll(320);
        Check(f.Released==1 && f.Requests==0 && f.Quits==0,"planned Guest left first");
        Write("Host.stop","end");
        f.Poll(350);
        Check(f.Requests==1 && f.Quits==0,"exact role marker at grace boundary");
        f=New(stop:false);
        f.Start(100,9000,222);
        Write("Host.stop","end");
        f.Poll(351);
        Check(f.Requests==0 && f.Quits==1,"late Host marker");
        foreach (string fault in new[]{"pair","pid","live","manual","changed","stop","unexpected","otherPid",
            "global","watch","missing","unverified","expired","lostGuest","delayedStop"})
        {
            f=New(size:fault=="pair"?2:3,stop:false);
            if (fault=="pid") Write("Host.pid","333");
            if (fault=="live") Write("live","different");
            if (fault=="manual") Write("mode.txt","Live");
            if (fault=="changed") Write("fleet","4");
            if (fault=="stop") Write("Host.stop","other");
            if (fault=="unexpected") File.Delete(FileOf("Guest.stop"));
            if (fault=="otherPid") Write("Guest.pid","444");
            if (fault=="global") Write("stop","stop");
            if (fault=="watch") File.SetLastWriteTimeUtc(FileOf("watch"),DateTime.UtcNow.AddSeconds(-61));
            if (fault=="unverified") f.Match=false;
            f.Start(100,fault=="expired"?100:9000,fault=="missing"?0:222);
            if (fault=="lostGuest") File.Delete(FileOf("Guest.stop"));
            if (fault=="delayedStop") Write("stop","stop");
            f.Poll(116);
            Check(f.Requests==0 && f.Quits==1,"immediate fallback "+fault);
        }

        foreach (string fault in new[]{"guard","removed","fault","exception","timeout","watchdog","stop"})
        {
            f=New();
            f.Throw=fault=="exception";
            f.Start(100,fault=="watchdog"?500:9000);
            if (fault=="guard") f.Match=false;
            if (fault=="removed") File.Delete(FileOf("Host.stop"));
            f.Poll(116);
            f.Fault=fault=="fault";
            if (fault=="stop") Write("stop","stop");
            if (fault is "timeout" or "watchdog")
            {
                int end=fault=="timeout"?4100:500;
                f.Poll(end-1);
                Check(f.Quits==0,"kept original deadline "+fault);
                f.Poll(end);
                Check(f.Reason=="deadline","bounded "+fault);
            }
            if (fault is not ("timeout" or "watchdog"))
            {
                f.Poll(132);
                Check(f.Quits==1,"immediate fallback "+fault);
            }
            f.Poll(4300);
            Check(f.Requests==(fault is "guard" or "removed"?0:1) && f.Quits==1 &&
                  f.Reason!="runner drained","no retry "+fault);
        }
        return checks;
    }
}
'@)
$root=[IO.Path]::GetFullPath("$PSScriptRoot/../../../artifacts/fixture")
$path=Join-Path $root ([guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($path)
try {
    $count=[HillCrew.Local.DepartureReplay]::Run($path)
    if ($count -lt 62) {throw 'Incomplete fleet departure replay.'}
    "PASS $count supervised fleet departure checks"
}
finally {
    $actual=[IO.Path]::GetFullPath($path)
    if ([IO.Path]::GetDirectoryName($actual) -ceq $root) { Remove-Item -LiteralPath $actual -Recurse -Force }
}
