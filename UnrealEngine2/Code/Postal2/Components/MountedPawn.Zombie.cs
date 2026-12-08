using System.Collections.Generic;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool Zombie { get; set; }
	[Property] public float SwipeRange { get; set; }
	[Property] public string[] SpitSounds { get; set; }
	[Property] public string[] ZombieMoans { get; set; }

	[Property] public float WalkMoanChance { get; set; }
	[Property] public float WalkCheckInterval { get; set; }

	Weapons.Weapon zombiePickup;

	static void NoticeZombiePickup( Weapons.Weapon weapon, Weapons.Weapon.ZombieGrabSettings grab )
	{
		MountedPawn nearest = null;
		float best = grab.SearchRadius * grab.SearchRadius;
		foreach ( var pawn in weapon.Scene.GetAllComponents<MountedPawn>() )
		{
			if ( !pawn.Zombie || !pawn.UsesZombieController || pawn.Stationary || pawn.Health <= 0 || pawn.zombiePickup.IsValid() ) continue;
			float distance = pawn.WorldPosition.DistanceSquared( weapon.WorldPosition );
			if ( distance >= best || pawn.HasViolentWeapon ) continue;
			nearest = pawn;
			best = distance;
		}
		if ( nearest is null ) return;
		nearest.EndCurrentSchedule();
		nearest.zombiePickup = weapon;
	}

	sealed class ZombieGrabSchedule : BaseSchedule
	{
		Weapons.Weapon pickup;
		public override int Priority => SchedulePriorities.Combat;
		protected override bool ShouldCancel() => !pickup.IsValid() || pickup.IsHeld;

		protected override void OnStart()
		{
			pickup = ((MountedPawn)Npc).zombiePickup;
			if ( !ShouldCancel() ) AddTask( new Grab( pickup ) { Speed = Npc.Movement.RunSpeed } );
		}

		sealed class Grab( Weapons.Weapon pickup ) : MoveToTask( pickup.GameObject, pickup.ZombieGrab.GrabRadius )
		{
			protected override void OnEnd()
			{
				base.OnEnd();
				if ( Status != TaskResult.Success || !pickup.IsValid() || pickup.IsHeld ) return;
				float reach = 2 * pickup.ZombieGrab.GrabRadius;
				var nearest = pickup.GameObject.GetBounds().ClosestPoint( Npc.WorldPosition );
				if ( Npc.WorldPosition.DistanceSquared( nearest ) < reach * reach )
					Npc.GetComponent<BaseNpcInventory>()?.Add( pickup );
			}
		}

		protected override void OnEnd() => ((MountedPawn)Npc).zombiePickup = null;
	}

	TimeUntil nextWalkMoan;

	void CheckWalkMoan()
	{
		if ( nextWalkMoan > 0 || WalkCheckInterval <= 0 ) return;
		nextWalkMoan = WalkCheckInterval;
		if ( Movement.Status != Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Moving || Game.Random.Float() >= WalkMoanChance ) return;
		if ( HeadSevered ) Vocalize( SpitSounds, idle: true );
		else if ( Hmm is { Length: > 0 } lines ) PlayVoice( Game.Random.FromArray( lines ).Path, idle: true );
	}

	internal const float GestureFade = 0.1f;

	[Property] public Dictionary<string, float> Strikes { get; set; }
	[Property] public float SwipeDamage { get; set; }
	[Property] public float SmashDamage { get; set; }
	[Property] public float SmashChance { get; set; }
	[Property] public string[] AttackYells { get; set; }

	public record struct ZombiePursuit( float ChargeChance, float WalkTimeHalf, float ChargeTimeHalf, float PathCheckTime );
	[Property] public ZombiePursuit Pursuit { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnChargeStyleChanged ) )] bool AlternateCharge { get; set; }
	void OnChargeStyleChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "charge_style", after ? 1f : 0f );

	TimeUntil? reportZombieAt;

	void ReportZombie()
	{
		foreach ( var obj in Scene.FindInPhysics( new Sphere( EyePosition, ReportLooksRadius ) ) )
		{
			if ( obj.GetComponent<MountedPawn>() is not { WitnessSafeDistance: > 0, Health: > 0 } witness
				|| witness.Zombie || witness.opponent.IsValid() || witness.ActiveSchedule is PoliceWarningSchedule or PrepareArrestSchedule
				|| witness.ActiveSchedule?.Priority >= SchedulePriorities.Survival || !witness.CanWitness( GameObject ) ) continue;
			if ( witness.HasUsableWeapon )
			{
				witness.GetComponent<CarriedAccessories>()?.Drop();
				witness.Confront( GameObject );
				witness.Vocalize( witness.AttackAnimal );
			}
			else witness.FleeFromThreat( GameObject );
		}
	}

	void ReactToZombieHit( IDamageable.DamageEvent hit )
	{
		if ( hit.Instigator == GameObject || (hit.Instigator.IsValid() && !AllowsZombieOpponent( hit.Instigator )) ) return;
		var info = hit.DamageInfo;
		if ( ActiveSchedule is ZombieStrikeSchedule or ZombieSpitSchedule && info.Tags.Has( "blunt" ) && !info.Tags.Has( "slash" )
			&& info.Weapon?.GetComponent<Weapons.Sledge>() is null && info.Weapon?.GetComponent<Weapons.ThrownSledge>() is null ) return;
		var position = WorldTransform.PointToLocal( info.Position );
		PlayGesture( position.x < 0 ? "z_hitback" : position.y < 0 ? "z_hitright" : "z_hitleft" );
	}

	bool AllowsZombieOpponent( GameObject target ) => (Hero.IsValid() || !target.Tags.Has( "postal2_cowboss" ))
		&& (target.GetComponent<MountedPawn>() is not { Zombie: true } zombie
			|| (zombie.UsesZombieController && (!zombie.opponent.IsValid() || zombie.opponent == GameObject || zombie.opponent == Hero)) );

	bool CanHunt( GameObject target )
	{
		if ( !target.IsValid() || target == Hero || target == GameObject || target.Tags.Has( "postal2_headdog" )
			|| !AllowsZombieOpponent( target ) ) return false;
		return target.GetComponent<BaseNpc>() is { } npc ? npc.Health > 0 : target.GetComponent<PlayerController>().IsValid();
	}

	TimeUntil yieldUntil;

	bool MovingZombie => ActiveSchedule is WanderSchedule or ZombiePursuitSchedule
		&& Movement.Status == Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Moving;

	internal void OnZombieContact( GameObject actor )
	{
		if ( actor.GetComponent<MountedPawn>() is { UsesZombieController: true } other
			&& opponent != actor && other.opponent != GameObject )
		{
			if ( yieldUntil > 0 || other.yieldUntil > 0 ) return;
			if ( MovingZombie && other.MovingZombie )
			{
				var waiter = Game.Random.Float() < 0.5f ? this : other;
				waiter.yieldUntil = Game.Random.Float( 1f, 2f );
				waiter.EndCurrentSchedule();
				return;
			}
		}
		HuntIfIdle( actor );
	}

	sealed class YieldToZombieSchedule : BaseSchedule
	{
		protected override void OnStart()
		{
			Npc.Movement.Stop();
			AddTask( new WaitTask( ((MountedPawn)Npc).yieldUntil ) );
		}
	}

	void HearZombieSpeaker( GameObject speaker )
	{
		if ( !zombiePickup.IsValid() ) HuntIfIdle( speaker );
	}

	void HuntIfIdle( GameObject actor )
	{
		if ( Health > 0 && !Stationary && !IsLiveTarget( opponent ) && IsLiveTarget( actor ) && Hunt( actor ) )
			EndCurrentSchedule();
	}

	bool Hunt( GameObject target )
	{
		if ( !CanHunt( target ) ) return false;
		opponent = target;
		yieldUntil = 0;
		GetComponent<CarriedAccessories>()?.Drop();
		Vocalize( HeadSevered ? SpitSounds : ZombieMoans );
		return true;
	}

	BaseSchedule SelectZombiePursuit()
	{
		if ( yieldUntil > 0 ) return GetSchedule<YieldToZombieSchedule>();
		if ( !IsLiveTarget( opponent ) || opponent == Hero || opponent.GetComponent<BaseNpc>() is { Health: <= 0 } )
		{
			opponent = null;
			if ( !Hunt( Senses?.FindBestTarget() ) ) return null;
		}
		if ( InStrikeRange() && Strikes is { Count: > 0 } ) return GetSchedule<ZombieStrikeSchedule>();
		var distance = WorldPosition.Distance( opponent.WorldPosition );
		if ( distance < Spit.Range && Spit.Projectile.IsValid() && Strikes.ContainsKey( "z_spit" )
			&& Game.Random.Float() < Spit.Chance * (distance < 2 * SwipeRange ? 0.25f : 1) && HasLineOfSight( opponent ) )
			return GetSchedule<ZombieSpitSchedule>();
		return GetSchedule<ZombiePursuitSchedule>();
	}

	bool InStrikeRange() => WorldPosition.DistanceSquared( opponent.WorldPosition ) < SwipeRange * SwipeRange;

	void Strike( bool smash )
	{
		var forward = WorldRotation.Forward.WithZ( 0 );
		var origin = CollisionCenter + forward * (0.8f * GetComponent<NavMeshAgent>( true ).Radius);
		var impulse = -forward * ((smash ? 110 : 100) * Units.InchesPerUnit);
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, (smash ? 140 : 130) * Units.InchesPerUnit ) ) )
		{
			if ( obj == GameObject || obj == Hero || (smash && obj != opponent) || obj.GetComponent<IDamageable>() is not { } victim ) continue;
			var point = obj.GetComponent<Collider>()?.GetWorldBounds().Center ?? obj.WorldPosition;
			if ( Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( obj ).IgnoreDynamic().WithoutTags( "trigger" ).Run().Hit ) continue;
			var damage = new DamageInfo( smash ? SmashDamage : SwipeDamage, GameObject, GameObject ) { Origin = origin, Position = point, Impulse = impulse };
			damage.Tags.Add( "melee" );
			damage.Tags.Add( "slash" );
			if ( smash )
			{
				damage.Tags.Add( "crush" );
				damage.Tags.Add( "zombie_smash" );
			}
			victim.OnDamage( damage );
		}
	}

	sealed class ZombieStrikeSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Combat;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var zombie = (MountedPawn)Npc;
			zombie.Movement.Stop();
			zombie.Animation.SetLookTarget( zombie.opponent );
			var roll = Game.Random.Float();
			var name = roll < zombie.SmashChance ? (Game.Random.Float() < 0.5f && zombie.Strikes.ContainsKey( "z_smash_alt" ) ? "z_smash_alt" : "z_smash")
				: roll < 0.5f ? "z_swipeleft" : "z_swiperight";
			if ( !zombie.Strikes.TryGetValue( name, out var duration ) ) return;
			zombie.Vocalize( zombie.HeadSevered ? zombie.SpitSounds : zombie.AttackYells );
			zombie.PlayGesture( name );
			AddTask( new WaitTask( duration + GestureFade ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class ZombiePursuitSchedule : BaseSchedule
	{
		MoveToTask move;
		bool outsideSpitRange, charging;
		TimeUntil nextCheck;
		public override int Priority => SchedulePriorities.Combat;

		protected override void OnStart()
		{
			var zombie = (MountedPawn)Npc;
			outsideSpitRange = zombie.WorldPosition.Distance( zombie.opponent.WorldPosition ) >= zombie.Spit.Range;
			Npc.Animation.SetLookTarget( zombie.opponent );
			move = new MoveToTask( zombie.opponent ) { FaceTarget = zombie.opponent };
			SetPace( zombie, !outsideSpitRange && Game.Random.Float() < zombie.Pursuit.ChargeChance );
			AddTask( move );
		}

		void SetPace( MountedPawn zombie, bool charge )
		{
			charging = charge;
			move.Speed = charge ? Npc.Movement.RunSpeed : Npc.Movement.WalkSpeed;
			if ( charge ) zombie.AlternateCharge = Game.Random.Float() < 0.5f;
			float half = charge ? zombie.Pursuit.ChargeTimeHalf : zombie.Pursuit.WalkTimeHalf;
			nextCheck = 0.1f + Game.Random.Float( half, 2 * half );
		}

		protected override bool ShouldCancel()
		{
			var zombie = (MountedPawn)Npc;
			if ( !IsLiveTarget( zombie.opponent ) || (zombie.Strikes is { Count: > 0 } && zombie.InStrikeRange())
				|| (outsideSpitRange && zombie.WorldPosition.Distance( zombie.opponent.WorldPosition ) < zombie.Spit.Range) ) return true;
			if ( nextCheck > 0 ) return false;
			if ( zombie.HasLineOfSight( zombie.opponent ) ) return true;
			if ( charging ) SetPace( zombie, false );
			else if ( Game.Random.Float() < zombie.Pursuit.ChargeChance ) SetPace( zombie, true );
			else nextCheck = zombie.Pursuit.PathCheckTime;
			return false;
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}
}
