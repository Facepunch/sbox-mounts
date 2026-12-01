using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Security Guard" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_barney", "barney", MonsterClass.PlayerAlly, 35, 16, 72, 145,
	Mount = "bhl", ArmorGroup = 10, Attack = NpcAttack.Bullet, Range = 1024, ProjectileModel = "rpgrocket",
	StrikeEvents = [3, 8, 10], Gibs = GibSet.Human, Blood = BloodColor.Red )]
public sealed class BrutalGuard : Personnel
{
	public enum Loadout { Random, Magnum, DesertEagle, Smg, Saw, Shotgun, RocketLauncher, Glock = 9, Unarmed }

	readonly record struct Firearm( int HolsteredBody, int Capacity, string Attack, string Sound, float Damage,
		float Spread, int Pellets = 1, float Range = 1024, int TracerFrequency = 4 );
	Firearm Weapon => Armament switch
	{
		Loadout.Magnum => new( 3, 6, "shootpython", "weapons/357_shot1.wav", 40, 0.01745f ),
		Loadout.DesertEagle => new( 5, 9, "shootpython", "weapons/desert_eagle_fire.wav", 34, 0.01745f ),
		Loadout.Smg => new( 7, 35, "shootmp5", "weapons/hks1.wav", 5, 0.08716f, Range: 2048 ),
		Loadout.Saw => new( 9, 50, "shootsaw", "weapons/saw_fire.wav", 6, 0.08716f, Range: 2048 ),
		Loadout.Shotgun => new( 11, 8, "shootshotgun", "weapons/sbarrel1.wav", 5, 0.13053f, 6, 2048, 1 ),
		Loadout.RocketLauncher => new( 13, 1, "shootrpg", "weapons/rocketfire1.wav", 150, 0.07f ),
		Loadout.Unarmed => default,
		_ => new( 1, 17, "shootglock", "weapons/pl_gun3.wav", 5, 0.01745f )
	};

