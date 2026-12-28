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
    private long prior, settledAt=-1, missingAt=-1;
    internal TrialStation? Selected { get; private set; }
    internal int Incomplete { get; private set; }

    internal SongWindow(TrialStation initial,long now)
    {
        if (!initial.Valid || initial.count<2 || now<0) throw new InvalidOperationException("initial deck");
        this.initial=initial;
        prior=now;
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
        if (value is not TrialStation s || !s.Valid)
        {
            if (missingAt<0) missingAt=now;
            if (now-missingAt>300) throw new InvalidOperationException("incomplete deck");
            Incomplete++;
            settledAt=-1;
            return false;
        }
        if (missingAt>=0 && now-missingAt>300) throw new InvalidOperationException("late deck");
        missingAt=-1;
        if (s.album!=initial.album || s.count!=initial.count || s.track-s.index!=initial.track-initial.index)
            throw new InvalidOperationException("catalogue changed");
        if (Selected==null && s==initial) return false;
        if (s.track==initial.track || (Selected.HasValue && Selected.Value!=s))
            throw new InvalidOperationException("unexpected selection");
        Selected=s;
        if (settledAt<0) settledAt=now;
        return now-settledAt>=300;
    }
}
