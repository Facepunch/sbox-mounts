namespace Source1.JabroniBrawl;

public sealed class LandMine : SurfaceCharge
{
	const string Model = "models/weapons/w_landmine_placed.mdl";
	const string PlacedSound = "JB.Projectile.LandMine.Placed";
	const float GracePeriod = 2;
	const float CheckInterval = 0.1f;
	const float TripRadius = 5;
	const int ActiveLimit = 6;

	[Sync( SyncFlags.FromHost )] public bool Armed { get; private set; }
	TimeUntil _nextCheck;

	protected override float HullSize => 8;
	protected override bool BlocksMovement => false;
	protected override float Gravity => 480;
	protected override string BlastSound => "JB.Projectile.LandMine.Explode";

	internal static LandMine Place( GameObject owner, SceneTraceResult hit, Weapon weapon = null )
	{
		var mine = Spawn<LandMine>( owner, Mount.GameId, hit.EndPosition + hit.Normal, Vector3.Zero,
			220, 300, Model, weapon: weapon, rotation: Rotation.LookAt( hit.Normal ) * Rotation.FromPitch( 90 ) );
		if ( !mine.IsValid() ) return null;
		mine.Age = 0;
		mine.Attach( hit, 1 );
		mine._nextCheck = GracePeriod;
		mine.PlayPlaced();

		foreach ( var old in mine.Scene.GetAllComponents<LandMine>()
			.Where( placed => placed.Attacker == owner )
			.OrderBy( placed => (float)placed.Age ).Skip( ActiveLimit ).ToArray() )
			old.GameObject.Destroy();
		return mine;
	}

	protected override bool Simulate()
	{
		if ( base.Simulate() ) return true;
		if ( _nextCheck > 0 ) return false;
		Armed = true;
		_nextCheck = CheckInterval;

		if ( Scene.GetAllComponents<PlayerController>().Any( PlayerInRange )
			|| Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Any( npc => InRange( npc.GameObject, npc.GameObject.GetBounds() ) ) )
			Detonate();
		return false;
	}

	bool PlayerInRange( PlayerController player )
	{
		var halfWidth = new Vector3( player.BodyRadius, player.BodyRadius, 0 );
		var bounds = new BBox( player.WorldPosition - halfWidth, player.WorldPosition + halfWidth + Vector3.Up * player.CurrentHeight );
		return InRange( player.GameObject, bounds );
	}

	bool InRange( GameObject target, BBox bounds )
		=> bounds.ClosestPoint( WorldPosition ).DistanceSquared( WorldPosition ) <= TripRadius * TripRadius
			&& Npcs.HealthOf( target ) is { Health: > 0 };

	protected override void Hit( SceneTraceResult hit )
	{
		if ( hit.HasTag( "source1_sky" ) || hit.StartedSolid ) GameObject.Destroy();
		else Attach( ConfirmContactFace( hit ), 1 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayPlaced()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( PlacedSound, MountName ) is { } sound )
			Sound.Play( sound, WorldPosition );
	}
}
