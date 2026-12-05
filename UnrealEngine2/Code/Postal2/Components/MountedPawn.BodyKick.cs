using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : Component.IAnimationEvent
{
	[Property] public float BodyKickDuration { get; set; }
	[Property] public float Conscience { get; set; }
	[Property] public string[] KickDead { get; set; }
	GameObject kickBody;

	sealed class ConsiderBodyKickTask( GameObject body, float curiosity ) : WaitTask( 1 + curiosity )
	{
		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			if ( Status == TaskResult.Success && body.IsValid() && pawn.BodyKickDuration > 0
				&& (Game.Random.Float() > pawn.Conscience || Game.Random.Float() > curiosity) )
				pawn.kickBody = body;
		}
	}

	sealed class KickBodySchedule : BaseSchedule
	{
		public GameObject Body { get; private set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Body.IsValid();

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Body = pawn.kickBody;
			pawn.kickBody = null;
			var center = Body.GetBounds().Center;
			const float stopDistance = 70 * Units.InchesPerUnit;
			AddTask( new MoveToTask( center, stopDistance ) { Speed = pawn.Movement.WalkSpeed } );
			AddTask( new LookAtTask( center ) );
			AddTask( new KickTask( pawn.BodyKickDuration ) );
			AddTask( new ConsiderBodyKickTask( Body, pawn.Curiosity ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class KickTask( float duration, bool taunt = true ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			pawn.PlayGesture( "body_kick" );
			if ( taunt && Game.Random.Float() < 0.3f ) pawn.Vocalize( pawn.KickDead );
		}
	}

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( !Networking.IsHost || data is not Base.AnimationNotify { Name: "Notify_DoKickingDamage" } ) return;
		if ( ActiveSchedule is InvestigateDonutSchedule { Food: null } && rejectedFood.IsValid() && rejectedFood.CanBeKicked && !rejectedFood.Inventory.IsValid() )
		{
			var food = rejectedFood.GameObject;
			var foodReach = 100 * Units.InchesPerUnit;
			if ( WorldPosition.DistanceSquared( food.WorldPosition ) <= foodReach * foodReach && HasLineOfSight( food )
				&& food.GetComponent<Rigidbody>() is { } body )
				body.Velocity = WorldRotation.Forward.WithZ( 0.8f ) * (50000 * Units.InchesPerUnit / body.MassOverride );
			return;
		}
		if ( ActiveSchedule is not KickBodySchedule kick || !kick.Body.IsValid() ) return;
		var center = kick.Body.GetBounds().Center;
		const float reach = 100 * Units.InchesPerUnit;
		if ( WorldPosition.DistanceSquared( center ) > reach * reach || !HasLineOfSight( kick.Body ) ) return;
		var physics = kick.Body.GetComponent<ModelPhysics>();
		if ( !physics.IsValid() || physics.Model.Bones.GetBone( "MALE01 pelvis" ) is not { } pelvis ) return;

		// Blunt impacts move the whole ragdoll and apply the dampened kick at the pelvis.
		var impulse = WorldRotation.Forward.WithZ( 0.8f ) * (50000 * 0.5f * Units.InchesPerUnit);
		foreach ( var part in physics.Bodies )
			if ( part.Component.IsValid() ) part.Component.Velocity = impulse * 0.004f;
		foreach ( var part in physics.Bodies )
		{
			if ( part.Bone != pelvis.Index || !part.Component.IsValid() ) continue;
			part.Component.ApplyImpulseAt( center + Vector3.Random.Normal * (10 * Units.InchesPerUnit), impulse );
			break;
		}
	}
}
