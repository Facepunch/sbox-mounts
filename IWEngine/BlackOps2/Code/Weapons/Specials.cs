namespace BlackOps2;

/// <summary>The weapons that need more than a trigger.</summary>
enum Special { None, Slip, Slow, Jet, Acid, Air, Fire, Lightning, Water }

sealed partial class GunKind
{
	public const int MostCharge = 3;

	public Special Special => Weapon.Name switch
	{
		_ when Weapon.Name.StartsWith( "slipgun" ) => Special.Slip,
		_ when Weapon.Name.StartsWith( "slowgun" ) => Special.Slow,
		_ when Weapon.Name.StartsWith( "jetgun" ) => Special.Jet,
		_ when Weapon.Name.StartsWith( "blundersplat" ) => Special.Acid,
		_ when Weapon.Name.StartsWith( "staff_air" ) => Special.Air,
		_ when Weapon.Name.StartsWith( "staff_fire" ) => Special.Fire,
		_ when Weapon.Name.StartsWith( "staff_lightning" ) => Special.Lightning,
		_ when Weapon.Name.StartsWith( "staff_water" ) => Special.Water,
		_ => Special.None
	};
	/// <summary>Has a page of its own in the spawn menu, together with the famous ones that fire like other guns.</summary>
	public bool IsWonder => Special != Special.None || Weapon.Name.StartsWith( "ray_gun" ) || Weapon.Name.StartsWith( "raygun_mark2" ) || Weapon.Name.StartsWith( "blundergat" );
	/// <summary>It runs for as long as the trigger is held, until it gets too hot. It has no ammo.</summary>
	public bool Overheats => Special is Special.Slow or Special.Jet;
	/// <summary>Holding the trigger makes the next shot stronger.</summary>
	public bool Charges => Upgraded && Special >= Special.Air;
	/// <summary>The game has a gun for each strength of a charged shot, which nobody can hold.</summary>
	public bool IsCharge => Weapon.Name.EndsWith( "_upgraded2_zm" ) || Weapon.Name.EndsWith( "_upgraded3_zm" );
	/// <summary>What its element is called in the names of sounds.</summary>
	public string Element => Special switch { Special.Air => "airstaff", Special.Fire => "firestaff", Special.Lightning => "lightningstaff", _ => "waterstaff" };

	/// <summary>What a shot that was charged for this long counts as.</summary>
	public GunKind ChargedTo( int level ) => level < 2 || !Charges ? this : _host.GetGun( Weapon.Name.Replace( UpgradedSuffix, $"_upgraded{level}_zm" ) ) ?? this;
}

/// <summary>What the special weapons do when they fire, on the host.</summary>
static class Specials
{
	const float DartRange = 1500, DartCone = 15;
	const float ZapRange = 660, ZapWidth = 48;
	const float PullRange = 2048, PullWidth = 0.7f, KnockRange = 256, GrindRange = 128, ItemRange = 500, ItemSpeed = 250;
	const float IceRange = 600, IceCone = 12.5f, FireSpread = 4;
	const float BlownPush = 26000, BossGrind = 50;

	internal static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>Everyone that a special weapon can reach from a spot.</summary>
	public static Zombie[] Near( Scene scene, Vector3 at, float radius ) => scene.GetAllComponents<Zombie>().Where( x => x.CanSuffer && x.Middle.Distance( at ) <= radius ).OrderBy( x => x.Middle.DistanceSquared( at ) ).ToArray();

