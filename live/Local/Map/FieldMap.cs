using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppFunCore.Managers;
using Il2CppFusion;
using UnityEngine;

namespace HillCrew.Local;

// One main-thread trip through the game's own UI states. See OTH-LAN's
// LanStart and Autopilot for the original runner, lobby and spawn approach.
internal sealed class FieldMap
{
    private readonly bool host, single;
    private readonly string area;
    private readonly Action<string> log;
    private string lastState;
    private float pollAfter, stableAfter, runnerReadyAfter, joinAfter;
    private bool instantiated, pushing, leftMenu, visitedLobby, spawnSent, stopped;
    private GarageStage garage;

    internal void EnableGarage(string run,string role)
    {
        if (!host || single || Started || garage!=null) throw new InvalidOperationException("Expected a fresh host.");
        garage=new GarageStage(run,role,log);
    }

    public string Status { get; private set; } = "waiting for game";
    public bool Started { get; private set; }

    public FieldMap(bool host, string area, Action<string> log, bool single = false)
    {
        this.host = host;
        this.single = single;
        this.area = string.IsNullOrWhiteSpace(area) ? "R1A1_Valley" : area;
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    private void Report(string status)
    {
        if (Status == status) return;
        Status = status;
        log("map " + status);
    }

    public void Tick(bool startAllowed)
    {
        if (stopped && garage?.Pending!=true) return;
        float now = Time.realtimeSinceStartup;
        if (now < pollAfter) return;
        pollAfter = now + .25f;
        if (stopped)
        {
            if (spawnSent) garage.Observe(now);
            pollAfter=now+.75f;
            return;
        }
        try
        {
            if (!HybridSingleton<GameStateManager>.Initialised()) return;
            var states = HybridSingleton<GameStateManager>.Instance;
            var state = states?.PeekState();
            if (state == null) return;
            var name = state.GetIl2CppType().Name;
            if (name != lastState)
            {
                lastState = name;
                stableAfter = now + .75f;
                Report("screen " + name);
            }
            if (now < stableAfter) return;
            if (!Started)
            {
                if (!startAllowed || pushing || state.TryCast<StateMainMenu>() == null) return;
                Start(states, now);
                return;
            }

            if (state.TryCast<StateMainMenu>() != null)
            {
                if (leftMenu)
                {
                    stopped = true;
                    Report("returned to menu");
                }
                return;
            }
            leftMenu = true;
            var lobby = state.TryCast<StateLobbyMenu>();
            if (garage!=null && !spawnSent && (lobby!=null || visitedLobby && !garage.Pending))
            {
                if (lobby!=null) visitedLobby=true;
                if (!garage.Ready(lobby,state.TryCast<StateMerchantMenu>(),now)) return;
            }
            if (lobby != null)
            {
                visitedLobby = true;
                if (spawnSent || lobby.isSpawning || now < joinAfter) return;
                joinAfter = now + 3f;
                // The IL2CPP projection of CallbackContext is a class, even though
                // the game passes a value type. A null argument never reaches Unity.
                lobby.JoinButtonPressed(new UnityEngine.InputSystem.InputAction.CallbackContext());
                Report("depart requested");
                return;
            }

            // The player may open this map again while driving. Only the
            // initial selection reached from staging belongs to this trip.
            var map = state.TryCast<StateMapScreen>();
            if (map != null && visitedLobby && !map.openedFromHotkey && !spawnSent)
            {
                Spawn();
                return;
            }
            if (visitedLobby && state.TryCast<StateGame>() != null && !StateLobbyMenu.IsInLobby)
            {
                stopped = true;
                Report("left staging");
                garage?.Spawned(now);
                if (garage!=null) pollAfter=now+1.5f;
            }
        }
        catch (Exception error)
        {
            // Never double-push a start or a spawn if a callback fails.
            if (pushing || spawnSent) stopped = true;
            Report((stopped ? "stopped after " : "waiting after ") + error.GetType().Name + " on " + lastState);
            pollAfter = now + 2f;
        }
    }

    private void Start(GameStateManager states, float now)
    {
        var network = OverlandNetworkRunner.Instance;
        if (network == null)
        {
            if (!instantiated)
            {
                instantiated = true;
                Report("initializing runner");
                OverlandNetworkRunner.Instantiate();
            }
            return;
        }
        if (runnerReadyAfter == 0)
        {
            runnerReadyAfter = now + 5f;
            Report("waiting for runner");
            return;
        }
        if (now < runnerReadyAfter) return;
        var target = Resolve();
        if (target == null) return;
        // This loopback pair has no online region.
        var context = new GameSetupContext
        {
            AreaInfo = target,
            GameMode = single ? GameMode.Single : host ? GameMode.Host : GameMode.Client,
            RoomName = "Hill Crew Local",
            RoomCode = "",
            ServerRegion = null,
            MaxPlayers = single ? 1 : 2,
            TimeOfDayMinutes = 12 * 60,
            RoomProperties = new OverlandRoomProperties { AllowMods = true }
        };
        pushing = true;
        states.PushState(new StateStartGame(context));
        Started = true;
        pushing = false;
        Report("start " + context.GameMode + " " + target.name);
    }

    private AreaInfo Resolve()
    {
        var available = new List<string>();
        foreach (var item in Resources.FindObjectsOfTypeAll<AreaInfo>())
        {
            if (item == null) continue;
            if (item.name == area) return item;
            available.Add(item.name);
        }
        // The region catalog may not be loaded before the selection UI opens.
        var resolved = BenchmarkBootRunner.ResolveArea(area);
        if (resolved != null && resolved.name == area) return resolved;
        Report("waiting for " + area + ", loaded " + string.Join(", ", available));
        pollAfter = Time.realtimeSinceStartup + 2f;
        return null;
    }

    private void Spawn()
    {
        var request = MapController.RequestSpawn;
        if (request == null) { Report("waiting for spawn picker"); return; }
        SpawnablePointOfInterest first = null;
        // DataId is shared by the level. Unity instance IDs can differ between windows.
        foreach (var point in UnityEngine.Object.FindObjectsOfType<SpawnablePointOfInterest>())
        {
            if (point == null || !point.CanSpawnAtLocation) continue;
            if (first == null || point.DataId < first.DataId) first = point;
        }
        if (first == null) { Report("waiting for unlocked spawn"); return; }
        spawnSent = true;
        Report("requesting spawn " + first.DataId);
        request.Invoke(first);
    }
}
