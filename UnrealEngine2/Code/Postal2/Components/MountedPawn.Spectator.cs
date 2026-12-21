using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool NoticesCatImpacts { get; set; }
	[Property] public VoiceLine[] ApplauseLines { get; set; }
	[Property] public string ClappingSound { get; set; }
	[Property] public float ApplauseDuration { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnClappingChanged ) )] bool Clapping { get; set; }
	SoundHandle clapping;

	void OnClappingChanged( bool previous, bool active )
	{
		clapping?.Stop();
		if ( !active || Application.IsDedicatedServer || ClappingSound is null || SoundFile.Load( $"{ClappingSound}/loop.vsnd" ) is not { } sound ) return;
		clapping = Sound.PlayFile( sound );
		if ( !clapping.IsValid() ) return;
		clapping.Position = WorldPosition;
		clapping.Parent = GameObject;
		clapping.FollowParent = true;
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( !Networking.IsHost || Health <= 0 ) return;
		if ( !Zombie && Hero is not null && Hero == death.Victim ) LoseCompanion();
		if ( ActiveSchedule is DogAttackSchedule attack && attack.Target == death.Victim && MarkTime > 0 )
			defeatedBody = death.Ragdoll;
		if ( observation is WatchNoiseSchedule pending && pending.Interest == death.Victim )
			observation = null;
		if ( ActiveSchedule is WatchNoiseSchedule watching && watching.Interest == death.Victim )
		{
			EndCurrentSchedule();
			return;
		}
		if ( Police || Animal || ActiveSchedule is not WatchNoiseSchedule watch
			|| watch.Victim != death.Victim || !death.Victim.IsValid() || !CanWitness( death.Victim ) ) return;
		ReactToSpectacle( death.Victim.WorldPosition );
	}

	internal static void NoticeCatImpact( GameObject victim, GameObject shooter, Vector3 position, float range )
	{
		if ( !IsLiveTarget( shooter ) ) return;
		if ( victim.GetComponent<MountedPawn>() is { Animal: false } struck ) struck.ForceVomit( shooter, attacked: true );

		foreach ( var obj in victim.Scene.FindInPhysics( new Sphere( position, range ) ) )
		{
			if ( obj == victim || obj == shooter || obj.GetComponent<MountedPawn>() is not { NoticesCatImpacts: true, Health: > 0 } witness
				|| witness.ActiveSchedule is not (WanderSchedule or WatchNoiseSchedule or EscapeSchedule) || witness.opponent.IsValid() || !witness.CanWitness( victim ) ) continue;
			witness.ReactToSpectacle( shooter.WorldPosition, shooter );
		}
	}

	void ReactToSpectacle( Vector3 position, GameObject shooter = null )
	{
		float roll = Game.Random.Float();
		if ( roll >= 0.6f && shooter is null ) return;
		var reaction = GetSchedule<SpectatorSchedule>();
		reaction.Position = position;
		reaction.Shooter = shooter;
		reaction.Response = roll < 0.3f ? SpectatorResponse.Laugh : roll < 0.6f ? SpectatorResponse.Applaud : SpectatorResponse.Stare;
		EndCurrentSchedule();
		observation = reaction;
	}

	enum SpectatorResponse { Laugh, Applaud, Stare }

	sealed class SpectatorSchedule : BaseSchedule
	{
		public Vector3 Position;
		public GameObject Shooter;
		public SpectatorResponse Response;
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Movement.Stop();
			pawn.GetComponent<BaseNpcInventory>()?.Switch( null, allowHolster: true );
			if ( Shooter.IsValid() ) Npc.Animation.SetLookTarget( Shooter );
			else Npc.Animation.SetLookTarget( Position );
			if ( Response == SpectatorResponse.Stare )
			{
				if ( pawn.Hmm is { Length: > 0 } lines )
					pawn.PlayVoice( pawn.Scene.GetSystem<DialogueVoices>().Next( pawn.DialogueClass, "lHmm", lines ).Path, false );
				AddTask( new WaitTask( Game.Random.Float( 1, 6 ) ) );
			}
			else if ( Response == SpectatorResponse.Laugh )
			{
				if ( pawn.GestureReply( true ) is { } laugh ) AddTask( laugh );
			}
			else AddApplause( pawn );
			if ( Shooter.IsValid() ) AddTask( new WatchPersonTask( Shooter ) );
		}

		void AddApplause( MountedPawn pawn )
		{
			if ( pawn.ApplauseDuration > 0 )
			{
				pawn.PlayGesture( "s_applause" );
				pawn.Clapping = true;
			}
			AddTask( new WaitTask( 0.1f ) );
			if ( pawn.ApplauseLines is { Length: > 0 } lines )
				AddTask( new VoiceLineTask( Game.Random.FromArray( lines ), pawn.ApplauseDuration > 0 ? pawn.ApplauseDuration - 0.1f : null ) );
			else if ( pawn.ApplauseDuration > 0.1f ) AddTask( new WaitTask( pawn.ApplauseDuration - 0.1f ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.Clapping )
			{
				pawn.Clapping = false;
				pawn.PlayGesture( "gesture_end" );
			}
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class WatchPersonTask( GameObject person ) : BaseTask
	{
		protected override TaskResult OnUpdate()
		{
			var pawn = (MountedPawn)Npc;
			if ( IsLiveTarget( person ) ) pawn.observation = pawn.Watch( person.WorldPosition, person );
			return TaskResult.Success;
		}
	}
}
