using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>A titan loadout's ordnance (offhand 0), fired in place of the buddy's shoulder salvo.</summary>
public enum TitanOrdnance
{
	/// <summary>mp_titanweapon_salvo_rockets (Monarch, and BT).</summary>
	Salvo,
	/// <summary>mp_titanweapon_laser_lite (Ion).</summary>
	LaserShot,
	/// <summary>mp_titanweapon_tracker_rockets (Tone).</summary>
	TrackerRockets,
	/// <summary>mp_titanweapon_flame_wall (Scorch).</summary>
	FlameWall,
	/// <summary>mp_titanability_power_shot (Legion).</summary>
	PowerShot,
	/// <summary>mp_titanweapon_dumbfire_rockets (Northstar's cluster missile).</summary>
	ClusterMissile,
	/// <summary>mp_titanweapon_arc_wave (Ronin).</summary>
	ArcWave,
}

/// <summary>A titan loadout's defensive ability (offhand 1).</summary>
public enum TitanDefense
{
	None,
	/// <summary>mp_titanweapon_vortex_shield_ion (Ion).</summary>
	Vortex,
	/// <summary>mp_titanability_particle_wall (Tone).</summary>
	ParticleWall,
	/// <summary>mp_titanweapon_heat_shield (Scorch).</summary>
	HeatShield,
	/// <summary>mp_titanability_gun_shield (Legion).</summary>
	GunShield,
	/// <summary>mp_titanability_basic_block (Ronin's sword block).</summary>
	SwordBlock,
}

/// <summary>
/// The loadouts' ordnance and defensive abilities, with their weapon scripts' numbers ([$sp], and the NPC ones where they
/// differ). Ordnance is fired at the moment the buddy's salvo would be (see <see cref="Titan.Salvo"/>), on every machine for
/// its effects, with the host dealing the damage:
/// <list type="bullet">
/// <item>Laser Shot: one hitscan blast to 5000, 90 damage, 1500 to heavy armour (P_wpn_hand_laser_beam, exp_laser_lite).</item>
/// <item>Tracker Rockets: eight homing missiles at 1800, 14 a second, each 150 on impact and 100 (200 to heavy armour) within
/// 60 to 120.</item>
/// <item>Firewall: a ground wave of 15 steps of 100 that leaves thermite where it passes for 5.2 seconds, 20 a tick (100 to heavy
/// armour) within 60 (P_wpn_meteor_wall).</item>
/// <item>Power Shot (long range): a bolt at 10000, 200 direct (2000 to titans) and 200 (1800) within 50 to 150, after a 0.75
/// second charge.</item>
/// <item>Cluster Missile: a missile at 3500 to the target's feet, 66 (150 to heavy armour) within 150 to 220, then 20 bursts
/// of the same over 5 seconds within 250 of it, five at a time.</item>
/// <item>Arc Wave: a ground wave of 15 steps of 112, each step hitting everything within 112 once for 150 (1250 to heavy
/// armour) (P_arcwave_exp).</item>
/// </list>
/// The defensive abilities hold off fire from in front (within half their field of view) for their duration, raised when the
/// titan takes npc_use_min_damage (700) or more within a second and its cooldown is over: the vortex (120 degrees, 2.5
/// seconds), the particle wall (120 degrees, 1750 health, 8 seconds), the heat shield (120 degrees, 2 seconds, burning
/// hostiles in a 70 degree cone within 175 for 25 every 0.1 seconds, 200 to heavy armour), the gun shield (2500 health) and
/// the sword block (0.3 of the damage within 150 degrees).
/// </summary>
public sealed partial class Titan
{
	[Property, Group( "Ordnance" )] public TitanOrdnance Ordnance { get; set; } = TitanOrdnance.Salvo;
	[Property, Group( "Defense" )] public TitanDefense Defense { get; set; } = TitanDefense.None;
	[Property, Group( "Defense" )] public float DefenseCooldown { get; set; } = 10;

	/// <summary>npc_use_min_damage: the damage within a second that raises the defensive ability.</summary>
	const float DefenseTrigger = 700;

	TimeUntil _defenseUntil;
	TimeUntil _defenseReady;
	float _defenseHealth;
	float _recentDamage;
	TimeSince _sinceHeatBurn;

