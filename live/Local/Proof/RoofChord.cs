using System;
using HillCrew.Host;
using Unity.Collections;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace HillCrew.Local;

// The supervised diagonal approach can be shorter than the distance covered
// between two keyboard updates. Queue the same physical W + Space chord in
// one game-local event, retaining the device state of every unrelated key.
internal sealed class RoofChord
{
    private readonly Keyboard device;
    private bool pending;

    internal RoofChord(Keyboard source)
    {
        if (source==null || !source.added || !source.enabled || source.anyKey.isPressed ||
            source.wKey.isPressed || source.spaceKey.isPressed) throw new InvalidOperationException();
        device=source;
    }

    private void Send(float value)
    {
        var state=StateEvent.From(device,out var ev,Allocator.Temp);
        try
        {
            if (!ev.valid || ev.deviceId!=device.deviceId) throw new InvalidOperationException();
            InputControlExtensions.WriteValueIntoEvent<float>(device.wKey,value,ev);
            InputControlExtensions.WriteValueIntoEvent<float>(device.spaceKey,value,ev);
            InputSystem.QueueEvent(ev);
            pending=value>0;
        }
        finally { state.Dispose(); }
    }

    internal void Press()
    {
        if (pending || !Live.Same(device,Keyboard.current) || !device.added || !device.enabled ||
            device.anyKey.isPressed || device.wKey.isPressed || device.spaceKey.isPressed ||
            !RoofTrial.CanVault) throw new InvalidOperationException();
        Send(1);
    }

    internal void Release()
    {
        if (!pending) return;
        if (device.added) Send(0);
        pending=false;
    }
}
