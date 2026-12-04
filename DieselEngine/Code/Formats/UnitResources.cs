using System.Text;
using System.Text.RegularExpressions;

namespace Diesel;

/// <summary>
/// Read-only resource cache for one <see cref="BundleDatabase"/>. Missing or invalid resources are cached as null.
/// </summary>
sealed class UnitResources( BundleDatabase database )
{
	readonly Dictionary<string, XmlNode> units = new( StringComparer.Ordinal );
	readonly Dictionary<string, XmlNode> objects = new( StringComparer.Ordinal );
	readonly Dictionary<string, ScriptTable> sequenceManagers = new( StringComparer.Ordinal );
	readonly Dictionary<string, LinkedListNode<(string Path, ModelFile File)>> models = new( StringComparer.Ordinal );
	readonly LinkedList<(string Path, ModelFile File)> recentModels = new();
	const int ModelCacheSize = 48;

	/// <summary>Diesel XML with the compatibility repairs some shipped units and objects need.</summary>
	public static XmlNode ParseXml( byte[] bytes )
	{
		var text = Encoding.UTF8.GetString( bytes ).TrimEnd( '\0', '\r', '\n', ' ' );
		// Repair the first-person AMCAR object's missing closing-tag delimiter.
		if ( text.EndsWith( "</dynamic_object", StringComparison.Ordinal ) ) text += ">";
		// Shipped DLC weapon units close their base extension with </extensions>.
		if ( text.Contains( "</extensions>", StringComparison.Ordinal ) )
			text = MisclosedExtension.Replace( text, "$1</extension>" );
		return XmlNode.Parse( text );
	}

	static readonly Regex MisclosedExtension = new( """(<var name="name_id" value="(?:glock|ak47|m79)"\s*/>\s*)</extensions>""" );

	/// <summary>The unit definition XML, or null.</summary>
	public XmlNode Unit( string unit )
	{
		if ( string.IsNullOrEmpty( unit ) ) return null;
		return GetOrParse( units, unit, () => database.Find( "unit", unit ) is { } bytes ? ParseXml( bytes ) : null );
	}

	/// <summary>Cached value, parsed outside the lock so one slow parse never blocks other threads (first result wins).</summary>
	static T GetOrParse<T>( Dictionary<string, T> cache, string key, Func<T> parse )
	{
		lock ( cache ) { if ( cache.TryGetValue( key, out var cached ) ) return cached; }
		var value = parse();
		lock ( cache )
		{
			if ( cache.TryGetValue( key, out var existing ) ) return existing;
			return cache[key] = value;
		}
	}

	/// <summary>The object path a unit renders, or null.</summary>
	public string ObjectPath( string unit ) => Unit( unit )?.Element( "object" )?.Attribute( "file" ) is { Length: > 0 } path ? path : null;

	/// <summary>The object XML at a path, or null.</summary>
	public XmlNode Object( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		return GetOrParse( objects, path, () => database.Find( "object", path ) is { } bytes ? ParseXml( bytes ) : null );
	}

	/// <summary>The sequence manager named by an object, or null.</summary>
	public ScriptTable SequenceManager( XmlNode obj ) => SequenceManager( obj?.Element( "sequence_manager" )?.Attribute( "file" ) );

	/// <summary>The sequence manager at a path, or null.</summary>
	public ScriptTable SequenceManager( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		return GetOrParse( sequenceManagers, path, () => database.Find( "sequence_manager", path ) is { } bytes ? ScriptData.Read( bytes ) : null );
	}

	/// <summary>The parsed model at an object path, or null. Recently used models are kept (bounded).</summary>
	public ModelFile Model( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		lock ( models )
		{
			if ( models.TryGetValue( path, out var node ) )
			{
				recentModels.Remove( node );
				recentModels.AddFirst( node );
				return node.Value.File;
			}
		}
		if ( database.Find( "model", path ) is not { } bytes ) return null;
		var file = new ModelFile( bytes );
		lock ( models )
		{
			if ( models.TryGetValue( path, out var existing ) ) return existing.Value.File;
			models[path] = recentModels.AddFirst( (path, file) );
			while ( recentModels.Count > ModelCacheSize )
			{
				models.Remove( recentModels.Last.Value.Path );
				recentModels.RemoveLast();
			}
		}
		return file;
	}

	public void Clear()
	{
		lock ( units ) units.Clear();
		lock ( objects ) objects.Clear();
		lock ( sequenceManagers ) sequenceManagers.Clear();
		lock ( models ) { models.Clear(); recentModels.Clear(); }
	}
}
