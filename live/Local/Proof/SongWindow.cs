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
