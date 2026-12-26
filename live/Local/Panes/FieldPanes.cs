using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HillCrew.Local;

/// <summary>Keep both players ticking. Only the foreground copy owns the physical controls.</summary>
internal sealed class FieldPanes : IDisposable
{
    private readonly InputSettings.BackgroundBehavior onBlur;
    private readonly Action<string> log;
    private readonly PaneWindow window;
    private InputSettings settings;
    private InputSettings.BackgroundBehavior previous;
    private long recheck, arrangeAt;
    private int windowNumber;
    private bool disposed, applied, changedRun, changedInput, warned;

    public FieldPanes(bool host, Action<string> log, bool exercise = false)
    {
        // Explicit automated trials enqueue Unity-only keyboard events in both processes.
        // Interactive play always resets the devices in the inactive window.
        onBlur = exercise ? InputSettings.BackgroundBehavior.IgnoreFocus : InputSettings.BackgroundBehavior.ResetAndDisableAllDevices;
        this.log = log;
        window = new PaneWindow(host);
    }

    public bool Focused { get; private set; }
    public bool IsForeground() => !disposed && window.Foreground;
    public void SizeChanged()
    {
        applied = false;
        arrangeAt = Environment.TickCount64 + 1200;
    }

    public void Tick() => Update(Environment.TickCount64);

    internal void Update(long now)
    {
        if (disposed) return;
        Focused = false;
        try
        {
            // Unity can replace settings during startup. Only edit the running instance.
            if (now >= recheck)
            {
                recheck = now + 500;
                if (!Application.runInBackground)
                {
                    Application.runInBackground = true;
                    changedRun = true;
                }

                var active = InputSystem.settings;
                if (active != null)
                {
                    if (settings != active)
                    {
                        settings = active;
                        previous = active.backgroundBehavior;
                        changedInput = false;
                    }
                    if (active.backgroundBehavior != onBlur)
                    {
                        active.backgroundBehavior = onBlur;
                        changedInput = true;
                    }
                }

                if (window.Attach())
                {
                    // Wait out the initial resolution change, then leave personal sizing alone.
                    if (windowNumber != window.Generation)
                    {
                        windowNumber = window.Generation;
                        arrangeAt = now + 1500;
                        applied = false;
                    }
                    if (!applied && now >= arrangeAt && window.Arrange())
                    {
                        applied = true;
                        log("Arranged the game window. Click or Alt+Tab to switch.");
                    }
                }
            }
            Focused = Application.isFocused && window.Foreground;
        }
        catch (Exception e)
        {
            if (!warned) log("Local window setup unavailable: " + e.GetType().Name);
            warned = true;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Focused = false;
        try
        {
            if (changedInput && settings != null && settings == InputSystem.settings && settings.backgroundBehavior == onBlur)
                settings.backgroundBehavior = previous;
        }
        catch (Exception e) { log("Input settings no longer accessible: " + e.GetType().Name); }
        try
        {
            if (changedRun && Application.runInBackground) Application.runInBackground = false;
        }
        catch (Exception e) { log("Background state no longer accessible: " + e.GetType().Name); }
    }
}
