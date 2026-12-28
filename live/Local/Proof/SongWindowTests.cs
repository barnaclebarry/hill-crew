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