	bool Defending => Defense != TitanDefense.None && !_defenseUntil;

	/// <summary>The activity the ordnance plays: the special attack for the ground waves, the offhand pose otherwise.</summary>
	string OrdnanceActivity => Ordnance switch
	{
		TitanOrdnance.FlameWall or TitanOrdnance.ArcWave => "ACT_SPECIAL_ATTACK",
		_ => "ACT_RANGE_ATTACK2",
	};

	/// <summary>Releases the ordnance on the clip's throw or fire event, or at its end where it has neither.</summary>
	static bool IsOrdnanceEvent( SourceModelSequenceData.Event e ) => e is null || e.Name.Contains( "THROW", StringComparison.OrdinalIgnoreCase )
		|| e.Name.Contains( "FIRE", StringComparison.OrdinalIgnoreCase ) || e.Name.Contains( "OFFHAND", StringComparison.OrdinalIgnoreCase );

	Vector3 Muzzle => (Npc?.Weapon?.WorldModel?.GetComponentInChildren<SkinnedModelRenderer>( true )?.GetAttachment( "muzzle_flash" )?.Position)
		?? Npc.EyePosition + WorldRotation.Forward * 80;

	/// <summary>Fires the ordnance at the enemy, on the host.</summary>
	void FireOrdnance( GameObject enemy )
	{
		if ( !enemy.IsValid() ) return;
		var target = Npcs.CapturePoint( enemy );
		switch ( Ordnance )
		{
			case TitanOrdnance.TrackerRockets:
				FireTrackers( enemy, 8 );
				break;
			case TitanOrdnance.ClusterMissile:
				LaunchKitMissile( Muzzle, enemy.WorldPosition, (int)TitanOrdnance.ClusterMissile, enemy );
				break;
			case TitanOrdnance.PowerShot:
				PlaySoundAt( "Weapon_Predator_Powershot_ChargeUp_3P", Muzzle );
				FirePowerShotLater( enemy );
				break;
			default:
				KitAttack( (int)Ordnance, Muzzle, target );
				break;
		}
	}

	async void FireTrackers( GameObject enemy, int count )
	{
		for ( var i = 0; i < count && IsValid && enemy.IsValid() && Npc is { Health: > 0 }; i++ )
		{
			var pod = Npc.Renderer?.GetAttachment( i % 2 == 0 ? "POD_R" : "POD_L" )?.Position ?? Muzzle;
			LaunchKitMissile( pod, Npcs.CapturePoint( enemy ), (int)TitanOrdnance.TrackerRockets, enemy );
			await GameTask.DelaySeconds( 1 / 14f );
		}
	}

