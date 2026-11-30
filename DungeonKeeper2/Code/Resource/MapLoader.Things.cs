namespace DungeonKeeper2;

sealed partial class MapLoader
{
	/// <summary>The terrain of a dungeon heart, which is where a keeper starts.</summary>
	const int DungeonHeartTerrain = 14;

	/// <summary>How far from a dungeon heart to look for open floor to start a player on, in tiles.</summary>
	const int SpawnSearchRadius = 10;

	void SpawnThings()
	{
		var models = new Dictionary<string, Model>( StringComparer.OrdinalIgnoreCase );

		foreach ( var thing in _level.Things )
		{
			if ( !_level.Contains( thing.X, thing.Y ) )
				continue;

			switch ( thing.Kind )
			{
				case ThingKind.Object:
					Spawn( models, _catalog.Objects.GetValueOrDefault( thing.TypeId ), thing, 0f );
					break;

				case ThingKind.NeutralCreature:
				case ThingKind.GoodCreature:
				case ThingKind.KeeperCreature:
					Spawn( models, _catalog.Creatures.GetValueOrDefault( thing.TypeId ), thing, 0f );
					break;

				case ThingKind.Trap:
					Spawn( models, _catalog.Traps.GetValueOrDefault( thing.TypeId ), thing, 0f );
					break;

				case ThingKind.Door:
					// Doors are modelled across a passage that runs north to south
					bool acrossColumn = IsSolid( thing.X, thing.Y - 1 ) && IsSolid( thing.X, thing.Y + 1 );
					Spawn( models, _catalog.Doors.GetValueOrDefault( thing.TypeId ), thing, acrossColumn ? 90f : 0f );
					break;
			}
		}
	}

	/// <summary>
	/// Things are scenery here: they stand where the level puts them, creatures in their idle
	/// animation and doors shut, and nothing collides with them.
	/// </summary>
	void Spawn( Dictionary<string, Model> models, ThingType type, LevelThing thing, float angle )
	{
		if ( type?.Model is not { } resource || !Host.HasModel( resource.Name ) )
			return;

		if ( !models.TryGetValue( resource.Name, out var model ) )
			models[resource.Name] = model = Model.Load( Host.ModelPath( resource.Name ) );

		if ( !model.IsValid() || model == Model.Error )
			return;

		var go = new GameObject( true, type.Name ) { Parent = _root };
		go.WorldPosition = World( thing.X, thing.Y );
		go.WorldRotation = Rotation.FromYaw( angle );

		if ( resource.Type != ArtResourceType.AnimatingMesh )
		{
			go.AddComponent<ModelRenderer>().Model = model;
			return;
		}

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;

		var animation = go.AddComponent<KeeperVertexAnimation>();
		animation.Renderer = renderer;
		if ( resource.FramesPerSecond > 0 )
			animation.FramesPerSecond = resource.FramesPerSecond;

		// Doors stay shut, on the last frame of the animation that closes them
		if ( thing.Kind == ThingKind.Door )
		{
			animation.Loop = false;
			animation.Frame = model.MorphCount;
		}
	}

	bool IsOpenFloor( int x, int y )
	{
		const TerrainFlags Blocked = TerrainFlags.Solid | TerrainFlags.Room | TerrainFlags.Water | TerrainFlags.Lava;
		return TerrainAt( x, y ) is { } terrain && (terrain.Flags & Blocked) == 0;
	}

	/// <summary>Players start on open floor beside each dungeon heart, or failing that near the middle of the level.</summary>
	void CreateSpawnPoints()
	{
		int count = 0;

		foreach ( var room in _rooms )
		{
			if ( room.Type.TerrainId != DungeonHeartTerrain )
				continue;

			int x = (int)room.Tiles.Average( t => t.X );
			int y = (int)room.Tiles.Average( t => t.Y );
			if ( AddSpawnPoint( x, y ) )
				count++;
		}

		if ( count == 0 )
			AddSpawnPoint( _level.Width / 2, _level.Height / 2, Math.Max( _level.Width, _level.Height ) );
	}

	bool AddSpawnPoint( int x, int y, int radius = SpawnSearchRadius )
	{
		// Rings of tiles, nearest first
		for ( int distance = 0; distance <= radius; distance++ )
		{
			for ( int dy = -distance; dy <= distance; dy++ )
			{
				for ( int dx = -distance; dx <= distance; dx++ )
				{
					if ( Math.Max( Math.Abs( dx ), Math.Abs( dy ) ) != distance || !IsOpenFloor( x + dx, y + dy ) )
						continue;

					var go = new GameObject( true, "Spawn Point" ) { Parent = _root };
					go.WorldPosition = World( x + dx, y + dy, 0.05f );
					go.AddComponent<SpawnPoint>();
					return true;
				}
			}
		}

		return false;
	}
}
