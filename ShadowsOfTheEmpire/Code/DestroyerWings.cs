using Sandbox;

namespace ShadowsOfTheEmpire;

// One lifetime budget per menu placement. A failed clearance or network
// publication consumes no fighter. Never catch up missed waves in a burst.
internal struct DestroyerSchedule
{
	internal int Count { get; private set; }
	float next, waveStart;
	internal bool Ready( float now ) => Count < 14 && now >= next;
	internal void Blocked( float now ) => next = now + .5f;
	internal void Departed( float now )
	{
		if ( Count % 4 == 0 ) waveStart = now;
		Count++;
		next = Count % 4 == 0 ? System.Math.Max( waveStart + 30, now + .2f ) : now + .2f;
	}
}

public sealed partial class DestroyerPlacement
{
	DestroyerSchedule schedule;
	GameObject[] launched;
	internal GameObject AttachHull( StarDestroyerBank bank )
	{
		var body = new GameObject( GameObject, false, "Main hull" );
		body.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		body.LocalPosition = Vector3.Zero;
		body.LocalRotation = Rotation.Identity;
		body.LocalScale = Vector3.One;
		body.Tags.Add( "world" );
		var collider = body.AddComponent<PhysicsCollider>( false );
		collider.Static = true;
		collider.Physics = bank.MenuSolid;
		collider.Enabled = true;
		body.Enabled = true;
		return body;
	}

	internal void Dispatch( Component contact )
	{
		if ( !Networking.IsHost || !Placed || !Active || !schedule.Ready( Time.Now ) ) return;
		// DATA30 G411/412 bound the recessed ventral opening. In the
		// unscaled mesh the ceiling is Z -14.875, aft lip reaches -29.62.
		// Fly out below the lip along four laterally separated tracks.
		int lane = schedule.Count % 4;
		float x = lane switch { 0 => 20, 1 => -20, 2 => 60, _ => -60 };
		var local = new Vector3( 375, -205, -17 ) * 16 - DestroyerGun.Anchor + Vector3.Forward * x;
		var start = WorldTransform.PointToWorld( local * PcMeshes.Scale );
		var heading = WorldRotation * new Vector3( 0, .8f, -.6f );
		var exit = Scene.Trace.Sphere( TieFighter.Radius, start, start + heading * TieFighter.ExitDistance )
			.WithoutTags( "trigger" ).Run();
		if ( exit.Hit || exit.StartedSolid ) { schedule.Blocked( Time.Now ); return; }
		var prefab = PrefabFile.Load( TieBank.FighterPath );
		if ( prefab == null ) { schedule.Blocked( Time.Now ); return; }
		var obj = GameObject.Clone( prefab, new Transform( start, Rotation.LookAt( heading ) * Rotation.FromYaw( -90 ) ) );
		var fighter = obj?.GetComponent<TieFighter>();
		if ( !fighter.IsValid() ) { obj?.Destroy(); schedule.Blocked( Time.Now ); return; }
		fighter.Depart( this, schedule.Count, contact );
		if ( Networking.IsActive && !obj.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
		{
			obj.Destroy();
			schedule.Blocked( Time.Now );
			return;
		}
		launched ??= new GameObject[14];
		launched[schedule.Count] = obj;
		schedule.Departed( Time.Now );
	}

	internal void Retire( int index, GameObject ship )
	{
		if ( launched != null && launched[index] == ship ) launched[index] = null;
	}

	void Recall()
	{
		if ( launched == null ) return;
		foreach ( var ship in launched )
			if ( ship.IsValid() ) ship.Destroy();
		launched = null;
	}
}