	async void FirePowerShotLater( GameObject enemy )
	{
		await GameTask.DelaySeconds( 0.75f );
		if ( IsValid && enemy.IsValid() && Npc is { Health: > 0 } )
			LaunchKitMissile( Muzzle, Npcs.CapturePoint( enemy ), (int)TitanOrdnance.PowerShot, enemy );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	// The mount's plain enums aren't in the game's type library, so RPCs carry them as ints.
	void LaunchKitMissile( Vector3 from, Vector3 target, int ordnance, GameObject homing )
	{
		var kind = (TitanOrdnance)ordnance;
		var go = new GameObject( true, $"{kind}_missile" ) { WorldPosition = from, NetworkMode = NetworkMode.Never };
		var missile = go.AddComponent<KitMissile>();
		missile.Owner = GameObject;
		missile.Kind = kind;
		missile.Target = target;
		missile.Homing = kind == TitanOrdnance.TrackerRockets ? homing : null;
	}

	/// <summary>The instant and ground-wave ordnance, on every machine.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void KitAttack( int ordnance, Vector3 from, Vector3 target )
	{
		var kind = (TitanOrdnance)ordnance;
		switch ( kind )
		{
			case TitanOrdnance.LaserShot:
				LaserShot( from, target );
				break;
			case TitanOrdnance.FlameWall:
			case TitanOrdnance.ArcWave:
				var go = new GameObject( true, kind.ToString() ) { WorldPosition = WorldPosition, NetworkMode = NetworkMode.Never };
				var wave = go.AddComponent<KitWave>();
				wave.Owner = GameObject;
				wave.Kind = kind;
				wave.Direction = (target - WorldPosition).WithZ( 0 ).Normal is { LengthSquared: > 0.5f } d ? d : WorldRotation.Forward;
				break;
		}
	}

	void LaserShot( Vector3 from, Vector3 target )
	{
		var direction = (target - from).Normal;
		var tr = Scene.Trace.Ray( from, from + direction * 5000 ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "ragdoll", "debris" ).Run();
		var end = tr.Hit ? tr.HitPosition : tr.EndPosition;
		TitanKits.Effect( "P_wpn_hand_laser_beam", from, Rotation.LookAt( end - from ), 1 );
		TitanKits.Sound( "Weapon_ShoulderLaser_Fire_3P", from );
		if ( tr.Hit )
			TitanKits.Impact( "exp_laser_lite", tr.HitPosition, tr.Normal, tr.GameObject, tr.Surface );
		if ( Networking.IsHost && tr.Hit )
			TitanKits.Hit( GameObject, tr.GameObject, tr.HitPosition, 90, 1500 );
	}

	// -- Defense --------------------------------------------------------------------------------------------------------

	/// <summary>Hit from within half the ability's field of view of where it faces.</summary>
	bool FromFront( Component.IDamageable.DamageEvent e, float fov )
	{
		var from = e.DamageInfo?.Origin is { } origin && origin != default ? origin : e.Instigator?.WorldPosition ?? WorldPosition;
		var to = (from - WorldPosition).WithZ( 0 );
		return to.LengthSquared < 1 || Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), to ) <= fov * 0.5f;
	}

	/// <summary>What the defensive ability takes off a hit; raises it once the titan is taking enough fire.</summary>
	float DefendAgainst( Component.IDamageable.DamageEvent e, float damage )
	{
		_recentDamage += damage;
		if ( Defense == TitanDefense.None )
			return damage;
		if ( !Defending && _defenseReady && _recentDamage >= DefenseTrigger )
			RaiseDefense();
		if ( !Defending )
			return damage;
		switch ( Defense )
		{
			case TitanDefense.SwordBlock:
				return FromFront( e, 150 ) && e.DamageInfo?.Tags.Has( DamageTags.Melee ) != true ? damage * 0.3f : damage;
			case TitanDefense.ParticleWall:
			case TitanDefense.GunShield:
				if ( !FromFront( e, 120 ) ) return damage;
				var absorbed = MathF.Min( _defenseHealth, damage );
				_defenseHealth -= absorbed;
				if ( _defenseHealth <= 0 ) LowerDefense();
				return damage - absorbed;
			default:
				return FromFront( e, 120 ) ? 0 : damage;
		}
	}

	void RaiseDefense()
	{
		var (duration, health) = Defense switch
		{
			TitanDefense.Vortex => (2.5f, 0f),
			TitanDefense.ParticleWall => (8f, 1750f),
			TitanDefense.HeatShield => (2f, 0f),
			TitanDefense.GunShield => (6f, 2500f),
			TitanDefense.SwordBlock => (2.5f, 0f),
			_ => (0f, 0f),
		};
		_defenseUntil = duration;
		_defenseHealth = health;
		_defenseReady = duration + DefenseCooldown;
		ShowDefense( (int)Defense, duration );
	}

	void LowerDefense() => _defenseUntil = 0;

	/// <summary>Each tick: the record of recent damage fades, and the heat shield burns what's in front of it.</summary>
	void UpdateDefense()
	{
		_recentDamage = MathF.Max( 0, _recentDamage - _recentDamage * Time.Delta * 2 - Time.Delta * 100 );
		if ( Defense != TitanDefense.HeatShield || !Defending || _sinceHeatBurn < 0.1f )
			return;
		_sinceHeatBurn = 0;
		var center = WorldPosition + Vector3.Up * 150;
		foreach ( var victim in Scene.FindInPhysics( new Sphere( center, 175 ) ).Select( x => x.GetComponentInParent<Component.IDamageable>() ).Where( x => x is not null ).Distinct() )
		{
			var root = (victim as Component)?.GameObject.Root;
			if ( root is null || TitanKits.Spared( GameObject, root ) ) continue;
			var to = (root.WorldPosition - WorldPosition).WithZ( 0 );
			if ( to.LengthSquared > 1 && Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), to ) > 35 ) continue;
			victim.OnDamage( TitanKits.Info( GameObject, TitanKits.IsHeavy( root ) ? 200 : 25, root.WorldPosition, DamageTags.Burn ) );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowDefense( int defense, float duration )
	{
		var kind = (TitanDefense)defense;
		var (effect, start, loop, end, attachment) = kind switch
		{
			TitanDefense.Vortex => ("wpn_vortex_chargingCP_titan", "", "vortex_shield_loop_3P", "", "muzzle_flash"),
			TitanDefense.ParticleWall => ("P_xo_shield_wall", "", "", "", ""),
			TitanDefense.HeatShield => ("P_wpn_HeatShield", "", "heat_shield_3p_loop", "heat_shield_3p_end", "muzzle_flash"),
			TitanDefense.GunShield => ("P_titan_gun_shield_3P", "weapon_predator_mountedshield_start_3p", "", "weapon_predator_mountedshield_stop_3p", "gun_shield"),
			TitanDefense.SwordBlock => ("", "", "", "", ""),
			_ => ("", "", "", "", ""),
		};
		var at = kind == TitanDefense.ParticleWall
			? new Transform( WorldPosition + WorldRotation.Forward * 100 - Vector3.Up * 64, WorldRotation )
			: (attachment.Length > 0 ? Npc?.Weapon?.WorldModel?.GetComponentInChildren<SkinnedModelRenderer>( true )?.GetAttachment( attachment ) : null)
				?? new Transform( WorldPosition + Vector3.Up * 150 + WorldRotation.Forward * 120, WorldRotation );
		if ( effect.Length > 0 )
			TitanKits.Effect( effect, at.Position, at.Rotation, duration, parent: kind == TitanDefense.ParticleWall ? null : GameObject );
		if ( start.Length > 0 ) TitanKits.Sound( start, at.Position );
		if ( loop.Length > 0 && MilesPlayer.Play( loop, GameObject, world: true ) is { } voices )
			StopLater( voices, duration, end );
		else if ( end.Length > 0 )
			EndSoundLater( duration, end );
	}

	async void StopLater( MilesPlayer.Voices voices, float duration, string end )
	{
		await GameTask.DelaySeconds( duration );
		voices?.Stop();
		if ( end.Length > 0 && IsValid ) TitanKits.Sound( end, WorldPosition + Vector3.Up * 150 );
	}

	async void EndSoundLater( float duration, string end )
	{
		await GameTask.DelaySeconds( duration );
		if ( IsValid ) TitanKits.Sound( end, WorldPosition + Vector3.Up * 150 );
	}
}

