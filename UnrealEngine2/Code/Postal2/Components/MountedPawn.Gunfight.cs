using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : BaseCombatWeapon.IEvents
{
	[Property] public string WeaponBone { get; set; } = "MALE01 r hand";
	[Property] public string[] StartingWeapons { get; set; }
	[Property] public string FarFirearm { get; set; }
	[Property] public string CloseFirearm { get; set; }
	[Property] public float WeaponChangeDistance { get; set; }
	[Property] public float FleeBelowHealth { get; set; }
	[Property] public float HolsterFrequency { get; set; }
	[Property] public bool DrawWeaponWhenIdle { get; set; }
	[Property] public bool Authority { get; set; }
	[Property] public bool FriendOfAuthority { get; set; }
	[Property] public bool Animal { get; set; }
	[Property] public bool Police { get; set; }
	GameObject opponent;
	internal GameObject CombatTarget => opponent.IsValid() ? opponent : null;
	GameObject warningTarget;
	BaseNpcInventory inventory;

	internal bool HasViolentWeapon => FarFirearm is not null || GetComponent<BaseNpcInventory>()?.Items.Any(
		item => item is BaseCombatWeapon && item is not Weapons.Weapon { Violent: false } ) == true;

	bool HasUsableWeapon => FarFirearm is not null || CarriedWeapon().IsValid();

	static bool CanFightWith( BaseCombatWeapon weapon ) => weapon is { UsableByNpcs: true }
		&& (weapon is Weapons.Firearm or Weapons.ScissorsWeapon or Weapons.GrenadeWeapon { NpcCharge: not null } || weapon is Weapons.MeleeWeapon { Violent: true } melee && Weapons.MeleeWeapon.HasNpcSwing( melee.PawnFiringMode ));

	BaseCombatWeapon CarriedWeapon()
	{
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		if ( !inventory.IsValid() ) return null;
		if ( inventory.ActiveItem is BaseCombatWeapon active && CanFightWith( active ) ) return active;
		return inventory.Items.OfType<BaseCombatWeapon>().FirstOrDefault( CanFightWith );
	}

	internal Ray WeaponAim( Vector3 fireOffset )
	{
		var origin = EyePosition + WorldRotation * fireOffset;
		return new Ray( origin, opponent.IsValid() ? (CalculateAimPoint( opponent ) - origin).Normal : WorldRotation.Forward );
	}

	[Property] public string[] SpotSounds { get; set; }
	[Property] public float SpotSoundChance { get; set; }
	[Property] public float EnemyAbandonRadius { get; set; }

	PlayerController protectedPlayer;

	void FindProtectedPlayer()
	{
		if ( protectedPlayer.IsValid() && protectedPlayer.Active ) return;
		protectedPlayer = null;
		float nearest = float.MaxValue;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			float distance = WorldPosition.DistanceSquared( player.WorldPosition );
			if ( !player.Active || distance >= nearest ) continue;
			nearest = distance;
			protectedPlayer = player;
		}
	}

	bool WithinPlayerRange( GameObject target ) => !protectedPlayer.IsValid()
		|| protectedPlayer.WorldPosition.DistanceSquared( target.WorldPosition ) <= EnemyAbandonRadius * EnemyAbandonRadius;

	[Property] public float DeathWeaponDropSpeed { get; set; }

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		// Release carried items and put the phone away before the renderer is cloned for the corpse.
		if ( ActiveSchedule is FetchSchedule or PhoneCallSchedule ) EndCurrentSchedule();
		if ( GetComponent<BaseNpcInventory>() is { } items )
		{
			var active = items.ActiveItem;
			var velocity = GetVelocity( GameObject );
			var center = CollisionCenter;
			var radius = GetComponent<NavMeshAgent>( true ).Radius;
			foreach ( var item in items.Items )
			{
				if ( item is not (BaseCombatWeapon or PowerupPickup) ) continue;
				if ( item is BaseCombatWeapon weapon && weapon.UsesAmmo && weapon.Clip1 <= 0 && weapon.Ammo1 <= 0 && weapon.Clip2 <= 0 && weapon.Ammo2 <= 0 ) continue;
				items.Drop( item );
				if ( !item.IsValid() || item.Inventory.IsValid() ) continue;
				if ( item is Weapons.Firearm firearm ) firearm.RollDeathPickupAmmo();
				bool equipped = item is BaseCombatWeapon && item == active;
				var rotation = equipped ? WorldRotation : Rotation.FromYaw( Game.Random.Float( 360 ) );
				item.WorldRotation = rotation;
				item.WorldPosition = equipped && DeathWeaponDropSpeed > 0 ? center : center + (Vector3.Up + rotation.Forward * 0.3f) * radius;
				if ( item.GetComponent<Rigidbody>() is { } body )
					body.Velocity = DeathToss( velocity, equipped, item is PowerupPickup );
			}
		}
		base.OnDeath( death );
	}

	Vector3 DeathToss( Vector3 velocity, bool equipped, bool powerup )
	{
		if ( !equipped )
			return Vector3.Random.Normal.WithZ( powerup ? 0.4f : 0.5f ) * (100 * Units.InchesPerUnit + Game.Random.Float() * (velocity.Length + 300 * Units.InchesPerUnit));
		if ( DeathWeaponDropSpeed > 0 )
			return new Vector3( Game.Random.Float() - Game.Random.Float(), Game.Random.Float() - Game.Random.Float(), Game.Random.Float() ) * DeathWeaponDropSpeed;
		if ( velocity.LengthSquared > 0 )
			return (velocity.Normal + Vector3.Random.Normal * 0.5f).Normal * (velocity.Length + 280 * Units.InchesPerUnit);
		return (WorldRotation.Forward * Game.Random.Float( 127 ) + Vector3.Up * Game.Random.Float( 255 )) * Units.InchesPerUnit;
	}

	void TossWeapon()
	{
		if ( GetComponent<BaseNpcInventory>() is not { ActiveItem: BaseCombatWeapon weapon } items ) return;
		var path = weapon.GameObject.PrefabInstanceSource;
		items.Drop( weapon );
		if ( !weapon.IsValid() || weapon.Inventory.IsValid() ) return;

		var agent = GetComponent<NavMeshAgent>( true );
		weapon.WorldRotation = WorldRotation;
		weapon.WorldPosition = WorldPosition + Vector3.Up * (agent.Height * 0.5f + agent.Radius) + WorldRotation.Forward * (0.3f * agent.Radius);
		if ( weapon.GetComponent<Rigidbody>() is { } body )
			body.Velocity = (WorldRotation.Forward * 500 + Vector3.Up * 220) * Units.InchesPerUnit;

		if ( CloseFirearm == path ) CloseFirearm = null;
		if ( FarFirearm == path ) FarFirearm = CloseFirearm;
		WeaponChangeDistance = 0;
	}

	void DrawFirearm()
	{
		if ( FarFirearm is { } path ) EquipWeapon( path );
		else if ( CarriedWeapon() is { } carried && inventory.ActiveItem != carried ) inventory.Switch( carried );
	}

	BaseSchedule SelectGunfight()
	{
		if ( pendingSideStep is { } step )
		{
			pendingSideStep = null;
			if ( IsLiveTarget( step.Target ) && step.Target == opponent ) return step;
		}
		if ( opponent is null )
		{
			warningTarget = null;
			return null;
		}
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		if ( !IsLiveTarget( opponent ) )
		{
			inventory?.Switch( null, allowHolster: true );
			opponent = null;
			return null;
		}

		var active = inventory?.ActiveItem as BaseCombatWeapon;
		float threshold = WeaponChangeDistance;
		if ( active.IsValid() ) threshold *= active.GameObject.PrefabInstanceSource == CloseFirearm ? 1.2f : 0.8f;
		var path = WorldPosition.Distance( opponent.WorldPosition ) < threshold ? CloseFirearm : FarFirearm;
		if ( path is null )
		{
			active = CarriedWeapon();
			if ( !active.IsValid() )
			{
				danger = opponent;
				opponent = null;
				return null;
			}
			if ( active != inventory.ActiveItem ) inventory.Switch( active );
		}
		else if ( !active.IsValid() || active.GameObject.PrefabInstanceSource != path )
		{
			active = EquipWeapon( path );
			if ( !active.IsValid() ) return null;
		}
		if ( ActiveSchedule is WarnPeopleSchedule warning && warning.Target == opponent ) return warning;
		if ( warningTarget != opponent )
		{
			if ( SafeDistance > 0 ) GetComponent<CarriedAccessories>()?.Drop();
			warningTarget = opponent;
			if ( SpotSoundChance > 0 && Game.Random.Float() < SpotSoundChance ) Vocalize( SpotSounds, interrupt: true );
			if ( active is Weapons.Weapon && WarnPeople > 0 && Game.Random.Float() < WarnPeople && WarnBystanders() is { } shout ) return shout;
		}
		var engage = GetSchedule<CombatEngageSchedule>();
		if ( ActiveSchedule != engage )
		{
			if ( ActiveSchedule is ClearShotSchedule moving ) return moving;
			var clearShot = !Stationary && active is Weapons.Firearm ? CheckLineOfFire() : null;
			ReportDrawnWeapon();
			if ( clearShot is not null ) return clearShot;
		}
		engage.Target = opponent;
		engage.Weapon = active;
		engage.EngageSpeed = Movement.RunSpeed;
		return engage;
	}

	BaseInventoryItem FindWeapon( string path ) =>
		inventory.Items.FirstOrDefault( item => item.GameObject.PrefabInstanceSource == path );

	BaseCombatWeapon EquipWeapon( string path )
	{
		if ( path is null ) return null;
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		var item = FindWeapon( path );
		if ( item is null && path == Handcuffs ) item = inventory.Pickup( path );
		if ( item is not BaseCombatWeapon weapon ) return null;
		if ( inventory.ActiveItem != weapon ) inventory.Switch( weapon );
		return weapon;
	}

	public override Relationship GetRelationship( GameObject other )
	{
		if ( EnemyAbandonRadius > 0 && other.IsValid() )
		{
			bool prey = other != GameObject && other.GetComponent<BaseNpc>() is { Health: > 0 } target && target is not MountedPawn { Animal: true };
			return (prey || other == opponent) && WithinPlayerRange( other ) ? new( Disposition.Hostile ) : new( Disposition.Neutral );
		}
		if ( other.IsValid() && other == opponent ) return new( Disposition.Hostile );
		if ( RaptorRoarTime > 0 && other.IsValid() && other != GameObject && other != Hero
			&& (other.GetComponent<BaseNpc>() is { Health: > 0 } || other.GetComponent<PlayerController>().IsValid())
			&& !SameGang( other.GetComponent<MountedPawn>() ) ) return new( Disposition.Hostile );
		if ( Zombie && CanHunt( other ) ) return new( Disposition.Hostile );
		if ( PlayerIsEnemy && SafeDistance > 0 && !Stationary && other.IsValid() && other.GetComponent<PlayerController>().IsValid() )
		{
			if ( !HasViolentWeapon ) return new( Disposition.Fearful );
			if ( WorldPosition.DistanceSquared( other.WorldPosition ) < RecognitionRange * RecognitionRange ) return new( Disposition.Hostile );
		}
		const float searchRadius = 512 * Units.InchesPerUnit;
		if ( other.IsValid() && HatesGang( other ) && WorldPosition.DistanceSquared( other.WorldPosition ) < searchRadius * searchRadius )
			return new( Disposition.Hostile );
		if ( Cat.IsValid() && other.IsValid() && CatchableCat.IsRunner( other ) ) return new( Disposition.Fearful );
		return base.GetRelationship( other );
	}

	void UpdateWeaponPose( BaseInventoryItem previous, BaseInventoryItem current )
	{
		if ( !Renderer.IsValid() ) return;
		var parameters = Renderer.Animation.Parameters;
		var weapon = current as BaseCombatWeapon;
		bool armed = weapon.IsValid() && weapon is not Weapons.Weapon { Violent: false }
			&& (FarFirearm is not null || CanFightWith( weapon ));
		if ( armed ) parameters.TrySet( "gun_style", weapon switch
		{
			Weapons.MeleeWeapon { PawnFiringMode: "SHOVEL1" } => 2f,
			Weapons.MeleeWeapon { PawnFiringMode: "BATON1" } => 3f,
			Weapons.MeleeWeapon { PawnFiringMode: "BASEBALLBAT1" } => 4f,
			Weapons.ScissorsWeapon or Weapons.GrenadeWeapon => 5f,
			Weapons.Fists => 6f,
			_ => weapon.HoldType == WeaponHolds.Pistol ? 0f : 1f
		} );
		parameters.TrySet( "gun_weight", armed ? 1f : 0f );
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !Renderer.IsValid() || (FarFirearm is null && !CanFightWith( weapon )) ) return;
		var parameters = Renderer.Animation.Parameters;
		if ( name == WeaponEvents.Attack && weapon is Weapons.Fists fists )
			parameters.TrySet( "punch", fists.SwingTrigger switch { "left_jab" => 0f, "alt_right_jab" => 2f, "alt_right_uppercut" => 3f, _ => 1f } );
		if ( name == WeaponEvents.Deploy ) parameters.TryTrigger( "gun_draw" );
		if ( name == WeaponEvents.Attack && weapon is Weapons.GrenadeWeapon )
		{
			parameters.TryTrigger( "grenade_throw" );
			return;
		}
		if ( name == WeaponEvents.Attack && Animation.IsValid() && Animation.IsGrounded && (weapon is Weapons.MeleeWeapon or Weapons.ScissorsWeapon || Animation.MoveVelocity.WithZ( 0 ).LengthSquared < 1) )
			parameters.TryTrigger( "gun_fire" );
		if ( name == WeaponEvents.Reload ) parameters.TryTrigger( "gun_reload" );
	}
}
