namespace BlackOps2;

// Shots of special weapons: some seek, and the darts of the Acid Gat stick first and blow up later
public sealed partial class GunProjectile
{
	const float Seek = 14, FireLift = 200, LobGravity = 800;
	const float DartBlast = 300, DartDamage = 1000, DartEdge = 500, DartLure = 250, DartLureUpgraded = 500;
	const string DartModel = "t6_wpn_zmb_projectile_blundergat", DartTrail = "weapon/titus/fx_titus_trail_bolt", DartHit = "weapon/blundersplat/fx_blundersplat_impact", DartBurst = "weapon/blundersplat/fx_blundersplat_exp";
	const float DartSpeed = 3000;

	Zombie _target;
	int _level = 1;
	Zombie _host;
	Transform _grip;
	bool _stuck;
	TimeUntil _fuse;
	bool _better;

	static float SpeedOf( GunKind kind, int level ) => kind.Special switch { Special.Acid => DartSpeed, Special.Fire when level > 1 => 1300, _ => MathF.Max( kind.Weapon.ProjectileSpeed, 300 ) };

	bool Falls( GunKind kind ) => kind.Special == Special.None ? kind.Launches && !kind.IsRayGun && !kind.Weapon.Name.StartsWith( "usrpg" ) : kind.Special == Special.Fire && _level > 1;

	/// <summary>A dart on the floor that zombies are drawn to.</summary>
	internal static GunProjectile LureFor( Scene scene, Vector3 place ) => scene.GetAllComponents<GunProjectile>()
		.Where( x => x._stuck && !x._host.IsValid() && x.WorldPosition.Distance( place ) < (x._better ? DartLureUpgraded : DartLure) ).MinBy( x => x.WorldPosition.DistanceSquared( place ) );

	void SeekTarget()
	{
		if ( !_target.IsValid() || !_target.CanSuffer ) return;
		float speed = _velocity.Length;
		var way = (_target.Middle + Vector3.Up * 8 - WorldPosition).Normal;
		// Whatever it can't turn to any more it flies past
		if ( way.Dot( _velocity.Normal ) > 0 ) _velocity = Vector3.Lerp( _velocity.Normal, way, MathF.Min( 1, Time.Delta * Seek ) ).Normal * speed;
	}

	void LandSpecial( GunKind kind, SceneTraceResult hit )
	{
		var zombie = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<Zombie>() : null;
		if ( kind.Special == Special.Acid )
		{
			Stick( kind, hit, zombie );
			return;
		}
		// Anyone else just gets hurt
		if ( zombie is null && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is { } victim && !ZombiesMode.Restricts )
		{
			var damage = new DamageInfo { Damage = MathF.Max( 50, MathF.Min( kind.Weapon.Damage, 500 ) ), Attacker = _attacker, Weapon = _weapon, Origin = WorldPosition, Position = hit.HitPosition, Impulse = _velocity.Normal * 4000 };
			victim.OnDamage( damage );
		}
		Specials.Land( kind, _level, zombie, hit.HitPosition + hit.Normal * 4, WorldPosition - _velocity.Normal * 64, _attacker, _weapon );
		Burst( hit.HitPosition + hit.Normal * 2, hit.Normal );
		GameObject.Destroy();
	}

	void Stick( GunKind kind, SceneTraceResult hit, Zombie zombie )
	{
		_done = _stuck = true;
		_better = kind.Upgraded;
		_fuse = _better ? Game.Random.Float( 3, 4 ) : Game.Random.Float( 1, 2.5f );
		if ( zombie is { CanSuffer: true } )
		{
			_host = zombie;
			_grip = zombie.WorldTransform.ToLocal( WorldTransform );
			if ( zombie.IsOrdinary && !zombie.IsDarted ) zombie.React( "acid_stun", _fuse );
			zombie.IsDarted = true;
		}
		Hiss( hit.HitPosition, hit.Normal );
	}

	/// <summary>Stay where it's stuck until the time is up.</summary>
	void HoldOn()
	{
		if ( _host.IsValid() && !_host.IsDying ) WorldTransform = _host.WorldTransform.ToWorld( _grip ).WithScale( 1 );
		if ( !_fuse ) return;
		_stuck = false;
		if ( _host.IsValid() && _host.CanSuffer )
		{
			_host.IsDarted = false;
			_host.Slay( Known( _attacker ), Known( _weapon ), WorldPosition, Doom.Blown, 16000, "explosion" );
		}
		Blasts.Hurt( DartBlast, DartDamage, DartEdge, WorldPosition + Vector3.Up * 4, GameObject, Known( _attacker ), Known( _weapon ), 0 );
		Burst( WorldPosition, Vector3.Up );
		GameObject.Destroy();
	}

	static GameObject Known( GameObject thing ) => thing.IsValid() ? thing : null;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Hiss( Vector3 position, Vector3 normal )
	{
		EffectSystem.Play( Scene, DartHit, position, normal );
		Mount?.Sounds?.Play( "wpn_blundersplat_fuse", GameObject, Vector3.Zero );
	}

	/// <returns>Whether that's all there is to show.</returns>
	bool BurstSpecial( GunKind kind, Vector3 position, Vector3 normal )
	{
		if ( kind.Special == Special.None ) return false;
		var (effect, sound) = kind.Special switch
		{
			Special.Acid => (DartBurst, "wpn_blundersplat_explode"),
			Special.Slip => ("impacts/fx_liquifier_explo_gen", "wpn_slipgun_explode"),
			_ => (kind.Weapon.ExplosionEffect, kind.Weapon.ExplosionSound)
		};
		Mount.Sounds.PlayAt( sound, position );
		EffectSystem.Play( Scene, effect, position, normal );
		return true;
	}
}