/// <summary>Effects, sounds and damage shared by the titan loadouts' ordnance.</summary>
internal static class TitanKits
{
	/// <summary>A hostile's side spares its own: the owner, and characters it isn't hostile to.</summary>
	public static bool Spared( GameObject owner, GameObject target )
	{
		if ( target == owner?.Root ) return true;
		var self = owner?.GetComponent<BaseNpc>();
		var character = target.GetComponent<BaseNpc>() is not null || target.GetComponent<PlayerController>() is not null;
		return character && self.IsValid() && self.GetDisposition( target ) != Disposition.Hostile;
	}

	public static bool IsHeavy( GameObject root ) => root.GetComponent<Titan>() is not null || root.GetComponent<HeavyArmor>() is not null;

	public static DamageInfo Info( GameObject owner, float amount, Vector3 position, string tag = null )
	{
		var info = new DamageInfo { Damage = amount, Attacker = owner, Origin = position, Position = position };
		info.Tags.Add( tag ?? DamageTags.Explosion );
		return info;
	}

	/// <summary>A direct hit, at the light or heavy armour damage.</summary>
	public static void Hit( GameObject owner, GameObject hit, Vector3 position, float damage, float heavy, string tag = null )
	{
		if ( hit?.GetComponentInParent<Component.IDamageable>() is not { } victim ) return;
		var root = (victim as Component)?.GameObject.Root;
		if ( root is null || Spared( owner, root ) ) return;
		victim.OnDamage( Info( owner, IsHeavy( root ) ? heavy : damage, position, tag ?? DamageTags.Bullet ) );
	}

