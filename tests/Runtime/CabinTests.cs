using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppFusion;

namespace Il2Cpp
{
    // Deliberately numeric, no song titles, waveforms or outside audio.
    public sealed class InGameMusicManager
    {
        public static InGameMusicManager Instance;
        public sealed class FixtureAlbum { public string[] TrackNames=new string[4]; }
        public FixtureAlbum[] albums={new(),new()};
        public int CurrentAlbumIndex,CurrentTrackNumber,currentTrackIx,Basis=1;
        public bool IsMusicOn;
        public float currentTrackStartTime=0;
        public int Plays,Pauses,Restarts,Changes;
        public float LocalVolume=.23f;
        public bool PersonalMute=true;
        public FixtureAlbum GetCurrentAlbum()=>albums[CurrentAlbumIndex];
        public void SelectAlbumAndTrack(int a,int n)
        {
            if(a<0 || a>=albums.Length || n<Basis || n>=albums[a].TrackNames.Length+Basis)
                throw new InvalidOperationException("Bad catalog index.");
            CurrentAlbumIndex=a;
            CurrentTrackNumber=n;
            currentTrackIx=n-Basis;
            currentTrackStartTime+=1;
            ++Changes;
        }
        public void Play() { IsMusicOn=true; ++Plays; }
        public void Pause() { IsMusicOn=false; ++Pauses; }
        public void RestartCurrentTrack() { currentTrackStartTime+=1; ++Restarts; }
    }
}