	public static bool Sees( Scene scene, Vector3 from, Zombie zombie ) => !scene.Trace.Ray( from, zombie.Middle ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip" ).Run().Hit;

	static IEnumerable<Zombie> InCone( Scene scene, Vector3 from, Vector3 way, float range, float degrees ) =>
		Near( scene, from, range ).Where( x => Vector3.GetAngle( way, x.Middle - from ) <= degrees && Sees( scene, from, x ) );

	/// <param name="shot">What is fired, which can be a stronger one than the gun itself.</param>
	public static void Cast( GunKind shot, int level, GameObject attacker, GameObject gun, Vector3 from, Vector3 way )
	{
		var scene = gun.Scene;
		bool better = shot.Upgraded || shot.IsCharge;
		switch ( shot.Special )
		{
			case Special.Acid:
				var marks = InCone( scene, from, way, DartRange, DartCone ).ToArray();
				GunProjectile.Launch( shot, attacker, gun, from, way, marks.FirstOrDefault( x => !x.IsDarted ) ?? marks.FirstOrDefault() );
				break;
			case Special.Air when level < 2:
				foreach ( var zombie in InCone( scene, from, way, better ? 600 : 400, better ? 30 : 22.5f ) )
				{
					zombie.Harm( better ? 3300 : 2050, attacker, gun, from, Doom.Blown, BlownPush );
					if ( zombie.CanSuffer ) zombie.React( "acid_stun", 1 );
				}
				break;
			case Special.Fire when level is not 2:
				foreach ( int side in new[] { 0, -1, 1 } ) GunProjectile.Launch( shot, attacker, gun, from, Turned( way, side * FireSpread ), null, level );
				break;
			case Special.Water when level < 2:
				var cold = InCone( scene, from, way, IceRange, IceCone ).Take( 3 ).ToArray();
				for ( int i = 0; i < 3; i++ ) GunProjectile.Launch( shot, attacker, gun, from, Turned( way, (i - 1) * 2 ), cold.Length > 0 ? cold[i % cold.Length] : null );
				break;
			case Special.Lightning when level > 1:
				SpecialField.Create( FieldKind.Ball, level, better, from + way * 40, attacker, gun, way * shot.Weapon.ProjectileSpeed / 2 );
				break;
			default:
				GunProjectile.Launch( shot, attacker, gun, from, way, null, level );
				break;
		}
	}

	static Vector3 Turned( Vector3 way, float degrees ) => (Rotation.LookAt( way ) * Rotation.FromYaw( degrees )).Forward;

	/// <summary>A special shot arrives.</summary>
	/// <param name="hit">Who it hit, if anyone.</param>
	public static void Land( GunKind shot, int level, Zombie hit, Vector3 at, Vector3 from, GameObject attacker, GameObject gun )
	{
		var scene = Game.ActiveScene;
		bool better = shot.Upgraded || shot.IsCharge;
		switch ( shot.Special )
		{
			case Special.Slip:
				hit?.Slip( 0, attacker, gun );
				foreach ( var zombie in Near( scene, at, 60 ) ) zombie.Slip( 1, attacker, gun );
				if ( Floor( scene, at, 120 ) is { } floor ) SpecialField.Create( FieldKind.Goo, level, better, floor, attacker, gun );
				break;
			case Special.Air:
				SpecialField.Create( FieldKind.Whirlwind, level, true, Floor( scene, at, 400 ) ?? at, attacker, gun );
				break;
			case Special.Water when level > 1:
				SpecialField.Create( FieldKind.Blizzard, level, true, Floor( scene, at, 400 ) ?? at, attacker, gun );
				break;
			case Special.Water:
				hit?.Freeze( better ? 3300 : 2050, attacker, gun, from );
				break;
			case Special.Fire:
				float radius = level switch { 3 => 200, 2 => 160, _ => better ? 120 : 100 }, damage = level switch { 3 => 20000, 2 => 11500, _ => better ? 3300 : 2050 };
				foreach ( var zombie in Near( scene, at, radius + 20 ) )
				{
					zombie.Harm( zombie == hit ? damage : damage * 0.75f, attacker, gun, from, Doom.Burnt );
					zombie.Burn( level switch { 3 => 600, 2 => 450, _ => better ? 300 : 150 }, 8, attacker, gun );
				}
				if ( level > 1 && Floor( scene, at, 200 ) is { } ground ) SpecialField.Create( FieldKind.Fire, level, true, ground, attacker, gun );
				break;
			case Special.Lightning:
				foreach ( var zombie in Near( scene, at, better ? 128 : 96 ).Union( hit is null ? [] : [hit] ) )
				{
					zombie.Harm( better ? zombie == hit ? 3300 : 3000 : zombie == hit ? 2050 : 1750, attacker, gun, from, Doom.Shocked );
					Shock( zombie );
				}
				break;
		}
	}

	public static void Shock( Zombie zombie )
	{
		if ( !zombie.CanSuffer ) return;
		zombie.Flare( "maps/zombie/fx_zombie_tesla_shock_eyes", "j_eyeball_le", 1 );
		zombie.React( "acid_stun", 1 );
	}

	public static Vector3? Floor( Scene scene, Vector3 at, float depth )
	{
		var hit = scene.Trace.Ray( at + Vector3.Up * 8, at + Vector3.Down * depth ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip", "player", "npc" ).Run();
		return hit.Hit && hit.Normal.z > 0.6f ? hit.EndPosition : null;
	}

	/// <summary>One moment of the Paralyzer.</summary>
	public static void Zap( GunKind kind, GameObject attacker, GameObject gun, Vector3 from, Vector3 way )
	{
		foreach ( var zombie in Near( gun.Scene, from, ZapRange ) )
		{
			var offset = zombie.Middle - from;
			float along = offset.Dot( way );
			// Those right in front are always hit
			if ( along < 0 || (offset - way * along).Length > ZapWidth || !Sees( gun.Scene, from, zombie ) ) continue;
			var body = zombie.Middle;
			float damage = (kind.Upgraded ? 60 : 40) * Game.Random.Float( 0.667f, 1.5f ) * zombie.Paralyze();
			zombie.Flare( $"weapon/paralyzer/fx_paralyzer_hit_dmg{(kind.Upgraded ? "_ug" : "")}", Game.Random.Int( 1 ) == 0 ? "j_spineupper" : "j_spine4", 0.3f );
			if ( zombie.IsOrdinary && damage >= zombie.Health )
			{
				zombie.Flare( $"weapon/paralyzer/fx_paralyzer_body_disintegrate{(kind.Upgraded ? "_ug" : "")}", "j_spinelower", 0 );
				zombie.Sound( "wpn_paralyzer_dsintegrate" );
			}
			zombie.Harm( damage, attacker, gun, from, Doom.Vanish, 0, Zombie.QuietTag );
		}
	}

	/// <summary>One moment of the Jet Gun: pull everyone in, and shred those who arrive.</summary>
	/// <returns>How many it shredded.</returns>
	public static int Suck( GameObject attacker, GameObject gun, Vector3 from, Vector3 way )
	{
		int shredded = 0;
		foreach ( var zombie in Near( gun.Scene, from, PullRange ) )
		{
			var offset = zombie.Middle - from;
			if ( offset.Normal.Dot( way ) < PullWidth || !Sees( gun.Scene, from, zombie ) ) continue;
			if ( offset.Length < GrindRange )
			{
				if ( !zombie.IsOrdinary )
				{
					zombie.Harm( BossGrind, attacker, gun, from, Doom.None, 0, Zombie.QuietTag );
					continue;
				}
				zombie.Flare( "weapon/jet_gun/fx_jetgun_kill", "j_spine4", 0 );
				zombie.Sound( "evt_jetgun_zmb_suck" );
				zombie.Sound( "zmb_death_gibs" );
				zombie.Slay( attacker, gun, from, Doom.Vanish );
				shredded++;
				continue;
			}
			zombie.Drag( from.WithZ( zombie.WorldPosition.z ), offset.Length < PullRange / 4 ? 420 : offset.Length < PullRange / 2 ? 280 : 180 );
		}
		foreach ( var item in gun.Scene.GetAllComponents<PowerUp>().Where( x => x.WorldPosition.Distance( from ) < ItemRange && (x.WorldPosition - from).Normal.Dot( way ) > PullWidth ).ToArray() )
			item.WorldPosition += (from - item.WorldPosition).WithZ( 0 ).ClampLength( ItemSpeed * Gun.StreamStep );
		return shredded;
	}
}
