using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Human Grunt" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_human_grunt", "hgrunt", MonsterClass.HumanMilitary, 60, 16, 72, 160,
	Mount = "bhl", ArmorGroup = 11, Attack = NpcAttack.Bullet, Damage = 4, Range = 2048,
	ProjectileModel = "grenade", StrikeEvents = [4, 5, 6], Gibs = GibSet.Human, Blood = BloodColor.Red )]
public sealed class BrutalGrunt : HumanGrunt
{
	// The values are the weapon bodygroup indices in v3's hgrunt.mdl.
	public enum Armament { M4A1 = 1, Smg, Mp40, Shotgun, Saw, Glock, Sniper }

	[Property, Sync( SyncFlags.FromHost ), Change( nameof( EquipmentUpdated ) )]
	public Armament Firearm { get; set; } = Armament.Smg;

	[Sync( SyncFlags.FromHost ), Change( nameof( FirearmDropped ) )] bool Dropped { get; set; }

	bool _standing;
	int _burstsRemaining;
	GameObject _burstTarget;

	readonly record struct FirearmSettings( string Sequence, int Capacity, string Sound, int Pellets, float Damage, float Spread, float Range = 2048 );

	FirearmSettings Settings => Firearm switch
	{
		Armament.Shotgun => new( "shotgun", 8, "weapons/sbarrel1.wav", 5, 6, 0.13053f ),
		Armament.M4A1 => new( "m4a1", 30, "weapons/m4a1_fire.wav", 1, 5, 0.08716f ),
		Armament.Saw => new( "saw", 50, "weapons/saw_fire.wav", 1, 6, 0.08716f ),
		Armament.Mp40 => new( "mp40", 32, "weapons/mp40_fire.wav", 1, 4, 0.08716f ),
		Armament.Glock => new( "glock", 17, "weapons/pl_gun3.wav", 1, 7, 0.08716f ),
		Armament.Sniper => new( "m40a1", 5, "weapons/sniper_fire.wav", 1, 25, 0.02618f, 2200 ),
		_ => new( "mp5", 30, "weapons/hks1.wav", 1, 4, 0.08716f )
	};

	internal override string BurstWeapon => Settings.Sequence;
	protected override int Capacity => Settings.Capacity;
	internal override float KickDamage => 8;
	internal override float AttackRange => Settings.Range;
	internal override Vector3 AimOrigin => WorldPosition + Vector3.Up * (_standing ? 60 : 48);
	internal override bool CanShootFromRope => !Dropped && base.CanShootFromRope;
	internal override string[] ExtraActions =>
	[
		.. base.ExtraActions,
		"standing_m4a1", "crouching_m4a1", "reload_m4a1",
		"standing_saw", "crouching_saw", "reload_saw",
		"standing_mp40", "crouching_mp40", "reload_mp40",
		"standing_glock", "reload_glock", "standing_m40a1", "crouching_m40a1"
	];

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		var flags = entity.GetInt( "weapons" );
		if ( flags == 0 ) flags = 3;

