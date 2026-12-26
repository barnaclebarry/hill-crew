using System;
using System.Linq;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Lab;

// A single game-local control. No OS keyboard, window focus or key remapping.
internal sealed class UnityKey
{
    private readonly object key;
    private readonly MethodInfo queue;
    private bool pending;
    internal static object Keyboard => Live.Get(Live.TypeOf("UnityEngine.InputSystem.Keyboard"),"current");
    internal bool Down => Live.Get(key,"isPressed") is true;
    internal bool Up => Live.Get(key,"isPressed") is false;

    internal UnityKey(object keyboard) : this(keyboard,"enterKey") {}

    internal UnityKey(object keyboard,string field)
    {
        if (Live.Get(keyboard,"added") is not true || Live.Get(keyboard,"enabled") is not true ||
            Live.Get(Live.Get(keyboard,"anyKey"),"isPressed") is not false)
            throw new InvalidOperationException();
        key=Live.Get(keyboard,field);
        if (!Up) throw new InvalidOperationException();
        queue=Live.TypeOf("UnityEngine.InputSystem.InputControlExtensions")
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name=="QueueValueChange" && m.IsGenericMethodDefinition &&
                m.GetGenericArguments().Length==1 && m.GetParameters().Length==3)
            .MakeGenericMethod(typeof(float));
        if (!queue.GetParameters()[0].ParameterType.IsInstanceOfType(key)) throw new MissingMemberException();
    }

    internal void Press()
    {
        if (pending || !Up) throw new InvalidOperationException();
        pending=true;
        queue.Invoke(null,new object[]{key,1f,-1d});
    }

    internal void Release()
    {
        if (!pending) return;
        queue.Invoke(null,new object[]{key,0f,-1d});
        pending=false;
    }

    // Exercise the actual mod keyboard bindings and ControlRouter, one event
    // per frame. Never parse key names from files or emit OS-level input.
    internal sealed class Chord
    {
        private readonly object keyboard;
        private readonly UnityKey ctrl, button;
        private int frame;
        internal bool Releasing => frame>=2;
        internal Chord(ActionKind action)
        {
            var name=action switch
            {
                ActionKind.Exit=>"eKey",
                ActionKind.Board=>"jKey",
                ActionKind.TakeHook=>"gKey",
                ActionKind.CancelHook=>"bKey",
                ActionKind.ReturnHome=>"homeKey",
                _=>throw new ArgumentOutOfRangeException(nameof(action))
            };
            keyboard=Keyboard;
            ctrl=new UnityKey(keyboard,"leftCtrlKey");
            button=new UnityKey(keyboard,name);
        }

        internal bool Tick()
        {
            if (!Live.Same(Keyboard,keyboard)) throw new InvalidOperationException();
            switch (frame++)
            {
                case 0: ctrl.Press(); break;
                case 1:
                    if (!ctrl.Down) throw new InvalidOperationException();
                    button.Press();
                    break;
                case 2:
                    if (!button.Down || !ctrl.Down) throw new InvalidOperationException();
                    button.Release();
                    break;
                case 3: ctrl.Release(); break;
                case 4:
                    if (!button.Up || !ctrl.Up) throw new InvalidOperationException();
                    return true;
                default: throw new InvalidOperationException();
            }
            return false;
        }

        internal void Release()
        {
            try { button.Release(); }
            finally { ctrl.Release(); }
        }
    }
}
