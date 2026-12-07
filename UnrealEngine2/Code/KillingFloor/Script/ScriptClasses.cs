using Sandbox;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UnrealEngine2.KillingFloor.Script;

/// <summary>
/// Reads Killing Floor's shipped UnrealScript source (<c>&lt;Package&gt;/Classes/*.uc</c>) for class hierarchy and
/// <c>defaultproperties</c>. Killing Floor ships the source of every gameplay package, which is far simpler
/// and more robust to read than the compiled defaults inside the <c>.u</c> files.
/// Files are indexed by class name up front and parsed only when a class is first requested.
/// </summary>
internal sealed class ScriptClasses
{
	/// <summary>Packages whose sources are indexed, in lookup priority order.</summary>
	static readonly string[] Packages = [ "KFMod", "KFChar", "ROEngine", "ROEffects", "KFMutators", "KFStoryGame", "XGame", "UnrealGame", "Old2K4", "Engine", "Core" ];

	readonly BaseFileSystem files;
	readonly Dictionary<string, (string Package, string File)> index = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ScriptClass> parsed = new( StringComparer.OrdinalIgnoreCase );

	public ScriptClasses( BaseFileSystem files )
	{
		this.files = files;
		foreach ( var package in Packages )
		{
			var folder = $"{package}/Classes";
			if ( !files.DirectoryExists( folder ) ) continue;
			foreach ( var file in files.FindFile( folder, "*.uc" ) )
				index.TryAdd( System.IO.Path.GetFileNameWithoutExtension( file ), (package, $"{folder}/{file}") );
		}
	}

	/// <summary>All indexed class names.</summary>
	public IEnumerable<string> Names => index.Keys;

	/// <summary>Gets a class by bare name (<c>Single</c>) or qualified name (<c>KFMod.Single</c>).</summary>
	public ScriptClass Get( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		int dot = name.LastIndexOf( '.' );
		if ( dot >= 0 ) name = name[(dot + 1)..];
		if ( parsed.TryGetValue( name, out var cached ) ) return cached;
		if ( !index.TryGetValue( name, out var entry ) ) return parsed[name] = null;
		var text = files.ReadAllText( entry.File );
		var result = ScriptClass.Parse( this, entry.Package, name, text );
		parsed[name] = result;
		return result;
	}

