using System;
using System.Collections.Generic;
using System.IO;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HillCrew.Local;

// One fixed operation per supervised command. The original wheel iterator
// drives Q and the installed arrow directions. The only modal input allowed
// here is the game's own unambiguous Escape binding. No submit, photo,
// camera setter, pause override, selection API or synthetic screen change.
internal sealed partial class RadioTrial
{
    private static readonly WheelItem[] ScreenOrder = {
        WheelItem.Camera,WheelItem.Camera,WheelItem.Map,WheelItem.Map,WheelItem.Compendium,WheelItem.Photo
    };
    private string screenRole,screenSubject;
    private int screenStep,checks,interruptions;
    private ScreenReading reading;
    private Vector3 priorOrigin,priorDirection;

    private sealed class ScreenReading
    {
        public int step {get;init;}
        public string action {get;init;}
        public string state {get;set;}
        public int observed {get;set;}
        public long neutralMs {get;set;}
        public long highlightMs {get;set;}
        public string exitKey {get;set;}
        public int cancels {get;set;}
        public int releases {get;set;}
        public bool shutter {get;set;}
        public float? originM {get;set;}
        public float? angle {get;set;}
        public string photoMap {get;set;}
        public bool photoExit {get;set;}
        public bool photoContext {get;set;}
    }

    private static RadioTrial ArmScreens(string command,string directory)
    {
        string role=Path.GetFileNameWithoutExtension(command);
        string subject=File.ReadAllText(Path.Combine(directory,"wheel-screens"));
        if(role is not ("Host" or "Guest") || subject is not ("Host" or "Guest") ||
            Path.GetFileName(command)!=role+".request") return null;
        return new RadioTrial(directory,false,false) { screenRole=role,screenSubject=subject };
    }

    private bool ScreenArmed() => screenRole==screenSubject &&
        File.ReadAllText(Path.Combine(dir,"mode.txt")).Trim()=="Controls" &&
        File.ReadAllText(Path.Combine(dir,"wheel-screens"))==screenRole &&
        !File.Exists(Path.Combine(dir,"radio")) && !File.Exists(Path.Combine(dir,"ignition"));

    private static bool PhotoContext(out string type,out bool capturing)
    {
        if(StockExercise.Top<StatePolaroidModeMenu>() is { } animal)
        {
            type=nameof(StatePolaroidModeMenu);
            capturing=animal.screenshotCoroutineIsStillRunning;
            return animal.uiContext!=null;
        }
        if(StockExercise.Top<StatePhotoModeMenu>() is { } photo)
        {
            type=nameof(StatePhotoModeMenu);
            capturing=photo.screenshotCoroutineIsStillRunning;
            return photo.photoModeMenuUIContext!=null;
        }
        type=null;
        capturing=false;
        return false;
    }

    // FieldProof may keep this one operator live during this exact native
    // screen. A tutorial, dialog or different user context cannot inherit it.
    internal bool ExpectedScreen(string state) =>
        screenRole!=null && screenRole==screenSubject && Busy && failure==null &&
        screenStep<ScreenOrder.Length && !string.IsNullOrEmpty(state) &&
        (reading.state==null || reading.state==state) && (ScreenOrder[screenStep] switch
        {
            WheelItem.Photo=>state is nameof(StatePhotoModeMenu) or nameof(StatePolaroidModeMenu),
            WheelItem.Compendium=>state==nameof(StateCompendiumMenu),
            _=>false
        });

    private bool InGame()
    {
        var maps=GameInput.GetActiveMaps();
        return StockExercise.Top<StateGame>()!=null && !session.Paused && !session.Picker.Open &&
            maps!=null && maps.Length>0 && maps[0]==GameInput.Map.UIWithCameraZoomAndOrbit &&
            GameInput.IsMapActive(GameInput.Map.UIWithCameraZoomAndOrbit);
    }

