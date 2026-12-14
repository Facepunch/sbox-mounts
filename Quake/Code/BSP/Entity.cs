using System;

namespace Quake.BSP;

internal readonly struct Entity
{
	public string TypeName { get; }
	public string TargetName { get; }
	public int SpawnFlags { get; }
	public Vector3 Position => Transform.Position;
	public Angles Angles { get; }
	public Rotation Rotation => Transform.Rotation;
	public Transform Transform { get; }

	private readonly ReadOnlyMemory<KeyValuePair<string, string>> fields;

	internal Entity( ReadOnlyMemory<KeyValuePair<string, string>> fields )
	{
		this.fields = fields;
		Vector3 origin = default, scale = Vector3.One;
		foreach ( var (key, value) in fields.Span )
		{
			switch ( key )
			{
				case "classname": TypeName = value; break;
				case "targetname": TargetName = value; break;
				case "spawnflags": SpawnFlags = ParseInt( value ); break;
				case "angles": Angles = string.IsNullOrWhiteSpace( value ) ? default : Angles.Parse( value ); break;
				case "angle": Angles = new( 0, value.ToFloat(), 0 ); break;
				case "origin": origin = string.IsNullOrWhiteSpace( value ) ? default : Vector3.Parse( value ); break;
				case "scales": scale = string.IsNullOrWhiteSpace( value ) ? Vector3.One : Vector3.Parse( value ); break;
			}
		}
		Transform = new( origin, Rotation.From( Angles ), scale );
	}

	public string GetString( string key, string defaultValue = default )
	{
		bool rotationField = key is "angle" or "angles";
		var values = fields.Span;
		for ( int i = values.Length - 1; i >= 0; i-- )
		{
			var field = values[i];
			if ( field.Key == key ) return field.Value;
			// Both spellings assign the same Quake entity field in file order.
			if ( rotationField && field.Key is "angle" or "angles" ) break;
		}
		return defaultValue;
	}

	private string Value( string key ) => GetString( key ) is { } value && !string.IsNullOrWhiteSpace( value ) ? value : null;

	public Vector3 GetVector( string key, Vector3 fallback = default ) => Value( key ) is { } value ? Vector3.Parse( value ) : fallback;
	public Vector4 GetVector4( string key ) => Value( key ) is { } value ? Vector4.Parse( value ) : default;
	public Angles GetAngles( string key, Angles fallback = default ) => Value( key ) is { } value ? Angles.Parse( value ) : fallback;
	public float GetFloat( string key, float fallback = 0 ) => Value( key ) is { } value ? value.ToFloat() : fallback;

	// Quake entity spawn functions often treat an explicit zero as an unset map field.
	public float GetNonZeroFloat( string key, float fallback )
	{
		var value = GetFloat( key );
		return value == 0 ? fallback : value;
	}

	public int GetNonZeroInt( string key, int fallback )
	{
		var value = GetInt( key );
		return value == 0 ? fallback : value;
	}

	public bool TryGetFloat( string key, out float number )
	{
		var value = Value( key );
		number = value.ToFloat();
		return value is not null;
	}

	public int GetInt( string key ) => ParseInt( GetString( key ) );

	private static int ParseInt( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) ) return 0;
		// Map fields may have trailing text after their numeric value.
		var text = value.AsSpan().TrimStart();
		int end = text[0] is '+' or '-' ? 1 : 0;
		while ( end < text.Length && char.IsAsciiDigit( text[end] ) ) end++;
		int.TryParse( text[..end], System.Globalization.NumberStyles.AllowLeadingSign,
			System.Globalization.CultureInfo.InvariantCulture, out int number );
		return number;
	}
}
