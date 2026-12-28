#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Host;

// Identifiers refer to this installation's own catalog. No sound, names,
// volume, mixer settings, shuffled lists or local paths cross the network.
internal readonly record struct Station(int Album,int Track,bool Playing)
{
    internal RadioChoice For(Truck truck,bool restart=false) => new(truck,Album,Track,Playing,restart);
    internal static Station From(RadioChoice choice) => new(choice.Album,choice.Track,choice.Playing);
}

internal readonly record struct Listening(Station Value,float Start,bool InMenu);
internal interface IRadioDeck
{
    bool Read(out Listening sample);
    bool Select(Station value,bool restart);
}

internal sealed class CabinRadio : IDisposable
{
    private readonly IRadioDeck deck;
    private readonly ICrew bus;
    private readonly List<IDisposable> listeners=new();
    private CrewState? seat;
    private Station? personal, awaiting;
    private Listening? heard;
    private RadioState? incoming;
    private bool seed, restoring, changed;
    private long retryAt,expires,menuUntil;
    internal uint LastSequence { get; private set; }
    internal int Published { get; private set; }
    internal int Confirmed { get; private set; }
    internal int Refused { get; private set; }
    internal Station? Playing => heard?.Value;
    internal Truck Occupied => seat?.Current ?? default;
    internal CabinRadio(ICrew bus,IRadioDeck? deck=null)
    {
        this.bus=bus;
        this.deck=deck ?? new NativeRadio();
        listeners.Add(bus.On<Frame>(Tick));
        listeners.Add(bus.On<Reset>(_=>Leave()));
        listeners.Add(bus.On<CrewState>(State));
        listeners.Add(bus.On<RadioState>(Receive));
        listeners.Add(bus.On<TruckLost>(t=>{if(Occupied==t.Truck) Leave();}));
        listeners.Add(bus.On<MemberLeft>(m=>{if(seat?.Player==m.Player || Occupied==m.Home) Leave();}));
    }

    private void State(CrewState next)
    {
        if(next.Player!=bus.Current.Me) return;
        if(next.Mode is not (Mode.Driving or Mode.Riding) || next.Current.Generation==0) { Leave();return; }
        if(seat?.Current==next.Current) { seat=next;return; }
        Leave();
        seat=next;
        seed=next.Mode==Mode.Driving;
        // Give the authority's existing cabin snapshot priority over pre-entry listening.
        retryAt=bus.Current.NowMs+250;
    }

    private void Receive(RadioState state)
    {
        if(seat==null || state.Value.Truck!=Occupied || state.Sequence==0 ||
            LastSequence!=0 && unchecked((int)(state.Sequence-LastSequence))<=0) return;
        LastSequence=state.Sequence;
        seed=false;
        incoming=state;
        awaiting=null;
        expires=bus.Current.NowMs+1800;
        retryAt=0;
    }

    private void Leave()
    {
        if(seat==null) return;
        seat=null;
        if(changed && personal is Station old)
        {
            try
            {
                if(deck.Read(out var now) && now.Value!=old && !deck.Select(old,false)) ++Refused;
            }
            catch(Exception) { ++Refused; }
        }
        personal=awaiting=null;
        incoming=null;
        heard=null;
        seed=changed=false;
        // The game may update its selection asynchronously after the command.
        restoring=true;
        retryAt=menuUntil=expires=0;
        LastSequence=0;
    }