    internal bool BeginScreen()
    {
        if(screenRole==null || screenRole!=screenSubject || Busy || failure!=null || screenStep>=ScreenOrder.Length ||
            session?.Scripted!=true || session.Control(LocalButton.Menu)!="Q" || session.Control(LocalButton.Cancel)!="X" ||
            Live.Get(session,"self") is not CrewState state || state.Mode!=Mode.Walking || state.Home!=state.Current ||
            state.Home.Generation==0 || state.Player!=bus.Current.Me || !InGame() || session.MapOpen!=(screenStep==3) ||
            session.FirstPerson!=(screenStep!=1) || !Camera.main) return false;
        keyboard=UnityKey.Keyboard;
        actor=state;
        if(!CurrentActor()) return false;
        var choice=ScreenOrder[screenStep];
        priorOrigin=Camera.main.transform.position;
        priorDirection=Camera.main.transform.forward;
        reading=new ScreenReading { step=screenStep+1,action=choice.ToString() };
        deadline=Environment.TickCount64+4800;
        route=ScreenRoute(choice).GetEnumerator();
        if(choice==WheelItem.Photo) StartPhoto();
        return true;
    }

    // Sample from FieldProof, independently of the button iterator. At least
    // two samples must see the actual focused native context before closing.
    internal object Screens(GameSession active)
    {
        if(screenRole==null || !ReferenceEquals(session,active)) return null;
        if(failure!=null) SavePhoto();
        ++checks;
        if(screenRole!=screenSubject)
        {
            if(StockExercise.Top<StateGame>()==null || active.Paused || active.Picker.Open || active.MapOpen ||
                !GameInput.IsMapActive(GameInput.Map.Driving) || Live.Get(active,"self") is not CrewState {Mode:Mode.Driving})
                ++interruptions;
        }
        else if(Busy && failure==null && screenStep<ScreenOrder.Length)
        {
            var item=ScreenOrder[screenStep];
            if(item==WheelItem.Photo && StockExercise.Top<StateGame>()==null)
            {
                reading.photoContext=PhotoContext(out string type,out bool capturing);
                var shutter=GameInput.PlayerInputActions.m_PhotoMode_TakePhoto;
                reading.shutter|=capturing || shutter==null ||
                    shutter.IsPressed() || shutter.WasPerformedThisFrame();
                var maps=GameInput.GetActiveMaps();
                reading.photoMap=maps!=null && maps.Length>0 ? maps[0].ToString() : "";
                reading.photoExit=GameInput.PlayerInputActions.m_PhotoMode_ExitPhotoMode.enabled;
                var camera=Camera.main;
                if(reading.photoContext && ExpectedScreen(type) && camera!=null && camera.isActiveAndEnabled &&
                    (GameInput.IsMapActive(GameInput.Map.PhotoModeUI) || GameInput.IsMapActive(GameInput.Map.PhotoModeFreeCamera) ||
                        type==nameof(StatePolaroidModeMenu) && shutter?.enabled==true) && reading.photoExit)
                {
                    if(reading.observed==0)
                    {
                        photoFocus=Environment.TickCount64;
                        reading.originM=Vector3.Distance(priorOrigin,camera.transform.position);
                        reading.angle=Vector3.Angle(priorDirection,camera.transform.forward);
                    }
                    reading.state=type;
                    ++reading.observed;
                }
            }
            else if(item==WheelItem.Compendium && StockExercise.Top<StateCompendiumMenu>()?.contextUI!=null &&
                GameInput.PlayerInputActions.m_UI_Cancel.enabled)
            {
                reading.state=nameof(StateCompendiumMenu);
                ++reading.observed;
            }
        }
        return new { role=screenRole,subject=screenSubject,checks,interruptions,completed=screenStep,
            busy=Busy,failure,reading };
    }

    private static bool BoundToEscape(InputAction action)
    {
        if(action==null) return false;
        var controls=action.controls;
        for(int i=0;i<controls.Count;i++)
            if(Live.Same(controls[i],Keyboard.current.escapeKey)) return true;
        return false;
    }

