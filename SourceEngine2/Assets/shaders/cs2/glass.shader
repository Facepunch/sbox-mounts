import sbox.surface.v1;
#include "sbox/engine.slangh"
#include "sbox/classes/env_map.slangh"


static float3 paneTransmission;

public struct GlassVertex
{
	public float4 Color : COLOR0;
	public float HasColor : HAS_COLOR0;
	public float4 Shard : TEXCOORD4;
}

[VertexLayout( VertexLayout.Common ), StreamWhen( Stream.Color, PaintVertexColors ), StreamWhen( Stream.VertexPaintBlend, VertexBreakAnimation ), ShaderFlagOf( "translucent", "OpaqueCubemapRefraction == 0" ),
	ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct GlassPanel : ISurface
{
	typealias Varyings = GlassVertex;

	[Feature, Range( 0, 1 ), BlendMap( BlendMode.Premultiplied, BlendMode.Opaque )] int OpaqueCubemapRefraction;
	float RefractMinRoughness;
	[Feature] bool PaintVertexColors;
	[Feature] bool VertexBreakAnimation;
	float BreakTime;
	float3 BreakShotPosition;
	float BreakShotSize = 100;
	float BreakBounceFloor = 64;
	[Attribute( "$ent_renderbounds" )] float3 EntityRenderBounds;
	[Srgb] Texture2D GlassDust;
	[Srgb] Texture2D GlassTintColor;
	Texture2D Normal;

	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool DoNotCastShadows;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TranslucencyRemap = float2( 0, 1 );
	float ModelTintAmount = 1;

	bool FogEnabled = true;

	static void RotateShard( float3 axis, float angle, inout float3 offset, inout float3 normal )
	{
		float s, c;
		sincos( angle, s, c );
		offset = c * offset + s * cross( axis, offset ) + (1 - c) * dot( axis, offset ) * axis;
		normal = c * normal + s * cross( axis, normal ) + (1 - c) * dot( axis, normal ) * axis;
	}

	void AnimateShard( inout WorldVertexInput v, float4 shard )
	{
		// TEXCOORD4 is shared by all vertices of a shard: its local pivot and random seed.
		float3 pivot = shard.xyz;
		float seed = shard.w;
		float time = min( BreakTime, 3 );
		float3 delta = float3( 0, BreakShotPosition.yz ) - pivot;
		float distance = length( delta );
		float3 direction = delta / max( distance, 1e-6 );
		float radius = saturate( distance / max( BreakShotSize, 1e-6 ) );
		float side = fmod( seed, 0.01 ) <= 0.005 ? 1 : -1;
		float3 center = pivot;
		center.x -= side * 1200 * time * pow( 1 - radius, 16 );
		center += direction * (center.x * 0.3 * side);

		float3 offset = v.ObjectPosition - pivot;
		float3 normal = v.ObjectNormal;
		float3 axis = cross( float3( side, 0, 0 ), direction );
		float fall = max( 0, time - lerp( radius * 0.25, radius, seed ) );
		RotateShard( axis, radians( 20 ) * abs( center.x ), offset, normal );
		RotateShard( axis, radians( 100 ) * fall * side, offset, normal );

		float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
		float3x3 objectFrame = float3x3( v.ObjectTangent.xyz, bitangent, v.ObjectNormal );
		float3x3 worldFrame = float3x3( v.TangentU, v.TangentV, v.Normal );
		float3x3 toWorld = mul( transpose( worldFrame ), objectFrame );
		float3 gravity = normalize( -toWorld[2] );
		center += gravity * (375 * fall * fall);
		float floorDepth = EntityRenderBounds.z > 0 ? EntityRenderBounds.z * 0.5 + 0.25 : BreakBounceFloor;
		if ( center.z < -floorDepth && abs( center.x ) < 8 )
		{
			float height = max( 0, pivot.z + floorDepth );
			float bounce = max( 0, fall - sqrt( height / 375 ) );
			float speed = sqrt( 1500 * height ) * (1 - seed);
			center.z = -floorDepth;
			center.x += side * 0.1 * speed * bounce;
			center += gravity * (bounce * (375 * bounce - 0.5 * speed));
			RotateShard( float3( side, 0, 0 ), radians( 800 ) * bounce * (1 - seed), offset, normal );
		}

		float size = smoothstep( -floorDepth - 20, -floorDepth, center.z ) * (1 - smoothstep( 5, 250, abs( center.x ) ));
		float scale = length( v.Position - v.ObjectOrigin ) / max( length( v.ObjectPosition ), 1e-6 );
		v.Position += mul( toWorld, center + offset * size - v.ObjectPosition ) * scale;
		v.Normal = normalize( mul( toWorld, normal ) );
		v.TangentV = cross( v.Normal, v.TangentU ) * v.ObjectTangent.w;
	}

	public void Vertex( inout WorldVertexInput v, inout GlassVertex paint )
	{
		if ( VertexBreakAnimation && BreakTime > 0 ) AnimateShard( v, paint.Shard );
		if ( !VertexBreakAnimation && ( !PaintVertexColors || paint.HasColor == 0 ) ) paint.Color = 1;
	}

	// Blend the radiance and its directional normalization with the same probe weights.
	static float3 RefractedLight( SurfaceInput<GlassVertex> i, float3 ray, float roughness, float3 irradiance )
	{
		float3 radiance = 0;
		float4 normalization = 0;
		float coverage = 0.01;
		ClusterRange range = Cluster::Query( ClusterItemType_EnvMap, i.ScreenPosition );
		ClusterForEach( range )
		{
			uint index = range.Item;
			float4x3 transform = EnvMapWorldToLocal( index );
			float3 position = mul( float4( i.Position, 1 ), transform );
			EnvMapBlend blend = EnvMapBlend::At( index, position );
			if ( !blend.Reaches() ) continue;
			float weight = smoothstep( 0, 1, blend.Coverage() ) * (1 - coverage);
			float3 direction = normalize( mul( float4( ray, 0 ), transform ) );
			float3 projected = CubeMapProjection( direction, position, index );
			float3 sampleDir = lerp( projected, direction, roughness );
			radiance += weight * SampleEnvironmentMapLevel( sampleDir, sqrt( roughness ), index, ClusterEnvMapTexture( index ) );
			normalization += weight * EnvMapNormalizationSH( index );
			coverage += weight;
			if ( coverage > 0.99 ) break;
		}

		float measured = dot( float4( ray, 1 ), normalization ) / coverage;
		float target = dot( irradiance, float3( 0.2125, 0.7154, 0.0721 ) );
		float ceiling = 1 + 31 * saturate( (roughness - 0.1) / 0.9 );
		return (radiance / coverage) * (measured > 0 ? min( target / measured, ceiling ) : 1);
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<GlassVertex> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterial( o );
		float3 color = light.Color( o );
		if ( OpaqueCubemapRefraction != 0 )
		{
			float3 ray = refract( -i.View, o.Normal, 0.66 );
			float roughness = lerp( RefractMinRoughness, 1, o.Roughness );
			color += paneTransmission * RefractedLight( i, ray, roughness, light.IndirectDiffuse );
		}
		float4 shaded = float4( color, o.Opacity );
		if ( o.Fog && lighting.FogEnabled() )
		{
			shaded.rgb = lighting.Fog( shaded.rgb );
			shaded.rgb = lighting.VolumetricFog( shaded.rgb );
		}
		return shaded;
	}

	public void Evaluate( SurfaceInput<GlassVertex> i, inout SurfaceOutput o )
	{
		o.Fog = FogEnabled;
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		// The compiled glass mask stores the dust colour in RGB and its translucency in alpha.
		// The second texture packs the pane tint in RGB and its transmission mask in alpha.
		float4 dust = i.Sample( GlassDust, uv );
		float4 tint = i.Sample( GlassTintColor, uv );
		float3 packed = i.Sample( Normal, uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		if ( DontFlipBackfaceNormals && !i.FrontFace )
			o.Normal = reflect( o.Normal, i.Normal );
		float4 vertexTint = VertexBreakAnimation ? 1.0 : i.VertexTint * i.Varyings.Color;
		o.Roughness = packed.b * vertexTint.a;
		float dustCoverage = saturate( lerp( TranslucencyRemap.x, TranslucencyRemap.y, saturate( dust.a * vertexTint.a ) ) );
		// Shatter panes use painted red as a minimum dust coverage.
		if ( VertexBreakAnimation && PaintVertexColors ) dustCoverage = max( dustCoverage, i.Varyings.Color.r );
		float clearGlassFraction = 1 - dustCoverage;
		float3 paneTint = tint.rgb * lerp( 1, vertexTint.rgb, ModelTintAmount );
		float facing = saturate( dot( i.View, i.Normal ) );
		float fresnel = 0.04 + 0.96 * pow( 1 - facing, 5 );
		float pathLength = rsqrt( 1 - (4.0 / 9.0) * (1 - facing * facing) );
		float3 transmission = pow( saturate( paneTint ), pathLength ) * ((1 - fresnel) * clearGlassFraction);
		o.Albedo = dust.rgb * dustCoverage * (1 + transmission * pow( paneTint, 1.6 ));
		o.Transmission = dust.rgb * (tint.a * dustCoverage * dustCoverage);
		o.BackfaceTransmission = true;
		paneTransmission = transmission;
		o.Opacity = OpaqueCubemapRefraction != 0 ? 1 : 1 - dot( transmission, float3( 0.2125, 0.7154, 0.0721 ) );
	}
}