    private void Tick(Frame frame)
    {
        if(seat==null || frame.NowMs<retryAt) return;
        retryAt=frame.NowMs+100;
        try
        {
            if(!deck.Read(out var now))
            {
                if(incoming!=null && frame.NowMs>expires) { incoming=null; ++Refused; }
                return;
            }
            if(now.InMenu) menuUntil=frame.NowMs+500;
            personal??=now.Value;
            if(incoming is RadioState item)
            {
                incoming=null;
                var target=Station.From(item.Value);
                var restart=item.Value.Restart && !item.Snapshot && item.Player!=frame.Me;
                if(frame.NowMs>expires || !restart && now.Value==target)
                {
                    if(now.Value==target) ++Confirmed; else ++Refused;
                }
                else if(deck.Select(target,restart))
                {
                    awaiting=target;
                    changed=true;
                }
                else ++Refused;
                heard=now;
                restoring=false;
                return;
            }
            if(awaiting is Station expected)
            {
                if(now.Value!=expected && frame.NowMs<expires) return;
                if(now.Value==expected) ++Confirmed; else ++Refused;
                awaiting=null;
                heard=now;
                return;
            }
            // Only the driver advances a shared shuffle automatically. An
            // occupant can still explicitly select a song or restart playback.
            bool explicitEdit=now.InMenu || menuUntil>frame.NowMs;
            bool restarted=!restoring && explicitEdit && heard is Listening before &&
                now.Value.Playing && before.Value==now.Value && now.Start>before.Start+.05f;
            bool edit=heard!=null && (now.Value!=heard.Value.Value || restarted);
            bool publish=seed || edit && (seat.Value.Mode==Mode.Driving || explicitEdit);
            heard=now;
            restoring=false;
            seed=false;
            if(!publish) return;
            // The stock deck starts after the first driving snapshot and may
            // advance on its own. Only a borrowed cabin mix needs restoring.
            if(edit && seat.Value.Mode==Mode.Riding) changed=true;
            ++Published;
            bus.Emit(now.Value.For(Occupied,restarted));
        }
        catch(Exception)
        {
            // A stale UI or invalid instance must never interrupt driving.
            ++Refused;
            incoming=null;
            awaiting=null;
            retryAt=frame.NowMs+1000;
        }
    }

    public void Dispose()
    {
        Leave();
        foreach(var item in listeners) item.Dispose();
        listeners.Clear();
    }
}

internal sealed class NativeRadio : IRadioDeck
{
    private object? manager;
    private int trackBase;
    private object? GetManager() => Live.Get(Live.TypeOf("Il2Cpp.InGameMusicManager"),"Instance");

    private static int Count(object? list) => (Live.Get(list,"Count") ?? Live.Get(list,"Length")) switch
    {
        int n=>n, long n when n is >=0 and <=int.MaxValue=>(int)n, _=>0
    };

    private static object? Entry(object? list,int index)
    {
        if(index<0 || index>=Count(list)) return null;
        if(list is System.Collections.IList local) return local[index];
        return Live.Call(list,"get_Item",index) ?? Live.Call(list,"get_Item",(long)index);
    }

    private static bool Catalog(object deck,int album,int index,out object? entry)
    {
        entry=Entry(Live.Get(deck,"albums"),album);
        return Live.Alive(entry) && index>=0 && index<Count(Live.Get(entry,"TrackNames"));
    }

    public bool Read(out Listening sample)
    {
        sample=default;
        var native=GetManager();
        if(!Live.Alive(native) || Live.Get(native,"CurrentAlbumIndex") is not int album ||
            Live.Get(native,"CurrentTrackNumber") is not int number || Live.Get(native,"currentTrackIx") is not int index ||
            Live.Get(native,"IsMusicOn") is not bool playing || Live.Get(native,"currentTrackStartTime") is not float start ||
            album is <0 or >1023 || number is <0 or >4095 || !float.IsFinite(start) || number-index is <0 or >1 ||
            !Catalog(native!,album,index,out var albumObject) || !Live.Same(albumObject,Live.Call(native,"GetCurrentAlbum"))) return false;
        manager=native;
        trackBase=number-index;
        var states=Live.TypeOf("Il2CppFunCore.Managers.GameStateManager");
        var top=Live.Call(states,"Initialised") is true ? Live.Call(Live.Get(states,"Instance"),"PeekState") : null;
        var music=Live.TypeOf("Il2Cpp.StateMusicMenu");
        var menu=music!=null && Live.Project(top,music)!=null;
        sample=new(new Station(album,number,playing),start,menu);
        return true;
    }

    public bool Select(Station value,bool restart)
    {
        var deck=GetManager();
        if(!Live.Alive(deck) || !Live.Same(manager,deck) || value.Album is <0 or >1023 ||
            value.Track is <0 or >4095 || !Catalog(deck!,value.Album,value.Track-trackBase,out _)) return false;
        bool different=Live.Get(deck,"CurrentAlbumIndex") is not int album || album!=value.Album ||
            Live.Get(deck,"CurrentTrackNumber") is not int number || number!=value.Track;
        if(different && !Live.Invoke(deck,"SelectAlbumAndTrack",out _,value.Album,value.Track)) return false;
        if(!different && restart && !Live.Invoke(deck,"RestartCurrentTrack",out _)) return false;
        if(Live.Get(deck,"IsMusicOn") is not bool playing) return false;
        return playing==value.Playing || Live.Invoke(deck,value.Playing ? "Play" : "Pause",out _);
    }
}
