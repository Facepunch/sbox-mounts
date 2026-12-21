using Sandbox;
using Sandbox.Npcs.Schedules;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public sealed record RunSound( string Sample, float Volume, float Radius );
	[Property] public RunSound RunningSound { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnAnimalRunChanged ) )] bool InAnimalRun { get; set; }
	SoundHandle runningSound;

	void OnAnimalRunChanged( bool previous, bool active )
	{
		runningSound?.Stop();
		if ( active ) nextGroundShake = StampedeShakeInterval;
		if ( !active || Application.IsDedicatedServer || RunningSound is not { } loop || SoundFile.Load( loop.Sample ) is not { } sample ) return;
		runningSound = Sound.PlayFile( sample, loop.Volume );
		if ( !runningSound.IsValid() ) return;
		runningSound.Position = WorldPosition;
		runningSound.Distance = loop.Radius;
		runningSound.Parent = GameObject;
		runningSound.FollowParent = true;
	}

	abstract class AnimalRunSchedule : BaseSchedule
	{
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.InAnimalRun = pawn.RunningSound is not null || pawn.StampedeShakeInterval > 0;
		}

		protected override void OnEnd() => ((MountedPawn)Npc).InAnimalRun = false;
	}
}
