using System;
using System.Globalization;

namespace Source1;

internal sealed class MapEntity( Dictionary<string, string> values, IReadOnlyList<KeyValuePair<string, string>> entries = null )
{
	internal IReadOnlyDictionary<string, string> Values => values;
	internal IReadOnlyList<KeyValuePair<string, string>> KeyValues { get; } = entries ?? values.ToArray();
	public string Get( string key, string fallback = null ) => values.GetValueOrDefault( key, fallback );
	public Angles Angles
	{
		get
		{
			var angles = Angles.Zero;
			foreach ( var entry in KeyValues )
			{
				if ( entry.Key.Equals( "angles", StringComparison.OrdinalIgnoreCase ) )
				{
					var value = ParseVector( entry.Value );
					angles = new Angles( value.x, value.y, value.z );
				}
				else if ( entry.Key.Equals( "angle", StringComparison.OrdinalIgnoreCase ) )
				{
					var yaw = ParseNumber( entry.Value );
					angles = yaw >= 0 ? new Angles( angles.pitch, yaw, angles.roll )
						: MathF.Truncate( yaw ) == -1 ? new Angles( -90, 0, 0 ) : new Angles( 90, 0, 0 );
				}
			}
			return angles;
		}
	}

	internal Transform Transform => new( Vector( "origin" ), Angles.ToRotation() );

	internal MapEntity At( Transform transform )
	{
		var position = transform.Position;
		var angles = transform.Rotation.Angles();
		var fields = new Dictionary<string, string>( values, StringComparer.OrdinalIgnoreCase )
		{
			["origin"] = FormattableString.Invariant( $"{position.x} {position.y} {position.z}" ),
			["angles"] = FormattableString.Invariant( $"{angles.pitch} {angles.yaw} {angles.roll}" )
		};
		fields.Remove( "angle" );
		var entries = KeyValues.Where( pair => !pair.Key.Equals( "angle", StringComparison.OrdinalIgnoreCase )
			&& !pair.Key.Equals( "angles", StringComparison.OrdinalIgnoreCase )
			&& !pair.Key.Equals( "origin", StringComparison.OrdinalIgnoreCase ) ).ToList();
		entries.Add( new( "origin", fields["origin"] ) );
		entries.Add( new( "angles", fields["angles"] ) );
		return new MapEntity( fields, entries );
	}

	public int Integer( string key, int fallback = 0 )
	{
		if ( !values.TryGetValue( key, out var text ) )
			return fallback;
		// Source reads integer entity fields with atoi, including the numeric prefix.
		var span = text.AsSpan().TrimStart();
		var start = !span.IsEmpty && span[0] is '+' or '-' ? 1 : 0;
		var end = start;
		while ( end < span.Length && char.IsAsciiDigit( span[end] ) ) end++;
		if ( end == start ) return 0;
		return int.TryParse( span[..end], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value )
			? value : span[0] == '-' ? int.MinValue : int.MaxValue;
	}

	public float Number( string key, float fallback = 0 ) =>
		values.TryGetValue( key, out var text ) ? ParseNumber( text ) : fallback;

	public Vector3 Vector( string key, Vector3 fallback = default ) =>
		values.TryGetValue( key, out var text ) ? ParseVector( text ) : fallback;

	// Only the RGB components of a color32 are used here.
	public Vector3 Color( string key, Vector3 fallback = default ) => Vector( key, fallback );

	private static Vector3 ParseVector( ReadOnlySpan<char> text )
	{
		// UTIL_StringToVector reads up to three whitespace-separated fields and zero-fills the rest.
		var result = Vector3.Zero;
		for ( var i = 0; i < 3; i++ )
		{
			text = text.TrimStart();
			if ( text.IsEmpty ) break;
			var end = 0;
			while ( end < text.Length && !char.IsWhiteSpace( text[end] ) ) end++;
			result[i] = ParseNumber( text[..end] );
			text = text[end..];
		}
		return result;
	}

	private static float ParseNumber( ReadOnlySpan<char> text )
	{
		text = text.TrimStart();
		var length = SourceNumber.PrefixLength( text );
		return float.TryParse( text[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out var value )
			&& float.IsFinite( value ) ? value : 0;
	}
}
