namespace CreationEngine.Formats;

public abstract partial class LoadOrder
{
	const int MaxParents = 4;

	readonly Dictionary<uint, WorldIndex> openWorlds = [];
	readonly Lazy<IReadOnlyDictionary<uint, Worldspace>> worlds;

	/// <summary>What land is covered by, by form ID.</summary>
	public abstract IReadOnlyDictionary<uint, LandTexture> LandTextures { get; }

	/// <summary>Grass forms by form ID.</summary>
	public abstract IReadOnlyDictionary<uint, GrassForm> Grasses { get; }

	/// <summary>Water forms by form ID.</summary>
	public abstract IReadOnlyDictionary<uint, WaterForm> Waters { get; }

	/// <summary>Worldspaces by form ID.</summary>
	public IReadOnlyDictionary<uint, Worldspace> Worlds => worlds.Value;

	IReadOnlyDictionary<uint, Worldspace> ReadWorlds()
	{
		var found = new Dictionary<uint, Worldspace>();
		var children = new Dictionary<uint, List<(Plugin, PluginEntry)>>();
		foreach ( var plugin in plugins )
		{
			foreach ( var entry in TopGroup( plugin, "WRLD" ) )
			{
				if ( entry.GroupType == PluginGroup.WorldChildren )
				{
					if ( !children.TryGetValue( entry.FormId, out var groups ) )
						children[entry.FormId] = groups = [];
					groups.Add( (plugin, entry) );
				}
				else if ( entry.Type == "WRLD" && Worldspace.Read( plugin, entry ) is { EditorId: not null } world )
				{
					found[entry.FormId] = world;
				}
			}
		}
		return found.Where( x => children.ContainsKey( x.Key ) ).ToDictionary( x => x.Key, x => x.Value with { Children = children[x.Key] } );
	}

	/// <summary>
	/// The cells of a worldspace. It takes a while the first time, and can be called from any thread.
	/// </summary>
	public WorldIndex OpenWorld( Worldspace world )
	{
		lock ( openWorlds )
		{
			if ( !openWorlds.TryGetValue( world.FormId, out var index ) )
				openWorlds[world.FormId] = index = new WorldIndex( world );
			return index;
		}
	}

	/// <summary>
	/// The worldspace that really has something, as some have it from their parents.
	/// </summary>
	public Worldspace ResolveParent( Worldspace world, Worldspace.ParentUse use )
	{
		for ( int depth = 0; depth < MaxParents && (world.FromParent & use) != 0 && Worlds.TryGetValue( world.Parent, out var parent ); depth++ )
			world = parent;
		return world;
	}

	/// <summary>
	/// The record of a cell's land, or null if there's none.
	/// </summary>
	public (Plugin Plugin, PluginEntry Record)? FindLand( Worldspace world, CellIndex index ) =>
		OpenWorld( world ).FindLand( index )
		?? ((world.FromParent & Worldspace.ParentUse.Land) != 0 && Worlds.TryGetValue( world.Parent, out var parent ) ? FindLand( parent, index ) : null);

	/// <summary>
	/// The height of a cell's water and its form, or null if it has none.
	/// </summary>
	public (float Height, uint Water)? FindWater( Worldspace world, CellIndex index )
	{
		var source = ResolveParent( world, Worldspace.ParentUse.Water );
		OpenWorld( world ).Cells.TryGetValue( index, out var cell );
		if ( source != world && cell?.WaterHeight is null && OpenWorld( source ).Cells.TryGetValue( index, out var parentCell ) )
			cell = parentCell;
		if ( cell is not { HasWater: true } )
			return null;

		float height = cell.WaterHeight ?? source.WaterHeight;
		return height > float.MinValue ? (height, cell.Water != 0 ? cell.Water : source.Water) : null;
	}

	/// <summary>
	/// The cells of a worldspace, and the parts of it that aren't loaded along with them.
	/// </summary>
	public sealed class WorldIndex
	{
		readonly Dictionary<uint, Placed> persistent = [];
		readonly ILookup<CellIndex, Placed> persistentByCell;

