import sbox.surface.v1;

/// Each wound's two cull ellipsoids, as positions in their own space (unit sphere = the ellipsoid's surface).
public struct InfectedWoundVaryings
{
	// The vertex's position in the MDL's own space, from the mount: the GPU has skinned the position by the vertex stage
	public float4 Bind : TEXCOORD4;
	public float3 Wound0 : TEXCOORD8;
	public float3 Wound0Secondary : TEXCOORD9;
	public float3 Wound1 : TEXCOORD10;
	public float3 Wound1Secondary : TEXCOORD11;
}

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Stream( Stream.VertexPaintBlend ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagIf( "alphatest", "AlphaTest" )]
public struct InfectedProp : ISurface
{
	typealias Varyings = InfectedWoundVaryings;

	[Input( Inputs.Masks, "Infected", 0, 0 ), InputSpace( Inputs.Masks, ColorSpace.Linear ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGBA, Inputs.Masks )] Texture2D Masks;
	[Srgb, Input( Inputs.Palette, "Infected", 0, 10 ), InputSpace( Inputs.Palette, ColorSpace.Srgb ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGB, Inputs.Palette )] Texture2D Palette;
	[Srgb, Input( Inputs.Detail, "Infected", 0, 20 ), InputSpace( Inputs.Detail, ColorSpace.Srgb ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGBA, Inputs.Detail )] Texture2D Detail;
	Texture2D WoundCutout;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState PaletteFilter;

	// A $wounded material: the only kind the game cuts wounds into
	[Feature, AlphaTest] bool AlphaTest;

	float2 PaletteRows;
	float2 SheetOffset;
	float2 BloodRange;
	float3 BloodColor;
	float2 DetailParams;
	float3 PhongExponents;
	// $cutoutdecalfalloff, $cutoutdecalmappingscale, $cutouttexturebias
	float3 CutoutParams;

	// Per object, from InfectedWounds: each ellipsoid as three rows taking a point in the MDL's vertex space to its
	// space, and which are in use (x, y: the first wound's primary and secondary; z, w: the second's)
	[Attribute( "InfectedWounds" )] float4 Wounds;
	// Per wound, 1 where it is a slash, which reads the cutout texture's right half instead of the gunshot's left
	[Attribute( "InfectedWoundSlash" )] float2 WoundSlash;
	[Attribute( "InfectedWound0X" )] float4 Wound0X;
	[Attribute( "InfectedWound0Y" )] float4 Wound0Y;
	[Attribute( "InfectedWound0Z" )] float4 Wound0Z;
	[Attribute( "InfectedWound0SX" )] float4 Wound0SX;
	[Attribute( "InfectedWound0SY" )] float4 Wound0SY;
	[Attribute( "InfectedWound0SZ" )] float4 Wound0SZ;
	[Attribute( "InfectedWound1X" )] float4 Wound1X;
	[Attribute( "InfectedWound1Y" )] float4 Wound1Y;
	[Attribute( "InfectedWound1Z" )] float4 Wound1Z;
	[Attribute( "InfectedWound1SX" )] float4 Wound1SX;
	[Attribute( "InfectedWound1SY" )] float4 Wound1SY;
	[Attribute( "InfectedWound1SZ" )] float4 Wound1SZ;

	static float3 ToEllipsoid( float3 p, float4 x, float4 y, float4 z )
	{
		return float3( dot( x.xyz, p ) + x.w, dot( y.xyz, p ) + y.w, dot( z.xyz, p ) + z.w );
	}

	// The game's wound vertex shader (infected_vs30.vcs, disassembled): the position before skinning, in each ellipsoid's
	// space, projected to the cutout texture as xy / (sqrt(1 - z^2) * $cutoutdecalmappingscale) + 0.5 with y down, so the
	// cut follows the animated body; past the ellipsoid's depth it lands off the texture. A secondary ellipsoid passes on
	// its distance, culled inside 1.
	float2 WoundUv( float3 e )
	{
		float2 xy = e.xy * float2( 1, -1 );
		float k = 1 - e.z * e.z;
		// Past the depth the game divides by zero: +-infinity saturates to an edge, 0/0 to 0
		return k > 0 ? xy * rsqrt( k ) / CutoutParams.y + 0.5 : step( 1e-6, xy );
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		float3 p = values.Bind.xyz;
		values.Wound0 = float3( WoundUv( ToEllipsoid( p, Wound0X, Wound0Y, Wound0Z ) ), 0 );
		values.Wound0Secondary = length( ToEllipsoid( p, Wound0SX, Wound0SY, Wound0SZ ) );
		values.Wound1 = float3( WoundUv( ToEllipsoid( p, Wound1X, Wound1Y, Wound1Z ) ), 0 );
		values.Wound1Secondary = length( ToEllipsoid( p, Wound1SX, Wound1SY, Wound1SZ ) );
	}

	// The game's wound pixel shader (infected_ps30.vcs, disassembled): the cutout texture's left half for a gunshot, its
	// right for a slash, sampled clamped; above $cutouttexturebias (its solid core) the pixel is culled, and its value
	// adds to the blood gradient's input.
	float Wound( SurfaceInput<Varyings> i, float2 uv, float used, float slash )
	{
		return used * i.Sample( WoundCutout, float2( ( saturate( uv.x ) + slash ) * 0.5, saturate( uv.y ) ), PaletteFilter ).r;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 masks = i.Sample( Masks, i.Uv );
		float tint = masks.b * 2 - 1;
		float row = tint > 0 ? PaletteRows.x : PaletteRows.y;
		float3 palette = i.Sample( Palette, float2( ( masks.a * 255 + 0.5 ) / 256, row ), PaletteFilter ).rgb;
		float luminance = dot( palette, float3( 0.2126, 0.7152, 0.0722 ) );
		float3 color = lerp( luminance, palette, abs( tint ) );

		// R and G contain four independent wear and blood patterns in a 2x2 atlas.
		float2 wear = i.Sample( Masks, frac( i.Uv ) * 0.5 + SheetOffset ).rg * 2 - 1;
		float specular = saturate( -wear.r );
		if ( DetailParams.y > 0 )
		{
			float4 detail = i.Sample( Detail, i.Uv * DetailParams.x );
			float weight = saturate( wear.r * DetailParams.y );
			color = lerp( color, detail.rgb, weight );
			specular = lerp( specular, detail.a, weight );
		}
		float wound = 0;
		float cut = 0;
		if ( AlphaTest )
		{
			wound = max( Wound( i, i.Varyings.Wound0.xy, Wounds.x, WoundSlash.x ), Wound( i, i.Varyings.Wound1.xy, Wounds.z, WoundSlash.y ) );
			cut = step( CutoutParams.z, wound );
			cut = max( cut, Wounds.y * step( i.Varyings.Wound0Secondary.x, 1 ) );
			cut = max( cut, Wounds.w * step( i.Varyings.Wound1Secondary.x, 1 ) );
		}
		float blood = smoothstep( BloodRange.x, BloodRange.y, saturate( wear.g ) + wound );
		o.Opacity = 1 - cut;
		o.AlphaTestReference = 0.5;

		o.Albedo = color * lerp( 1, BloodColor, blood ) * i.VertexTint.rgb; // as infected_ps30: albedo *= lerp( 1, blood, amount )
		float exponent = lerp( lerp( PhongExponents.x, PhongExponents.y, saturate( tint ) ), PhongExponents.z, blood );
		o.Roughness = lerp( 1, pow( 2 / ( max( 0, exponent ) + 2 ), 0.25 ), max( specular, blood ) );
	}
}
