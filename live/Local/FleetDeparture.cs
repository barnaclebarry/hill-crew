using System;
using System.IO;

namespace HillCrew.Local;

// Driven only by private Controls update frames. No blocking waits, task
// continuations, retries or deadline extensions during scene teardown.
internal abstract class FleetDeparture
{
    private enum Stage { Idle, Neutral, Requested, Drained, Done }
    protected enum Result { Waiting, Drained, Failed }
    private readonly string run, role;
    private readonly int count, pid;
    private Stage stage;
    private long deadline, roleDeadline;
    private int exitingGuest;
    private bool marked;

    protected FleetDeparture(string run, string role, int count, int pid)
        => (this.run,this.role,this.count,this.pid) = (run,role,count,pid);

    protected abstract bool Verified(bool requested);
    protected abstract void Neutral();
    protected abstract void Request();
    protected abstract Result Read();
    protected abstract void Quit(string outcome);

    private bool Matches(long now)
    {
        string PathOf(string file) => Path.Combine(run,file);
        string ReadFile(string file) => File.ReadAllText(PathOf(file)).Trim();
        var watch=File.GetLastWriteTimeUtc(PathOf("watch"));
        var age=(DateTime.UtcNow-watch).TotalSeconds;
        if (now>=deadline || count is not (3 or 4) || age is <0 or >60 ||
            File.Exists(PathOf("stop")) || ReadFile("live")!=Path.GetFileName(run) ||
            ReadFile("mode.txt")!="Controls" || ReadFile("fleet")!=count.ToString() ||
            ReadFile(role+".pid")!=pid.ToString() || !Verified(stage>=Stage.Requested)) return false;

        // The launcher waits for Guest to exit before writing Host.stop. A
        // normal Guest completion can beat this Host's partner-loss check.
        if (!marked && exitingGuest>0)
        {
            if (role!="Host" || now>roleDeadline || ReadFile("Guest.pid")!=exitingGuest.ToString() ||
                ReadFile("Guest.stop")!="end") return false;
            if (!File.Exists(PathOf(role+".stop"))) return true;
        }
        marked=ReadFile(role+".stop")=="end";
        return marked;
    }

    internal void Start(long now, long stopAt, int plannedGuest=0)
    {
        if (stage!=Stage.Idle) return;
        deadline=Math.Min(stopAt,now+4000);
        roleDeadline=now+250;
        exitingGuest=plannedGuest;
        try
        {
            if (Matches(now))
            {
                stage=Stage.Neutral;
                Neutral();
                return;
            }
        }
        catch (Exception e) { Finish("guard failed "+e.GetType().Name); return; }
        Finish("guard declined");
    }

    internal void Poll(long now)
    {
        if (stage is Stage.Idle or Stage.Done) return;
        string reason="guard lost";
        try
        {
            if (now>=deadline) reason="deadline";
            else if (Matches(now))
            {
                if (!marked) return;
                if (stage==Stage.Neutral)
                {
                    // Give the queued key releases one input update first.
                    stage=Stage.Requested;
                    Request();
                    return;
                }
                if (stage==Stage.Drained) reason="runner drained";
                else
                {
                    var result=Read();
                    if (result==Result.Waiting) return;
                    if (result==Result.Drained) { stage=Stage.Drained; return; }
                    reason="runner failed";
                }
            }
        }
        catch (Exception e) { reason="leave failed "+e.GetType().Name; }
        Finish(reason);
    }

    private void Finish(string reason)
    {
        stage=Stage.Done;
        Quit(reason);
    }
}
