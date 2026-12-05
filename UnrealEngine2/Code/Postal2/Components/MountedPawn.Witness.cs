using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : Component.IDamageable.IEvents
{
	[Property] public float WitnessRange { get; set; }
	[Property] public float DogAttackRange { get; set; }
	[Property] public string[] AttackAnimal { get; set; }
	[Property] public bool GunCrazy { get; set; }
	[Property] public float Courage { get; set; }
	[Property] public string[] Screams { get; set; }
	Stimulus? lastGunshot;
	GameObject lastThreat;
	TimeUntil calm;
	Vector3? watchPosition;

	BaseSchedule ListenForGunshot()
	{
		if ( watchPosition is { } position )
		{
			watchPosition = null;
			return Watch( position );
		}
		if ( WitnessRange <= 0 || Senses?.Disturbance is not { Kind: StimulusKinds.Gunshot } shot || shot == lastGunshot ) return null;
		lastGunshot = shot;
		if ( calm > 0 || ActiveSchedule?.Priority >= SchedulePriorities.Alert ) return null;
		if ( BiteDamage > 0 )
		{
			if ( affection <= 0 || !Hero.IsValid() || ActiveSchedule is FetchSchedule { Carrying: true } || !shot.Source.IsValid() ) return null;
			if ( shot.Source.GetComponent<BaseNpc>()?.ActiveSchedule is not CombatEngageSchedule fight || fight.Target != Hero ) return null;
			quarry = shot.Source;
			return GetSchedule<DogAttackSchedule>();
		}
		if ( Police )
		{
			var investigate = GetSchedule<InvestigateSchedule>();
			investigate.TargetPosition = shot.Position;
			return investigate;
		}
		return Watch( shot.Position );
	}

	WatchNoiseSchedule Watch( Vector3 point )
	{
		var watch = GetSchedule<WatchNoiseSchedule>();
		watch.Position = point;
		return watch;
	}

	sealed class WatchNoiseSchedule : BaseSchedule
	{
		public Vector3 Position { get; set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			AddTask( new LookAtTask( Position ) );
			AddTask( new WaitTask( 1f ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		var victim = hit.Victim;
		var attacker = hit.Instigator;
		if ( !Networking.IsHost || Health <= 0 || WitnessRange <= 0 || hit.AcceptedDamage <= 0
			|| victim == GameObject || attacker == GameObject || victim == attacker || !attacker.IsValid() || !victim.IsValid()
			|| opponent.IsValid() || (calm > 0 && lastThreat == attacker) ) return;
		if ( !victim.GetComponent<BaseNpc>().IsValid() && !victim.GetComponent<PlayerController>().IsValid() ) return;
		var actor = attacker.GetComponent<BaseNpc>();
		if ( !actor.IsValid() && !attacker.GetComponent<PlayerController>().IsValid() ) return;
		if ( DogAttackRange > 0 && actor is MountedPawn { BiteDamage: > 0 } dog && hit.DamageInfo.Tags.Has( "slash" )
			&& dog.ActiveSchedule is DogAttackSchedule attack && attack.Target == victim )
		{
			if ( WorldPosition.DistanceSquared( dog.WorldPosition ) > DogAttackRange * DogAttackRange ) return;
			if ( !Police && PlayerIsFriend && dog.Hero.IsValid() && dog.Hero.GetComponent<PlayerController>().IsValid() )
				watchPosition = dog.WorldPosition;
			else if ( FarFirearm is not null )
			{
				opponent = attacker;
				Vocalize( AttackAnimal );
			}
			else
				danger = attacker;

			lastThreat = attacker;
			calm = 3f;
			EndCurrentSchedule();
			return;
		}
		if ( WorldPosition.DistanceSquared( victim.WorldPosition ) > WitnessRange * WitnessRange ) return;
		if ( BiteDamage > 0 && affection > 0 && actor is MountedPawn packmate && packmate.Hero == Hero
			&& packmate.ActiveSchedule is DogAttackSchedule bite && bite.Target == victim && hit.DamageInfo.Tags.Has( "slash" ) )
		{
			HelpCompanion( victim, defending: false );
			return;
		}
		if ( actor is MountedPawn other && ((Gang is { Length: > 0 } && Gang == other.Gang) || (Police && (other.Authority || other.FriendOfAuthority))) ) return;
		if ( !hit.DamageInfo.Tags.Has( "bullet" ) && !hit.DamageInfo.Tags.Has( "buckshot" ) )
		{
			var weapon = hit.DamageInfo.Weapon?.GetComponent<BaseCombatWeapon>();
			if ( !weapon.IsValid() || weapon is Weapons.Weapon { Violent: false } ) return;
		}

		if ( BiteDamage > 0 )
		{
			if ( victim == Hero ) HelpCompanion( attacker, defending: true );
			else if ( attacker == Hero ) HelpCompanion( victim, defending: false );
			return;
		}
		if ( !CanWitness( victim ) || !CanWitness( attacker ) ) return;
		lastThreat = attacker;
		calm = 3f;
		if ( FarFirearm is not null && Health >= FleeBelowHealth && (Police || Game.Random.Float() < Courage) )
		{
			bool helpingGang = Gang is { Length: > 0 } && victim.GetComponent<MountedPawn>()?.Gang == Gang;
			if ( Police || GunCrazy || helpingGang || attacker.GetComponent<PlayerController>().IsValid() )
				opponent = attacker;
			else
				watchPosition = attacker.WorldPosition;
		}
		else if ( SafeDistance > 0 )
		{
			danger = attacker;
			Vocalize( Screams );
		}
		else return;
		EndCurrentSchedule();
	}

	bool CanWitness( GameObject actor )
	{
		var delta = (actor.WorldPosition - WorldPosition).WithZ( 0 );
		if ( delta.LengthSquared > 1 && Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), delta ) > Senses.FieldOfView * 0.5f ) return false;
		var point = actor.GetComponent<BaseNpc>()?.EyePosition ?? actor.GetBounds().Center;
		var trace = Scene.Trace.Ray( EyePosition, point ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( actor ).WithoutTags( "trigger" ).Run();
		return !trace.Hit;
	}
}