	/// <summary>Full damage within the inner radius, falling to nothing at the outer one.</summary>
	public static void Blast( GameObject owner, Vector3 position, float inner, float outer, float damage, float heavy, HashSet<GameObject> once = null, string tag = null )
	{
		foreach ( var victim in Game.ActiveScene.FindInPhysics( new Sphere( position, outer ) ).Select( x => x.GetComponentInParent<Component.IDamageable>() ).Where( x => x is not null ).Distinct() )
		{
			var root = (victim as Component)?.GameObject.Root;
			if ( root is null || Spared( owner, root ) || (once is not null && !once.Add( root )) ) continue;
			var distance = root.GetBounds().ClosestPoint( position ).Distance( position );
			var falloff = distance <= inner ? 1 : Math.Clamp( 1 - (distance - inner) / Math.Max( outer - inner, 1 ), 0, 1 );
			if ( falloff > 0 )
				victim.OnDamage( Info( owner, (IsHeavy( root ) ? heavy : damage) * falloff, position, tag ) );
		}
	}

	/// <summary>A particle system from the game, for a while, facing along its rotation (a beam toward where it ends).</summary>
	public static GameObject Effect( string system, Vector3 position, Rotation rotation, float duration, GameObject parent = null )
	{
		if ( MountedEffects.Prefab( system, "r2" ) is not { } prefab ) return null;
		var go = prefab.Clone( new CloneConfig { Transform = new Transform( position, rotation ), StartEnabled = false } );
		go.NetworkMode = NetworkMode.Never;
		if ( parent.IsValid() ) go.SetParent( parent, true );
		go.Enabled = true;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = duration;
		EndLater( go, duration );
		return go;
	}

	/// <summary>
	/// Its time up, an effect stops emitting, and the particles Respawn gives an hour's life (the thermite flames, cores) go
	/// with it, as the bolts' trails do; otherwise the temporary effect waits on them forever.
	/// </summary>
	static async void EndLater( GameObject go, float duration )
	{
		await GameTask.DelaySeconds( duration );
		if ( !go.IsValid() ) return;
		Component.ITemporaryEffect.DisableLoopingEffects( go );
		foreach ( var effect in go.GetComponentsInChildren<ParticleEffect>( true ) )
			if ( effect.Lifetime.Evaluate( 0.5f, 0.5f ) > 600 )
				effect.Lifetime = 0.001f;
	}

	public static void Sound( string name, Vector3 position )
	{
		var source = new GameObject( true, name ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
		MilesPlayer.Play( name, source, world: true );
		source.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 5;
	}

	public static void Impact( string table, Vector3 position, Vector3 normal, GameObject hit, Surface surface )
	{
		if ( Sandbox.Mounting.Directory.Get( "r2" ) is SourceGameMount mount )
			ImpactTables.Play( mount, new BaseCombatWeapon.ShotEffect( position, true, normal, hit, surface ), table, false );
	}

	/// <summary>The ground under a point, or the point itself where there's none within reach.</summary>
	public static Vector3 Ground( Vector3 point, GameObject ignore )
	{
		var tr = Game.ActiveScene.Trace.Ray( point + Vector3.Up * 120, point + Vector3.Down * 400 ).IgnoreGameObjectHierarchy( ignore )
			.WithoutTags( "player", "npc", "trigger", "debris", "ragdoll" ).Run();
		return tr.Hit ? tr.HitPosition : point;
	}
}

/// <summary>
/// A loadout missile: Tone's tracker rocket (homing on its target, its turn rate rising from 100 to 200), Legion's long range
/// power shot and Northstar's cluster missile, each with its script's speed, damage, trail and impact.
/// </summary>
[Title( "Titanfall 2 Titan Missile" )]
[Category( "Titanfall 2" )]
public sealed class KitMissile : Component
{
	[Property] public GameObject Owner { get; set; }
	[Property] public TitanOrdnance Kind { get; set; }
	[Property] public Vector3 Target { get; set; }
	[Property] public GameObject Homing { get; set; }

	const float Lifetime = 10;
	float _age;
	GameObject _trail;
	MilesPlayer.Voices _loop;

	float Speed => Kind switch { TitanOrdnance.TrackerRockets => 1800, TitanOrdnance.PowerShot => 10000, _ => 3500 };

