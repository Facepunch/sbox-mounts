using Sandbox;
using Sandbox.Npcs;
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

	void CheckForCat()
	{
		if ( catPartner.IsValid() || Health <= 0 || ActiveSchedule is not WanderSchedule || nextCatCheck > 0 ) return;
		nextCatCheck = 2;
		Senses.FindNearestVisible( "postal2_dog" )?.GetComponent<MountedPawn>()?.NoticeCat( this );
		if ( Senses.VisibleThreats.Count > 0 ) return;
		if ( Cat.RestTime > 0 && Game.Random.Float() < 0.1f &&
			(Senses.FindNearestVisible( "player" ).IsValid() || Senses.FindNearestVisible( "npc" )?.GetComponent<BaseNpc>() is { Health: > 0 } and not MountedPawn { Cat: not null }) )
		{
			EndCurrentSchedule();
			Cat.Resting = true;
			return;
		}
		if ( Cat.SniffDuration <= 0 || Game.Random.Float() >= 0.2f ) return;
		var other = Senses.FindNearestVisible( "postal2_cat" )?.GetComponent<MountedPawn>();
		if ( !other.IsValid() || other.Health <= 0 || other.catPartner.IsValid() || other.ActiveSchedule is not WanderSchedule
			|| other.Animation.MoveVelocity.Length >= other.Movement.WalkSpeed || other.Senses.VisibleThreats.Count > 0 ) return;

		EndCurrentSchedule();
		other.EndCurrentSchedule();
		catPartner = other;
		other.catPartner = this;
		waitingForSniff = false;
		other.waitingForSniff = true;
	}

	sealed class RestNearPersonSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;

		protected override void OnStart()
		{
			var cat = ((MountedPawn)Npc).Cat;
			AddTask( new WaitTask( cat.LieDownTime ) );
			do AddTask( new PurrTask( cat ) );
			while ( Game.Random.Float() < 0.35f );
			AddTask( new GetUpTask( cat ) );
		}

		protected override void OnEnd() => ((MountedPawn)Npc).Cat.Resting = false;
	}

	sealed class PurrTask( CatchableCat cat ) : WaitTask( cat.RestTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			((MountedPawn)Npc).PlayVoice( cat.Purr, true );
		}
	}

	sealed class GetUpTask( CatchableCat cat ) : WaitTask( cat.GetUpTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			cat.Resting = false;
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
			cat.PlayVoice( cat.Cat.SniffSound, false );
		}
	}
}
