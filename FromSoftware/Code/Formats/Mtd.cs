using System;
using System.Buffers.Binary;
using System.Text;

namespace FromSoftware;

/// <summary>
/// MTD, a material definition: the shader and the values it is used with.
/// </summary>
static class Mtd
{
	// Names, types and values are each in blocks of their own, which end with a marker byte and padding
	const byte NameEnd = 0xA3, TypeEnd = 0x04, HeaderEnd = 0xCA, WholeHeaderEnd = 0xC5;
	const int MaxGap = 64;

	/// <summary>
	/// What a material's color texture is multiplied by where it is not metal and where it is, which can be brighter than
	/// white. Then how far its textures drift each second, and how it blends. Most have a texture of roughness and metal, others one of
	/// <paramref name="HasSpecularColors"/>. Mist and shafts of light fade towards their <paramref name="Edge"/>: the cosine of the angle where nothing is
	/// left, and one over how much more it takes for all of it.
	/// </summary>
	public readonly record struct Settings( Vector3 Diffuse, Vector3 Metal, Vector2 Drift, int Blend, bool HasSpecularColors, Vector2 Edge, WaterLook? Water, SnowLook? Snow );

	/// <summary>The ways to blend: parts are cut out, mixed with what is behind, added to it or taken away from it, as stains are. All else covers it.</summary>
	public const int Cut = 1, Mix = 2, Add = 4, Subtract = 5;

	/// <summary>Set for some skies, next to how they blend.</summary>
	const int SkyBlend = 32;

	/// <summary>
	/// Water: its color and how much that hides, by the angle it is seen at how much it reflects (a power, the share that does
	/// not depend on the angle, and the most), the color it reflects in, whether that is the scene around it, how deep it is before its color is at its strongest in meters, and three layers of
	/// ripples: how often each repeats, how strong it is, and where it drifts.
	/// </summary>
	public readonly record struct WaterLook( Vector4 Color, Vector3 Fresnel, Vector3 Tint, bool Mirrors, float Depth, float Height, Vector3 Scales, Vector3 Strengths, Vector2 Drift0, Vector2 Drift1, Vector2 Drift2 );

	public static Settings Read( ReadOnlySpan<byte> file ) =>
		new( ReadColor( file, "g_DiffuseMapColor" ), ReadColor( file, "g_SpecularMapColor" ), Pair( file, "g_TexScroll_0" ),
			Whole( file, "g_BlendMode" ) & ~SkyBlend, Whole( file, "g_MaterialWorkflow" ) == 1, ReadEdge( file ), ReadWater( file ), ReadSnow( file ) );

	static Vector2 ReadEdge( ReadOnlySpan<byte> file )
	{
		float none = Single( file, "g_Normal2Alpha_MinAngle", float.NaN ), full = Single( file, "g_Normal2Alpha_MaxAngle", float.NaN );
		if ( float.IsNaN( none ) || float.IsNaN( full ) ) return default;
		var least = MathF.Cos( float.DegreesToRadians( none ) );
		return new Vector2( least, 1 / MathF.Max( 0.001f, MathF.Cos( float.DegreesToRadians( full ) ) - least ) );
	}

	/// <summary>A whole number, or 0 if there is none.</summary>
	static int Whole( ReadOnlySpan<byte> file, string name )
	{
		Span<float> value = stackalloc float[1];
		return Find( file, name, "int", value, WholeHeaderEnd ) ? BitConverter.SingleToInt32Bits( value[0] ) : 0;
	}

	static WaterLook? ReadWater( ReadOnlySpan<byte> file )
	{
		Span<float> color = stackalloc float[4];
		if ( !Find( file, "g_WaterColor", "float4", color ) ) return null;
		return new WaterLook( new Vector4( color[0], color[1], color[2], color[3] ),
			new Vector3( Single( file, "g_FresnelPow", 4 ), Single( file, "g_FresnelBias", 0.1f ), Single( file, "g_FresnelScale", 0.9f ) ),
			ReadColor( file, "g_FresnelColor" ), file.IndexOf( "FRPG_Water_Reflect"u8 ) >= 0,
			Single( file, "g_WaterFadeBegin", 0.5f ), Single( file, "g_WaterWaveHeight", 0.1f ),
			new Vector3( Scale( file, 0 ), Scale( file, 1 ), Scale( file, 2 ) ),
			new Vector3( Single( file, "g_TileBlend_0", 0.5f ), Single( file, "g_TileBlend_1", 0.5f ), Single( file, "g_TileBlend_2", 0.5f ) ),
			Pair( file, "g_TexScroll_0" ), Pair( file, "g_TexScroll_1" ), Pair( file, "g_TexScroll_2" ) );
	}