	protected override void OnStart()
	{
		WorldRotation = Rotation.LookAt( (Target - WorldPosition).Normal );
		var (trail, fire, loop) = Kind switch
		{
			TitanOrdnance.TrackerRockets => ("Rocket_Smoke_SMALL_Titan_2", "weapon_trackingrockets_fire_3P", "Weapon_Sidwinder_Projectile"),
			TitanOrdnance.PowerShot => ("P_proj_predator_alt_pwr", "Weapon_Predator_Powershot_LongRange_3P", ""),
			_ => ("Rocket_Smoke_SMALL_Titan_2", "ShoulderRocket_Cluster_Fire_3P", "Weapon_Sidwinder_Projectile"),
		};
		if ( MountedEffects.Prefab( trail, "r2" ) is { } prefab )
		{
			_trail = prefab.Clone( new CloneConfig { Parent = GameObject, Transform = global::Transform.Zero, StartEnabled = false } );
			_trail.NetworkMode = NetworkMode.Never;
			_trail.Enabled = true;
		}
		TitanKits.Sound( fire, WorldPosition );
		if ( loop.Length > 0 ) _loop = MilesPlayer.Play( loop, GameObject, world: true );
	}

	protected override void OnFixedUpdate()
	{
		if ( _age > Lifetime )
		{
			Explode( WorldPosition, -WorldRotation.Forward, null, default );
			return;
		}
		var direction = WorldRotation.Forward;
		if ( Homing.IsValid() )
		{
			// Turns toward its target at 100 degrees a second, rising by 15 every 0.2 seconds to 200.
			var rate = Math.Min( 200, 100 + 15 * MathF.Floor( _age / 0.2f ) );
			var wanted = (Npcs.CapturePoint( Homing ) - WorldPosition).Normal;
			var angle = Vector3.GetAngle( direction, wanted );
			if ( angle > 0.01f )
				direction = Rotation.Slerp( Rotation.LookAt( direction ), Rotation.LookAt( wanted ), Math.Min( 1, rate * Time.Delta / angle ) ).Forward;
		}
		var start = WorldPosition;
		var end = start + direction * Speed * Time.Delta;
		var tr = Scene.Trace.Ray( start, end ).UseHitboxes().IgnoreGameObjectHierarchy( Owner ?? GameObject ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "ragdoll", "debris" ).Run();
		_age += Time.Delta;
		if ( tr.Hit )
		{
			Explode( tr.HitPosition, tr.Normal, tr.GameObject, tr.Surface );
			return;
		}
		WorldPosition = end;
		WorldRotation = Rotation.LookAt( direction );
	}

	void Explode( Vector3 position, Vector3 normal, GameObject hit, Surface surface )
	{
		switch ( Kind )
		{
			case TitanOrdnance.TrackerRockets:
				TitanKits.Impact( "exp_rocket_shoulder", position, normal, hit, surface );
				if ( Networking.IsHost )
				{
					TitanKits.Hit( Owner, hit, position, 150, 150, DamageTags.Explosion );
					TitanKits.Blast( Owner, position, 60, 120, 100, 200 );
				}
				break;
			case TitanOrdnance.PowerShot:
				TitanKits.Impact( "exp_rocket_shoulder", position, normal, hit, surface );
				if ( Networking.IsHost )
				{
					TitanKits.Hit( Owner, hit, position, 200, 2000 );
					TitanKits.Blast( Owner, position, 50, 150, 200, 1800 );
				}
				break;
			default:
				TitanKits.Impact( "exp_rocket_dumbfire", position, normal, hit, surface );
				if ( Networking.IsHost )
					TitanKits.Blast( Owner, position, 150, 220, 66, 150 );
				var go = new GameObject( true, "cluster" ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
				go.AddComponent<KitCluster>().Owner = Owner;
				break;
		}
		GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		_loop?.Stop();
		if ( !_trail.IsValid() ) return;
		foreach ( var effect in _trail.GetComponentsInChildren<ParticleEffect>( true ) )
			if ( effect.Lifetime.Evaluate( 0.5f, 0.5f ) > 600 )
				effect.Lifetime = 0.001f;
	}
}

/// <summary>The cluster missile's popcorn: 20 bursts over 5 seconds within 250 of the impact, five at a time.</summary>
[Title( "Titanfall 2 Cluster Bursts" )]
[Category( "Titanfall 2" )]
public sealed class KitCluster : Component
{
	[Property] public GameObject Owner { get; set; }

