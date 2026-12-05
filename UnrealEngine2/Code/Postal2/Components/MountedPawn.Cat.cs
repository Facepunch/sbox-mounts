using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	MountedPawn catPartner;
	bool waitingForSniff;

	TimeUntil nextCatCheck;

	internal void FleePickup( Vector3 origin )
	{
		if ( ActiveSchedule?.Priority >= SchedulePriorities.Survival ) return;
		EndCurrentSchedule();
		var escape = GetSchedule<EscapeSchedule>();
		escape.NoisePosition = origin;
		escape.Distance = (WorldPosition - origin).WithZ( 0 ).Length + 512 * Units.InchesPerUnit;
		observation = escape;
	}

	void AlertNearbyDogs()
	{
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, Senses.SightRange ) ) )
		{
			if ( obj.IsValid() && obj.Tags.Has( "postal2_dog" ) && obj.GetComponent<MountedPawn>() is { Health: > 0 } dog && HasLineOfSight( obj ) )
				dog.NoticeCat( this );
		}
	}

	void CheckForCat()
	{
		if ( catPartner.IsValid() || Health <= 0 || ActiveSchedule is not WanderSchedule || nextCatCheck > 0 ) return;
		nextCatCheck = 2;
		AlertNearbyDogs();
		if ( Senses.VisibleThreats.Count > 0 ) return;
		if ( Cat.RestTime > 0 && Game.Random.Float() < 0.1f &&
			(Senses.FindNearestVisible( "player" ).IsValid() || Senses.FindNearestVisible( "npc" )?.GetComponent<BaseNpc>() is { Health: > 0 } and not MountedPawn { Cat: not null }) )
		{
			EndCurrentSchedule();
			Cat.Resting = true;
			return;
		}
		if ( Cat.SniffDuration > 0 && Game.Random.Float() < 0.2f && TrySniffCat() ) return;
		if ( Movement.Status == MovementLayer.MovementStatus.Moving || Game.Random.Float() < 0.6f ) return;
		if ( Game.Random.Float() < 0.5f && StandDuration > 0 ) observation = GetSchedule<StandingCatSchedule>();
		else if ( Cat.SitTime > 0 ) observation = GetSchedule<RestNearPersonSchedule>();
		else return;
		EndCurrentSchedule();
	}

	bool TrySniffCat()
	{
		var other = Senses.FindNearestVisible( "postal2_cat" )?.GetComponent<MountedPawn>();
		if ( !other.IsValid() || other.Health <= 0 || other.catPartner.IsValid() || other.ActiveSchedule is not (WanderSchedule or StandingCatSchedule)
			|| other.Animation.MoveVelocity.Length >= other.Movement.WalkSpeed || other.Senses.VisibleThreats.Count > 0 ) return false;

		EndCurrentSchedule();
		other.EndCurrentSchedule();
		catPartner = other;
		other.catPartner = this;
		waitingForSniff = false;
		other.waitingForSniff = true;
		return true;
	}

	void Meow()
	{
		if ( Cat.Meows is not { Length: 3 } sounds ) return;
		var roll = Game.Random.Float();
		PlayVoice( sounds[roll < 0.3f ? 0 : roll < 0.6f ? 1 : 2], false, interrupt: true );
	}

	sealed class StandingCatSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			do
			{
				AddTask( new WaitTask( pawn.StandDuration ) );
				AddTask( new ContentCatTask( pawn ) );
				if ( pawn.Cat.SniffDuration > 0 && Game.Random.Float() < 0.4f ) AddTask( new SniffTask( pawn ) );
			} while ( Game.Random.Float() < 0.1f );
		}
	}

	sealed class ContentCatTask( MountedPawn pawn ) : BaseTask
	{
		protected override TaskResult OnUpdate()
		{
			pawn.AlertNearbyDogs();
			if ( Game.Random.Float() < 0.5f ) pawn.Meow();
			else pawn.PlayVoice( pawn.Cat.Purr, true );
			return TaskResult.Success;
		}
	}

	sealed class RestNearPersonSchedule : BaseSchedule
	{
		public GameObject Speaker;
		public override int Priority => SchedulePriorities.Ambient;

		protected override void OnStart()
		{
			var cat = ((MountedPawn)Npc).Cat;
			bool sit = Speaker.IsValid() || !cat.Resting;
			if ( Speaker.IsValid() ) Npc.Animation.SetLookTarget( Speaker );
			cat.Sitting = sit;
			AddTask( new WaitTask( sit ? cat.SitDownTime : cat.LieDownTime ) );
			do AddTask( new RestTask( cat, sit ) );
			while ( Game.Random.Float() < (sit ? 0.15f : 0.35f) );
			AddTask( new GetUpTask( cat, sit ) );
		}

		protected override void OnEnd()
		{
			var cat = ((MountedPawn)Npc).Cat;
			cat.Sitting = cat.Resting = false;
			if ( Speaker.IsValid() ) Npc.Animation.ClearLookTarget();
			Speaker = null;
		}
	}

	sealed class RestTask( CatchableCat cat, bool sit ) : WaitTask( sit ? cat.SitTime : cat.RestTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			if ( sit ) pawn.AlertNearbyDogs();
			if ( sit && pawn.Senses.VisibleThreats.Count > 0 )
			{
				pawn.danger = pawn.Senses.VisibleThreats[0];
				pawn.EndCurrentSchedule();
				return;
			}
			if ( sit ) pawn.Meow();
			else pawn.PlayVoice( cat.Purr, true );
		}
	}

	sealed class GetUpTask( CatchableCat cat, bool sit ) : WaitTask( sit ? cat.StandUpTime : cat.GetUpTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			cat.Sitting = cat.Resting = false;
		}
	}

	sealed class InvestigateCatSchedule : BaseSchedule
	{
		MountedPawn cat, partner;
		Vector3 waitingPosition;
		float radius;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !partner.IsValid() || partner.Health <= 0 || partner.catPartner != cat
			|| cat.Senses.VisibleThreats.Count > 0 || (!cat.waitingForSniff && partner.WorldPosition.DistanceSquared( waitingPosition ) > radius * radius);

		protected override void OnStart()
		{
			cat = (MountedPawn)Npc;
			partner = cat.catPartner;
			if ( cat.waitingForSniff )
			{
				AddTask( new WaitForPartnerTask() );
				return;
			}
			waitingPosition = partner.WorldPosition;
			radius = partner.GetComponent<NavMeshAgent>().Radius;
			AddTask( new MoveToTask( waitingPosition - partner.WorldRotation.Forward * (2 * radius), radius ) { Speed = cat.Movement.WalkSpeed } );
			AddTask( new LookAtTask( partner.GameObject ) );
			AddTask( new SniffTask( cat ) );
		}

		protected override void OnEnd()
		{
			cat.catPartner = null;
			if ( partner.IsValid() && partner.catPartner == cat ) partner.catPartner = null;
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class WaitForPartnerTask : BaseTask
	{
		protected override TaskResult OnUpdate() => TaskResult.Running;
	}

	sealed class SniffTask( MountedPawn cat ) : WaitTask( cat.Cat.SniffDuration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			cat.PlayGesture( "sniff" );
			cat.PlayVoice( cat.Cat.SniffSound, false, interrupt: true );
		}
	}
}
