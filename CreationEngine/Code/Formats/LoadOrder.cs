namespace CreationEngine.Formats;

/// <summary>
/// What becomes of forms that are placed in a cell.
/// </summary>
public enum FormKind
{
	/// <summary>It stays where it is.</summary>
	Fixture,
	/// <summary>It opens and closes.</summary>
	Door,
	/// <summary>It can be moved around.</summary>
	Item,
}

/// <summary>
/// A form that's placed in cells as a model.
/// </summary>
/// <param name="Kind">What becomes of it.</param>
/// <param name="EditorId">The name it's known by in the editor.</param>
/// <param name="Model">Normalized path of its NIF, or null if it doesn't have one.</param>
/// <param name="IsMarker">Whether it's only for the editor.</param>
public sealed record ModelForm( FormKind Kind, string EditorId, string Model, bool IsMarker );

/// <summary>
/// The combined records of a list of plugins, where later plugins override earlier ones. This has what the games share,
/// and each adds what it has its own way of storing.
/// </summary>
public abstract partial class LoadOrder : IDisposable
{
	readonly FormIdScheme formIds;
	readonly List<Plugin> plugins = [];
	readonly Lazy<Dictionary<uint, ModelForm>> models;

	/// <summary>The records of forms that are placed in cells as models.</summary>
	static readonly (string Type, FormKind Kind)[] modelTypes =
	[
		("STAT", FormKind.Fixture), ("FURN", FormKind.Fixture), ("CONT", FormKind.Fixture), ("TREE", FormKind.Fixture),
		("ACTI", FormKind.Fixture), ("TACT", FormKind.Fixture), ("FLOR", FormKind.Fixture),
		("DOOR", FormKind.Door),
		("WEAP", FormKind.Item), ("ARMO", FormKind.Item), ("MISC", FormKind.Item), ("MSTT", FormKind.Item), ("ALCH", FormKind.Item),
		("INGR", FormKind.Item), ("BOOK", FormKind.Item), ("AMMO", FormKind.Item), ("SLGM", FormKind.Item), ("APPA", FormKind.Item),
		("SCRL", FormKind.Item), ("KEYM", FormKind.Item),
	];

	/// <summary>Forms that are placed in cells as models, by form ID.</summary>
	public IReadOnlyDictionary<uint, ModelForm> Models => models.Value;

	protected IReadOnlyList<Plugin> Plugins => plugins;

	/// <param name="files">Plugins in load order. Masters have to come before what depends on them.</param>
	/// <param name="formIds">How their form IDs are made global.</param>
	protected LoadOrder( IEnumerable<(string Name, Stream Stream)> files, FormIdScheme formIds )
	{
		this.formIds = formIds;
		models = new( ReadModels );

		foreach ( var (name, stream) in files )
			plugins.Add( new Plugin( name, stream, formIds ) );
	}

	protected static IEnumerable<PluginEntry> TopGroup( Plugin plugin, string label ) =>
		plugin.TopLevel().Where( x => x.Label == label ).SelectMany( plugin.Children );

	/// <summary>The forms of a type by form ID, other than those that are read as null.</summary>
	protected Dictionary<uint, T> ReadForms<T>( string type, Func<PluginEntry, List<PluginField>, T> read ) where T : class
	{
		var forms = new Dictionary<uint, T>();
		foreach ( var plugin in plugins )
		{
			foreach ( var record in TopGroup( plugin, type ) )
			{
				if ( read( record, plugin.ReadFields( record ) ) is { } form )
					forms[record.FormId] = form;
			}
		}
		return forms;
	}

	/// <summary>The plugin that a form belongs to, and its ID within it.</summary>
	protected (Plugin Plugin, uint Id) OwnerOf( uint formId )
	{
		var (index, id) = formIds.Split( formId );
		return (plugins[index], id);
	}

	protected static string FieldString( List<PluginField> fields, string type ) => fields.FirstOrDefault( x => x.Type == type ) is { Type: not null } field ? field.String() : null;

	Dictionary<uint, ModelForm> ReadModels()
	{
		var forms = new Dictionary<uint, ModelForm>();
		foreach ( var (type, kind) in modelTypes )
		{
			// Armor has what it looks like when it's not worn, for males and females.
			string[] modelFields = type == "ARMO" ? ["MOD2", "MOD4"] : ["MODL"];
			foreach ( var (formId, form) in ReadForms( type, ( record, fields ) => ReadModel( kind, record, fields, modelFields ) ) )
				forms[formId] = form;
		}
		return forms;
	}

	static ModelForm ReadModel( FormKind kind, PluginEntry record, List<PluginField> fields, string[] modelFields )
	{
		var model = modelFields.SelectMany( type => fields.Where( x => x.Type == type ) ).FirstOrDefault();
		return new ModelForm( kind, FieldString( fields, "EDID" ) ?? "", model.Type is null ? null : model.MeshPath(), (record.Flags & RecordFlags.Marker) != 0 );
	}

	public void Dispose()
	{
		foreach ( var plugin in plugins )
			plugin.Dispose();
	}
}