	const int Bursts = 20, Group = 5;
	const float Duration = 5, Spread = 250;
	int _fired;
	TimeUntil _next = 0.5f;

	protected override void OnUpdate()
	{
		if ( !_next ) return;
		if ( _fired >= Bursts )
		{
			GameObject.Destroy();
			return;
		}
		for ( var i = 0; i < Group && _fired < Bursts; i++, _fired++ )
		{
			var offset = Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( 0, Spread );
			var point = TitanKits.Ground( WorldPosition + offset, Owner );
			TitanKits.Impact( "exp_rocket_cluster_secondary", point, Vector3.Up, null, default );
			if ( Networking.IsHost )
				TitanKits.Blast( Owner, point, 150, 220, 66, 150 );
		}
		_next = Duration / (Bursts / (float)Group) + Game.Random.Float( -0.3f, 0.3f );
	}
}

/// <summary>
/// A ground wave from the titan toward its target, a step at a time: Scorch's firewall (15 steps of 100, each leaving thermite
/// for 5.2 seconds that burns 20 a tick, 100 to heavy armour, within 60) and Ronin's arc wave (15 steps of 112, each hitting
/// everything within 112 once for 150, 1250 to heavy armour).
/// </summary>
[Title( "Titanfall 2 Ground Wave" )]
[Category( "Titanfall 2" )]
public sealed class KitWave : Component
{
	[Property] public GameObject Owner { get; set; }
	[Property] public TitanOrdnance Kind { get; set; }
	[Property] public Vector3 Direction { get; set; }

	const int Steps = 15;
	const float StepTime = 0.05f, BurnTime = 5.2f, BurnTick = 0.2f;
	int _step;
	TimeUntil _next;
	TimeSince _sinceTick;
	readonly List<(Vector3 Point, TimeSince Since)> _burning = [];
	readonly HashSet<GameObject> _hit = [];

	float StepLength => Kind == TitanOrdnance.ArcWave ? 112 : 100;

	protected override void OnStart()
	{
		TitanKits.Sound( Kind == TitanOrdnance.ArcWave ? "arcwave_fire_3p" : "flamewall_start_3p", WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( _step < Steps && _next )
		{
			_next = StepTime;
			_step++;
			var point = TitanKits.Ground( WorldPosition + Direction * StepLength * _step, Owner );
			if ( Kind == TitanOrdnance.ArcWave )
			{
				TitanKits.Effect( "P_arcwave_exp", point, Rotation.LookAt( Direction ), 1 );
				if ( Networking.IsHost )
					TitanKits.Blast( Owner, point, 112, 112, 150, 1250, _hit );
			}
			else
			{
				TitanKits.Effect( "P_wpn_meteor_wall", point, Rotation.LookAt( Direction ), BurnTime );
				_burning.Add( (point, 0) );
				if ( _step == 1 ) TitanKits.Sound( "flamewall_flame_start", point );
			}
		}
		_burning.RemoveAll( x => x.Since > BurnTime );
		if ( Networking.IsHost && _burning.Count > 0 && _sinceTick >= BurnTick )
		{
			_sinceTick = 0;
			// One shared inflictor: a target in several flames burns once a tick.
			var once = new HashSet<GameObject>();
			foreach ( var (point, _) in _burning )
				TitanKits.Blast( Owner, point + Vector3.Up * 30, 60, 60, 20, 100, once, DamageTags.Burn );
		}
		if ( _step >= Steps && _burning.Count == 0 )
			GameObject.Destroy();
	}
}

/// <summary>
/// The thermite launcher's burst (mp_titanweapon_meteor, Proto_MeteorCreatesThermite): where its shell hits, or bursts in the
/// air after METEOR_LIFE_TIME (1.2 seconds), a base flame (P_wpn_meteor_exp) and four pieces (P_wpn_meteor_exp_trail) thrown
/// on along its flight at 0.35 of its speed (capped at 2500), each 50 off in a random direction, falling as debris. They burn
/// 2 to 2.5 seconds, a quarter longer in the campaign (SP_THERMITE_DURATION_SCALE), the base the longest. From 0.2 seconds on,
/// every 0.1 seconds each piece burns everything within 45 (more while it's still moving fast) for 20, 100 to heavy armour
/// (NPC_METEOR_DAMAGE_TICK), a target burning once a tick however many pieces reach it.
/// </summary>
[Title( "Titanfall 2 Thermite" )]
[Category( "Titanfall 2" )]
public sealed class Thermite : Component
{
	[Property] public GameObject Owner { get; set; }
	[Property] public Vector3 Velocity { get; set; }
	/// <summary>On world geometry, the base flame stays where it landed.</summary>
	[Property] public bool Landed { get; set; }

