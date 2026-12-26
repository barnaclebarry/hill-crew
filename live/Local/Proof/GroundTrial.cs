using System;
using HillCrew.Host;
using HillCrew.Lab;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Opt-in refusal exercise shared by solo and walking users. Observe the game's
// own checks, never invoke one or change its result. Queue only game-local UI
// input. A valid, absent, stale or uncertain candidate goes straight to Cancel.
internal sealed class GroundTrial : IDisposable
{
    private readonly StockTrace trace;
    private StatePortableWinchAnchorPositioning screen;
    private Mouse mouse;
    private UnityKey submit;
    private Vector2 start, aim;
    private Vector3 point, blocked;
    private int pass, seen, frame, controls, checkFrame = -1;
    private long moved, pressed;
    private bool queued, released;
    private uint item;
    public string Outcome { get; private set; } = "UNRUN";

    public GroundTrial(StockTrace trace) => this.trace = trace;
    public bool Active => screen != null;
    private string Reason => seen > 0 ? "HasObstacleClearance" : null;
    public object Report => new { outcome = Outcome, item, reason = Reason, seen, controls, point = At(point), pass,
        aimed = moved != 0, submitted = pressed != 0 };
    private static StatePortableWinchAnchorPositioning Preview => StockExercise.Top<StatePortableWinchAnchorPositioning>();

    internal void Begin()
    {
        if (item != 0 || Preview == null || !trace.Complete || trace.Charges != 0 || trace.Placements != 0)
            throw new InvalidOperationException("Unexpected starting preview.");
        screen = Preview;
        item = screen.consumableItemId;
        if (item == 0 || AnchorItem() != item) throw new InvalidOperationException("Unknown item.");
        mouse = Mouse.current;
        var action = GameInput.PlayerInputActions.m_UI_Point;
        trace.Record("pointer", new { present = mouse != null, enabled = mouse?.enabled, bound = action?.enabled });
        if (mouse == null || !mouse.added || !mouse.enabled || action == null || !action.enabled) return;
        var bindings = action.controls;
        for (int i = 0; i < bindings.Count; i++)
            if (Live.Same(bindings[i], mouse.position)) { start = mouse.position.ReadValue(); queued = true; break; }
    }

    // Stock leaves the world hit intact but clears the placement candidate
    // after a failed obstacle check. Zero alone is never evidence of refusal.
    private bool SameCursor(StateTerrainObjectPlacement state, Vector3 p) =>
        Active && Live.Same(screen, state) && state.consumableItemId == item && state.cursorWithinViewport &&
        state.HasCursorHit && Vector3.Distance(state.CursorWorldPosition, p) <= .05f &&
        state.candidatePoint.sqrMagnitude == 0f;

    internal void Clearance(StateTerrainObjectPlacement state, Vector3 p, bool ok)
    {
        if (!Active || pressed != 0 || !Live.Same(screen, state)) return;
        checkFrame = ok ? -1 : Time.frameCount;
        blocked = p;
    }

    internal void Validated(StatePortableWinchAnchorPositioning state)
    {
        if (!Active || pressed != 0 || !Live.Same(screen, state)) return;
        int now = Time.frameCount;
        if (checkFrame != now || !SameCursor(state, blocked)) { seen = 0; return; }
        if (Vector3.Distance(point, blocked) > .03f || now - frame > 1) seen = 0;
        if (frame != now) seen++;
        frame = now;
        point = blocked;
    }

    internal void Confirm(StateTerrainObjectPlacement state)
    {
        if (Active && pressed != 0 && SameCursor(state, point)) controls++;
    }

    public bool Tick()
    {
        if (!Active || !Live.Same(Preview, screen) || item != screen.consumableItemId ||
            !trace.Complete || trace.Charges != 0 || trace.Placements != 0)
            throw new InvalidOperationException("Preview, inventory or placement changed.");
        long now = Environment.TickCount64;
        if (pressed != 0)
        {
            if (!released && now >= pressed + 125)
            {
                if (!submit.Down) throw new InvalidOperationException("Submit was missed.");
                submit.Release();
                released = true;
            }
            if (now < pressed + 900) return false;
            if (!submit.Up || controls != 1 || !SameCursor(screen, point))
                throw new InvalidOperationException("Unverified placement refusal.");
            return Finish("REFUSED");
        }
        if (!queued || !Live.Same(mouse, Mouse.current) || !mouse.enabled ||
            mouse.leftButton.isPressed || mouse.rightButton.isPressed) return Finish("UNRUN");
        if (moved != 0 && now - moved >= 180 && seen >= 3 && Time.frameCount - frame <= 1 &&
            SameCursor(screen, point) && Vector2.Distance(mouse.position.ReadValue(), aim) <= 2f)
        {
            var field = StockExercise.Binding(GameInput.PlayerInputActions.m_UI_Submit);
            if (field == null) return Finish("UNRUN");
            submit = new UnityKey(UnityKey.Keyboard, field);
            trace.Record("refusal control", Report);
            pressed = now;
            submit.Press();
            return false;
        }
        if (now - moved < 390) return false;
        if (pass != 0) trace.Record("ground candidate", new { pass, reason = Reason, seen, inside = screen.cursorWithinViewport,
            hit = screen.HasCursorHit, cursor = At(screen.CursorWorldPosition), candidate = At(screen.candidatePoint),
            followed = Vector2.Distance(mouse.position.ReadValue(), aim) <= 2f });
        if (pass >= 6 || screen.camera == null || screen.playerCarTransform == null) return Finish("UNRUN");
        var car = screen.playerCarTransform;
        // First aim at the visible truck and its corners. The last two points
        // ask the UI for more distant ground. A clamped valid hit never submits.
        Vector3 projected = screen.camera.WorldToScreenPoint(pass switch
        {
            0 => car.position,
            1 => car.position + car.right,
            2 => car.position - car.right,
            3 => car.position - 2f * car.forward,
            _ => car.position + 14f * (pass == 4 ? car.right : -car.forward)
        });
        pass++;
        if (!float.IsFinite(projected.x) || !float.IsFinite(projected.y) || !float.IsFinite(projected.z) ||
            projected.z <= 0 || projected.x < 4 || projected.x >= Screen.width - 4 ||
            projected.y < 4 || projected.y >= Screen.height - 4) return false;
        aim = new Vector2(projected.x, projected.y);
        moved = now;
        checkFrame = -1;
        seen = 0;
        InputControlExtensions.QueueValueChange<Vector2>(mouse.position, aim, -1d);
        return false;
    }

    private bool Finish(string result)
    {
        Outcome = result;
        trace.Record("ground result", Report);
        Dispose();
        return true;
    }

    public void Dispose()
    {
        submit?.Release();
        if (queued && moved != 0 && Live.Same(mouse, Mouse.current) && mouse.enabled &&
            Vector2.Distance(mouse.position.ReadValue(), aim) <= 2f)
            InputControlExtensions.QueueValueChange<Vector2>(mouse.position, start, -1d);
        screen = null;
        queued = false;
    }
}
