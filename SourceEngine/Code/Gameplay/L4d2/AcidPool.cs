namespace Source1.L4d;

/// <summary>L4D2's insect_swarm, as its server.dll runs it: patches spread for a moment, then all expire together.</summary>
[Hide]
public class AcidPool : Component, Component.IDamageable.IEvents
{
	const float Lifetime = 7, DamageInterval = 0.2f;
	/// <summary>z_spit_spread_delay: every patch spawns one more this often.</summary>
	const float SpreadInterval = 0.2f;
	const float SpreadDuration = 5, SpawnAngle = 120, PatchRadius = 60, PatchCenter = 40, StepHeight = 20;
	const int MaxDepth = 4;
	/// <summary>common_dps_window: how far back a survivor's hits from commons count.</summary>
	const float CommonWindow = 2;
	protected virtual int MaxFlames => 10;
	[Property] public string MountName { get; set; }
	[Property] public GameObject Attacker { get; set; }
	[Sync( SyncFlags.FromHost )] public NetList<Vector3> Flames { get; set; } = [];
	readonly List<(int Depth, float Yaw)> _spread = [];
	readonly List<(GameObject Victim, float Damage, TimeSince Age)> _commonHits = [];
	TimeSince _age;
	TimeUntil _nextSpread, _nextDamage;
	AcidPuddle _puddle;
	int _shown;

	/// <summary>Damage a second at each second of its life, in between interpolated.</summary>
	static readonly float[] DamageRates = [0, 5, 10, 20, 30, 30, 20, 7];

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
		_nextSpread = SpreadInterval;
		_nextDamage = DamageInterval;
		if ( Networking.IsHost ) AddFlame( Vector3.Zero, 0, 0 );
		if ( Application.IsDedicatedServer ) return;
		_puddle = AcidPuddle.Create( this );
		if ( Sounds.Sound( "SpitterZombie.Acid", MountName ) is { } sound ) GameObject.PlaySound( sound );
	}

	void AddFlame( Vector3 offset, int depth, float yaw )
	{
		Flames.Add( offset );
		_spread.Add( (depth, yaw) );
	}

	protected override void OnUpdate()
	{
		while ( _puddle.IsValid() && _shown < Flames.Count ) _puddle.Add( Flames[_shown++] );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _age >= Lifetime ) { GameObject.Destroy(); return; }
		if ( _nextSpread <= 0 && _age < SpreadDuration )
		{
			_nextSpread = SpreadInterval;
			for ( int parent = 0, count = Flames.Count; parent < count && Flames.Count < MaxFlames; parent++ ) Spread( parent );
		}
		if ( _nextDamage > 0 ) return;
		_nextDamage += DamageInterval;
		Burn( DamageRate( _age ) * DamageInterval );
	}

	static float DamageRate( float age )
	{
		var second = System.Math.Min( (int)age, DamageRates.Length - 2 );
		var rate = DamageRates[second];
		// Easy halves the second's own rate, but not the climb to the next one
		var start = SpecialInfected.Skill == 0 ? rate * 0.5f : rate;
		// Every inferno's damage also fades in over its first two seconds
		return (start + (DamageRates[second + 1] - rate) * (age - second)) * System.Math.Min( age / 2, 1 );
	}

	void Spread( int parent )
	{
		var (depth, yaw) = _spread[parent];
		if ( depth + 1 >= MaxDepth ) return;
		var from = WorldPosition + Flames[parent];
		for ( var attempt = 0; attempt < 4; attempt++ )
		{
			// The first patch spreads any way, the others onward from their parent
			var angle = depth == 0 ? Game.Random.Float( -180, 180 ) : yaw + Game.Random.Float( -SpawnAngle, SpawnAngle );
			var edge = from + Rotation.FromYaw( angle ).Forward * Game.Random.Float( 50, 75 );
			var floor = World( edge + Vector3.Up * 50, edge + Vector3.Down * 200 );
			if ( !floor.Hit || floor.StartedSolid ) continue;
			var point = floor.EndPosition + Vector3.Up;
			if ( World( from + Vector3.Up * 30, point + Vector3.Up * 30 ).Hit || SourceWaterMap.IsUnderwater( Scene, point ) ) continue;
			var offset = point - WorldPosition;
			if ( Flames.Any( f => (f + Vector3.Up * PatchCenter).Distance( offset ) < PatchRadius ) ) continue;
			AddFlame( offset, depth + 1, angle );
			return;
		}
	}

	internal SceneTraceResult World( Vector3 from, Vector3 to ) =>
		Scene.Trace.Ray( from, to ).WithoutTags( "trigger", "projectile", "player", "npc", "playercontroller", "ragdoll" ).Run();

	void Burn( float amount )
	{
		_commonHits.RemoveAll( hit => hit.Age > CommonWindow );
		var seen = new HashSet<GameObject>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, 75 * (MaxDepth - 1) + PatchRadius + PatchCenter ) ) )
		{
			if ( obj.GetComponentInParent<IDamageable>() is not Component victim || !seen.Add( victim.GameObject ) || !Harms( victim.GameObject ) ) continue;
			var bounds = victim.GameObject.GetBounds();
			foreach ( var offset in Flames )
			{
				var patch = WorldPosition + offset;
				var center = patch + Vector3.Up * PatchCenter;
				var point = bounds.ClosestPoint( center );
				// Feet more than a step above the patch are clear of it
				if ( point.Distance( center ) >= PatchRadius || bounds.ClosestPoint( patch ).z - patch.z > StepHeight || World( center, point ).Hit ) continue;
				var hit = new DamageInfo( Softened( victim.GameObject, amount ), Attacker.IsValid() ? Attacker : GameObject, GameObject ) { Origin = center, Position = point };
				hit.Tags.Add( "acid" );
				((IDamageable)victim).OnDamage( hit );
				break;
			}
		}
	}

	/// <summary>Acid goes easy on a survivor an infected has pinned, and on one the commons are already tearing at.</summary>
	float Softened( GameObject victim, float amount )
	{
		if ( SpecialInfected.IsHeld( victim ) ) return 1;
		var most = SpecialInfected.Skill switch { 0 => 2f, 1 => 6, 2 => 10, _ => 20 };
		var share = _commonHits.Where( hit => hit.Victim == victim ).Sum( hit => hit.Damage ) / CommonWindow / most;
		return share > 0.5f ? System.Math.Max( amount * share.Remap( 0.5f, 1, 1, 0.35f ), 1 ) : amount;
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( Networking.IsHost && hit.DamageInfo.Attacker?.GetComponent<CommonInfected>() is not null )
			_commonHits.Add( (hit.Victim, hit.DamageInfo.Damage, 0) );
	}

	/// <summary>The game's acid only hurts survivors, which here are players and any creature that isn't infected.</summary>
	static bool Harms( GameObject target ) => Npcs.IsPlayer( target )
		|| target.GetComponent<Sandbox.Npcs.BaseNpc>() is { } npc && npc is not (SpecialInfected or CommonInfected);
}

/// <summary>A dead Spitter leaves only a small splash around the corpse.</summary>
[Hide]
public sealed class DeathAcidPool : AcidPool
{
	protected override int MaxFlames => 2;
}
