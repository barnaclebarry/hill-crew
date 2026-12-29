using System;
using System.IO;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(HillCrew.Local.FieldMod), "Hill Crew Local", "0.1.0", "Hill Crew")]
[assembly: MelonGame("Funselektor", "over the hill")]

namespace HillCrew.Local;

public sealed partial class FieldMod : MelonMod
{
    private string run, name;
    private bool host, active, quitting, selected, exercise, supervised, survey, requestSeen, controls;
    private System.Diagnostics.Process partner;
    private bool PartnerFocused() => selected && proof.Both && partner != null && !partner.HasExited && PaneWindow.IsForeground(partner.Id);

    private void BindPartner()
    {
        var other = host ? "Guest" : "Host";
        string file = Path.Combine(run, other + ".pid");
        if (!File.Exists(file) || !int.TryParse(File.ReadAllText(file).Trim(), out int id)) return;
        var expected = Path.Combine(Directory.GetParent(run).Parent.FullName, other, "over the hill.exe");
        var candidate = System.Diagnostics.Process.GetProcessById(id);
        if (candidate.Id == Environment.ProcessId ||
            !string.Equals(candidate.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase))
        {
            candidate.Dispose();
            throw new InvalidOperationException("Wrong partner process.");
        }
        partner = candidate;
    }
    private long next, stopAt;
    private FieldMap map;
    private FieldLink link;
    private bool windowed, announced, running;
    private long layoutAt;
    private FieldPanes panes;
    private FieldProof proof;
    private FieldCheck check;
    private bool rollTarget;
    private StockExercise stock;
    private StockTrace trace;
    private string FileFor(string suffix) => Path.Combine(run, name + suffix);

    private void Note(string message)
    {
        try { File.AppendAllText(FileFor(".log"), DateTime.UtcNow.ToString("HH:mm:ss.fff") + " " + message + "\n"); }
        catch (IOException) { }
        LoggerInstance.Msg(message);
    }

    private void Write(string suffix, string text)
    {
        var path = FileFor(suffix);
        File.WriteAllText(path + ".new", text);
        try { File.Move(path + ".new", path, true); }
        // Windows readers without FileShare.Delete can briefly prevent atomic replacement.
        // Only skip this telemetry sample. Save and session guards still run on this frame.
        catch (UnauthorizedAccessException) when (suffix == ".json" && File.Exists(path)) { }
        catch (IOException) when (suffix == ".json" && File.Exists(path)) { }
    }

    private void Stop(string why,bool ordered=false,int plannedGuest=0)
    {
        if (quitting) return;
        quitting = true;
        if (controls) TrailPilot.Stop();
        if (stock?.RecordingPush == true) VehicleActionTrial.Stop();
        Note("Leaving private test: " + why);
        if (ordered && departure!=null) departure.Start(Environment.TickCount64,stopAt,plannedGuest);
        else Application.Quit();
    }

