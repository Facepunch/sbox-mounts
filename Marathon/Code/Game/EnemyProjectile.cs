namespace Marathon.Game;

/// <summary>Something an enemy throws or launches: a grenade that falls and goes off, or an orb that follows its target.</summary>
[Title( "Marathon Enemy Projectile" ), Category( "Marathon" )]
public sealed class EnemyProjectile : Component
{
	public GameObject Attacker { get; set; }
	public GameObject Target { get; set; }
	public float Damage { get; set; } = 50;
	public float Radius { get; set; } = 160;
	public float Gravity { get; set; } = 800;
	public float Homing { get; set; }
	public float Life { get; set; } = 4;
	public bool Bounces { get; set; }
	[Sync] public Vector3 Velocity { get; set; }

	TimeSince born;
	protected override void OnStart() => born = 0;

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		float dt = Time.Delta;
		Velocity += Vector3.Down * Gravity * dt;
		if ( Homing > 0 && Target.IsValid() )
		{
			var to = (Target.WorldPosition + Vector3.Up * 40 - WorldPosition).Normal;
			Velocity = Vector3.Lerp( Velocity.Normal, to, MathF.Min( 1, Homing * dt ) ).Normal * Velocity.Length;
		}
		var step = Velocity * dt;
		var hit = Scene.Trace.Sphere( 4, WorldPosition, WorldPosition + step ).IgnoreGameObjectHierarchy( Attacker ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( hit.Hit )
		{
			bool body = MarathonEnemy.Living( hit.GameObject ) is not null;
			if ( !Bounces || body ) { WorldPosition = hit.EndPosition; Explode(); return; }
			WorldPosition = hit.EndPosition + hit.Normal * 0.5f;
			Velocity = Vector3.Reflect( Velocity, hit.Normal ) * 0.4f;
		}
		else WorldPosition += step;
		if ( Velocity.Length > 5 ) WorldRotation *= Rotation.FromPitch( Velocity.Length * dt * 0.8f );
		if ( born > Life ) Explode();
	}

	void Explode()
	{
		Blast( Scene, WorldPosition, Radius, Damage, Attacker, GameObject );
		Burst( WorldPosition );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Burst( Vector3 at ) => Show( at );

	internal static void Show( Vector3 at )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( ResourceLibrary.Get<PrefabFile>( "prefabs/engine/explosion_med.prefab" ) is not { } prefab ) return;
		// Only the look of it: Blast does the hurting, on the host.
		var go = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( at ), StartEnabled = false } );
		foreach ( var damage in go.GetComponentsInChildren<RadiusDamage>( true ) ) damage.Destroy();
		go.Enabled = true;
	}

	/// <summary>Hurts everything alive in range that isn't behind cover, less with distance.</summary>
	internal static void Blast( Scene scene, Vector3 at, float radius, float damage, GameObject attacker, GameObject weapon )
	{
		var done = new HashSet<GameObject>();
		foreach ( var near in scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( MarathonEnemy.Living( near ) is not { } hurt || hurt is not Component c || !done.Add( c.GameObject ) || c.GameObject == attacker ) continue;
			var middle = c.WorldPosition + Vector3.Up * 36;
			if ( scene.Trace.Ray( at + Vector3.Up * 8, middle ).IgnoreGameObjectHierarchy( c.GameObject.Root ).IgnoreGameObjectHierarchy( weapon ).WithoutTags( "npc", "player" ).Run().Hit ) continue;
			float share = 1 - Math.Clamp( middle.Distance( at ) / radius, 0, 1 ) * 0.7f;
			// Not marked as an explosion: Sandbox throws players across the map for those.
			hurt.OnDamage( new DamageInfo
			{
				Damage = damage * share,
				Attacker = attacker,
				Weapon = weapon,
				Origin = at,
				Position = middle,
				Impulse = (middle - at).Normal * damage * share * 40,
				Tags = new TagSet { MarathonEnemy.BlastTag },
			} );
		}
	}
}
