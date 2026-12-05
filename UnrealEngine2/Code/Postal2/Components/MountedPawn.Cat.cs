using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	MountedPawn catPartner;
	bool waitingForSniff;

	TimeUntil nextCatCheck;

	void CheckForCat()
	{
		if ( catPartner.IsValid() || Health <= 0 || ActiveSchedule is not WanderSchedule || nextCatCheck > 0 ) return;
		nextCatCheck = 2;
		if ( Cat.SniffDuration <= 0 || Senses.VisibleThreats.Count > 0 || Game.Random.Float() >= 0.2f ) return;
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

	sealed class InvestigateCatSchedule : BaseSchedule
	{
		MountedPawn cat, partner;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !partner.IsValid() || partner.Health <= 0 || partner.catPartner != cat || cat.Senses.VisibleThreats.Count > 0;

		protected override void OnStart()
		{
			cat = (MountedPawn)Npc;
			partner = cat.catPartner;
			if ( cat.waitingForSniff )
			{
				AddTask( new WaitForPartnerTask() );
				return;
			}
			float radius = partner.GetComponent<NavMeshAgent>().Radius;
			AddTask( new MoveToTask( partner.WorldPosition - partner.WorldRotation.Forward * (2 * radius), radius ) { Speed = cat.Movement.WalkSpeed } );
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