internal static class CabinTests
{
    private static readonly Truck Home=new(10,1),Friend=new(11,1);
    public static int Run()
    {
        int count=0;
        void Require(bool ok,string action) { if(!ok) throw new Exception("Cabin: "+action);++count; }
        var prior=InGameMusicManager.Instance;
        var screens=Il2CppFunCore.Managers.GameStateManager.Instance;
        var original=screens.Top;
        var game=OverlandNetworkRunner.Instance;
        try
        {
            foreach(int basis in new[]{0,1})
            foreach(bool host in new[]{false,true})
            foreach(bool driving in new[]{false,true})
            {
                var deck=InGameMusicManager.Instance=new InGameMusicManager{Basis=basis,CurrentTrackNumber=basis};
                using var bus=new CrewBus(new(1,1,host,0,.02f));
                using var radio=new CabinRadio(bus);
                var entries=new List<RadioChoice>();
                using var observer=bus.On<RadioChoice>(entries.Add);
                var key=driving ? Home:Friend;
                var seat=new CrewState(1,driving ? Mode.Driving : Mode.Riding,Home,key,driving ? 0:1,default);
                void Next(int ms=120)=>bus.Advance(bus.Current with {NowMs=bus.Current.NowMs+ms});
                void Order(int n,Truck truck,int album,int track,bool play,bool restart=false,bool snap=false,int who=2) =>
                    bus.Emit(new RadioState(who,(uint)n,new(truck,album,track,play,restart),snap));
                screens.Top=new StateGame();
                bus.Emit(seat);
                Next(300);
                Require(entries.Count==(driving?1:0) && deck.Changes==0,"only driver seeds a new cabin");
                entries.Clear();
                Order(1,key,1,basis+2,true,true,true);
                Next();Next();
                Require(deck.Changes==1 && deck.Plays==1 && deck.Restarts==0 && entries.Count==0 &&
                    radio.Confirmed==1 && deck.CurrentTrackNumber==basis+2,"late snapshot selects, plays and never restarts");
                Order(2,key,1,basis+2,true,true);
                Order(2,key,1,basis+2,true,true);
                Next();Next();
                Require(deck.Restarts==1 && entries.Count==0,"ordered restart without echo");
                Order(1,key,1,basis,false);
                Order(3,key with {Generation=2},0,basis,false);
                Next();
                Require(deck.IsMusicOn && deck.Changes==1,"stale sequence and replacement truck ignored");
                Order(4,key,0,basis,true);
                Order(5,key,1,basis+1,false);
                Next();Next();
                Require(deck.CurrentAlbumIndex==1 && deck.CurrentTrackNumber==basis+1 && deck.Pauses==1 &&
                    deck.Changes==2 && entries.Count==0,"same frame uses the last confirmed selection");
                Order(6,key,2,basis,true);
                Next();
                Order(7,key,1,basis+4,true);
                Next();
                Require(deck.Changes==2 && radio.Refused==2 && !deck.IsMusicOn,"absent album and track fail locally");
                screens.Top=new StateMusicMenu();
                deck.SelectAlbumAndTrack(0,basis+1);
                deck.Play();
                Next();
                Require(entries.Count==1 && entries[0]==new RadioChoice(key,0,basis+1,true,false),
                    "either seat can select and play using the real menu context");
                deck.RestartCurrentTrack();
                Next();
                Require(entries.Count==2 && entries[1].Restart,"same track restart from music menu");
                Order(8,key,0,basis+1,true,true,false,1);
                Next(); Next();
                Require(deck.Restarts==2 && entries.Count==2,"sender does not restart twice");
                screens.Top=new StateGame();
                bus.Emit(seat with {Mode=Mode.Walking,Current=default,Seat=-1});
                Order(9,key,0,basis+3,true);
                Next();
                Require(deck.CurrentTrackNumber==basis && deck.CurrentAlbumIndex==0 && !deck.IsMusicOn &&
                    deck.PersonalMute && deck.LocalVolume==.23f,"exit restores personal listening and preserves mixer");
                bus.Emit(seat);
                Order(10,key,1,basis+3,true,false,true);
                Next();Next();
                Require(deck.IsMusicOn && deck.CurrentTrackNumber==basis+3 && entries.Count==2,
                    "reentry consumes snapshot ahead of personal seed");
                bus.Emit(new TruckLost(key));
                Next();
                Require(radio.Occupied==default && !deck.IsMusicOn,"vehicle loss clears listening");
            }
            // On Emerald Lake the driver's own radio finished loading after
            // the first snapshot. Leaving then restored a paused startup track.
            foreach (bool localHost in new[]{true,false})
            {
                using var bus=new CrewBus(new(1,1,localHost,0,.02f));
                var deck=InGameMusicManager.Instance=new InGameMusicManager{CurrentTrackNumber=2,currentTrackIx=2};
                using var radio=new CabinRadio(bus);
                var start=new CrewState(1,Mode.Driving,Home,Home,0,default);
                bus.Emit(start);
                void Tick(int t)=>bus.Advance(bus.Current with {NowMs=t});
                Tick(300);
                deck.SelectAlbumAndTrack(0,3);
                deck.Play();
                Tick(500);
                bus.Emit(new RadioState(1,2,new(Home,0,3,true,false),false));
                Tick(600);
                bus.Emit(start with {Mode=Mode.Walking,Current=default,Seat=-1});
                Require(deck.IsMusicOn && deck.CurrentTrackNumber==3 && deck.Pauses==0 && deck.Changes==1,
                    "driver exit must not rewind the stock startup transition");
                bus.Emit(start with {Mode=Mode.Riding,Current=Friend,Seat=1});
                bus.Emit(new RadioState(2,5,new(Friend,1,1,true,false),true));
                Tick(800);Tick(950);
                Require(deck.IsMusicOn && deck.CurrentAlbumIndex==1 && deck.CurrentTrackNumber==1,
                    "passenger follows the occupied truck");
                bus.Emit(start with {Mode=Mode.Walking,Current=default,Seat=-1});
                Require(deck.IsMusicOn && deck.CurrentAlbumIndex==0 && deck.CurrentTrackNumber==3,
                    "leaving restores music heard directly before boarding");
            }
            OverlandNetworkRunner.Instance=new OverlandNetworkRunner();
            using var session=new CrewBus(new(1,1,true,0,.02f));
            var player=new FusionPlayer { Object=new NetworkObject() };
            var vehicle=player.vehicleBase;
            vehicle.winch.fusionPlayer=player;
            vehicle.winch.vehicleInput=vehicle.vehicleInput;
            var engine=vehicle.Ignition=new CarIgnition{Object=player.Object};
            session.Track(Home,vehicle);
            using var starter=new TruckIgnition(session);
            var observations=new List<EngineReading>();
            using var observe=session.On<EngineReading>(observations.Add);
            var homeView=new TruckView(Home,1,default,0);
            session.Emit(homeView);
            session.Emit(homeView);
            Require(observations.Count==1 && starter.Label(Home)=="off","one native authority sample");
            void Key(uint sequence)=>session.Emit(new IgnitionAccepted(2,sequence,Home));
            Key(1);Key(1);Key(2);
            Require(starter.Waiting && vehicle.vehicleInput.Toggles==1 && starter.Confirmed==0,"no double toggle");
            engine.IsEngineStarting=true;
            session.Advance(session.Current with {NowMs=240});
            Require(starter.Waiting && starter.Confirmed==0,"cranking is not a start");
            engine.IsEngineStarting=false;
            engine.IsEngineStarted=true;
            session.Advance(session.Current with {NowMs=360});
            Require(!starter.Waiting && starter.Confirmed==1,"engine confirmation from actual component");
            session.Emit(homeView);
            Require(observations.Count==2 && starter.Label(Home)=="running" && starter.Find(10)?.Started==true,
                "authority samples changed before idle refresh");
            using(var guest=new CrewBus(new(1,1,false,60000,.02f)))
            {
                var proxy=new FusionPlayer { Object=new NetworkObject {HasStateAuthority=false} };
                var copy=proxy.vehicleBase;
                copy.winch.fusionPlayer=proxy;
                copy.winch.vehicleInput=copy.vehicleInput;
                copy.Ignition=new CarIgnition{Object=proxy.Object, IsEngineStarted=true};
                guest.Track(Home,copy);
                using var input=new TruckIgnition(guest);
                guest.Emit(homeView);
                Require(input.Label(Home)==null,"client cannot declare its own motor state");
                guest.Emit(observations[1]);
                guest.Emit(new IgnitionAccepted(2,1,Home));
                Require(input.Waiting && input.Sent==1,"fresh host reading enables the normal input-owner command");
                guest.Advance(guest.Current with {NowMs=60200});
                Require(input.Waiting && input.Confirmed==0,"no confirmation from input alone");
                // Live Guest kept its old bit even when the Host and RPM had switched off.
                guest.Emit(new EngineReading(Home,3,false,false));
                guest.Emit(observations[1]);
                guest.Advance(guest.Current with {NowMs=60400});
                Require(input.Label(Home)=="off" && !input.Waiting && input.Confirmed==1 && copy.Ignition.IsEngineStarted && copy.vehicleInput.Toggles==1,
                    "host state confirms shutdown and labels Q without engine writes");
                guest.Emit(new EngineReading(Home,4,false,true));
                Require(input.Label(Home)=="starting","render authoritative cranking state");
                guest.Emit(new EngineReading(Home,5,true,false));
                guest.Advance(guest.Current with {NowMs=62200});
                guest.Emit(new IgnitionAccepted(2,2,Home));
                Require(input.Label(Home)==null && input.Sent==1 && input.Refused==1,"stale readback cannot toggle");
                guest.Emit(new EngineReading(Home,6,false,false));
                guest.Forget(Home);
                guest.Track(Home,copy);
                Require(input.Find(Home.NetworkId)==null,"truck retirement clears remote observation");
                Require(copy.vehicleInput.Toggles==1,"one guest button pulse through the whole test");
            }
            // Idling engines must not crowd out sprinting players. A state
            // transition still propagates at the very next sample.
            for (int i=1; i<=7; ++i)
            {
                session.Advance(session.Current with {NowMs=360+125*i});
                session.Emit(homeView);
                Require(observations.Count==2 && starter.Label(Home)=="running","suppress redundant ignition traffic");
            }
            session.Advance(session.Current with {NowMs=1360});
            session.Emit(homeView);
            Require(observations.Count==3 && observations[2].Started && observations[2].Serial>observations[1].Serial,
                "refresh idle engine once before observer expiration");
            Key(3);
            session.Advance(session.Current with {NowMs=session.Current.NowMs+6001});
            Require(!starter.Waiting && starter.Confirmed==1 && vehicle.vehicleInput.Toggles==2,"no retry on timeout");
            engine.IsEngineStarted=false;
            engine.EngineStartBlocked=true;
            Key(4);
            engine.EngineStartBlocked=false;
            player.Object.HasInputAuthority=false;
            Key(5);
            player.Object.HasInputAuthority=true;
            player.Object.Runner.IsResimulation=true;
            Key(6);
            player.Object.Runner.IsResimulation=false;
            engine.Object=new NetworkObject();
            Key(7);
            Require(vehicle.vehicleInput.Toggles==2 && starter.Refused==6,"blocked, wrong authority, rollback and stale engine ignored");
        }
        finally { InGameMusicManager.Instance=prior; screens.Top=original; OverlandNetworkRunner.Instance=game; }
        return count;
    }

}