		public Worldspace World { get; }
		public IReadOnlyDictionary<CellIndex, ExteriorCell> Cells { get; }

		internal WorldIndex( Worldspace world )
		{
			World = world;

			var cells = new Dictionary<uint, ExteriorCell>();
			uint persistentCell = 0;
			foreach ( var (plugin, group) in world.Children )
			{
				foreach ( var entry in plugin.Children( group ) )
				{
					if ( entry.Type == "CELL" )
						persistentCell = entry.FormId;
					else if ( entry.GroupType == PluginGroup.CellChildren )
						ReadPlaced( persistent, [(plugin, entry)] );
					else if ( entry.GroupType == PluginGroup.ExteriorBlock )
						ReadCells( plugin, plugin.Children( entry ).Where( x => x.IsGroup ).SelectMany( plugin.Children ), cells );
				}
			}

			// Where more than one cell is in the same place, it's the last that's seen.
			var byIndex = new Dictionary<CellIndex, ExteriorCell>();
			foreach ( var cell in cells.Values.Where( x => x.FormId != persistentCell && x.Index is not null ) )
				byIndex[cell.Index.Value] = cell;
			Cells = byIndex;
			persistentByCell = persistent.Values.Where( x => x.Base != 0 ).ToLookup( x => CellIndex.At( x.Placement.Position ) );
		}

		static void ReadCells( Plugin plugin, IEnumerable<PluginEntry> entries, Dictionary<uint, ExteriorCell> cells )
		{
			foreach ( var entry in entries )
			{
				bool isChildren = entry.GroupType == PluginGroup.CellChildren;
				if ( entry.Type != "CELL" && !isChildren )
					continue;
				if ( !cells.TryGetValue( entry.FormId, out var cell ) )
					cells[entry.FormId] = cell = new ExteriorCell { FormId = entry.FormId };

				if ( isChildren )
					cell.Children.Add( (plugin, entry) );
				else
					cell.Read( plugin, entry );
			}
		}

		/// <summary>What's in a cell when the game starts.</summary>
		public CellContents ReadContents( CellIndex index )
		{
			var placed = new Dictionary<uint, Placed>();
			if ( Cells.TryGetValue( index, out var cell ) )
				ReadPlaced( placed, cell.Children );

			var inCell = placed.Values.ToList();
			inCell.AddRange( persistentByCell[index].Where( x => !placed.ContainsKey( x.Record.FormId ) ) );
			return ToContents( new Known( placed, persistent ), inCell );
		}

		/// <summary>The references that are always loaded.</summary>
		public CellContents ReadPersistent() => ToContents( persistent, persistent.Values );

		internal (Plugin, PluginEntry)? FindLand( CellIndex index )
		{
			if ( !Cells.TryGetValue( index, out var cell ) )
				return null;

			(Plugin, PluginEntry)? found = null;
			foreach ( var (plugin, group) in cell.Children )
			{
				foreach ( var record in plugin.Records( group ).Where( x => x.Type == "LAND" ) )
					found = (plugin, record);
			}
			return found;
		}
	}

	/// <summary>
	/// Two sets of references as one.
	/// </summary>
	sealed class Known( Dictionary<uint, Placed> first, Dictionary<uint, Placed> second ) : IReadOnlyDictionary<uint, Placed>
	{
		public bool TryGetValue( uint key, out Placed value ) => first.TryGetValue( key, out value ) || second.TryGetValue( key, out value );
		public bool ContainsKey( uint key ) => first.ContainsKey( key ) || second.ContainsKey( key );
		public Placed this[uint key] => TryGetValue( key, out var value ) ? value : throw new KeyNotFoundException();
		public IEnumerable<uint> Keys => this.Select( x => x.Key );
		public IEnumerable<Placed> Values => this.Select( x => x.Value );
		public int Count => this.Count();
		public IEnumerator<KeyValuePair<uint, Placed>> GetEnumerator() => first.Concat( second.Where( x => !first.ContainsKey( x.Key ) ) ).GetEnumerator();
		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
