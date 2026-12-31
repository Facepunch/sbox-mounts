using System;
using Numerics = System.Numerics;

namespace FromSoftware;

/// <summary>
/// The light, fog and color settings of an area. Parts of its maps say which rows of the tables they use.
/// </summary>
sealed class DrawParam
{
	readonly Dictionary<string, Dictionary<int, byte[]>> _tables = new( StringComparer.OrdinalIgnoreCase );

	static readonly string[] Tables = ["LightBank", "FogBank", "LightScatteringBank", "ToneMapBank", "ToneCorrectBank", "ShadowBank", "PointLightBank"];

	/// <summary>The light of characters, which not every area has.</summary>
	const string CharacterLight = "s_LightBank";

	/// <summary>
	/// How much of their own, much brighter light characters get. The rest is that of the map: with all of it they look pale and
	/// stand out, and with none metal is black in the shade.
	/// </summary>
	const float CharacterShare = 0.35f;

	/// <summary>The most bytes a row of any of the tables has.</summary>
	const int RowSize = 92;

	public static DrawParam Read( ArchiveData data )
	{
		var result = new DrawParam();
		foreach ( var file in Bnd3.Read( data ) )
		{
			var name = file.Name[(file.Name.LastIndexOf( '\\' ) + 1)..];
			if ( Tables.FirstOrDefault( x => name.EndsWith( $"_{x}.param", StringComparison.OrdinalIgnoreCase ) ) is not { } table ) continue;

			// Anor Londo has settings for when it is dark, which its script turns on after a boss
			if ( name.Contains( "_1_" ) ) continue;

			// A second version of the light, which starts with s, is for characters
			if ( name.StartsWith( 's' ) )
			{
				if ( table != "LightBank" ) continue;
				table = CharacterLight;
			}

			var rows = result._tables[table] = [];
			int count = data.UInt16( file.Offset + 0x0A );
			for ( var i = 0; i < count; i++ )
			{
				var entry = file.Offset + 0x30 + i * 12L;
				var at = data.UInt32( entry + 4 );
				if ( at >= file.Size ) throw new InvalidDataException( $"{name} has a row outside the file" );
				var row = new byte[RowSize];
				data.Slice( file.Offset + at, Math.Min( RowSize, file.Size - at ) ).CopyTo( row );
				rows[data.Int32( entry )] = row;
			}
		}

		foreach ( var table in Tables )
			if ( !result._tables.ContainsKey( table ) ) throw new InvalidDataException( $"Missing {table}" );
		return result;
	}

	/// <summary>
	/// A row of a table. Each block of an area has ten, and the first is its normal outdoor setting. Parts without
	/// a setting of their own have 255, and get that one.
	/// </summary>
	byte[] Row( string table, int row, int block )
	{
		var rows = _tables[table];
		return rows.GetValueOrDefault( row ) ?? rows.GetValueOrDefault( block * 10 ) ?? rows.GetValueOrDefault( 0 ) ?? throw new InvalidDataException( $"{table} has no settings for {row}" );
	}

	/// <summary>Colors are red, green, blue and a strength in percent.</summary>
	static Vector3 Shade( byte[] row, int at )
	{
		var strength = Short( row, at + 6 ) / 25500f;
		return new Vector3( Short( row, at ), Short( row, at + 2 ), Short( row, at + 4 ) ) * strength;
	}

	/// <summary>Light around, unlike the color of the air, is linear.</summary>
	static Vector3 Light( byte[] row, int at )
	{
		var color = Shade( row, at );
		return new Vector3( MathF.Pow( MathF.Abs( color.x ), Gamma ), MathF.Pow( MathF.Abs( color.y ), Gamma ), MathF.Pow( MathF.Abs( color.z ), Gamma ) );
	}

	const float Gamma = 2.2f;

	/// <summary>How strong the light from above and below is, and that of lamps. Set by eye, for shade that is dark but not black.</summary>
	const float AmbientStrength = 1.7f, LampStrength = 1.8f;