	const int Pieces = 4;
	const float PieceSpeed = 50, SpeedScale = 0.35f, MaxSpeed = 2500, Ignite = 0.2f, Tick = 0.1f, Radius = 45;
	const float LifeMin = 2 * 1.25f, LifeMax = 2.5f * 1.25f;

	sealed class Piece
	{
		public Vector3 Position, Velocity, Last;
		public float Life;
		public bool Resting;
		public GameObject Effect;
	}

	readonly List<Piece> _pieces = [];
	TimeSince _age;
	TimeSince _sinceTick;

	/// <summary>Bursts at a point, on the peer that calls it; the host deals the damage.</summary>
	public static void Burst( GameObject owner, Vector3 position, Vector3 velocity, bool landed )
	{
		var go = new GameObject( true, "thermite" ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
		var thermite = go.AddComponent<Thermite>();
		thermite.Owner = owner;
		thermite.Velocity = velocity;
		thermite.Landed = landed;
	}

	protected override void OnStart()
	{
		var speed = Math.Min( Velocity.Length, MaxSpeed ) * SpeedScale;
		var along = Velocity.LengthSquared > 0 ? Velocity.Normal * speed : Vector3.Zero;
		Add( "P_wpn_meteor_exp", Landed ? Vector3.Zero : along, LifeMax );
		for ( var i = 0; i < Pieces; i++ )
		{
			var turn = Rotation.From( Game.Random.Float( -360, 360 ), Game.Random.Float( -360, 360 ), Game.Random.Float( -360, 360 ) );
			Add( "P_wpn_meteor_exp_trail", along + turn.Forward * PieceSpeed + turn.Up * PieceSpeed, Game.Random.Float( LifeMin, LifeMax ) );
		}
	}

	void Add( string effect, Vector3 velocity, float life )
	{
		var piece = new Piece { Position = WorldPosition, Last = WorldPosition, Velocity = velocity, Life = life, Resting = velocity.LengthSquared < 1 };
		piece.Effect = TitanKits.Effect( effect, WorldPosition, Rotation.LookAt( Vector3.Up ), life );
		_pieces.Add( piece );
	}

	protected override void OnFixedUpdate()
	{
		foreach ( var piece in _pieces )
		{
			if ( piece.Resting ) continue;
			// Titanfall's 750 gravity, as its bolts fall.
			piece.Velocity += Vector3.Down * 750 * Time.Delta;
			var next = piece.Position + piece.Velocity * Time.Delta;
			var tr = Scene.Trace.Ray( piece.Position, next ).IgnoreGameObjectHierarchy( Owner ?? GameObject )
				.WithoutTags( "player", "npc", "trigger", "debris", "ragdoll" ).Run();
			if ( tr.Hit )
			{
				next = tr.HitPosition + tr.Normal;
				// Debris: it settles on what it lands on rather than bouncing round.
				piece.Velocity = Vector3.Zero;
				piece.Resting = true;
			}
			piece.Position = next;
			if ( piece.Effect.IsValid() ) piece.Effect.WorldPosition = next;
		}

		if ( Networking.IsHost && _age >= Ignite && _sinceTick >= Tick )
		{
			_sinceTick = 0;
			var once = new HashSet<GameObject>();
			foreach ( var piece in _pieces )
			{
				if ( _age > piece.Life ) continue;
				var radius = Math.Max( Radius, piece.Position.Distance( piece.Last ) );
				TitanKits.Blast( Owner, piece.Position, radius, radius, 20, 100, once, DamageTags.Burn );
				piece.Last = piece.Position;
			}
		}
		if ( _age > LifeMax )
			GameObject.Destroy();
	}
}
