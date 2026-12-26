namespace BlackOps2;

// Where machines, the mystery box and wall guns go
public sealed partial class ZombiesMode
{
	const float Apart = 40, MachineNear = 160, MachineFar = 900, MachineCircle = 420;
	const float MachineSize = 28, BoxSize = 50, BoardSize = 46;
	const int BoxPlaces = 4;
	const float WallNear = 90, WallFar = 1100, WallHeight = 52, WallDepth = 24, BoardHeight = 13;

	readonly record struct Spot( Vector3 Position, Vector3 Front, float Size )
	{
		public Transform Facing( float yaw ) => new( Position, Rotation.FromYaw( Front.EulerAngles.yaw + yaw ) );
	}

	/// <summary>Where the mystery box can go next.</summary>
	readonly List<Transform> _boxPlaces = [];
	internal bool HasBoxPlace => Phase == RoundPhase.Fight && _boxPlaces.Count > 0;

	/// <summary>Another place for the box, which leaves its old one for later.</summary>
	internal Transform? NextBoxPlace( Transform old )
	{
		if ( _boxPlaces.Count == 0 ) return null;
		int chosen = Game.Random.Int( 0, _boxPlaces.Count - 1 );
		var place = _boxPlaces[chosen];
		_boxPlaces[chosen] = old;
		return place;
	}

	/// <summary>Put one of every machine around the players, with their backs against a wall if there is one.</summary>
	void PlaceMachines()
	{
		_boxPlaces.Clear();
		if ( Map?.Layout is { } layout )
		{
			PlaceOriginals( layout );
			return;
		}
		if ( Alive( Scene ).FirstOrDefault() is not { } player ) return;
		var center = player.WorldPosition;
		var taken = new List<Spot>();
		var kinds = MachineKind.All.Where( x => x.IsUsual && (HasMagic || x.Hangs) ).ToArray();

		// Only these need a wall, so they get to choose first
		var walls = kinds.Where( x => x.Hangs ).ToArray();
		var boards = FindWalls( center, walls.Length, taken );

		var machines = kinds.Where( x => !x.Hangs && !x.Surprises ).ToArray();
		var spots = FindSpots( center, machines.Length, MachineSize, taken );
		// The game's machines look to their right, and its box to its left
		for ( int i = 0; i < spots.Count; i++ ) Put( machines[i], spots[i].Facing( 90 ) );

		var boxes = FindSpots( center, BoxPlaces, BoxSize, taken );
		_boxPlaces.AddRange( boxes.Skip( 1 ).Select( x => x.Facing( -90 ) ) );
		if ( boxes.Count > 0 && kinds.FirstOrDefault( x => x.Surprises ) is { } box ) Put( box, boxes[0].Facing( -90 ) );

		int hanging = boards.Count;
		if ( hanging < walls.Length ) boards.AddRange( FindSpots( center, walls.Length - hanging, BoardSize, taken ) );
		for ( int i = 0; i < boards.Count; i++ )
		{
			bool stands = i >= hanging;
			Put( walls[i], boards[i].Facing( BoardYaw ).Add( Vector3.Up * (stands ? WallHeight : 0), true ), stands );
		}
	}

	const float BoardYaw = -90;

	Machine Put( MachineKind kind, Transform place, bool stands = false, bool bare = false )
	{
		if ( GameObject.GetPrefab( $"mount://{GameMount.Id}/{MachinePrefab.PathOf( kind )}" ) is not { } prefab ) return null;
		var machine = prefab.Clone( new CloneConfig { Transform = place, StartEnabled = false } );
		var sells = machine.GetComponent<Machine>( true );
		(sells.Stands, sells.IsBare) = (stands, bare);
		machine.Enabled = true;
		machine.Flags |= GameObjectFlags.NotSaved;
		machine.NetworkSpawn();
		_machines.Add( machine );
		return sells;
	}

	static SceneTrace Still( SceneTrace trace ) => trace.IgnoreDynamic().WithoutTags( "trigger", "player", "npc", "playerclip" );

	static bool IsFree( List<Spot> taken, Vector3 at, float size ) => taken.All( x => x.Position.WithZ( 0 ).Distance( at.WithZ( 0 ) ) >= x.Size + size + Apart );