	static short Short( byte[] row, int at ) => BitConverter.ToInt16( row, at );
	static float Single( byte[] row, int at ) => BitConverter.ToSingle( row, at );

	/// <summary>The way light travels, from a pitch and yaw in degrees.</summary>
	static Vector3 Travel( byte[] row, int at )
	{
		float pitch = float.DegreesToRadians( Short( row, at ) ), yaw = float.DegreesToRadians( Short( row, at + 2 ) );
		return Space.Direction( new Numerics.Vector3( MathF.Cos( pitch ) * MathF.Sin( yaw ), -MathF.Sin( pitch ), MathF.Cos( pitch ) * MathF.Cos( yaw ) ) );
	}

	/// <summary>
	/// How much light clear air and haze scatter per meter, which the settings scale. How strong is set by eye. The colors are
	/// those of physics: by the fourth power of the wavelength in air, and for haze by the square.
	/// </summary>
	static readonly Vector3 ClearAir = 0.001f * ByWavelength( 4 ), Haze = 0.006f * ByWavelength( 2 );

	/// <summary>How much more green and blue light, of 570 and 475 nanometers, is scattered than red of 650.</summary>
	static Vector3 ByWavelength( float power ) => new( 1, MathF.Pow( 650 / 570f, power ), MathF.Pow( 650 / 475f, power ) );

	/// <summary>What the parts of a map that use these rows look like.</summary>
	public SurfaceLight Surface( PartLight rows, int block )
	{
		var light = Row( "LightBank", rows.Light, block );
		byte[] fog = Row( "FogBank", rows.Fog, block ), air = Row( "LightScatteringBank", rows.Scattering, block );
		float start = Short( fog, 0 ) * Space.Scale, end = Short( fog, 2 ) * Space.Scale;
		var thickness = Short( air, 4 ) / 100f / Space.Scale;
		return new SurfaceLight
		{
			EnvironmentDiffuse = Light( light, 64 ),
			EnvironmentSpecular = Light( light, 72 ),
			SkyAmbient = Light( light, 36 ) * AmbientStrength,
			GroundAmbient = Light( light, 44 ) * AmbientStrength,
			FogColor = new Vector4( Shade( fog, 8 ), Short( fog, 6 ) / 100f ),
			FogRange = new Vector2( start, end > start ? 1 / (end - start) : 0 ),
			ScatterSun = new Vector4( Shade( air, 6 ), Short( air, 28 ) / 100f ),
			ScatterDirection = new Vector4( Travel( air, 0 ), Single( air, 16 ) ),
			Rayleigh = ClearAir * Single( air, 20 ) * thickness,
			Mie = Haze * Single( air, 24 ) * thickness,
			Reflectance = Shade( air, 30 )
		};
	}

	/// <summary>What characters look like that stand on a part of a map that uses these rows.</summary>
	public SurfaceLight OnCharacters( PartLight rows, int block )
	{
		var map = Surface( rows, block );
		return _tables.TryGetValue( CharacterLight, out var table ) && table.TryGetValue( rows.Light, out var own ) ? map.Towards( map with
		{
			EnvironmentDiffuse = Light( own, 64 ),
			EnvironmentSpecular = Light( own, 72 ),
			SkyAmbient = Light( own, 36 ) * AmbientStrength,
			GroundAmbient = Light( own, 44 ) * AmbientStrength
		}, CharacterShare ) : map;
	}

	/// <summary>How a lamp shines, or null if it does not.</summary>
	public LampLight? Lamp( int row )
	{
		if ( !_tables["PointLightBank"].TryGetValue( row, out var lamp ) ) return null;
		float begin = Single( lamp, 0 ) * Space.Scale, end = Single( lamp, 4 ) * Space.Scale;
		var color = Light( lamp, 8 ) * LampStrength;
		return end > 0 && color.Length > 0 ? new LampLight( color, begin, end ) : null;
	}

