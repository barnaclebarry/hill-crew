using System;
using System.IO;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine;

namespace HillCrew.Local;

public sealed partial class FieldMod
{
    private RunnerDeparture departure;

    // Created after FieldSaves.Install succeeded, only for a supervised roster.
    // Bind once on a full verified cohort, never to a replacement or menu.
    private sealed class RunnerDeparture : FleetDeparture
    {
        private readonly FieldMod mod;
        private readonly int expected;
        private NetworkRunner runner;
        private IntPtr origin;
        private Il2CppSystem.Threading.Tasks.Task task;

        internal RunnerDeparture(FieldMod mod,FieldRoster roster)
            : base(mod.run,mod.name,roster.Count,Environment.ProcessId)
            => (this.mod,expected)=(mod,roster.LocalIndex+1);

        internal void Observe()
        {
            if (origin!=IntPtr.Zero) return;
            var current=OverlandNetworkRunner.Instance?.NetworkRunner;
            if (current==null || current.LocalPlayer.RawEncoded!=expected) return;
            origin=current.Pointer;
            runner=current;
        }

        protected override bool Verified(bool requested)
        {
            if (!mod.active || !mod.supervised || !mod.controls || !mod.selected || !FieldSaves.Selected ||
                mod.link is not {Ready:true,Failed:false} || origin==IntPtr.Zero ||
                Environment.GetEnvironmentVariable("HILL_FIELD_RUN")!=Path.GetFileName(mod.run) ||
                Environment.GetEnvironmentVariable("HILL_FIELD_ROLE")!=mod.name) return false;
            var world=OverlandNetworkRunner.Instance;
            var current=world?.NetworkRunner;
            if (current!=null && current.Pointer!=origin) return false;
            if (requested) return true; // Runner destruction is expected only after Request.
            if (runner==null || current==null || world.IsMigratingHost || !runner.IsRunning ||
                runner.IsShutdown || runner.IsSinglePlayer || runner.IsResimulation ||
                runner.GameMode!=(mod.host ? GameMode.Host : GameMode.Client) || runner.IsServer!=mod.host ||
                runner.LocalPlayer.RawEncoded!=expected || !runner.IsPlayerValid(runner.LocalPlayer)) return false;
            var player=world.LocalPlayerNetworkObject;
            return player!=null && player.IsValid && player.HasInputAuthority &&
                player.InputAuthority.RawEncoded==expected && player.Runner?.Pointer==origin;
        }

        protected override void Neutral()
        {
            mod.check?.Dispose();
            mod.check=null;
            TraverseTrial.Stop();
            TowTrial.Dispose();
            ViewTrial.Tick(mod.FileFor(".view"),false);
            MapZoomTrial.Tick(mod.FileFor(".zoom"),false);
        }

        protected override void Request()
        {
            mod.Note("Fleet leave requesting normal runner shutdown.");
            // This is the ordinary Fusion async leave. No forced shutdown,
            // analytics interception, profile switch or transition to a menu.
            task=runner.Shutdown(destroyGameObject:true,shutdownReason:ShutdownReason.Ok,
                forceShutdownProcedure:false);
        }

        protected override Result Read()
        {
            if (task==null || task.IsCanceled || task.IsFaulted) return Result.Failed;
            return task.IsCompleted && (runner==null || runner.IsShutdown) ? Result.Drained : Result.Waiting;
        }

        protected override void Quit(string outcome)
        {
            try { mod.Note("Fleet leave: "+outcome); }
            finally { Application.Quit(); }
        }
    }
}