	[Property, Sync( SyncFlags.FromHost ), Change( nameof( ArmamentChanged ) )]
	public Loadout Armament { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( HelmetChanged ) )]
	public bool NoHelmet { get; set; }
	[Property] public bool NoVest { get; set; }
	[Sync( SyncFlags.FromHost )] public int Ammo { get; private set; } = -1;

	protected override int PainVariants => 3;
	internal override string SentencePrefix => "BA";
	internal override string HelmetHitGroup => "hitgroup_10";
	internal override NpcSounds Sounds { get; } = new( "!BA_IDLE", "!BA_ATTACK", "barney/ba_pain", "barney/ba_die",
		"barney/ba_attack2.wav", Follow: "!BA_OK", Wait: "!BA_WAIT" );
	internal override void DeathSound() => EmitSound( $"{Sounds.Death}{Game.Random.Int( 1, 3 )}.wav", WorldPosition, VoiceVolume, SpeechPitch, this );
	internal override Vector3 AimOrigin => WorldPosition + Vector3.Up * 55;
	internal override Vector3 AimAt( GameObject target ) => TargetBodyPosition( target );
	internal override float AttackRange => Armament == Loadout.Unarmed ? 64 : base.AttackRange;
	internal override IEnumerable<StudioSequence> ExtraSequences =>
		[.. base.ExtraSequences, .. Activities( Ranged ), Find( "draw" ), Find( "drawrifle" ), Find( "drawrpg" ), Find( "reload" ), Find( "lowkick" ), Find( "highkick" )];

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		// The editor lists 7 and 8, but v3's spawn code falls through to Glock for both.
		var weapon = entity.GetInt( "weapons" );
		Armament = weapon is >= 0 and <= 6 or 9 or 10 ? (Loadout)weapon : Loadout.Glock;
		NoVest = (entity.SpawnFlags & 8) != 0;
		NoHelmet = (entity.SpawnFlags & 64) != 0;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost && Armament == Loadout.Random )
		{
			var selection = Game.Random.Int( 0, 5 );
			Armament = selection == 0 ? Loadout.Glock : (Loadout)selection;
		}
		base.OnStart();
	}

	internal override void OnModelLoaded( ModelLoader loader )
	{
		base.OnModelLoaded( loader );
		EyeHeight = 50;
	}

	internal override void ApplyEquipment()
	{
		Renderer.SetBodyGroup( "helmet", NoHelmet ? 1 : 0 );
		Renderer.SetBodyGroup( "weapon", Weapon.HolsteredBody + (EquipmentDrawn && Weapon.Capacity > 0 ? 1 : 0) );
		if ( Networking.IsHost && Ammo < 0 ) Ammo = Weapon.Capacity;
	}

	void ArmamentChanged( Loadout before, Loadout after )
	{
		if ( Networking.IsHost ) Ammo = Weapon.Capacity;
		if ( Renderer?.Model.IsValid() == true ) ApplyEquipment();
	}

	void HelmetChanged( bool before, bool after )
	{
		if ( Renderer?.Model.IsValid() == true ) ApplyEquipment();
	}

	internal override bool InAttackRange( GameObject target, Vector3 aim ) => Armament == Loadout.Unarmed
		? WorldPosition.Distance( target.WorldPosition ) <= AttackRange
		: base.InAttackRange( target, aim );

	internal override void BeginAttack( GameObject target )
	{
		var distance = WorldPosition.Distance( target.WorldPosition );
		if ( WorldRotation.Forward.Dot( (target.WorldPosition - WorldPosition).Normal ) < 0.5f ) return;
		if ( distance <= 64 && Find( TargetHullBounds( target ).Size.z < 40 ? "lowkick" : "highkick" ) is { } kick )
		{
			PlayAction( kick );
			return;
		}
		if ( Armament == Loadout.Unarmed ) return;
		var draw = Armament switch
		{
			Loadout.Smg or Loadout.Saw or Loadout.Shotgun => "drawrifle",
			Loadout.RocketLauncher => "drawrpg",
			_ => "draw"
		};
		if ( !EquipmentDrawn && Find( draw ) is { } drawClip ) PlayAction( drawClip );
		else if ( Ammo == 0 && Find( "reload" ) is { } reload ) PlayAction( reload );
		else if ( Find( Weapon.Attack ) is { } fire ) AttackWith( target, fire );
	}

	internal override void HandleActionEvent( int id )
	{
		switch ( id )
		{
			case 2: EquipmentDrawn = true; break;
			case 4: EquipmentDrawn = false; break;
			case 9: Ammo = Weapon.Capacity; break;
			case 12: TraceMelee( 70, 10, "club", out _ ); break;
			case 13: EmitSound( ReloadSound, AimOrigin ); break;
		}
	}

	string ReloadSound => Armament switch
	{
		Loadout.Magnum => "weapons/357_reload_open.wav",
		Loadout.DesertEagle => "weapons/desert_eagle_clipin.wav",
		Loadout.Shotgun => "weapons/scock1.wav",
		Loadout.RocketLauncher => "weapons/rpg_reload.wav",
		Loadout.Smg or Loadout.Saw => "weapons/mp5_clipin1.wav",
		_ => "weapons/glock_clipin1.wav"
	};

	internal override void FireBullet( GameObject target, Vector3 origin, Vector3 end )
	{
		if ( Ammo <= 0 ) return;
		Ammo--;
		var burst = Armament is Loadout.Smg or Loadout.Saw;
		if ( !burst || IsFirstStrike ) PlayGunshot( Weapon.Sound, origin );
		if ( Armament == Loadout.RocketLauncher )
		{
			var aim = Rotation.LookAt( end - origin );
			var direction = (aim.Forward + (aim.Right * Game.Random.Float( -1, 1 ) + aim.Up * Game.Random.Float( -1, 1 )) * Weapon.Spread).Normal;
			NpcProjectile.Fire<GuardRocket>( GameObject, ProjectilePath, Weapon.Damage, null, origin, direction, null );
			return;
		}
		TraceBullets( origin, end, Weapon.Pellets, Weapon.Damage, Weapon.Spread, Weapon.Range, Weapon.TracerFrequency );
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		if ( GetComponent<ScriptedActor>()?.PlayingDeath == true )
		{
			hit.Cancelled = true;
			return;
		}
		var groups = HitGroups( hit.DamageInfo );
		var tags = hit.DamageInfo.Tags;
		if ( groups.Has( HelmetHitGroup ) )
		{
			if ( !NoHelmet && (tags.Has( "bullet" ) || tags.Has( "slash" ) || tags.Has( "club" )) ) AbsorbHelmetHit( hit );
		}
		else if ( !NoVest && (groups.Has( "hitgroup_2" ) || groups.Has( "hitgroup_3" )) &&
			(tags.Has( "bullet" ) || tags.Has( "slash" ) || tags.Has( "blast" ) || tags.Has( "explosion" )) ) hit.AcceptedDamage *= 0.5f;
		base.ModifyDamage( hit );
	}

	internal override void OnEnemySpotted( GameObject target )
	{
		if ( CanStartConversation ) Say( "ATTACK", target, Game.Random.Float( 2.8f, 3.2f ) );
	}

	protected override void OnDeath( Component.IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && Renderer.IsValid() && Renderer.Model.IsValid() )
		{
			var grip = Renderer.GetAttachment( "attachment1" ) ?? WorldTransform.WithPosition( AimOrigin );
			var dropped = Armament switch
			{
				Loadout.Magnum => WeaponPickupLoader.Drop<Magnum>( grip ),
				Loadout.DesertEagle => WeaponPickupLoader.Drop<DesertEagle>( grip ),
				Loadout.Smg => WeaponPickupLoader.Drop<Mp5>( grip ),
				Loadout.Saw => WeaponPickupLoader.Drop<Saw>( grip ),
				Loadout.Shotgun => WeaponPickupLoader.Drop<Shotgun>( grip ),
				Loadout.RocketLauncher => WeaponPickupLoader.Drop<RocketLauncher>( grip ),
				Loadout.Glock => WeaponPickupLoader.Drop<Glock>( grip ),
				_ => false
			};
			if ( dropped ) Renderer.SetBodyGroup( "weapon", 0 );
		}
		base.OnDeath( death );
	}
}
