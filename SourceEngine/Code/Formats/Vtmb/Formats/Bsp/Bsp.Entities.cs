using System;
using System.Globalization;
using System.Text;

namespace Source1.Vtmb;

internal sealed class MapEntity( Dictionary<string, string> values, IReadOnlyList<KeyValuePair<string, string>> entries = null )
{
	internal IReadOnlyList<KeyValuePair<string, string>> KeyValues { get; } = entries ?? values.ToArray();
	public string ClassName => Get( "classname", "" );
	public string Get( string key, string fallback = null ) => values.GetValueOrDefault( key, fallback );

	/// <summary>Keys apply in lump order, so a later <c>angle</c> overrides an earlier <c>angles</c> and vice versa.</summary>
	public Angles Angles
	{
		get
		{
			var angles = Angles.Zero;
			foreach ( var entry in KeyValues )
			{
				if ( entry.Key.Equals( "angles", StringComparison.OrdinalIgnoreCase ) )
				{
					var value = ParseVector( entry.Value, "angles" );
					angles = new Angles( value.x, value.y, value.z );
				}
				else if ( entry.Key.Equals( "angle", StringComparison.OrdinalIgnoreCase ) )
				{
					var yaw = ParseNumber( entry.Value, "angle" );
					angles = yaw >= 0 ? new Angles( angles.pitch, yaw, angles.roll )
						: MathF.Truncate( yaw ) == -1 ? new Angles( -90, 0, 0 ) : new Angles( 90, 0, 0 );
				}
				// CLight reads "pitch" as the X angle.
				else if ( entry.Key.Equals( "pitch", StringComparison.OrdinalIgnoreCase ) )
				{
					angles = new Angles( ParseNumber( entry.Value, "pitch" ), angles.yaw, angles.roll );
				}
			}
			return angles;
		}
	}

	/// <summary>An integer key. Hammer occasionally writes integer keys as decimals; those truncate like <c>atoi</c>.</summary>
	public int Integer( string key, int fallback = 0 )
	{
		if ( !values.TryGetValue( key, out var text ) || string.IsNullOrWhiteSpace( text ) )
			return fallback;
		if ( int.TryParse( text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value ) )
			return value;
		if ( float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number ) && float.IsFinite( number ) )
			return (int)number;
		throw InvalidValue( key, "an integer" );
	}

	public float Number( string key, float fallback = 0 )
	{
		if ( !values.TryGetValue( key, out var text ) || string.IsNullOrWhiteSpace( text ) )
			return fallback;
		return ParseNumber( text, key );
	}

	public Vector3 Vector( string key, Vector3 fallback = default )
	{
		if ( !values.TryGetValue( key, out var text ) || string.IsNullOrWhiteSpace( text ) )
			return fallback;
		return ParseVector( text, key );
	}

	/// <summary>Up to four numbers, such as a light's <c>"r g b brightness"</c>; missing trailing values take <paramref name="fallback"/>.</summary>
	public Vector4 Numbers( string key, Vector4 fallback )
	{
		if ( !values.TryGetValue( key, out var text ) || string.IsNullOrWhiteSpace( text ) )
			return fallback;
		var parts = text.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
		Span<float> result = [fallback.x, fallback.y, fallback.z, fallback.w];
		for ( var i = 0; i < Math.Min( parts.Length, 4 ); i++ )
			result[i] = ParseNumber( parts[i], key );
		return new Vector4( result[0], result[1], result[2], result[3] );
	}

	private Vector3 ParseVector( ReadOnlySpan<char> text, string key )
	{
		var remaining = text;
		Span<float> parts = stackalloc float[3];
		for ( var i = 0; i < parts.Length; i++ )
		{
			remaining = remaining.TrimStart();
			var length = 0;
			while ( length < remaining.Length && !char.IsWhiteSpace( remaining[length] ) )
				length++;
			if ( length == 0 )
				throw InvalidValue( key, "three finite numbers" );
			parts[i] = ParseNumber( remaining[..length], key );
			remaining = remaining[length..];
		}

		// Some Unofficial Patch maps append a fourth field to origin. Use the first three coordinates.
		if ( !key.Equals( "origin", StringComparison.OrdinalIgnoreCase ) && !remaining.IsWhiteSpace() )
			throw InvalidValue( key, "three finite numbers" );
		return new Vector3( parts[0], parts[1], parts[2] );
	}

	private float ParseNumber( ReadOnlySpan<char> text, string key )
	{
		if ( float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && float.IsFinite( value ) )
			return value;
		throw InvalidValue( key, "a finite number" );
	}

	private InvalidDataException InvalidValue( string key, string expected ) => new( $"Entity '{Get( "classname" )}' named '{Get( "targetname", "<unnamed>" )}' has invalid '{key}'; expected {expected}." );
}

