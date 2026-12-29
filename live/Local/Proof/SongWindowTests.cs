using System;

namespace HillCrew.Local;

public static class SongWindowTests
{
    public static int Check()
    {
        int count=0;
        void Require(bool ok)
        {
            if (!ok) throw new InvalidOperationException("Premature or missing song evidence");
            count++;
        }
        void Reject(Action check)
        {
            try { check(); }
            catch (InvalidOperationException) { count++; return; }
            throw new InvalidOperationException("Accepted conflicting native deck evidence");
        }

        int reads=0;
        int Item(int i) { reads++; return i+1; }
        Require(TrialShuffle.Inspect(10,-1,Item).item==null);
        Require(TrialShuffle.Inspect(10,10,Item).item==null);
        Require(TrialShuffle.Inspect(0,0,Item).item==null);
        Require(TrialShuffle.Inspect(4097,1,Item).item==null && reads==0);
        Require(TrialShuffle.Inspect(10,9,Item).item==10 && reads==1);

        foreach (int basis in new[]{0,1})
        {
            var initial=new TrialStation(0,4+basis,4,10,true);
            var next=initial with {track=5+basis,index=5};
            SongWindow Fresh() => new(initial,100);
            var proof=Fresh();
            Require(!proof.Read(initial,false,100));
            Require(!proof.Read(null,true,150));
            // One unusable stock frame at key release must not produce
            // evidence until a fresh, consistent selection has settled.
            Require(!proof.Read(null,false,175));
            Require(!proof.Read(next,false,220));
            Require(!proof.Read(next,false,519));
            Require(proof.Read(next,false,520) && proof.Selected==next && proof.Incomplete==1);
            Require(!proof.Read(next with {index=-1},false,530));
            Require(!proof.Read(next,false,550));
            Require(proof.Read(next,false,850) && proof.Incomplete==2);
            Reject(()=>proof.Read(initial,false,875));
            Reject(()=>proof.Read(next with {track=6+basis,index=6},false,900));
            Reject(()=>Fresh().Read(next with {album=2},false,101));
            Reject(()=>Fresh().Read(next with {count=14},false,101));
            Reject(()=>Fresh().Read(next with {track=5+(1-basis)},false,101));
            Reject(()=>Fresh().Read(initial with {playing=false},false,101));
            Reject(()=>Fresh().Read(initial,false,99));
            var lost=Fresh();
            Require(!lost.Read(null,false,100));
            Reject(()=>lost.Read(null,false,401));
            Reject(()=>lost.Read(next,false,410));
            var idle=Fresh();
            Require(!idle.Read(initial,false,600) && idle.Selected==null);
            Reject(()=>new SongWindow(initial with {index=20},100));

            // The second passenger in a convoy had three incomplete
            // snapshots ~100 ms apart before the 300 ms guard fired.
            // No subsequent selection was observed in that failed run.
            SongWindow Convoy() => new(initial,100,true);
            var four=Convoy();
            foreach (long time in new long[]{100,200,300,385,424})
                Require(!four.Read(null,false,time) && four.Selected==null);
            Require(!four.Read(next,false,470) && four.Incomplete==5);
            Require(!four.Read(next,false,769));
            Require(four.Read(next,false,770) && four.Selected==next);
            Require(!four.Read(null,false,820));
            Reject(()=>four.Read(next,false,1121));
            var missing=Convoy();
            Require(!missing.Read(null,false,100));
            Reject(()=>missing.Read(null,false,1001));
            Reject(()=>missing.Read(next,false,1002));
            var split=initial with {index=6};
            var other=initial with {index=6,track=6+basis};
            // Observed 4/4 -> 10/10 with count 10. A matching numeric
            // shuffle item still cannot supply a valid catalogue position.
            var edge=initial with {index=10,track=10+basis};
            var shuffle=new TrialShuffle(10,3,4);
            var trace=new SongTrace(initial,100,()=>shuffle);
            var window=Fresh();
            bool Read(TrialStation? s,bool changing,long now) => trace.Read(window,s,changing,now);
            Require(!Read(null,true,110) && trace.invalid==0);
            shuffle=new TrialShuffle(10,4,10);
            Require(!Read(edge,false,125));
            Require(!Read(edge,false,425));
            Reject(()=>Read(edge,false,426));
            Require(window.Selected==null && window.Incomplete==2);
            Require(trace.initial.deck==initial && trace.initial.shuffle.Value.item==4);
            Require(trace.reads==4 && trace.changing==1 && trace.invalid==3);
            Require(trace.firstBad.Value.state=="at-count" && trace.firstBad.Value.ms==25);
            Require(trace.last==trace.lastBad && trace.lastBad.Value.ms==326 &&
                trace.last.Value.deck==edge && trace.last.Value.shuffle==shuffle);
            var missingTrace=new SongTrace(initial,90,()=>throw new InvalidOperationException());
            var captured=Convoy();
            Require(!missingTrace.Read(captured,null,false,101));
            Require(!missingTrace.Read(captured,split,false,102));
            Require(!missingTrace.Read(captured,other,false,402));
            Require(missingTrace.Read(captured,other,false,702) && captured.Selected==other);
            Require(missingTrace.firstBad.Value.state=="no-catalogue" && missingTrace.lastBad.Value.state=="split");
            Require(missingTrace.last.Value.state=="aligned" && missingTrace.last.Value.shuffle==null &&
                missingTrace.invalid==2 && missingTrace.initial.shuffle==null);
            var past=Convoy();
            var convoyTrace=new SongTrace(initial,90,()=>shuffle);
            Require(!convoyTrace.Read(past,edge,false,100) && !convoyTrace.Read(past,edge,false,1000) && past.Selected==null);
            Reject(()=>convoyTrace.Read(past,edge,false,1001));
            var clash=Convoy();
            var conflictTrace=new SongTrace(initial,90,()=>shuffle);
            Require(!conflictTrace.Read(clash,split,false,100));
            Reject(()=>conflictTrace.Read(clash,next,false,350));
            Require(clash.Selected==null && conflictTrace.firstBad.Value.deck==split &&
                conflictTrace.last.Value.deck==next);
            var numeric=Convoy();
            Require(!numeric.Read(split,false,100));
            Require(!numeric.Read(split,false,415) && numeric.Selected==null);
            Require(!numeric.Read(other,false,480));
            Require(numeric.Read(other,false,780) && numeric.Selected==other);
            Reject(()=>numeric.Read(next,false,790));
            foreach (var bad in new[]{initial,next,split with {album=2},split with {count=8},split with {index=7}})
            {
                var conflict=Convoy();
                Require(!conflict.Read(split,false,150));
                Reject(()=>conflict.Read(bad,false,455));
            }
        }
        return count;
    }
}
