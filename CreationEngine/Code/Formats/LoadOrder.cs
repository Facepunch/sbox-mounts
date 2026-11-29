namespace CreationEngine.Formats;

/// <summary>
/// An interior cell, and the groups in each plugin that hold what's inside it.
/// </summary>
/// <param name="EditorId">The name it's known by in the editor.</param>
/// <param name="Lighting">Its own lighting, or null if it doesn't have any.</param>
/// <param name="LightingTemplate">The form that some of its lighting may come from.</param>
/// <param name="ImageSpace">The image space form that it's seen with.</param>
/// <param name="Children">Where what's inside it is.</param>
public sealed record InteriorCell( string EditorId, CellLighting? Lighting, uint LightingTemplate, uint ImageSpace, IReadOnlyList<(Plugin Plugin, PluginEntry Group)> Children );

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
public readonly record struct Reference( uint FormId, uint Base, Placement Placement, float Scale, LightAdjustment Light );

/// <summary>
/// What's inside an interior cell.
/// </summary>
/// <param name="References">The forms placed in it.</param>
/// <param name="Doors">The doors on the other side of those that lead out of it.</param>
public sealed record CellContents( IReadOnlyList<Reference> References, IReadOnlyList<uint> Doors );

/// <summary>
/// The combined records of a list of plugins, where later plugins override earlier ones.
/// </summary>
public sealed partial class LoadOrder : IDisposable
{
	/// <summary>The player's reference, which some others are enabled along with.</summary>
	const uint PlayerReference = 0x14;

	const byte EnableOpposite = 1;

	const int MaxEnableDepth = 16;

	readonly List<Plugin> plugins = [];
	readonly Lazy<Dictionary<uint, StaticForm>> statics;
	readonly Lazy<Dictionary<uint, LightForm>> lights;
	readonly Lazy<Dictionary<uint, CellLighting>> lightingTemplates;
	readonly Lazy<Dictionary<uint, ImageSpace>> imageSpaces;
	readonly Lazy<Dictionary<uint, Placement>> arrivals;

	public IReadOnlyList<InteriorCell> Cells { get; }

	/// <summary>Static forms by form ID.</summary>
	public IReadOnlyDictionary<uint, StaticForm> Statics => statics.Value;

	/// <summary>Light forms by form ID.</summary>
	public IReadOnlyDictionary<uint, LightForm> Lights => lights.Value;

	/// <summary>Image space forms by form ID.</summary>
	public IReadOnlyDictionary<uint, ImageSpace> ImageSpaces => imageSpaces.Value;

	/// <summary>Where each door puts whoever goes through it, by form ID.</summary>
	public IReadOnlyDictionary<uint, Placement> Arrivals => arrivals.Value;

	/// <param name="files">Plugins in load order. Masters have to come before what depends on them.</param>
	public LoadOrder( IEnumerable<(string Name, Stream Stream)> files )
	{
		statics = new( ReadStatics );
		lights = new( ReadLights );
		lightingTemplates = new( ReadLightingTemplates );
		imageSpaces = new( ReadImageSpaces );
		arrivals = new( ReadArrivals );

		var indices = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, stream) in files )
		{
			plugins.Add( new Plugin( name, stream, plugins.Count, indices ) );
			indices[name] = plugins.Count - 1;
		}
		Cells = ReadCells();
	}

	static IEnumerable<PluginEntry> TopGroup( Plugin plugin, string label ) =>
		plugin.TopLevel().Where( x => x.Label == label ).SelectMany( plugin.Children );

	List<InteriorCell> ReadCells()
	{
		var cells = new Dictionary<uint, (string EditorId, CellLighting? Lighting, uint Template, uint ImageSpace)>();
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
					(string EditorId, CellLighting? Lighting, uint Template, uint ImageSpace) cell = default;
					foreach ( var field in plugin.ReadFields( entry ) )
					{
						if ( field.Type == "EDID" ) cell.EditorId = field.String();
						if ( field.Type == "XCLL" ) cell.Lighting = CellLighting.Read( field, null );
						if ( field.Type == "LTMP" ) cell.Template = plugin.FormId( field );
						if ( field.Type == "XCIM" ) cell.ImageSpace = plugin.FormId( field );
					}
					if ( cell.EditorId is not null )
						cells[entry.FormId] = cell;
				}
			}
		}

		return cells.Where( x => children.ContainsKey( x.Key ) )
			.Select( x => new InteriorCell( x.Value.EditorId, x.Value.Lighting, x.Value.Template, x.Value.ImageSpace, children[x.Key] ) )
			.ToList();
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

	Dictionary<uint, LightForm> ReadLights()
	{
		var forms = new Dictionary<uint, LightForm>();
		foreach ( var plugin in plugins )
		{
			foreach ( var record in TopGroup( plugin, "LIGH" ) )
			{
				if ( LightForm.Read( plugin.ReadFields( record ) ) is { } form )
					forms[record.FormId] = form;
			}
		}
		return forms;
	}

	Dictionary<uint, CellLighting> ReadLightingTemplates()
	{
		var templates = new Dictionary<uint, CellLighting>();
		foreach ( var plugin in plugins )
		{
			foreach ( var record in TopGroup( plugin, "LGTM" ) )
			{
				var fields = plugin.ReadFields( record );
				var data = fields.FirstOrDefault( x => x.Type == "DATA" );
				var ambient = fields.FirstOrDefault( x => x.Type == "DALC" );
				if ( data.Type is not null && ambient.Type is not null )
					templates[record.FormId] = CellLighting.Read( data, ambient );
			}
		}
		return templates;
	}

	Dictionary<uint, ImageSpace> ReadImageSpaces()
	{
		var forms = new Dictionary<uint, ImageSpace>();
		foreach ( var plugin in plugins )
		{
			foreach ( var record in TopGroup( plugin, "IMGS" ) )
			{
				if ( ImageSpace.Read( plugin.ReadFields( record ) ) is { } form )
					forms[record.FormId] = form;
			}
		}
		return forms;
	}

	/// <summary>
	/// A cell's lighting, along with what it inherits, or null if it doesn't have any.
	/// </summary>
	public CellLighting? ResolveLighting( InteriorCell cell ) =>
		lightingTemplates.Value.TryGetValue( cell.LightingTemplate, out var template )
			? cell.Lighting?.InheritFrom( template ) ?? template
			: cell.Lighting;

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

	record struct Placed( uint FormId, RecordFlags Flags, uint Base, Placement Placement, float Scale, LightAdjustment Light, uint Door, uint EnableParent, bool EnableOpposite );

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
			enabled.Select( x => new Reference( x.FormId, x.Base, x.Placement, x.Scale, x.Light ) ).ToArray(),
			enabled.Where( x => x.Door != 0 ).Select( x => x.Door ).ToArray() );
	}

	/// <summary>Only a REFR gets a base, but anything placed in the cell can be an enable parent.</summary>
	static Placed ReadPlaced( Plugin plugin, PluginEntry record )
	{
		var placed = new Placed { FormId = record.FormId, Flags = record.Flags, Scale = 1 };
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
				case "XRDS":
					placed.Light = placed.Light with { Radius = field.Single() };
					break;
				case "XLIG":
					placed.Light = placed.Light with { FieldOfView = field.Single(), Fade = field.Single( 4 ) };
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
