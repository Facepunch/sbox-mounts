namespace Source1.L4d;

[Hide]
public sealed class Inferno : Component
{
	const int MaxFlames = 32;
	const float Spacing = 50;
	const float Lifetime = 15;
	[Property] public string MountName { get; set; }
	[Property] public GameObject Attacker { get; set; }
	[Sync( SyncFlags.FromHost )] public NetList<Vector3> Flames { get; set; } = [];
	[Sync( SyncFlags.FromHost )] int Expired { get; set; }
	readonly List<(float Born, int Depth)> _spread = [];
	readonly List<GameObject> _effects = [];
	int _extinguished;
	TimeSince _age;
	TimeUntil _nextSpread, _nextBurn;
	SoundHandle _loop;

	internal static void Ignite( Vector3 position, GameObject attacker, string mount )
	{
		var go = new GameObject( false, "Molotov fire" );
		go.WorldPosition = position;
		var fire = go.AddComponent<Inferno>();
		fire.Attacker = attacker;
		fire.MountName = mount;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	protected override void OnStart()
	{
		_age = 0;
		_nextBurn = 0;
		if ( Networking.IsHost ) AddFlame( Vector3.Zero, 0 );
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "molotov_explosion", WorldTransform, MountName );
		if ( Sounds.Sound( "Inferno.Start", MountName ) is { } start ) GameObject.PlaySound( start );
		if ( Sounds.Sound( "Inferno.Loop", MountName ) is { } loop ) _loop = GameObject.PlaySound( loop );
	}

	void AddFlame( Vector3 offset, int depth )
	{
		Flames.Add( offset );
		_spread.Add( (_age, depth) );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		while ( _effects.Count < Flames.Count )
		{
			var i = _effects.Count;
			_effects.Add( i < Expired ? null : MountedEffects.Attach( "molotov_groundfire", GameObject, MountName, new Transform( Flames[i] ) ) );
		}
		while ( _extinguished < Expired && _extinguished < _effects.Count ) _effects[_extinguished++]?.Destroy();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		while ( Expired < _spread.Count && _age - _spread[Expired].Born >= Lifetime ) Expired++;
		if ( Expired == _spread.Count ) { GameObject.Destroy(); return; }
		if ( Flames.Count < MaxFlames && _nextSpread <= 0 && _age - _spread[^1].Born < 5 )
		{
			_nextSpread = 0.05f;
			Spread();
		}
		if ( _nextBurn > 0 ) return;
		_nextBurn = 0.25f + System.Math.Max( (float)_nextBurn, -0.25f );
		Burn();
	}

	void Spread()
	{
		var parent = Game.Random.Int( Expired, Flames.Count - 1 );
		if ( _spread[parent].Depth >= 4 || _age - _spread[parent].Born >= 5 ) return;
		var start = WorldPosition + Flames[parent] + Vector3.Up * 20;
		var edge = start + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * Spacing;
		if ( Scene.Trace.Ray( start, edge ).WithoutTags( "trigger", "projectile" ).Run().Hit ) return;
		var floor = Scene.Trace.Ray( edge, edge + Vector3.Down * Spacing ).WithoutTags( "trigger", "projectile" ).Run();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < 0.5f ) return;
		var point = floor.EndPosition + Vector3.Up;
		var offset = point - WorldPosition;
		if ( Flames.Any( existing => existing.DistanceSquared( offset ) < Spacing * Spacing * 0.8f ) || SourceWaterMap.IsUnderwater( Scene, point ) ) return;
		AddFlame( offset, _spread[parent].Depth + 1 );
	}

	void Burn()
	{
		var checkedTargets = new HashSet<GameObject>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, Spacing * 5 + 64 ) ) )
		{
			if ( obj.GetComponentInParent<IDamageable>() is not Component victim || !checkedTargets.Add( victim.GameObject ) ) continue;
			var bounds = victim.GameObject.GetBounds();
			for ( var i = Expired; i < Flames.Count; i++ )
			{
				var origin = WorldPosition + Flames[i] + Vector3.Up * 8;
				var point = bounds.ClosestPoint( origin );
				if ( origin.DistanceSquared( point ) > Spacing * Spacing ) continue;
				var hit = Scene.Trace.Ray( origin, point ).WithoutTags( "trigger", "projectile" ).Run();
				if ( hit.Hit && hit.GameObject?.GetComponentInParent<IDamageable>() != (IDamageable)victim ) continue;
				if ( victim.IsProxy ) BurnOwner( victim.GameObject, origin, point );
				else ApplyBurn( victim.GameObject, origin, point );
				break;
			}
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BurnOwner( GameObject target, Vector3 origin, Vector3 point )
	{
		if ( target.IsValid() && !target.Network.IsProxy ) ApplyBurn( target, origin, point );
	}

	void ApplyBurn( GameObject target, Vector3 origin, Vector3 point )
	{
		// Four ticks per second, with the normal-difficulty survivor burn multiplier.
		var damage = target.GetComponent<PlayerController>().IsValid() ? 2 : 10;
		var info = new DamageInfo( damage, Attacker.IsValid() ? Attacker : GameObject, GameObject ) { Origin = origin, Position = point };
		info.Tags.Add( "burn" );
		target.GetComponent<IDamageable>()?.OnDamage( info );
	}

	protected override void OnDisabled() => _loop?.Stop();
}