internal partial class BspFile
{
	public List<MapEntity> Entities { get; private set; } = [];

	internal static List<MapEntity> ReadEntities( byte[] data )
	{
		var text = Encoding.Latin1.GetString( data ).TrimEnd( '\0' );
		var reader = new EntityReader( text );
		var result = new List<MapEntity>();
		while ( reader.TryRead( out var token, out var structural ) )
		{
			if ( !structural || token != "{" )
				throw new InvalidDataException( "BSP entity must start with '{'." );
			var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var entries = new List<KeyValuePair<string, string>>();
			while ( true )
			{
				if ( !reader.TryRead( out var key, out structural ) )
					throw new InvalidDataException( "Unterminated BSP entity." );
				if ( structural && key == "}" )
					break;
				if ( structural || !reader.TryRead( out var value, out structural ) )
					throw new InvalidDataException( "BSP entity must contain key/value pairs." );
				// The patch's sp_giovanni_2b has a stray word after a quoted value; the pairs after it misalign
				// until the closing brace, which then arrives where a value belongs. End the entity there.
				if ( structural )
				{
					if ( value != "}" )
						throw new InvalidDataException( "BSP entity must contain key/value pairs." );
					break;
				}
				// Unofficial Patch origins can use decimal commas or comma-space separators.
				if ( key.Equals( "origin", StringComparison.OrdinalIgnoreCase ) )
					value = value.Replace( ", ", " ", StringComparison.Ordinal ).Replace( ',', '.' );
				values[key] = value;
				entries.Add( new( key, value ) );
			}

			result.Add( new MapEntity( values, entries ) );
		}

		return result;
	}
}

internal ref struct EntityReader( string text )
{
	private int position;

	public bool TryRead( out string token, out bool structural )
	{
		token = null;
		structural = false;
		while ( position < text.Length )
		{
			if ( char.IsWhiteSpace( text[position] ) || text[position] == '\0' )
			{
				position++;
				continue;
			}

			if ( text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/' )
			{
				while ( position < text.Length && text[position] != '\n' )
					position++;
				continue;
			}

			break;
		}

		if ( position == text.Length )
			return false;
		var first = text[position++];
		if ( first is '{' or '}' )
		{
			token = first.ToString();
			structural = true;
			return true;
		}

		if ( first != '"' )
		{
			var start = position - 1;
			while ( position < text.Length && !char.IsWhiteSpace( text[position] ) && text[position] is not '{' and not '}' )
				position++;
			token = text[start..position];
			return true;
		}

		// Bloodlines escapes quotes inside values, as in the Python snippets of entity outputs: \"item_w_tire_iron\".
		var segmentStart = position;
		var escaped = false;
		while ( position < text.Length )
		{
			var c = text[position++];
			if ( c == '\\' && position < text.Length && text[position] == '"' )
			{
				position++;
				escaped = true;
				continue;
			}

			if ( c == '"' )
			{
				token = text[segmentStart..(position - 1)];
				if ( escaped )
					token = token.Replace( "\\\"", "\"" );
				return true;
			}
		}

		throw new InvalidDataException( "Unterminated quoted BSP entity value." );
	}
}