    public override void OnInitializeMelon()
    {
        var id = Environment.GetEnvironmentVariable("HILL_FIELD_RUN");
        name = Environment.GetEnvironmentVariable("HILL_FIELD_ROLE");
        if (!Guid.TryParseExact(id, "N", out _) || name is not ("Host" or "Guest" or "Third" or "Fourth")) return;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HillCrew", "Field", "27598189");
        if (!string.Equals(Environment.ProcessPath, Path.Combine(root, name, "over the hill.exe"), StringComparison.OrdinalIgnoreCase)) return;
        run = Path.Combine(root, "runs", id);
        if (!File.Exists(Path.Combine(run, "live"))) return;
        host = name == "Host";
        try
        {
            FieldSaves.Install(HarmonyInstance);
            Note("Read-only save guard installed for disposable slot 5.");
            var mode = File.ReadAllText(Path.Combine(run, "mode.txt")).Trim();
            bool single = mode is "Stock" or "StockTools" or "StockGround" or "StockPush" or "StockKick";
            controls = mode == "Controls";
            bool rescue = controls || mode is "Rescue" or "FocusedRescue" or "RescueGround";
            // FocusedRescue uses the real foreground guard and input map. The
            // pair exercises the same fixed walker keys without patching Active.
            exercise = controls || mode is "Rescue" or "Exercise" or "RescueGround";
            supervised = File.Exists(Path.Combine(run, "watch"));
            if (supervised) FieldEventStore.Install(HarmonyInstance, root, name, Note);
            rollTarget = host && supervised && controls && File.Exists(Path.Combine(run,"roll-target"));
            if (mode == "Verify" && supervised) ViewTrial.WatchCursor(HarmonyInstance);
            if (controls && !supervised) throw new InvalidOperationException("Controls requires a supervised run.");
            var rosterFile=Path.Combine(run,"fleet");
            var roster=new FieldRoster(Guid.ParseExact(id,"N"),name,
                File.Exists(rosterFile) ? File.ReadAllText(rosterFile).Trim() : null,
                controls && supervised && !File.Exists(Path.Combine(run,"stop")));
            PaneWindow.Configure(name,roster.Position,roster.Count,supervised && controls &&
                roster.Count==4 && File.Exists(Path.Combine(run,"fleet-drive")));
            panes = new FieldPanes(host, Note, exercise || single);
            if (rescue) trace = new StockTrace(id, FileFor(".rescue.ndjson"), HarmonyInstance, mode == "RescueGround");
            if (controls) VehicleActionTrial.Watch(HarmonyInstance,trace);
            if (controls) RoofTrial.Configure(run);
            if (supervised && (controls || single || mode=="Live") && File.Exists(Path.Combine(run,"brake")))
                PassengerBrakeTrial.Watch(HarmonyInstance,row=>File.AppendAllText(FileFor(".brake.ndjson"),row+"\n"),
                    roster.Count==4 && controls && supervised && File.Exists(Path.Combine(run,"fleet-drive")));
            if (supervised && (controls || single || mode == "Live") && File.Exists(Path.Combine(run,"trail")))
                ChallengeTrial.Watch(HarmonyInstance, row => File.AppendAllText(FileFor(".trail.ndjson"),row+"\n"),
                    controls && File.Exists(Path.Combine(run,"trailfinish")),
                    controls ? row => Write(".departures.json",row) : null);
            RiderLoadTrial.Enabled = controls && File.Exists(Path.Combine(run,"load"));
            FleetHangTrial.Configure(run,name,supervised && RiderLoadTrial.Enabled && roster.Count==3);
            var singleHang=RiderLoadTrial.Enabled && File.Exists(Path.Combine(run,"grip-hang"));
            GripHangSurvey.Enabled=singleHang || FleetHangTrial.Walker;
            GripPresentation.Configure(FileFor(".view"),singleHang);
            BankLoadTrial.Configure(run, RiderLoadTrial.Enabled);
            ImpactTrial.Enabled = RiderLoadTrial.Enabled && File.Exists(Path.Combine(run,"impact"));
            ExposureTrial.Enabled = controls && File.Exists(Path.Combine(run,"terrain"));
            WeatherPair.Configure(FileFor(".request"),controls && supervised && roster.Count==2 &&
                ExposureWitness.Enabled && RoofTrial.ModeName=="Roof");
            proof = new FieldProof(id, host, Note, exercise ? null : panes.IsForeground, PartnerFocused, trace, controls);
            proof.FourWalking=supervised && controls && roster.Count==4 && File.Exists(Path.Combine(run,"fleet-weather"));
            proof.Roster=roster;
            if (roster.Count==2 && controls && supervised &&
                (RoofTrial.ModeName=="Swim" || RoofTrial.ModeName=="Roof" &&
                    (ImpactTrial.Enabled || ExposureWitness.Enabled || host && BankLoadTrial.Enabled)))
                proof.TerrainPhotos=new(FileFor(".view"),RoofTrial.ModeName,ImpactTrial.Enabled,ExposureWitness.Enabled);
            if (roster.Count==2 && controls && supervised &&
                (File.Exists(Path.Combine(run,"grip")) || File.Exists(Path.Combine(run,"brake"))))
                proof.GripBindings=new();
            if (roster.Count==2 && controls && supervised && File.Exists(Path.Combine(run,"kit"))) proof.Loadout=new FieldLoadout(run,name);
            if (roster.Count==2 && controls && supervised && File.Exists(Path.Combine(run,"pair-shove"))) proof.PushDirectory=run;
            map = new FieldMap(host, "R1A1_Valley", Note, single);
            if (host && controls && supervised && File.Exists(Path.Combine(run,"garage"))) map.EnableGarage(run,name);
            survey = rescue || mode == "Survey";
            running = survey || mode is "Live" or "Verify" or "Exercise";
            if (exercise || rescue || mode == "Verify")
                check = new FieldCheck(FileFor(".request"), Note, exercise || rescue, rescue, trace?.Ground, controls);
            if (exercise) FieldCheck.UseLocalKeyboard(HarmonyInstance);
            if (single)
            {
                if (!host || !supervised) throw new InvalidOperationException("Stock exercise requires one supervised game.");
                bool release=mode=="StockPush" && File.Exists(Path.Combine(run,"release-park"));
                var path=Path.Combine(run,"traction");
                string pilot=release && File.Exists(path) ? File.ReadAllText(path).Trim() : null;
                if (pilot!=null && pilot is not ("compare" or "throttle")) throw new InvalidOperationException();
                trace = new StockTrace(id, FileFor(".stock.ndjson"), HarmonyInstance, mode == "StockGround");
                PickerTrial.WatchStock(HarmonyInstance, trace);
                stock = new StockExercise(id, trace, row => Write(".stock.json", row), Note,
                    mode == "StockTools", mode is "StockPush" or "StockKick") {
                        KickMethod=mode=="StockKick", ReleasePark=release, Pilot=pilot,
                        StockWheelPath=mode=="StockTools" ? FileFor(".picker.Stock.png") : null
                    };
            }
            if (running)
            {
                var port = ushort.Parse(File.ReadAllText(Path.Combine(run, "port.txt")).Trim());
                link = new FieldLink(roster, port, Note);
                link.Install();
            }
            stopAt = mode == "Live" && supervised ? long.MaxValue : Environment.TickCount64 + (check != null ? 900000 : 240000);
            if (controls && supervised && roster.Count is 3 or 4) departure=new RunnerDeparture(this,roster);
            active = true;
            Write(".init", Environment.ProcessId.ToString());
        }
        catch (Exception e)
        {
            Note("Startup stopped: " + e.GetBaseException().GetType().Name + " " + e.GetBaseException().Message);
            Stop("setup failed");
        }
    }

