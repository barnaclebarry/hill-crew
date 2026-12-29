using System;

namespace HillCrew.Local;

// The stock menu can publish the track index, number and playing flag on
// different updates. Record numeric catalogue positions only. Nothing here
// requests a second key press or changes the deck.
internal readonly record struct TrialStation(int album,int track,int index,int count,bool playing)
{
    internal bool Valid => album is >=0 and <=1023 && track is >=0 and <=4095 &&
        index>=0 && index<count && track-index is 0 or 1;
}

internal sealed class SongWindow
{
    private readonly TrialStation initial;
    private readonly bool convoy;
    private int? pendingIndex;
    private long prior, settledAt=-1, missingAt=-1;
    internal TrialStation? Selected { get; private set; }
    internal int Incomplete { get; private set; }

    internal SongWindow(TrialStation initial,long now,bool convoy=false)
    {
        if (!initial.Valid || initial.count<2 || now<0) throw new InvalidOperationException("initial deck");
        this.initial=initial;
        this.convoy=convoy;
        prior=now;
    }

    // Four clients can span several 100 ms observations before the first
    // complete stock selection. A split is never a confirmation. If either
    // numeric field has advanced, the complete deck must agree with it.
    private void ObserveSplit(TrialStation part)
    {
        if (part.album!=initial.album || part.count!=initial.count)
            throw new InvalidOperationException("catalogue changed");
        int basis=initial.track-initial.index;
        void Candidate(int index)
        {
            if (index<0 || index>=initial.count || index==initial.index) return;
            if (pendingIndex.HasValue && pendingIndex.Value!=index)
                throw new InvalidOperationException("conflicting split deck");
            pendingIndex=index;
        }
        Candidate(part.index);
        if (part.track is >=0 and <=4095) Candidate(part.track-basis);
    }

    // The surrounding wheel guard bounds the whole action and verifies
    // keyboard, menu, player, seat, truck and session identity on each step.
    internal bool Read(TrialStation? value,bool changing,long now)
    {
        if (now<prior) throw new InvalidOperationException("clock moved backwards");
        prior=now;
        if (changing)
        {
            settledAt=-1;
            return false;
        }
        // Only the initial settling window is longer in a four-client run.
        // The outer action deadline, stable 300 ms latch, post-selection
        // interruption budget and independent endpoint checks stay intact.
        bool first=convoy && !Selected.HasValue;
        int budget=first ? 900 : 300;
        if (value is not TrialStation s || !s.Valid)
        {
            if (missingAt<0) missingAt=now;
            if (now-missingAt>budget) throw new InvalidOperationException("incomplete deck");
            if (first && value.HasValue) ObserveSplit(value.Value);
            Incomplete++;
            settledAt=-1;
            return false;
        }
        if (missingAt>=0 && now-missingAt>budget) throw new InvalidOperationException("late deck");
        missingAt=-1;
        if (s.album!=initial.album || s.count!=initial.count || s.track-s.index!=initial.track-initial.index)
            throw new InvalidOperationException("catalogue changed");
        if (pendingIndex.HasValue && pendingIndex.Value!=s.index)
            throw new InvalidOperationException("unexpected selection after split");
        if (Selected==null && s==initial) return false;
        if (s.track==initial.track || (Selected.HasValue && Selected.Value!=s))
            throw new InvalidOperationException("unexpected selection");
        Selected=s;
        if (settledAt<0) settledAt=now;
        return now-settledAt>=300;
    }
}

// Private observer only. The shuffle cursor can be between entries. Never
// assume its value is a valid catalogue index or use it to resolve a choice.
internal readonly record struct TrialShuffle(int count,int cursor,int? item)
{
    internal static TrialShuffle Inspect(int count,int cursor,Func<int,int> read) =>
        new(count,cursor,cursor>=0 && cursor<count && count<=4096 ? read(cursor) : null);
}

internal sealed class SongTrace
{
    internal readonly record struct Reading(long ms,TrialStation? deck,string state,TrialShuffle? shuffle);
    public Reading initial {get;}
    public Reading? firstBad {get;private set;}
    public Reading? lastBad {get;private set;}
    public Reading? last {get;private set;}
    public int reads {get;private set;}
    public int changing {get;private set;}
    public int invalid {get;private set;}
    private readonly long start;
    private readonly Func<TrialShuffle?> inspect;

    internal SongTrace(TrialStation before,long now,Func<TrialShuffle?> inspect)
    {
        this.inspect=inspect;
        start=now;
        initial=new Reading(0,before,"initial",Shuffle());
    }

    private TrialShuffle? Shuffle()
    {
        try { return inspect(); }
        catch (Exception) { return null; } // Missing metadata cannot abort or confirm a selection.
    }

    // Evaluate the unchanged guard first, then observe the same read, even
    // when rejected. No second call to the native selection or deck getter.
    internal bool Read(SongWindow window,TrialStation? value,bool moving,long now)
    {
        bool settled=false;
        try { return settled=window.Read(value,moving,now); }
        finally { Observe(value,moving,now,settled); }
    }

    // Keep only the edges of a failure, even during a long four-player run.
    private void Observe(TrialStation? value,bool moving,long now,bool latched)
    {
        reads++;
        if (moving) { changing++; return; }
        var before=initial.deck.Value;
        string state=value is not TrialStation s ? "no-catalogue" :
            s.album!=before.album || s.count!=before.count ? "different-catalogue" :
            s.index==s.count && s.track-s.index==before.track-before.index ? "at-count" :
            s.index<0 || s.index>=s.count || s.track is <0 or >4095 ? "out-of-range" :
            s.track-s.index!=before.track-before.index ? "split" : "aligned";
        bool bad=state!="aligned";
        last=new Reading(now-start,value,state,bad || latched ? Shuffle() : null);
        if (!bad) return;
        invalid++;
        firstBad??=last;
        lastBad=last;
    }
}