	/// <summary>True if <paramref name="name"/> is <paramref name="ancestor"/> or derives from it.</summary>
	public bool IsA( string name, string ancestor )
	{
		for ( var c = Get( name ); c is not null; c = c.Parent )
			if ( c.Name.Equals( ancestor, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}
}

/// <summary>One parsed UnrealScript class: its parent and its own default properties (inherited values are resolved through <see cref="Parent"/>).</summary>
internal sealed class ScriptClass
{
	readonly ScriptClasses owner;
	readonly string parentName;
	readonly Dictionary<string, string> defaults = new( StringComparer.OrdinalIgnoreCase );
	readonly List<(string Target, string Value)> assignments = new();

	public string Package { get; }
	public string Name { get; }
	public bool IsAbstract { get; private set; }
	public ScriptClass Parent => parentName is null ? null : owner.Get( parentName );
	public string QualifiedName => $"{Package}.{Name}";

	ScriptClass( ScriptClasses owner, string package, string name, string parent )
	{
		this.owner = owner;
		Package = package;
		Name = name;
		parentName = parent;
	}

	internal static ScriptClass Parse( ScriptClasses owner, string package, string name, string text )
	{
		text = StripComments( text );
		string parent = null;
		bool isAbstract = false;
		// "class Name extends Parent <modifiers>;"
		int classAt = FindWord( text, "class", 0 );
		if ( classAt >= 0 )
		{
			int end = text.IndexOf( ';', classAt );
			if ( end > classAt )
			{
				var header = text[classAt..end].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
				int extends = Array.FindIndex( header, h => h.Equals( "extends", StringComparison.OrdinalIgnoreCase ) );
				if ( extends >= 0 && extends + 1 < header.Length ) parent = header[extends + 1];
				isAbstract = header.Any( h => h.Equals( "abstract", StringComparison.OrdinalIgnoreCase ) );
			}
		}
		var result = new ScriptClass( owner, package, name, parent ) { IsAbstract = isAbstract };
		// Object assignments in function bodies, such as the Stalker's "Skins[0] = Combiner'...'" when it uncloaks.
		foreach ( System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches( text, @"(\w+\[\d+\])\s*(?<![!=<>])=(?!=)\s*(\w+'[^']+')" ) )
			result.assignments.Add( (m.Groups[1].Value.Replace( " ", "" ), m.Groups[2].Value) );
		int defaultsAt = FindWord( text, "defaultproperties", 0 );
		if ( defaultsAt >= 0 )
		{
			int open = text.IndexOf( '{', defaultsAt );
			if ( open >= 0 ) result.ReadDefaults( text, open + 1 );
		}
		return result;
	}

	void ReadDefaults( string text, int start )
	{
		int depth = 0;
		foreach ( var rawLine in text[start..].Split( '\n' ) )
		{
			var line = rawLine.Trim();
			if ( line.Length == 0 ) continue;
			// Inline subobjects ("Begin Object ... End Object") define their own properties; skip them.
			if ( line.StartsWith( "Begin Object", StringComparison.OrdinalIgnoreCase ) ) { depth++; continue; }
			if ( line.StartsWith( "End Object", StringComparison.OrdinalIgnoreCase ) ) { depth--; continue; }
			if ( depth > 0 ) continue;
			if ( line.StartsWith( '}' ) ) return;
			int equals = line.IndexOf( '=' );
			if ( equals <= 0 ) continue;
			var key = line[..equals].Trim().Replace( " ", "" ).Replace( '[', '(' ).Replace( ']', ')' );
			var value = line[(equals + 1)..].Trim().TrimEnd( ';' ).Trim();
			defaults[key] = value;
		}
	}

	/// <summary>
	/// The first object of class <paramref name="type"/> that this class's code (or its parents') assigns to
	/// <paramref name="target"/>, written like <c>Skins[0]</c>, as <c>Package.Name</c>; null if none.
	/// </summary>
	public string CodeAssignment( string target, string type )
	{
		for ( var c = this; c is not null; c = c.Parent )
			foreach ( var (t, value) in c.assignments )
				if ( t.Equals( target, StringComparison.OrdinalIgnoreCase ) && ParseObjectType( value ).Equals( type, StringComparison.OrdinalIgnoreCase ) )
					return ParseObject( value );
		return null;
	}

	/// <summary>Raw value of a default property, inherited if not set here. Array elements use <c>Name(0)</c>.</summary>
	public string Raw( string key )
	{
		for ( var c = this; c is not null; c = c.Parent )
			if ( c.defaults.TryGetValue( key, out var value ) ) return value;
		return null;
	}

	/// <summary>The class in the hierarchy that set <paramref name="key"/>, or null.</summary>
	public ScriptClass Definer( string key )
	{
		for ( var c = this; c is not null; c = c.Parent )
			if ( c.defaults.ContainsKey( key ) ) return c;
		return null;
	}

	public string String( string key ) => Unquote( Raw( key ) );

	public float Float( string key, float fallback = 0 ) => ParseFloat( Raw( key ), fallback );

	public int Int( string key, int fallback = 0 ) => (int)MathF.Round( ParseFloat( Raw( key ), fallback ) );

	public bool Bool( string key, bool fallback = false ) => Raw( key ) is { } v ? v.Trim().Equals( "true", StringComparison.OrdinalIgnoreCase ) : fallback;

	/// <summary>
	/// An object reference as <c>Package.Group.Name</c>: accepts <c>Type'Pkg.Name'</c>, quoted strings
	/// (the <c>...Ref</c> properties used for dynamically loaded content) and bare names.
	/// </summary>
	public string ObjectRef( string key ) => ParseObject( Raw( key ) );

	/// <summary>The class named in a typed reference such as <c>Combiner'Pkg.Name'</c>, or null for untyped string references.</summary>
	public string ObjectType( string key ) => ParseObjectType( Raw( key ) );

	internal static string ParseObjectType( string value )
	{
		if ( value is null ) return null;
		int quote = value.IndexOf( '\'' );
		return quote > 0 ? value[..quote].Trim() : null;
	}

	/// <summary>A struct default such as <c>(X=1.0,Y=2.0)</c>, keyed by field name.</summary>
	public Dictionary<string, string> Struct( string key ) => ParseStruct( Raw( key ) );

	/// <summary>The elements of an array default, read from <c>Key(0)</c>, <c>Key(1)</c> ... up to <paramref name="max"/>.</summary>
	public string[] Elements( string key, int max = 16 )
	{
		var result = new string[max];
		int count = 0;
		for ( int i = 0; i < max; i++ )
		{
			result[i] = Raw( $"{key}({i})" ) ?? (i == 0 ? Raw( key ) : null);
			if ( result[i] is not null ) count = i + 1;
		}
		return result[..count];
	}

	internal static float ParseFloat( string value, float fallback )
	{
		if ( value is null ) return fallback;
		value = value.Trim().TrimEnd( 'f', 'F' );
		return float.TryParse( value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : fallback;
	}

	internal static string Unquote( string value )
	{
		if ( value is null ) return null;
		value = value.Trim();
		if ( value.Length >= 2 && value[0] == '"' )
		{
			int close = value.IndexOf( '"', 1 );
			return close > 0 ? value[1..close] : value[1..];
		}
		return value;
	}

	internal static string ParseObject( string value )
	{
		if ( value is null ) return null;
		value = value.Trim();
		if ( value.Equals( "None", StringComparison.OrdinalIgnoreCase ) || value.Length == 0 ) return null;
		int quote = value.IndexOf( '\'' );
		if ( quote >= 0 )
		{
			int close = value.IndexOf( '\'', quote + 1 );
			value = close > quote ? value[(quote + 1)..close] : value[(quote + 1)..];
		}
		else value = Unquote( value );
		return value.Length == 0 || value.Equals( "None", StringComparison.OrdinalIgnoreCase ) ? null : value;
	}

	internal static Dictionary<string, string> ParseStruct( string value )
	{
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( value is null ) return result;
		value = value.Trim();
		if ( value.StartsWith( '(' ) ) value = value[1..];
		if ( value.EndsWith( ')' ) ) value = value[..^1];
		int depth = 0, start = 0;
		for ( int i = 0; i <= value.Length; i++ )
		{
			char c = i < value.Length ? value[i] : ',';
			if ( c == '(' ) depth++;
			else if ( c == ')' ) depth--;
			else if ( c == ',' && depth == 0 )
			{
				var part = value[start..i];
				int eq = part.IndexOf( '=' );
				if ( eq > 0 ) result[part[..eq].Trim()] = part[(eq + 1)..].Trim();
				start = i + 1;
			}
		}
		return result;
	}

	static int FindWord( string text, string word, int start )
	{
		for ( int at = start; ; at += word.Length )
		{
			at = text.IndexOf( word, at, StringComparison.OrdinalIgnoreCase );
			if ( at < 0 ) return -1;
			bool before = at == 0 || !char.IsLetterOrDigit( text[at - 1] ) && text[at - 1] != '_';
			int after = at + word.Length;
			bool afterOk = after >= text.Length || !char.IsLetterOrDigit( text[after] ) && text[after] != '_';
			if ( before && afterOk ) return at;
		}
	}

	/// <summary>Removes <c>//</c> and <c>/* */</c> comments outside string literals and normalises line endings.</summary>
	static string StripComments( string text )
	{
		var sb = new StringBuilder( text.Length );
		bool inString = false, inName = false;
		for ( int i = 0; i < text.Length; i++ )
		{
			char c = text[i];
			if ( c == '\r' ) continue;
			if ( inString ) { sb.Append( c ); if ( c == '"' ) inString = false; if ( c == '\n' ) inString = false; continue; }
			if ( inName ) { sb.Append( c ); if ( c == '\'' || c == '\n' ) inName = false; continue; }
			if ( c == '"' ) { inString = true; sb.Append( c ); continue; }
			if ( c == '\'' ) { inName = true; sb.Append( c ); continue; }
			if ( c == '/' && i + 1 < text.Length && text[i + 1] == '/' )
			{
				while ( i < text.Length && text[i] != '\n' ) i++;
				sb.Append( '\n' );
				continue;
			}
			if ( c == '/' && i + 1 < text.Length && text[i + 1] == '*' )
			{
				int end = text.IndexOf( "*/", i + 2, StringComparison.Ordinal );
				i = end < 0 ? text.Length : end + 1;
				sb.Append( ' ' );
				continue;
			}
			sb.Append( c );
		}
		return sb.ToString();
	}
}
