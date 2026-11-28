namespace CreationEngine.Formats;

/// <summary>
/// An interior cell, and the groups in each plugin that hold what's inside it.
/// </summary>
public sealed record InteriorCell( string EditorId, IReadOnlyList<(Plugin Plugin, PluginEntry Group)> Children );

/// <summary>
/// A static form.
/// </summary>
/// <param name="EditorId">The name it's known by in the editor.</param>
/// <param name="Model">Normalized path of its NIF, or null if it doesn't have one.</param>
/// <param name="IsMarker">Whether it's only for the editor.</param>
public sealed record StaticForm( string EditorId, string Model, bool IsMarker );

/// <summary>
/// Where something was put in a cell. The rotation is in radians.
/// </summary>
public readonly record struct Placement( Vector3 Position, Vector3 Rotation );

/// <summary>
/// A form placed in a cell.
/// </summary>
public readonly record struct Reference( uint Base, Placement Placement, float Scale );

/// <summary>
/// What's inside an interior cell.
/// </summary>
/// <param name="References">The forms placed in it.</param>
/// <param name="Doors">The doors on the other side of those that lead out of it.</param>
public sealed record CellContents( IReadOnlyList<Reference> References, IReadOnlyList<uint> Doors );

/// <summary>
/// The combined records of a list of plugins, where later plugins override earlier ones.
/// </summary>
public sealed class LoadOrder : IDisposable
{
	/// <summary>The player's reference, which some others are enabled along with.</summary>
	const uint PlayerReference = 0x14;

	const byte EnableOpposite = 1;

	const int MaxEnableDepth = 16;

	readonly List<Plugin> plugins = [];
	readonly Lazy<Dictionary<uint, StaticForm>> statics;
	readonly Lazy<Dictionary<uint, Placement>> arrivals;

	public IReadOnlyList<InteriorCell> Cells { get; }

	/// <summary>Static forms by form ID.</summary>
	public IReadOnlyDictionary<uint, StaticForm> Statics => statics.Value;

	/// <summary>Where each door puts whoever goes through it, by form ID.</summary>
	public IReadOnlyDictionary<uint, Placement> Arrivals => arrivals.Value;

