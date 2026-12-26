namespace Source1.L4d;

/// <summary>Spit spreads briefly, then every patch expires on the same tick.</summary>
[Hide]
public class AcidPool : Component
{
	protected const float Spacing = 36;
	protected virtual int MaxFlames => 20;
	protected virtual float MaxRange => 120;
	[Property] public string MountName { get; set; }
	[Property] public GameObject Attacker { get; set; }
	[Sync( SyncFlags.FromHost )] public NetList<Vector3> Flames { get; set; } = [];
	TimeSince _age;
	TimeUntil _nextSpread;
	int _tick, _shown;

	// Four ticks per second. Damage peaks in the middle of the pool's lifetime, then tails off.
	static readonly int[] Ticks =
	[
		1, 1, 2, 3,  3, 4, 4, 4,  5, 6, 7, 7,
		7, 7, 7, 7,  6, 5, 4, 2,  2, 1, 1, 1
	];

	internal static void Spawn<T>( Vector3 position, GameObject attacker, string mount ) where T : AcidPool, new()
	{
		var go = new GameObject( false, "Spitter acid" ) { WorldPosition = position };
		var pool = go.AddComponent<T>();
		pool.MountName = mount;
		pool.Attacker = attacker;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	protected override void OnStart()
	{
		_age = 0;
		_nextSpread = 0.2f;
		if ( Networking.IsHost ) Flames.Add( Vector3.Zero );
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "spitter_projectile_explode", WorldTransform, MountName );
		if ( Sounds.Sound( "SpitterZombie.Acid", MountName ) is { } sound ) GameObject.PlaySound( sound );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		while ( _shown < Flames.Count )
			MountedEffects.Attach( "spitter_areaofdenial_base", GameObject, MountName, new Transform( Flames[_shown++] ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _age >= 6 ) { GameObject.Destroy(); return; }
		if ( Flames.Count < MaxFlames && _age < 1.5f && _nextSpread <= 0 )
		{
			_nextSpread = 0.05f;
			Spread();
		}
		while ( _tick < Ticks.Length && _age >= _tick * 0.25f ) DamagePatch( Ticks[_tick++] );
	}

	void Spread()
	{
		var start = WorldPosition + Flames[Game.Random.Int( 0, Flames.Count - 1 )] + Vector3.Up * 20;
		var edge = start + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * Spacing;
		if ( Scene.Trace.Ray( start, edge ).WithoutTags( "trigger", "projectile", "player", "npc", "playercontroller" ).Run().Hit ) return;
		var floor = Scene.Trace.Ray( edge, edge + Vector3.Down * Spacing ).WithoutTags( "trigger", "projectile", "player", "npc", "playercontroller" ).Run();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < 0.5f ) return;
		var point = floor.EndPosition + Vector3.Up;
		var offset = point - WorldPosition;
		if ( offset.Length > MaxRange || Flames.Any( f => f.DistanceSquared( offset ) < Spacing * Spacing * 0.8f ) ||
			SourceWaterMap.IsUnderwater( Scene, point ) ) return;
		Flames.Add( offset );
	}

	void DamagePatch( float amount )
	{
		var seen = new HashSet<GameObject>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, MaxRange + Spacing + 16 ) ) )
		{
			if ( obj.GetComponentInParent<IDamageable>() is not Component victim || !seen.Add( victim.GameObject ) ||
				victim.GetComponent<SpecialInfected>().IsValid() ) continue;
			var bounds = victim.GameObject.GetBounds();
			foreach ( var offset in Flames )
			{
				var origin = WorldPosition + offset + Vector3.Up * 8;
				var point = bounds.ClosestPoint( origin );
				if ( point.DistanceSquared( origin ) > Spacing * Spacing ) continue;
				var trace = Scene.Trace.Ray( origin, point ).WithoutTags( "trigger", "projectile" ).Run();
				if ( trace.Hit && trace.GameObject?.GetComponentInParent<IDamageable>() != (IDamageable)victim ) continue;
				var hit = new DamageInfo( amount, Attacker.IsValid() ? Attacker : GameObject, GameObject ) { Origin = origin, Position = point };
				hit.Tags.Add( "acid" );
				((IDamageable)victim).OnDamage( hit );
				break;
			}
		}
	}
}

/// <summary>A dead Spitter leaves a small splash around the corpse.</summary>
[Hide]
public sealed class DeathAcidPool : AcidPool
{
	protected override int MaxFlames => 5;
	protected override float MaxRange => Spacing;
}