	/// <summary>What someone who stands on a part of a map that uses these rows sees everything with.</summary>
	public AreaLight Area( PartLight rows, int block )
	{
		byte[] map = Row( "ToneMapBank", rows.Tone, block ), correct = Row( "ToneCorrectBank", rows.Correction, block ), shadow = Row( "ShadowBank", rows.Shadow, block );
		return new AreaLight
		{
			Key = Single( map, 16 ),
			Darkest = MathF.Min( Single( map, 20 ), Single( map, 24 ) ),
			Brightest = Single( map, 24 ),
			AdaptSpeed = Single( map, 28 ),
			Brightness = new Vector3( Single( correct, 0 ), Single( correct, 4 ), Single( correct, 8 ) ),
			Contrast = new Vector3( Single( correct, 12 ), Single( correct, 16 ), Single( correct, 20 ) ),
			Saturation = Single( correct, 24 ),
			ShadowDirection = Travel( shadow, 0 ),
			ShadowStrength = Short( shadow, 4 ) / 100f,
			ShadowFade = new Vector2( Single( shadow, 24 ), Single( shadow, 28 ) ) * Space.Scale
		};
	}
}

/// <summary>The rows of each table that a part of a map uses.</summary>
readonly record struct PartLight( int Light, int Fog, int Scattering, int Shadow, int Tone, int Correction )
{
	/// <summary>The first row of a block, which is its normal outdoor setting.</summary>
	public static PartLight Usual( int block ) => new( block * 10, block * 10, block * 10, block * 10, block * 10, block * 10 );
}

/// <summary>A lamp gives its full light up to one distance, and none beyond the other.</summary>
readonly record struct LampLight( Vector3 Color, float Begin, float End )
{
	/// <summary>
	/// Makes a light of the engine half as bright a bit after the distance up to which it gives its full light. The
	/// engine's falls with the square of the distance: with 1 it is at its brightest up to 85 units.
	/// </summary>
	public float Attenuation
	{
		get
		{
			const float Bright = 85 * 85, HalfWay = 0.25f;
			var half = float.Lerp( MathF.Min( Begin, End * 0.95f ), End, HalfWay );
			return MathF.Max( 0.01f, 2 * Bright * (1 / (half * half) - 1 / (End * End)) );
		}
	}
}

/// <summary>How a surface is lit, and what the air in front of it does.</summary>
public struct SurfaceLight
{
	public Vector3 EnvironmentDiffuse { get; set; }
	public Vector3 EnvironmentSpecular { get; set; }
	public Vector3 SkyAmbient { get; set; }
	public Vector3 GroundAmbient { get; set; }
	public Vector4 FogColor { get; set; }
	public Vector2 FogRange { get; set; }
	public Vector4 ScatterSun { get; set; }
	public Vector4 ScatterDirection { get; set; }
	public Vector3 Rayleigh { get; set; }
	public Vector3 Mie { get; set; }
	public Vector3 Reflectance { get; set; }

	/// <summary>Hands the settings to the shader.</summary>
	public readonly void Apply( RenderAttributes attributes )
	{
		attributes.Set( "DsrEnvDiffuse", EnvironmentDiffuse );
		attributes.Set( "DsrEnvSpecular", EnvironmentSpecular );
		attributes.Set( "DsrSkyAmbient", SkyAmbient );
		attributes.Set( "DsrGroundAmbient", GroundAmbient );
		attributes.Set( "DsrFogColor", FogColor );
		attributes.Set( "DsrFogRange", FogRange );
		attributes.Set( "DsrScatterSun", ScatterSun );
		attributes.Set( "DsrScatterDirection", ScatterDirection );
		attributes.Set( "DsrScatterRayleigh", Rayleigh );
		attributes.Set( "DsrScatterMie", Mie );
		attributes.Set( "DsrReflectance", Reflectance );
	}