	/// <param name="files">Plugins in load order. Masters have to come before what depends on them.</param>
	public LoadOrder( IEnumerable<(string Name, Stream Stream)> files )
	{
		statics = new( ReadStatics );
		arrivals = new( ReadArrivals );

		var indices = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, stream) in files )
		{
			plugins.Add( new Plugin( stream, plugins.Count, indices ) );
			indices[name] = plugins.Count - 1;
		}
		Cells = ReadCells();
	}

	static IEnumerable<PluginEntry> TopGroup( Plugin plugin, string label ) =>
		plugin.TopLevel().Where( x => x.Label == label ).SelectMany( plugin.Children );

	List<InteriorCell> ReadCells()
	{
		var names = new Dictionary<uint, string>();
		var children = new Dictionary<uint, List<(Plugin, PluginEntry)>>();

		foreach ( var plugin in plugins )
		{
			foreach ( var entry in TopGroup( plugin, "CELL" ).SelectMany( plugin.Children ).SelectMany( plugin.Children ) )
			{
				if ( entry.GroupType == PluginGroup.CellChildren )
				{
					if ( !children.TryGetValue( entry.FormId, out var groups ) )
						children[entry.FormId] = groups = [];
					groups.Add( (plugin, entry) );
				}
				else if ( entry.Type == "CELL" )
				{
					foreach ( var field in plugin.ReadFields( entry ).Where( x => x.Type == "EDID" ) )
						names[entry.FormId] = field.String();
				}
			}
		}

		return names.Where( x => children.ContainsKey( x.Key ) ).Select( x => new InteriorCell( x.Value, children[x.Key] ) ).ToList();
	}

	Dictionary<uint, StaticForm> ReadStatics()
	{
		var forms = new Dictionary<uint, StaticForm>();
		foreach ( var plugin in plugins )
		{
			foreach ( var record in TopGroup( plugin, "STAT" ) )
			{
				string editorId = "", model = null;
				foreach ( var field in plugin.ReadFields( record ) )
				{
					if ( field.Type == "EDID" ) editorId = field.String();
					if ( field.Type == "MODL" ) model = $"meshes/{field.String()}".Replace( '\\', '/' ).ToLowerInvariant();
				}
				forms[record.FormId] = new StaticForm( editorId, model, (record.Flags & RecordFlags.Marker) != 0 );
			}
		}
		return forms;
	}

	Dictionary<uint, Placement> ReadArrivals()
	{
		var result = new Dictionary<uint, Placement>();
		foreach ( var plugin in plugins )
		{
			foreach ( var top in plugin.TopLevel().Where( x => x.Label is "CELL" or "WRLD" ) )
				Visit( plugin, top );
		}
		return result;

		void Visit( Plugin plugin, PluginEntry group )
		{
			foreach ( var entry in plugin.Children( group ) )
			{
				// Doors that lead somewhere are always persistent.
				if ( entry.IsGroup && entry.GroupType != PluginGroup.TemporaryChildren )
					Visit( plugin, entry );
				if ( entry.Type != "REFR" )
					continue;

				foreach ( var field in plugin.ReadFields( entry ).Where( x => x.Type == "XTEL" ) )
					result[entry.FormId] = new Placement( field.Vector3( 4 ), field.Vector3( 16 ) );
			}
		}
	}

	record struct Placed( RecordFlags Flags, uint Base, Placement Placement, float Scale, uint Door, uint EnableParent, bool EnableOpposite );

	/// <summary>
	/// What's in a cell when the game starts.
	/// </summary>
	public CellContents ReadContents( InteriorCell cell )
	{
		var placed = new Dictionary<uint, Placed>();
		foreach ( var (plugin, group) in cell.Children )
		{
			foreach ( var record in plugin.Records( group ) )
				placed[record.FormId] = ReadPlaced( plugin, record );
		}

		var enabled = placed.Values.Where( x => x.Base != 0 && IsEnabled( placed, x, 0 ) ).ToArray();
		return new CellContents(
			enabled.Select( x => new Reference( x.Base, x.Placement, x.Scale ) ).ToArray(),
			enabled.Where( x => x.Door != 0 ).Select( x => x.Door ).ToArray() );
	}

	/// <summary>Only a REFR gets a base, but anything placed in the cell can be an enable parent.</summary>
	static Placed ReadPlaced( Plugin plugin, PluginEntry record )
	{
		var placed = new Placed { Flags = record.Flags, Scale = 1 };
		foreach ( var field in plugin.ReadFields( record ) )
		{
			switch ( field.Type )
			{
				case "NAME" when record.Type == "REFR":
					placed.Base = plugin.FormId( field );
					break;
				case "DATA" when record.Type == "REFR":
					placed.Placement = new Placement( field.Vector3(), field.Vector3( 12 ) );
					break;
				case "XSCL":
					placed.Scale = field.Single();
					break;
				case "XTEL":
					placed.Door = plugin.FormId( field );
					break;
				case "XESP":
					placed.EnableParent = plugin.FormId( field );
					placed.EnableOpposite = (field.Byte( 4 ) & EnableOpposite) != 0;
					break;
			}
		}
		return placed;
	}

	static bool IsEnabled( Dictionary<uint, Placed> placed, Placed reference, int depth )
	{
		if ( (reference.Flags & RecordFlags.Deleted) != 0 )
			return false;

		// A reference follows its parent no matter how it was left itself.
		if ( reference.EnableParent == PlayerReference )
			return !reference.EnableOpposite;
		if ( depth < MaxEnableDepth && placed.TryGetValue( reference.EnableParent, out var parent ) )
			return IsEnabled( placed, parent, depth + 1 ) != reference.EnableOpposite;

		// Parents in other cells aren't known about, but there are few of them.
		return (reference.Flags & RecordFlags.InitiallyDisabled) == 0;
	}

	public void Dispose()
	{
		foreach ( var plugin in plugins )
			plugin.Dispose();
	}
}
