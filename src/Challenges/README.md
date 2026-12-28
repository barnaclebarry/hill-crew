# Passenger trail progress

The cabin panel follows the driver's trail. Board before the start and stay in the same passenger seat through the finish. **Session +1** counts a ride in Hill Crew for this session. The game decides personal completion and saved rewards. You can check **Passenger finishes this session** in the help panel after the five-second finish notice fades. Leaving the session clears the number.

**Watching** includes late boarding, leaving and returning, and joining when the start could not be confirmed. A fresh start or retry rebuilds the roster. **Ride unverified** means the driver finished and Hill Crew lacked continuous evidence for a passenger finish. The elapsed time counts from the observed driver start.

Each local count requires a new start or retry, a later waypoint and a finish for the same driver, vehicle generation and attempt. The passenger keeps the same seat and home vehicle. The driver sends progress once a second. A gap above 3.5 seconds or a replayed snapshot breaks continuity. Duplicate finishes do not increase the count. No account identifiers, mission data or counts are saved.

## What the installed game exposes

On Steam build `27598189`, a trail is a local `ChallengeTrail` with an active instance and a sequence of waypoints. The game handles entry through its own trigger. The trail's `OnReached()` and `ActivateWaypoint()` take no player. Mission callbacks carry the mission object and, for start and completion, a first-time flag. That flag describes progression and cannot identify a passenger. The trail network calls found in this build manage placed tools and a restart. The separate meteorite and item-recovery completion calls are specific to those activities.

No verified trail entry point accepts a passenger and runs that player's eligibility checks. Calling a trigger, completion callback or reward method on receipt of a network message would skip the game's checks. Hill Crew observes the driver and displays the result in the cabin. It never submits a trail for a rider.

The initial Emerald Lake surveys saw three waypoint activations on each client while the trails were still uninitialized and inactive. Both surveys remained outside the gates. Activation alone does not demonstrate that anyone entered. The listener requires an initialized trail, the matching active object and a real start notification. A terminal notification can retire a pending start. A passenger boarding after 3.5 seconds without observations waits for fresh progress.

## Verification

Run these from the repository root.

```powershell
./Build.ps1 -Suite Host
./Build.ps1 -Suite Net
./Build.ps1 -Suite Runtime
```

The runtime replay projects stock events and uses the actual Hill Crew network handshake, seat decisions and encoded messages with either player hosting. It duplicates packets, abandons and retries the same trail, rejoins midway and repeats the entire course while seated. The host tests cover seats one through three, interrupted progress, reusing a truck identity and the difference between a fresh finish and delayed notifications.

For a supervised game test on the dedicated development PC, follow the [challenge procedure](../../live/Local/Proof/ChallengeTrial.ps1). Choose one command per trip. The short route stops after the first paired checkpoint. The full route needs matching gates in both games, a drivable dry path, an advancing driver event at each interior gate, a stock completion and one new passenger finish. A blocked corridor, lost rider or missing event ends the trial. Repeat with Guest driving to reverse the roles.

```powershell
./live/Local/Start.ps1 -Controls -Trial Cabin -Driver Host -Trail -TrailDrive
./live/Local/Start.ps1 -Controls -Trial Cabin -Driver Host -Trail -TrailDrive -TrailFinish
```

For personal credit, two independently signed-in players need eligible, previously incomplete profiles. Record the objective on each before the trip. Stay aboard from before the start through the finish, then exit normally and reload each profile independently. Check personal completion and interaction counts against solo and leave/rejoin controls. Repeat with roles reversed on a fresh objective. One account in two windows, a panel notice or a passed checkpoint leaves saved credit unverified.