	/// <summary>
	/// Snow, ash, slime and swamps, which lie on top of the ground as high as three layers of a height map say: their color,
	/// surface (roughness, metal and what is reflected), the heights where they start to show and where they hide the ground,
	/// how high they are in meters, the layers, small bumps on top of it (how often
	/// they repeat, how strong they are), and how often the ground below repeats.
	/// </summary>
	public readonly record struct SnowLook( Vector3 Color, Vector3 Surface, Vector2 Cover, float Height, Vector3 Scales, Vector3 Strengths, Vector2 Drift0, Vector2 Drift1, Vector2 Drift2, Vector2 Bumps, float GroundScale );

	static SnowLook? ReadSnow( ReadOnlySpan<byte> file )
	{
		Span<float> color = stackalloc float[4];
		if ( !Find( file, "g_SnowColor", "float4", color ) ) return null;
		return new SnowLook( new Vector3( color[0], color[1], color[2] ),
			new Vector3( Single( file, "g_SnowRoughness", 0.7f ), Single( file, "g_SnowMetalMask", 0 ), Single( file, "g_SnowDiffuseF0", 0.04f ) ),
			new Vector2( Single( file, "g_SnowDiffuseBlendBottomHeight", 0.1f ), Single( file, "g_SnowDiffuseBlendTopHeight", 0.2f ) ),
			Single( file, "g_SnowHeight", 0.7f ),
			new Vector3( Scale( file, 0, "g_SnowTileScale_" ), Scale( file, 1, "g_SnowTileScale_" ), Scale( file, 2, "g_SnowTileScale_" ) ),
			new Vector3( Single( file, "g_SnowTileBlend_0", 0.4f ), Single( file, "g_SnowTileBlend_1", 0 ), Single( file, "g_SnowTileBlend_2", 0 ) ),
			Pair( file, "g_TexScroll_0" ), Pair( file, "g_TexScroll_1" ), Pair( file, "g_TexScroll_2" ),
			new Vector2( Single( file, "g_SnowDetailBumpTileScale", 7 ), Single( file, "g_SnowDetailBumpPower", 1 ) ),
			Single( file, "g_SnowDiffuseTileScale", 1 ) );
	}

	/// <summary>Some materials have one scale and others one for each direction.</summary>
	static float Scale( ReadOnlySpan<byte> file, int layer, string name = "g_TileScale_" ) =>
		Single( file, $"{name}{layer}", float.NaN ) is var single && float.IsNaN( single ) ? Pair( file, $"{name}{layer}" ).x : single;

	static float Single( ReadOnlySpan<byte> file, string name, float usual )
	{
		Span<float> value = stackalloc float[1];
		return Find( file, name, "float", value ) ? value[0] : usual;
	}

	static Vector2 Pair( ReadOnlySpan<byte> file, string name )
	{
		Span<float> value = stackalloc float[2];
		return Find( file, name, "float2", value ) ? new Vector2( value[0], value[1] ) : default;
	}

	static Vector3 ReadColor( ReadOnlySpan<byte> file, string name )
	{
		Span<float> color = stackalloc float[3], power = stackalloc float[1];
		if ( !Find( file, name, "float3", color ) ) color.Fill( 1 );
		if ( !Find( file, $"{name}Power", "float", power ) ) power[0] = 1;
		return new Vector3( color[0], color[1], color[2] ) * power[0];
	}

	static bool Find( ReadOnlySpan<byte> file, string name, string type, Span<float> values, byte headerEnd = HeaderEnd )
	{
		var at = file.IndexOf( [.. Encoding.ASCII.GetBytes( name ), NameEnd] );
		if ( at < 0 ) return false;
		var rest = file[(at + name.Length + 1)..];

		var start = rest[..Math.Min( MaxGap, rest.Length )].IndexOf( [.. Encoding.ASCII.GetBytes( type ), TypeEnd] );
		if ( start < 0 ) return false;
		rest = rest[(start + type.Length + 1)..];

		start = rest[..Math.Min( MaxGap, rest.Length )].IndexOf( headerEnd );
		if ( start < 0 ) return false;

		// The marker is padded to four bytes, then come the number of values and the values
		var position = file.Length - rest.Length + start;
		var next = (position | 3) + 1;
		if ( next > file.Length ) return false;
		rest = file[next..];
		if ( rest.Length < 4 + values.Length * 4 || BinaryPrimitives.ReadInt32LittleEndian( rest ) != values.Length ) return false;
		for ( var i = 0; i < values.Length; i++ )
		{
			values[i] = BinaryPrimitives.ReadSingleLittleEndian( rest[(4 + i * 4)..] );
			if ( !float.IsFinite( values[i] ) ) return false;
		}

		return true;
	}
}
