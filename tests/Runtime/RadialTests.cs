using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using States = Il2CppFunCore.Managers.GameStateManager;

namespace UnityEngine.InputSystem
{
    public partial class Keyboard
    {
        public Button upArrowKey=new(),downArrowKey=new(),leftArrowKey=new(),rightArrowKey=new(),mKey=new();
    }
}
namespace UnityEngine
{
    public static class Resources
    {
        public static object[] Wheel=Array.Empty<object>(), Maps=Array.Empty<object>();
        public static object[] FindObjectsOfTypeAll(Type type) => type==typeof(RadialMenu) ? Wheel :
            type==typeof(MapView) ? Maps : Array.Empty<object>();
    }
}
namespace Il2CppFunCore.Managers
{
    public sealed class GameStateManager
    {
        public static bool Initialised()=>true;
        public static readonly GameStateManager Instance=new();
        public object Top=new StateGame();
        public object PeekState()=>Top;
    }
}
namespace Il2Cpp
{
    public sealed class StateGame { }
    public sealed class StatePhotoModeMenu { }
    public sealed class StatePolaroidModeMenu { }
    public sealed class StateCompendiumMenu { }
    public sealed class StateMusicMenu { }
    public sealed class RadialMenu
    {
        public class Visual
        {
            public object gameObject=new { activeInHierarchy=true,activeSelf=true };
            public bool enabled=true,interactable=true,blocksRaycasts=true;
            public bool StyleParentDisabled;
            public bool IsInteractable()=>interactable && !StyleParentDisabled;
            public float alpha;
            public Color color=new(1,1,1,1);
        }
        public sealed class Item : Visual
        {
            public Visual selector=new(),icon=new();
            public object transform;
            public Item(float x,float y) => transform=new { localPosition=new Vector3(x,y,0) };
        }
        public sealed class Emitter
        {
            public object Event=new();
            public readonly List<object> Played=new();
            public void Play(bool skip,object setup) => Played.Add(Event);
        }
        public Emitter OpenCloseAudioEmitter=new(),SelectAudioEmitter=new(),ConfirmAudioEmitter=new();
        public object OpenEventRef=new(),CloseEventRef=new();
        public Visual canvasGroupToActivate=new(),canvasGroupToFade=new(),selectorHighlightImage=new();
        public int TweenReads;
        public object canvasGroupFadeTweenId
        {
            get { TweenReads++; throw new NullReferenceException("The native optional field is inaccessible."); }
        }
        public bool firstTimeRegistered=true,tutorialRestrictsMenuToWinch,isOpen;
        public bool isActiveAndEnabled=>isOpen;
        public object gameObject=new { activeInHierarchy=true };
        public object localPlayerCarWinchSystem,localPlayerVehicleInput;
        // Deliberately different from the fallback and from list order.
        public Item photoModeMenuItem=new(-1,1),compendiumItem=new(-1,0),winchMenuItem=new(0,-1),
            toolsMenuItem=new(0,1),musicMenuItem=new(1,0),openMapMenuItem=new(-1,-1),
            ignitionMenuItem=new(1,1),cameraModeMenuItem=new(1,-1);
        public Item[] radialMenuItemsTransforms=>new[] {winchMenuItem,toolsMenuItem,musicMenuItem,
            photoModeMenuItem,compendiumItem,openMapMenuItem,ignitionMenuItem,cameraModeMenuItem};
        public int Opens,Closes,Music,Journal,Photo;
        public bool DeclinePhoto,Polaroid;
        public void OpenRadialMenu() { Opens++; isOpen=true; }
        public void CloseRadialMenu(bool perform)
        {
            if(perform) throw new Exception("Vehicle must never submit a hovered action.");
            Closes++; isOpen=false;
        }
        public void PerformPhotoModeAction()
        {
            Photo++;
            if(!DeclinePhoto) States.Instance.Top=Polaroid ? new StatePolaroidModeMenu() : new StatePhotoModeMenu();
        }
        public void PerformCompendiumAction() { Journal++; States.Instance.Top=new StateCompendiumMenu(); }
        public void PerformMusicMenuAction() { Music++; States.Instance.Top=new StateMusicMenu(); }
    }
}

