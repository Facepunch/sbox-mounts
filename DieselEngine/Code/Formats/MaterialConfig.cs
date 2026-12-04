using System.Globalization;
using System.Text;

namespace Diesel;

/// <summary>Material names match the hashed material sections referenced by model render atoms.</summary>
sealed record MaterialDefinition( string Name, string Template, string Diffuse, string Opacity, float AlphaReference, string Normal )
{
	// Cache ':'-separated template flags outside record state to preserve equality and copies.
	static readonly Dictionary<string, HashSet<string>> templateFlags = new( StringComparer.Ordinal );
	/// <summary>Whether the render template contains a ':'-separated flag.</summary>
	public bool Has( string flag )
	{
		HashSet<string> flags;
		lock ( templateFlags )
		{
			if ( !templateFlags.TryGetValue( Template, out flags ) )
				templateFlags[Template] = flags = new HashSet<string>( Template.Split( ':' ), StringComparer.Ordinal );
		}
		return flags.Contains( flag );
	}
	public string DecalMaterial { get; init; }
	public bool AlphaTest => Has( "ALPHA_MASKED" );
	public bool Translucent => Effect || Template is "opacity" or "decal"
		|| Template.StartsWith( "opacity:", StringComparison.Ordinal ) || Template.StartsWith( "decal:", StringComparison.Ordinal );
	public bool Effect => Template == "effect" || Template.StartsWith( "effect:", StringComparison.Ordinal );
	public int EffectBlend => !Effect ? 0 : Has( "BLEND_ADD" ) ? 1 : Has( "BLEND_MUL" ) ? 2 : 0;
	public int DetailBlend => !Effect ? 0 : Has( "DIFFUSE1_BLEND_OP_RGB_ADD" ) ? 1 : Has( "DIFFUSE1_BLEND_OP_RGB_MUL" ) ? 2 : 0;
	public string Detail { get; init; }
	public string Reflection { get; init; }
	public bool GlobalReflection { get; init; }
	public bool CubeReflection => !Effect && !Backdrop && Has( "CUBE_ENVIRONMENT_MAPPING" );
	public bool CubeFresnel => Has( "CUBE_FRESNEL" );
	// bias, exponent, maximum, matching the shipped reflection-pass shader.
	public Vector3 Fresnel { get; init; } = new( 0, 1, 1 );
	public string BlendDiffuse { get; init; }
	public string BlendMask { get; init; }
	public bool BlendMaskInAlpha => Has( "BLEND_MASK_D_A" );
	public bool BlendTintSecond => Has( "BLEND_TINT_SECOND" );
	public bool PixelTile => Has( "PIXEL_TILE" );
	public Vector2 PixelTileCells => Has( "PTS_B" ) ? new( 2, 1 )
		: Has( "PTS_C" ) ? new( 1, 4 ) : new( 4, 4 );
	public bool GroundBlend => Has( "BLEND_DIFFUSE" )
		&& (BlendMaskInAlpha || Has( "BLEND_MASK_SEPERATE" ))
		&& Has( "BLEND_SMOOTH" );
	public string EffectIntensity { get; init; }
	public bool ViewAngleFalloff => Effect && Has( "VIEW_ANGLE_FALLOFF_OP" );
	public bool BlueMaskTint => Has( "BLUE_MASK_TINT" );
	public bool SimpleTint => Has( "SIMPLE_TINT" );
	public Vector3 TintColor { get; init; } = Vector3.One;
	public float FalloffExponent { get; init; } = 1;
	public float? SpecularPower { get; init; }
	// Approximate gloss-to-roughness conversion; not calibrated to Diesel's BRDF.
	public float Roughness => SpecularPower is float power ? Math.Clamp( MathF.Sqrt( 1 - power ), 0.05f, 1 ) : 0.8f;
	public Vector2 UV0Speed { get; init; }
	public Vector2 UV1Speed { get; init; }
	public Vector2 DetailScroll => Effect && Has( "DIFFUSE1_UVANIM" ) ? UV1Speed : Vector2.Zero;
	public bool Hidden => Template.StartsWith( "shadow_caster_only", StringComparison.Ordinal );
	public bool VertexColor => Has( "VERTEX_COLOR" );
	public bool DoubleSided => Has( "DOUBLE_SIDED" );
	public bool Backdrop => Has( "RL_BACKDROP" );
	public bool SelfIlluminated => Has( "SELF_ILLUMINATION" );
	public string Emission { get; init; }
	public string EmissionMultiplier { get; init; }
	public Vector2 UVSpeed { get; init; }
	public Vector2 DiffuseScroll => Effect ? (Has( "DIFFUSE0_UVANIM" ) ? UV0Speed : Vector2.Zero) : Has( "DIFFUSE_UVANIM" ) ? UVSpeed : Vector2.Zero;
	public Vector2 NormalScroll => Has( "NORMAL_UVANIM" ) ? UVSpeed : Vector2.Zero;
	public Vector2 EmissionScroll => Has( "SELF_ILLUMINATION_UVANIM" ) ? UVSpeed : Vector2.Zero;
}