    public override void OnUpdate()
    {
        if (!active) return;
        if (quitting) { departure?.Poll(Environment.TickCount64); return; }
        try
        {
            var now = Environment.TickCount64;
            if (link?.Failed == true) { Stop("local transport failed"); return; }
            if (controls && supervised)
                proof?.Cost.Frame((long)(System.Diagnostics.Stopwatch.GetTimestamp() *
                    (1_000_000.0/System.Diagnostics.Stopwatch.Frequency)));
            if (selected && !windowed && map.Status == "screen StateMainMenu")
            {
                windowed = true;
                Screen.SetResolution(960, 540, FullScreenMode.Windowed);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                layoutAt = now + 500;
            }
            if (windowed && now > layoutAt)
            {
                if (Screen.fullScreenMode != FullScreenMode.Windowed)
                {
                    Screen.SetResolution(960, 540, FullScreenMode.Windowed);
                    panes.SizeChanged();
                    layoutAt = now + 2000;
                    Note("Restoring local window size after graphics configuration.");
                }
                else panes.Tick();
            }
            bool due=now>=next;
            if (due || selected && PassengerBrakeTrial.ConfirmationChanged(now))
            {
                bool tracking = controls && File.Exists(FileFor(".track"));
                // An extra confirmed tick never replaces a scheduled observation.
                if (due) next = now + (PassengerBrakeTrial.Tracking ? 27 : tracking ? 44 : trace != null && stock == null ? 80 : 250);
                if (!File.Exists(Path.Combine(run, "live")) || File.Exists(Path.Combine(run, "stop")) ||
                    File.Exists(FileFor(".stop")) || now > stopAt) { Stop("end of run",ordered:true); return; }
                if (supervised && DateTime.UtcNow - File.GetLastWriteTimeUtc(Path.Combine(run, "watch")) > TimeSpan.FromSeconds(60))
                { Stop("launcher closed"); return; }
                if (partner == null && running) BindPartner();
                if (partner?.HasExited == true)
                {
                    if (host && departure!=null) Stop("partner closed",ordered:true,plannedGuest:partner.Id);
                    else Stop("partner closed");
                    return;
                }
                if (FieldSaves.Selected && !selected)
                {
                    Note("Disposable profile confirmed in memory.");
                    selected = true;
                }
                if (selected && !FieldSaves.Selected) { Stop("profile changed"); return; }
                if (selected && stock == null)
                {
                    Write(".json", proof.Sample(panes.Focused, check != null,tracking));
                    if (controls && supervised && proof.Both)
                    {
                        departure?.Observe();
                        var shot = FileFor(".shot");
                        if (File.Exists(shot) && new FileInfo(shot).Length is > 0 and < 40 &&
                            proof.CharacterShot(FileFor(".view"), File.ReadAllText(shot).Trim()))
                            File.Delete(shot);
                    }
                    if (ViewTrial.CursorFrames() is string frames) File.AppendAllText(FileFor(".cursor.ndjson"), frames);
                    if (tracking && proof.Motion != null) File.AppendAllText(FileFor(".motion.ndjson"), proof.Motion + "\n");
                    if (survey && proof.Both && File.Exists(Path.Combine(run, "survey")))
                    {
                        // Require a later frame than the snapshot which triggered this request.
                        if (!requestSeen) requestSeen = true;
                        else if (proof.Survey() is string reading)
                        {
                            Write(".survey.json", reading);
                            survey = false;
                            Note("Observed driver winch, terrain and stock inventory.");
                        }
                    }
                    if (proof.ReturnedToMenu || map.Status == "returned to menu") { Stop("returned to menu"); return; }
                }
            }
            if (stock != null)
            {
                if (selected)
                {
                    map.Tick(windowed);
                    if (map.Status == "returned to menu") { Stop("returned to menu"); return; }
                    if (map.Started) stock.Tick();
                }
                return;
            }
            bool allowed = proof.Both && (exercise || panes.Focused) && selected && link?.Ready == true;
            check?.Tick(allowed);
            if (controls) ViewTrial.Tick(FileFor(".view"), allowed);
            // Both drivers queue whole Unity keyboard snapshots. Give R/T edges
            // one input update before allowing movement to queue another snapshot.
            if (controls && check?.MotorEdgeQueued != true) TraverseTrial.Tick(FileFor(".traverse"), allowed);
            if (controls && supervised) TrailPilot.Tick(FileFor(".traildrive"),allowed);
            if (controls && host && supervised && rollTarget) RollSetup.Tick(run,allowed);
            if (controls) TowTrial.Tick(FileFor(".tow"), allowed);
            if (controls) MapZoomTrial.Tick(FileFor(".zoom"), allowed);
            bool hostReady = host || File.Exists(Path.Combine(run, "Host.open"));
            if (selected) map.Tick(windowed && running && hostReady);
            if (host && !announced && link?.Ready == true && proof.CanJoin)
            {
                announced = true;
                Write(".open", "ready");
                Note("Host ready for the guest.");
            }
        }
        catch (IOException) { }
        catch (Exception e)
        {
            Note("Update stopped: " + e.GetBaseException().GetType().Name + " " + e.GetBaseException().Message);
            Stop("update failed");
        }
    }

    public override void OnFixedUpdate()
    {
        if (active && !quitting && selected && stock?.RecordingPush == true)
            VehicleActionTrial.Record(Path.GetFileName(run), FileFor(".kick.ndjson"),stock.KickCalls);
    }

    public override void OnApplicationQuit()
    {
        if (active) Note("Game closing. Suppressed writes: " + FieldSaves.Skipped);
        if (active && controls && supervised)
        {
            try
            {
                if (proof?.Cost.Summary(Path.GetFileName(run),name) is string data) Write(".cost.json", data);
            }
            catch (Exception e) { Note("Cost summary unavailable: " + e.GetType().Name); }
        }
        if (controls) TrailPilot.Stop();
        if (controls) TowTrial.Dispose();
        if (controls) TraverseTrial.Stop();
        check?.Dispose();
        stock?.Dispose();
        VehicleActionTrial.Stop();
        proof?.Dispose();
        trace?.Dispose();
        panes?.Dispose();
        partner?.Dispose();
        active = false;
    }
}