		Firearm = flags switch
		{
			_ when (flags & 8) != 0 => Armament.Shotgun,
			_ when (flags & 32) != 0 => Armament.M4A1,
			_ when (flags & 64) != 0 => Armament.Saw,
			_ when (flags & 128) != 0 => Armament.Mp40,
			_ when (flags & 256) != 0 => Armament.Glock,
			_ when (flags & 512) != 0 => Armament.Sniper,
			_ => Armament.Smg
		};
		Weapon = (flags & 4) != 0 ? Loadout.RifleWithGrenadeLauncher : Loadout.FromModelBody;
		HandGrenades = (flags & 2) != 0;
	}

	internal override void ApplyEquipment()
	{
		Renderer.SetBodyGroup( "weapon", Dropped ? 0 : (int)Firearm );
		if ( Networking.IsHost && Ammo < 0 ) Ammo = Capacity;
	}

	void EquipmentUpdated( Armament before, Armament after )
	{
		if ( Renderer?.Model.IsValid() != true ) return;
		if ( Networking.IsHost && !Dropped ) Ammo = Capacity;
		ApplyEquipment();
	}

	void FirearmDropped( bool before, bool after )
	{
		if ( Renderer?.Model.IsValid() == true ) ApplyEquipment();
	}

	internal override bool TryOccludedAttack( GameObject target ) => (!HasLauncher || !Dropped) && base.TryOccludedAttack( target );

	internal override void BeginAttack( GameObject target )
	{
		var offset = target.WorldPosition - WorldPosition;
		if ( offset.Length <= 64 && WorldRotation.Forward.Dot( offset.Normal ) >= 0.7f &&
			target.GetComponent<ClassicSnark>() is null && Find( "frontkick" ) is { } kick )
		{
			PlayAction( kick );
			return;
		}
		if ( Dropped || (HasLauncher && TryOccludedAttack( target )) || FriendlyInLine( target ) ) return;
		if ( Ammo == 0 )
		{
			PlayAction( Find( $"reload_{BurstWeapon}" ) ?? Find( "reload_mp5" ) );
			return;
		}
		if ( _burstsRemaining == 0 || _burstTarget != target )
		{
			_burstTarget = target;
			_burstsRemaining = 4;
			if ( Game.Random.Int( 0, 9 ) == 0 ) _standing = Game.Random.Int( 0, 1 ) == 1;
		}
		_burstsRemaining--;
		var stance = _standing ? "standing" : "crouching";
		AttackWith( target, Find( $"{stance}_{BurstWeapon}" ) ?? Find( $"standing_{BurstWeapon}" ) );
	}

	internal override void FireBullet( GameObject target, Vector3 origin, Vector3 end )
	{
		if ( Dropped || Ammo <= 0 || FriendlyInLine( target ) ) return;
		var gun = Settings;
		if ( IsFirstStrike ) PlayGunshot( gun.Sound, origin );
		Ammo--;
		EjectShell( origin - (end - origin).Normal * 24, WorldRotation, Firearm == Armament.Shotgun, Definition.Mount );
		TraceBullets( origin, end, gun.Pellets, gun.Damage, gun.Spread, gun.Range, tracerFrequency: gun.Pellets > 1 ? 0 : 4 );
	}

	internal override void HandleActionEvent( int id )
	{
		if ( id != 11 )
		{
			base.HandleActionEvent( id );
			return;
		}
		if ( !Dropped ) Dropped = DropFirearm( Renderer, Firearm );
	}

	internal override void OnGibbed()
	{
		if ( !Dropped ) Dropped = DropFirearm( Renderer, Firearm, toss: true );
	}

	internal override NpcCorpse AddCorpseComponent( GameObject go )
	{
		var corpse = go.AddComponent<BrutalGruntCorpse>();
		corpse.Firearm = Firearm;
		corpse.Dropped = Dropped;
		return corpse;
	}

	internal static bool DropFirearm( SkinnedModelRenderer renderer, Armament firearm, bool toss = false )
	{
		if ( renderer?.Model.IsValid() != true ) return false;
		var grip = renderer.GetAttachment( "attachment1" ) ?? renderer.WorldTransform;
		return firearm switch
		{
			Armament.Smg => WeaponPickupLoader.Drop<Mp5>( grip, toss ),
			Armament.Shotgun => WeaponPickupLoader.Drop<Shotgun>( grip, toss ),
			Armament.Glock => WeaponPickupLoader.Drop<Glock>( grip, toss ),
			Armament.M4A1 => WeaponPickupLoader.Drop<M4A1>( grip, toss ),
			Armament.Mp40 => WeaponPickupLoader.Drop<Mp40>( grip, toss ),
			Armament.Saw => WeaponPickupLoader.Drop<Saw>( grip, toss ),
			Armament.Sniper => WeaponPickupLoader.Drop<M40A1>( grip, toss ),
			_ => false
		};
	}
}