	/// <summary>Room to stand on the ground, for things that are twice this wide.</summary>
	List<Spot> FindSpots( Vector3 center, int count, float size, List<Spot> taken )
	{
		var spots = new List<Spot>();
		var space = new BBox( new Vector3( -size, -size, 8 ), new Vector3( size, size, 90 ) );

		void Try( Vector3 at, Vector3 front )
		{
			if ( spots.Count >= count || !IsFree( taken, at, size ) ) return;
			var floor = Still( Scene.Trace.Ray( at + Vector3.Up * 30, at + Vector3.Down * 60 ) ).Run();
			if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < 0.95f ) return;
			at = floor.HitPosition;
			if ( Still( Scene.Trace.Box( space, at, at ) ).Run() is { Hit: true } or { StartedSolid: true } ) return;
			// People have to be able to get there
			if ( Scene.NavMesh.GetClosestPoint( at + front * (size + 32), 60 ) is not { } step || !CanWalk( step, center ) ) return;
			var spot = new Spot( at, front, size );
			spots.Add( spot );
			taken.Add( spot );
		}

		for ( int i = 0; i < 24; i++ )
		{
			var way = Rotation.FromYaw( i * 15 ).Forward;
			var wall = Still( Scene.Trace.Ray( center + Vector3.Up * 50, center + Vector3.Up * 50 + way * MachineFar ) ).Run();
			if ( wall.Hit && !wall.StartedSolid && wall.Distance > MachineNear && MathF.Abs( wall.Normal.z ) < 0.1f )
				Try( (wall.HitPosition + wall.Normal * (size + 2)).WithZ( center.z ), wall.Normal );
		}
		foreach ( float circle in new[] { MachineCircle, MachineCircle * 1.5f, MachineCircle * 0.6f, MachineCircle * 2, MachineCircle * 2.5f, MachineCircle * 3, MachineCircle * 3.5f } )
			for ( int i = 0; i < 24; i++ )
			{
				var way = Rotation.FromYaw( i * 165 ).Forward;
				Try( center + way * circle, -way );
			}
		return spots;
	}

	/// <summary>Flat pieces of wall at the height of someone's chest.</summary>
	List<Spot> FindWalls( Vector3 center, int count, List<Spot> taken )
	{
		var spots = new List<Spot>();
		var from = new List<Vector3> { center };
		for ( int i = 0; i < 8; i++ )
			if ( Scene.NavMesh.GetClosestPoint( center + Rotation.FromYaw( i * 45 ).Forward * 400, 80 ) is { } point && MathF.Abs( point.z - center.z ) < SameFloor && CanWalk( point, center ) ) from.Add( point );

		foreach ( var start in from )
			for ( int i = 0; i < 48 && spots.Count < count; i++ )
			{
				var way = Rotation.FromYaw( i * 7.5f + 3 ).Forward;
				var eye = start + Vector3.Up * WallHeight;
				var wall = Still( Scene.Trace.Ray( eye, eye + way * WallFar ) ).Run();
				if ( !wall.Hit || wall.StartedSolid || wall.Distance < WallNear || MathF.Abs( wall.Normal.z ) > 0.05f ) continue;
				var (at, front) = (wall.HitPosition, wall.Normal.WithZ( 0 ).Normal);
				if ( !IsFree( taken, at, BoardSize ) || !IsFlat( at, front ) ) continue;
				var step = at + front * 32;
				var floor = Still( Scene.Trace.Ray( step, step + Vector3.Down * (WallHeight + 30) ) ).Run();
				if ( !floor.Hit || floor.Normal.z < 0.9f || Scene.NavMesh.GetClosestPoint( floor.HitPosition, 50 ) is not { } feet || !CanWalk( feet, center ) ) continue;
				var spot = new Spot( at.WithZ( floor.HitPosition.z + WallHeight ), front, BoardSize );
				if ( !IsFlat( spot.Position, front ) ) continue;
				spots.Add( spot );
				taken.Add( spot );
			}
		return spots;
	}

	bool IsFlat( Vector3 at, Vector3 front )
	{
		var side = Vector3.Cross( front, Vector3.Up );
		foreach ( float x in new[] { -BoardSize, 0, BoardSize } )
			foreach ( float y in new[] { -BoardHeight, BoardHeight } )
			{
				var start = at + front * WallDepth + side * x + Vector3.Up * y;
				var hit = Still( Scene.Trace.Ray( start, start - front * (WallDepth + 8) ) ).Run();
				if ( !hit.Hit || hit.StartedSolid || MathF.Abs( hit.Distance - WallDepth ) > 1.5f ) return false;
			}
		return true;
	}
}
