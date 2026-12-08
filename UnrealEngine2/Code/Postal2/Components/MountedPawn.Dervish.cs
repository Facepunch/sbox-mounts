using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float? TakesDervishDamage { get; set; }

	[Property] public bool FleesAttachedCat { get; set; }

	internal void CatAttached( GameObject cat )
	{
		if ( !FleesAttachedCat || Stationary || opponent == cat || danger == cat || ActiveSchedule is EscapeSchedule escape && escape.Attacker == cat ) return;
		opponent = null;
		FleeFromThreat( cat );
	}

	bool HandleDervishHit( GameObject attacker, float damage )
	{
		if ( damage <= 0 || Cat?.Dervish is not { } settings ) return false;
		if ( Cat.Whirling )
		{
			var victim = PlayerIsEnemy && Cat.SpinPhase == CatchableCat.DervishPhase.Attacking ? (ActiveSchedule as DervishSchedule)?.Attacker : null;
			EndCurrentSchedule();
			if ( IsLiveTarget( victim ) && victim.GetComponent<PlayerController>().IsValid() )
			{
				observation = SpinAt( victim, afterLanding: true );
				return true;
			}
			return false;
		}
		if ( !(Cat.HasUsedCatnip || settings.AlwaysEligible) || Game.Random.Float() >= settings.HurtChance ) return false;
		EndCurrentSchedule();
		danger = null;
		observation = SpinAt( attacker );
		return true;
	}

	BaseSchedule EscapeOrFightDog( EscapeSchedule escape )
	{
		if ( Cat?.Dervish is not { } settings || escape.NoisePosition.HasValue || !escape.Attacker.Tags.Has( "postal2_dog" )
			|| !IsLiveTarget( escape.Attacker ) || Game.Random.Float() >= settings.ChaserChance ) return escape;
		hissBeforeEscape = false;
		return SpinAt( escape.Attacker );
	}

	DervishSchedule SpinAt( GameObject target, bool afterLanding = false )
	{
		var chase = GetSchedule<DervishSchedule>();
		chase.Attacker = target;
		chase.AfterLanding = afterLanding;
		return chase;
	}

	sealed class DervishSchedule : BaseSchedule
	{
		public GameObject Attacker;
		public bool AfterLanding;
		TimeUntil expiry;
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			var settings = pawn.Cat.Dervish.Value;
			AddTask( new RakeTask( this, settings ) );
		}

		public void StartChase( CatchableCat cat, float duration )
		{
			cat.SpinPhase = CatchableCat.DervishPhase.Chasing;
			expiry = Game.Random.Float( duration * 0.5f, duration );
		}

		protected override bool ShouldCancel() => !IsLiveTarget( Attacker ) || (expiry <= 0 && ((MountedPawn)Npc).Cat.SpinPhase == CatchableCat.DervishPhase.Chasing);

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Cat.SpinPhase = CatchableCat.DervishPhase.Idle;
			pawn.Movement.Stop();
			if ( pawn.Health > 0 && pawn.Cat.Dervish.Value.EndSound is { } sound ) PlaySoundAt( sound, pawn.WorldPosition );
			Attacker = null;
		}
	}

	sealed class RakeTask( DervishSchedule chase, CatchableCat.DervishSettings settings ) : BaseTask
	{
		TimeUntil repath, nextHit, giveUp;
		float? stopHealth;
		Vector3 offset, velocity, releaseOffset;
		MovementLayer previousMover;
		Collider hull;
		bool wasTrigger;

		protected override TaskResult OnUpdate()
		{
			var pawn = (MountedPawn)Npc;
			var victim = chase.Attacker;
			if ( !pawn.Cat.Whirling )
			{
				if ( chase.AfterLanding && !pawn.Animation.IsGrounded ) return TaskResult.Running;
				chase.StartChase( pawn.Cat, settings.Duration );
			}
			var other = victim.GetComponent<BaseNpc>();
			var receiver = victim.GetComponentInChildren<IDamageable>();
			if ( receiver is null ) return TaskResult.Success;
			var bounds = victim.GetComponent<Collider>()?.GetWorldBounds() ?? victim.GetBounds();
			if ( !previousMover.IsValid() )
			{
				hull = pawn.GetComponent<Collider>();
				var cat = hull.GetWorldBounds();
				var contact = bounds.ClosestPoint( cat.Center );
				if ( cat.ClosestPoint( contact ).Distance( contact ) > 5 * Units.InchesPerUnit || !pawn.HasLineOfSight( victim ) )
				{
					if ( repath <= 0 )
					{
						Npc.Movement.MoveTo( contact, 5 * Units.InchesPerUnit, settings.Speed );
						repath = 0.25f;
					}
					return TaskResult.Running;
				}
				if ( victim.Tags.Has( "postal2_cat" ) ) return TaskResult.Success;
				if ( settings.Sever.TryApply( pawn.GameObject, other ) ) return TaskResult.Success;
				Npc.Movement.Stop();
				previousMover = pawn.Movement;
				pawn.SetMovement( pawn.GetComponent<FlyingLayer>( true ) );
				wasTrigger = hull.IsTrigger;
				hull.IsTrigger = true;
				releaseOffset = victim.WorldTransform.PointToLocal( pawn.WorldPosition );
				velocity = new Vector3( Game.Random.Float( -40, 40 ), Game.Random.Float( -40, 40 ), Game.Random.Float( 60, 90 ) ) * Units.InchesPerUnit;
				pawn.Cat.SpinPhase = CatchableCat.DervishPhase.Attacking;
				pawn.AlertAnimalAttackWitnesses( victim );
				nextHit = 0.4f;
				giveUp = settings.AttachTimeout;
				if ( other is MountedPawn person )
				{
					if ( person.TakesDervishDamage < 1 ) stopHealth = person.Health - person.MaxHealth * person.TakesDervishDamage;
					person.CatAttached( pawn.GameObject );
				}
			}
			if ( other.IsValid() && stopHealth is { } stop && other.Health < stop ) return TaskResult.Success;
			if ( settings.AttachTimeout > 0 && giveUp <= 0 ) return TaskResult.Success;

			var origin = bounds.Center;
			if ( other is MountedPawn && other.Renderer is { } visual && visual.Model.Bones.GetBone( "MALE01 spine1" ) is { } spine
				&& visual.TryGetBoneTransform( spine, out var pose ) ) origin = pose.Position;
			var limit = bounds.Size * new Vector3( 0.1f, 0.1f, 0.15f );
			var next = offset + velocity * Time.Delta;
			offset = next.Clamp( new Vector3( -limit.x, -limit.y, 0 ), limit );
			if ( next.x != offset.x ) velocity.x = -velocity.x;
			if ( next.y != offset.y ) velocity.y = -velocity.y;
			if ( next.z != offset.z ) velocity.z = -velocity.z;
			pawn.WorldPosition = origin + offset;
			if ( nextHit > 0 ) return TaskResult.Running;

			nextHit += 0.4f;
			var health = receiver.Health;
			var hit = new DamageInfo( settings.Damage, pawn.GameObject, pawn.GameObject ) { Position = pawn.WorldPosition, Impulse = Vector3.Random.Normal * (10000 * Units.InchesPerUnit) };
			hit.Tags.Add( "slash" );
			receiver.OnDamage( hit );
			if ( receiver is not Component { IsValid: true } ) return TaskResult.Success;
			if ( health > 0 && receiver.Health <= 0 ) return TaskResult.Success;
			if ( receiver.Health < health ) giveUp = settings.AttachTimeout;
			return TaskResult.Running;
		}

		protected override void OnEnd()
		{
			if ( !previousMover.IsValid() ) return;
			if ( chase.Attacker.IsValid() ) Npc.WorldPosition = chase.Attacker.WorldTransform.PointToWorld( releaseOffset );
			hull.IsTrigger = wasTrigger;
			Npc.SetMovement( previousMover );
		}
	}
}