static class MaterialConfig
{
	public static Dictionary<ulong, MaterialDefinition> Read( byte[] bytes )
	{
		var text = Encoding.UTF8.GetString( bytes ).TrimEnd( '\0' ).Trim();
		// Repair office_visitorchair's mismatched root closing tag.
		if ( text.StartsWith( "<materials ", StringComparison.Ordinal ) && text.EndsWith( "</material>", StringComparison.Ordinal ) )
			text = text[..^"</material>".Length] + "</materials>";
		var root = XmlNode.Parse( text );
		var result = new Dictionary<ulong, MaterialDefinition>();
		foreach ( var material in root.Elements( "material" ) )
		{
			string name = material.Attribute( "name" );
			if ( string.IsNullOrEmpty( name ) ) continue;
			var variables = new Dictionary<string, string>( StringComparer.Ordinal );
			foreach ( var variable in material.Elements( "variable" ) )
				if ( variable.Attribute( "name" ) is { } key ) variables.TryAdd( key, variable.Attribute( "value" ) );
			string Variable( string key ) => variables.GetValueOrDefault( key );
			string alpha = Variable( "alpha_ref" );
			float alphaRef = float.TryParse( alpha, NumberStyles.Float, CultureInfo.InvariantCulture, out var a ) && float.IsFinite( a ) ? Math.Clamp( a, 0, 1 ) : 0.5f;
			result[IdString.Hash( name )] = new( name, material.Attribute( "render_template" ) ?? "",
				material.Element( "diffuse_texture" )?.Attribute( "file" ),
				material.Element( "opacity_texture" )?.Attribute( "file" ), alphaRef,
				material.Element( "bump_normal_texture" )?.Attribute( "file" ) )
			{
				DecalMaterial = material.Attribute( "decal_material" ),
				Reflection = material.Element( "reflection_texture" )?.Attribute( "file" ),
				GlobalReflection = material.Element( "reflection_texture" )?.Attribute( "global_texture" ) == "current_global_texture",
				Fresnel = ReadVector( Variable( "fresnel_settings" ), new Vector3( 0, 1, 1 ) ),
				Detail = material.Element( "detail_diffuse_texture" )?.Attribute( "file" ),
				BlendDiffuse = material.Element( "diffuse_layer0_texture" )?.Attribute( "file" ),
				BlendMask = material.Element( "diffuse_layer1_texture" )?.Attribute( "file" ),
				EffectIntensity = Variable( "intensity" ),
				FalloffExponent = ReadNonnegative( Variable( "falloff_exp" ), 1 ),
				TintColor = ReadColor( Variable( "tint_color" ) ),
				SpecularPower = ReadSpecularPower( Variable( "specular_power" ) ),
				UV0Speed = ReadScroll( Variable( "uv0_speed" ) ),
				UV1Speed = ReadScroll( Variable( "uv1_speed" ) ),
				Emission = material.Element( "self_illumination_texture" )?.Attribute( "file" ),
				EmissionMultiplier = Variable( "il_multiplier" ),
				UVSpeed = ReadScroll( Variable( "uv_speed" ) )
			};
		}
		return result;
	}

	static Vector2 ReadScroll( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) ) return Vector2.Zero;
		var parts = value.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length != 3
			|| !float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float u )
			|| !float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float v )
			|| !float.IsFinite( u ) || !float.IsFinite( v ) ) return Vector2.Zero;
		// The third component is not a translation speed; rotation/stepping modes remain unsupported.
		return new( u, v );
	}

	static float ReadNonnegative( string text, float fallback ) =>
		float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value )
			&& float.IsFinite( value ) && value >= 0 ? value : fallback;

	static float? ReadSpecularPower( string text ) =>
		float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value )
			&& float.IsFinite( value ) ? Math.Clamp( value, 0, 1 ) : null;

	static Vector3 ReadColor( string text )
		=> ReadVector( text, Vector3.One );

	static Vector3 ReadVector( string text, Vector3 fallback )
	{
		var parts = text?.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
		if ( parts?.Length != 3 ) return fallback;
		float r = ReadNonnegative( parts[0], float.NaN ), g = ReadNonnegative( parts[1], float.NaN ), b = ReadNonnegative( parts[2], float.NaN );
		return float.IsFinite( r + g + b ) ? new Vector3( r, g, b ) : fallback;
	}
}