	/// <summary>Part of the way to another, whose air it is in from the start.</summary>
	public readonly SurfaceLight Towards( SurfaceLight other, float amount ) => other with
	{
		EnvironmentDiffuse = Vector3.Lerp( EnvironmentDiffuse, other.EnvironmentDiffuse, amount ),
		EnvironmentSpecular = Vector3.Lerp( EnvironmentSpecular, other.EnvironmentSpecular, amount ),
		SkyAmbient = Vector3.Lerp( SkyAmbient, other.SkyAmbient, amount ),
		GroundAmbient = Vector3.Lerp( GroundAmbient, other.GroundAmbient, amount )
	};

	/// <summary>
	/// With some light from everywhere, which objects have little of. The surroundings are black on one side in many rooms,
	/// and so would they be. How much is by eye.
	/// </summary>
	public readonly SurfaceLight WithLeast()
	{
		var around = MathF.Min( 0.5f, (EnvironmentDiffuse.x + EnvironmentDiffuse.y + EnvironmentDiffuse.z) / 3 );
		return this with { SkyAmbient = Vector3.Max( SkyAmbient, around * 0.6f ), GroundAmbient = Vector3.Max( GroundAmbient, around * 0.4f ) };
	}
}

/// <summary>Settings for the whole view.</summary>
public struct AreaLight
{
	/// <summary>How bright the average of the view should be.</summary>
	public float Key { get; set; }

	/// <summary>The eye adapts to how bright the view is, but not beyond these.</summary>
	public float Darkest { get; set; }
	public float Brightest { get; set; }
	public float AdaptSpeed { get; set; }

	/// <summary>
	/// The exposure for a view that is this bright on average. With nothing beyond the
	/// darker limit, halls would be nearly black, so the eye goes half the way further, up to twice as bright.
	/// </summary>
	public readonly float ExposureFor( float average )
	{
		var darkest = Darkest * MathF.Sqrt( (average / MathF.Max( Darkest, 0.001f )).Clamp( 0.25f, 1 ) );
		return Key / MathF.Max( 0.001f, average.Clamp( darkest, MathF.Max( darkest, Brightest ) ) );
	}

	/// <summary>In the middle of the limits, for when the view is not known.</summary>
	public readonly float Exposure => ExposureFor( MathF.Sqrt( Darkest * Brightest ) );

	/// <summary>Of red, green and blue each.</summary>
	public Vector3 Brightness { get; set; }
	public Vector3 Contrast { get; set; }
	public float Saturation { get; set; }
	public Vector3 ShadowDirection { get; set; }
	public float ShadowStrength { get; set; }
	public Vector2 ShadowFade { get; set; }

	/// <summary>How bright light of this strength is on screen, with the same curve as the shader.</summary>
	public readonly Vector3 ToneMap( Vector3 color )
	{
		var x = color * Exposure;
		return new Vector3( Curve( x.x ), Curve( x.y ), Curve( x.z ) );
	}

	static float Curve( float x ) => (1.25f * x * (x + 0.3f) / (x * (x + 1.65f) + 1.3f)).Clamp( 0, 1 );

	/// <summary>Part of the way to another.</summary>
	public readonly AreaLight Towards( AreaLight other, float amount ) => new()
	{
		Key = Key.LerpTo( other.Key, amount ),
		Darkest = Darkest.LerpTo( other.Darkest, amount ),
		Brightest = Brightest.LerpTo( other.Brightest, amount ),
		AdaptSpeed = other.AdaptSpeed,
		Brightness = Vector3.Lerp( Brightness, other.Brightness, amount ),
		Contrast = Vector3.Lerp( Contrast, other.Contrast, amount ),
		Saturation = Saturation.LerpTo( other.Saturation, amount ),
		ShadowDirection = other.ShadowDirection,
		ShadowStrength = ShadowStrength.LerpTo( other.ShadowStrength, amount ),
		ShadowFade = Vector2.Lerp( ShadowFade, other.ShadowFade, amount )
	};
}