    private bool OnScreen(WheelItem item) => item==WheelItem.Photo ?
        PhotoContext(out string actual,out _) && actual==reading.state :
        StockExercise.Top<StateCompendiumMenu>()?.contextUI!=null;

    // The first Camera choice mimics someone reading the menu. The second
    // still tests a quick selection. Never wait for a screenshot or commit
    // a different highlight if the observed state changes during the hold.
    private IEnumerable<string> ReadWheel(UnityKey q,UnityKey cancel,WheelItem item)
    {
        bool neutral=item==WheelItem.Neutral;
        long start=Environment.TickCount64;
        while (true)
        {
            bool wheel=q.Down && session.Picker.Page==PickerPage.Radial && !session.Paused &&
                StockExercise.Top<StateGame>()!=null;
            if (!wheel || session.Picker.Sector!=item || !NavigationTrial.Observed(session,item) ||
                Live.Get(session,"StockWheelVisible") is not true)
            {
                if (wheel && session.Control(LocalButton.Cancel)=="X")
                {
                    Press(cancel);
                    do { yield return "cancel changed wheel"; } while (!cancel.Down);
                }
                throw new WheelFailure("wheel changed while reading");
            }
            long elapsed=Environment.TickCount64-start;
            if (elapsed>=(neutral ? 220 : 150))
            {
                if (neutral) reading.neutralMs=elapsed;
                else reading.highlightMs=elapsed;
                yield break;
            }
            yield return neutral ? "read centre" : "read camera";
        }
    }

    private IEnumerable<string> ScreenRoute(WheelItem item)
    {
        foreach(var phase in Wheel(item,screenStep==0 && item==WheelItem.Camera)) yield return phase;
        if(item is WheelItem.Photo or WheelItem.Compendium)
        {
            long by=Environment.TickCount64+2000;
            while(!OnScreen(item) || reading.observed<2 ||
                item==WheelItem.Photo && Environment.TickCount64-photoFocus<360)
            {
                if(Environment.TickCount64>by) throw new WheelFailure(item+" screen unavailable");
                yield return "native "+item;
            }
            var actions=GameInput.PlayerInputActions;
            var cancel=item==WheelItem.Photo ? actions.m_PhotoMode_ExitPhotoMode : actions.m_UI_Cancel;
            if(!ExpectedScreen(reading.state) || !cancel.enabled || !BoundToEscape(cancel) || cancel.IsPressed() ||
                BoundToEscape(actions.m_UI_Submit) || BoundToEscape(actions.m_PhotoMode_TakePhoto) || reading.shutter ||
                (item==WheelItem.Photo && (!PhotoContext(out string actual,out bool capturing) || actual!=reading.state ||
                    capturing || actions.m_PhotoMode_TakePhoto.IsPressed() || actions.m_PhotoMode_TakePhoto.WasPerformedThisFrame())))
                throw new WheelFailure("no safe exit for "+item);
            var esc=new UnityKey(keyboard,"escapeKey");
            reading.exitKey="escapeKey";
            Press(esc);
            do { yield return "cancel "+item; } while(!esc.Down);
            ++reading.cancels;
            Release();
            do { yield return "cancel up"; } while(!esc.Up);
            ++reading.releases;
        }
        while(!InGame() || session.MapOpen!=(screenStep==2) || session.FirstPerson!=(screenStep!=0))
            yield return "restore "+item;
        if(reading.shutter || session.Picker.Open || GameInput.IsMapActive(GameInput.Map.PhotoModeUI) ||
            GameInput.IsMapActive(GameInput.Map.PhotoModeFreeCamera) || StateMapScreen.IsOpen ||
            Live.Get(Live.Get(keyboard,"anyKey"),"isPressed") is not false)
            throw new WheelFailure("input remained active");
        if(item==WheelItem.Photo)
        {
            long tail=Environment.TickCount64+150;
            while(Environment.TickCount64<tail) yield return "observe restored walking lens";
            SavePhoto();
        }
        ++screenStep;
    }
}