internal static partial class Program
{
    private static void RadialTests()
    {
        PhotoOriginTests();
        var home=Local.vehicleBase;
        var menu=new RadialMenu {localPlayerCarWinchSystem=home.winch,localPlayerVehicleInput=home.vehicleInput};
        var group=menu.canvasGroupToActivate;
        var content=menu.canvasGroupToFade;
        var toggle=menu.OpenCloseAudioEmitter;
        var idle=toggle.Event;
        var original=menu.musicMenuItem.icon.color;
        bool Closed() => !Session.Picker.Open && !menu.isOpen && group.alpha==0 && group.blocksRaycasts &&
            group.interactable && content.alpha==0 && content.interactable && content.blocksRaycasts &&
            menu.selectorHighlightImage.enabled && toggle.Event==idle &&
            original==menu.musicMenuItem.icon.color && GameInput.CurrentMap==GameInput.Map.UIWithCameraZoomAndOrbit;
        void Hold()
        {
            K.qKey.isPressed=true; Frame();
            Assert(Session.StockWheelVisible && group.alpha==1 && !group.blocksRaycasts && !group.interactable &&
                content.alpha==1 && !content.blocksRaycasts && !content.interactable &&
                !menu.isOpen && Session.Picker.Sector==WheelItem.Neutral &&
                Session.Picker.Order[0]==WheelItem.Tools && Session.Picker.Order[4]==WheelItem.Winch &&
                GameInput.CurrentMap==GameInput.Map.UIWithCameraZoomAndOrbit,"native canvas borrows visuals and actual order only");
        }
        void Release()
        {
            K.qKey.isPressed=K.upArrowKey.isPressed=K.rightArrowKey.isPressed=K.leftArrowKey.isPressed=
                K.downArrowKey.isPressed=K.wKey.isPressed=false;
            Frame();
        }
        Resources.Wheel=new object[]{menu};
        try
        {
            // On both stock routes every local selector had interactable=true,
            // StyleParentDisabled=true and IsInteractable()=false on open and close.
            foreach(var item in menu.radialMenuItemsTransforms) item.selector.StyleParentDisabled=true;
            Hold();
            Assert(!menu.musicMenuItem.selector.IsInteractable() &&
                Session.WheelAvailable(WheelItem.Music) && Session.WheelAvailable(WheelItem.Winch) &&
                Session.WheelAvailable(WheelItem.Camera),"parent canvas style cannot disable the registered wheel");
            Release();
            Assert(Closed() && menu.Opens==0 && toggle.Played.Count==0 && menu.TweenReads==0,
                "the idle panel restores with no stock action, audio mutation or tween access");
            Hold(); K.rightArrowKey.isPressed=true; Frame();
            Assert(Session.Picker.Sector==WheelItem.Music && original!=menu.musicMenuItem.icon.color &&
                menu.SelectAudioEmitter.Played.Count==0,"the stock icon follows input without invoking an emitter");
            Application.isFocused=false; Release(); Application.isFocused=true; Frame();
            Assert(Closed() && menu.Music==0,"focus loss cannot send a hovered action");
            foreach(bool removed in new[]{false,true})
            {
                Hold(); K.rightArrowKey.isPressed=true; Frame();
                try
                {
                    if(removed) K.added=false;
                    else K.enabled=false;
                    Frame();
                    Assert(Session.Paused && !Session.Picker.Open && group.alpha==0 && menu.Opens==0,
                        "a missing input device cancels the displayed choice without interpreting Q-up");
                }
                finally { K.added=K.enabled=true; }
                Frame(); Frame();
                Assert(Closed() && menu.Opens==0,"restoring the keyboard with Q still held does not reopen the wheel");
                Release();
                Assert(Closed() && menu.Music==0,"a late release cannot dispatch the interrupted menu");
            }
            Hold(); K.rightArrowKey.isPressed=true; Frame();
            K.xKey.isPressed=true; Frame();
            K.xKey.isPressed=false; Frame();
            K.rightArrowKey.isPressed=false; Frame(); Release();
            Assert(Closed() && menu.Music==0 && menu.Opens==0,
                "a trial that cannot verify the highlight cancels before releasing the direction and Q");
            Hold(); K.rightArrowKey.isPressed=true; Frame();
            menu.musicMenuItem.selector.interactable=false;
            Release();
            Assert(Closed() && menu.Opens==0,"native availability is rechecked at release");
            Hold(); K.rightArrowKey.isPressed=true; Frame();
            menu.musicMenuItem.selector.interactable=true;
            Release();
            Assert(Closed() && menu.Music==0,"previously disabled item requires a fresh choice");
            Hold(); K.rightArrowKey.isPressed=true; Frame();
            menu.localPlayerVehicleInput=new VehicleInput();
            Release();
            Assert(Closed() && menu.Opens==0,"another car cannot inherit the bound wheel");
            menu.localPlayerVehicleInput=home.vehicleInput;
            Hold(); K.rightArrowKey.isPressed=true; Frame(); Release();
            Assert(Closed() && menu.Music==1 && States.Instance.Top is StateMusicMenu,"one release opens the stock music screen");
            Frame(); States.Instance.Top=new StateGame();
            Hold(); K.leftArrowKey.isPressed=true; Frame(); Release();
            Assert(Closed() && menu.Journal==1 && States.Instance.Top is StateCompendiumMenu,"left opens the installed journal");
            Frame(); States.Instance.Top=new StateGame();
            Hold(); K.leftArrowKey.isPressed=K.upArrowKey.isPressed=true; Frame(); Release();
            Assert(Closed() && menu.Photo==1 && States.Instance.Top is StatePhotoModeMenu && menu.Opens==3 &&
                menu.Closes==3,"diagonal photo hands off exactly once and never submits the parked selection");
            Frame(); States.Instance.Top=new StateGame();
            var first=Session.FirstPerson;
            Hold(); K.rightArrowKey.isPressed=K.downArrowKey.isPressed=true; Frame(); Release(); Frame();
            Assert(Closed() && Session.FirstPerson!=first && menu.Opens==3,"camera choice targets only the walking view");
            Plain(K.bKey);
            Plain(K.cKey);
            Assert(Session.Crouched,"C accepted on a supported walking surface before the menu opens");
            Hold(); K.wKey.isPressed=true; Frame(); Release();
            Assert(Session.Picker.Page==PickerPage.Sockets && group.alpha==0 && Session.Crouched &&
                Session.InteractionEye(default).Y==1.06f,"W still opens Winch from crouched eyes across the installed order");
            Plain(K.xKey);
            Assert(Closed() && Session.Crouched,"leaving the picker preserves the accepted crouch");
            Plain(K.cKey);
            for(int i=0;i<12;i++) Frame(); // allow the full .22 s standing clearance sweep
            Assert(!Session.Crouched,"C remains available after leaving the picker");
            group.alpha=.3f;
            K.qKey.isPressed=true; Frame();
            string Issue() => Live.Get(Live.Get(Session,"installed"),"SurfaceIssue") as string;
            Assert(!Session.StockWheelVisible && group.alpha==.3f && Session.Picker.Open && Issue()=="fade",
                "an active stock fade keeps its own canvas and falls back to labels");
            Release();
            group.alpha=0;
            content.alpha=.3f;
            K.qKey.isPressed=true; Frame();
            Assert(!Session.StockWheelVisible && group.alpha==0 && content.alpha==.3f && Issue()=="fade" &&
                group.blocksRaycasts && group.interactable,"the icon fade cannot leave a ring without actions");
            Release();
            content.alpha=0;
            content.enabled=false;
            K.qKey.isPressed=true; Frame();
            Assert(!Session.StockWheelVisible && Issue()=="parent" && content.alpha==0 && group.alpha==0,
                "an inactive content layer uses the labeled wheel");
            Release();
            content.enabled=true;
            menu.canvasGroupToFade=null;
            K.qKey.isPressed=true; Frame();
            Assert(!Session.StockWheelVisible && Issue()=="canvas" && group.alpha==0,
                "missing content never exposes an unlabelled backdrop");
            Release();
            menu.canvasGroupToFade=content;
            Hold();
            content.alpha=.6f;
            Release();
            Assert(content.alpha==.6f && content.interactable && content.blocksRaycasts && group.alpha==0,
                "release respects an intervening native opacity change");
            content.alpha=0;
            group.interactable=false;
            K.qKey.isPressed=true; Frame();
            Assert(!Session.StockWheelVisible && group.alpha==0 && group.blocksRaycasts && !group.interactable &&
                Issue()=="parent","an unexpected panel state is left untouched");
            Release();
            group.interactable=true;
            menu.musicMenuItem.icon.enabled=false;
            K.qKey.isPressed=true; Frame();
            Assert(!Session.StockWheelVisible && group.alpha==0 && group.blocksRaycasts && group.interactable &&
                content.alpha==0 && content.interactable && content.blocksRaycasts &&
                menu.selectorHighlightImage.enabled && Issue()=="icon Music",
                "a missing visual restores the borrowed canvas and identifies the unpainted sector");
            Release();
            menu.musicMenuItem.icon.enabled=true;
            Assert(menu.TweenReads==0 && toggle.Played.Count==0 && menu.SelectAudioEmitter.Played.Count==0 &&
                menu.ConfirmAudioEmitter.Played.Count==0,"no native optional access, selection or confirmation audio calls");

            // Test the key edges that surround a native screen handoff. Closing
            // it while the original key is down must not submit a second action.
            int opens=menu.Opens,journals=menu.Journal;
            K.leftArrowKey.isPressed=true; Frame(); Hold(); Frame();
            Assert(Session.Picker.Sector==WheelItem.Neutral,"a direction held before opening cannot select a journal");
            Release();
            Hold(); K.leftArrowKey.isPressed=true; Frame();
            K.xKey.isPressed=true; Release(); K.xKey.isPressed=false; Frame();
            Assert(Closed() && menu.Opens==opens,"X on the Q release frame cancels the highlighted action");
            Hold(); K.leftArrowKey.isPressed=true; Frame();
            K.leftCtrlKey.isPressed=true; Frame(); K.leftCtrlKey.isPressed=false; Release();
            Assert(Closed() && menu.Opens==opens,"switching to a Ctrl chord cancels a pending native action");
            menu.tutorialRestrictsMenuToWinch=true;
            Hold(); K.leftArrowKey.isPressed=true; Frame();
            Assert(Session.WheelAvailable(WheelItem.Winch) && !Session.WheelAvailable(WheelItem.Tools) &&
                !Session.WheelAvailable(WheelItem.Compendium) && !Session.WheelAvailable(WheelItem.Photo),
                "stock winch-only tutorial restriction survives the scoped wheel");
            Release();
            menu.tutorialRestrictsMenuToWinch=false;
            Assert(Closed() && menu.Opens==opens,"disabled journal cannot open the native wheel");
            Hold(); K.leftArrowKey.isPressed=true; Frame();
            K.eKey.isPressed=true; Frame();
            Assert(Closed() && States.Instance.Top is StateCompendiumMenu && menu.Journal==journals+1,
                "fresh E opens the chosen journal while Q is held");
            Frame(); States.Instance.Top=new StateGame(); Frame(); Frame();
            Release(); K.eKey.isPressed=false; Frame();
            Assert(Closed() && States.Instance.Top is StateGame && menu.Journal==journals+1 &&
                menu.Opens==opens+1 && menu.Closes==menu.Opens,
                "held E, the restored gameplay frame and later Q release never resubmit");
            Resources.Wheel=Array.Empty<object>();
            K.qKey.isPressed=true; Frame();
            K.leftArrowKey.isPressed=K.upArrowKey.isPressed=true; Frame();
            Assert(!Session.StockWheelVisible && Session.Picker.Sector==WheelItem.Compendium &&
                !Session.WheelAvailable(WheelItem.Compendium) && !Session.WheelAvailable(WheelItem.Photo) &&
                !Session.WheelAvailable(WheelItem.Music),"fallback labels never invent a missing game screen");
            Release();
            Assert(Closed() && menu.Opens==opens+1,"missing menu cannot reuse an earlier bound screen");
            Resources.Wheel=new object[]{menu,menu};
            K.qKey.isPressed=true; Frame();
            Assert(!Session.StockWheelVisible && group.alpha==0 && !Session.WheelAvailable(WheelItem.Music),
                "ambiguous wheel cannot operate either native menu");
            Release();
            // A visible Photo icon can still be refused by the game's mode.
            // No repeated dispatch, fabricated camera or permanent success UI.
            Resources.Wheel=new object[]{menu};
            menu.Polaroid=true;
            int priorPhoto=menu.Photo;
            Hold(); K.leftArrowKey.isPressed=K.upArrowKey.isPressed=true; Frame(); Release(); Frame();
            Assert(Closed() && States.Instance.Top is StatePolaroidModeMenu && menu.Photo==priorPhoto+1 &&
                Live.Get(Session,"expectedScreen")==null,"co-op Photo recognizes the stock Polaroid screen");
            for(int frame=0;frame<80;frame++) Frame();
            Assert(menu.Photo==priorPhoto+1 && Live.Get(Session,"notice") as string!="The game did not open that screen.",
                "an open Polaroid menu does not time out or resubmit Photo");
            States.Instance.Top=new StateGame(); Frame();
            menu.Polaroid=false;
            menu.DeclinePhoto=true;
            int calls=menu.Photo;
            Hold(); K.leftArrowKey.isPressed=K.upArrowKey.isPressed=true; Frame(); Release();
            Assert(Closed() && States.Instance.Top is StateGame && menu.Photo==calls+1 &&
                Live.Get(Session,"expectedScreen") as string=="StatePhotoModeMenu",
                "a native Photo request still needs actual screen entry");
            for(int frame=0;frame<80;frame++) Frame();
            Assert(Closed() && Session.FirstPerson==first && States.Instance.Top is StateGame &&
                menu.Photo==calls+1 && menu.Opens==menu.Closes && Live.Get(Session,"expectedScreen")==null &&
                Live.Get(Session,"notice") as string=="The game did not open that screen.",
                "a native refusal times out once and leaves the player in the original view");
        }
        finally
        {
            States.Instance.Top=new StateGame();
            Resources.Wheel=Array.Empty<object>();
            Application.isFocused=true;
            K.eKey.isPressed=K.xKey.isPressed=K.leftCtrlKey.isPressed=false;
            K.qKey.isPressed=K.upArrowKey.isPressed=K.rightArrowKey.isPressed=K.leftArrowKey.isPressed=
                K.downArrowKey.isPressed=K.wKey.isPressed=false;
        }
    }
}
