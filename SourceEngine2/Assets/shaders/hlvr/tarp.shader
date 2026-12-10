import sbox.surface.v1;

public struct TarpVaryings
{
	public float3 Wind;
}

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "AnimatesVertices" )]
public struct Tarp : ISurface
{
	typealias Varyings = TarpVaryings;
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D PushTexture;
	Texture2D AnimationTexture;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	float SpatialFrequency;
	float Amplitude;
	float Speed;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float FadeExponent = 1;
	float Metalness;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;
	bool FogEnabled = true;

	float3 Wave( float3 phase )
	{
		return float3(
			AnimationTexture.Get().SampleLevel( g_MaterialFiltering, float2( phase.x, 0.5 ), 0 ).r,
			AnimationTexture.Get().SampleLevel( g_MaterialFiltering, float2( phase.y, 0.5 ), 0 ).r,
			AnimationTexture.Get().SampleLevel( g_MaterialFiltering, float2( phase.z, 0.5 ), 0 ).r ) - 0.5;
	}

	float Motion( float3 position, float3 normal, float3 wind, float time, float freedom )
	{
		float strength = length( wind );
		float3 direction = wind / strength;
		float3 side = cross( direction, normal );
		float3 p = position * SpatialFrequency;
		float phase = freedom * Amplitude * SpatialFrequency;
		float t = time * Speed;
		float3 wave = sin( p + phase + t ) * direction;
		wave += Wave( -1.3 * p + phase + 0.85 * t ) * normalize( direction + side * 0.05 );
		wave += Wave( -1.5 * p + phase + 0.935 * t ) * normalize( direction - side * 0.03 );
		return dot( wave, float3( 0.57 ) ) * freedom * freedom * strength;
	}

	public void Vertex( inout WorldVertexInput v, inout TarpVaryings output )
	{
		output.Wind = v.Wind;
		if ( !any( v.Wind ) ) return;
		float2 mask = PushTexture.Get().SampleLevel( g_MaterialFiltering, v.Uv, 0 ).rg;
		float3 direction = normalize( v.Wind );
		float3 pivotNormal = v.ObjectOrigin + v.Normal;
		float motion = Motion( v.Position, pivotNormal, v.Wind, v.Time, mask.r ) * mask.r;
		float3 offset = normalize( v.ObjectNormal + direction * 2 + 0.001 ) * motion;
		offset *= Amplitude * lerp( mask.g, 1, smoothstep( 0, 0.1, dot( offset, pivotNormal ) ) );
		float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
		v.Position += v.TangentU * dot( offset, v.ObjectTangent.xyz ) + v.TangentV * dot( offset, bitangent ) + v.Normal * dot( offset, v.ObjectNormal );
	}

	public void Evaluate( SurfaceInput<TarpVaryings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float4 color = i.SampleGrad( Color, uv, dx, dy );
		float4 normal = i.SampleGrad( Normal, uv, dx, dy );
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.AmbientOcclusion = i.SampleGrad( AmbientOcclusion, uv, dx, dy ).r;
		o.Metalness = Metalness;
		o.Roughness = normal.b;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Opacity = pow( i.VertexTint.a, FadeExponent ) * ( AlphaTest ? color.a : 1 );
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;
		o.Fog = FogEnabled;

		float3 wind = i.Varyings.Wind;
		if ( !any( wind ) ) return;
		uint width, height;
		PushTexture.Get().GetDimensions( width, height );
		float2 step = 4.0 / float2( width, height );
		float center = Motion( i.Position, i.Normal, wind, i.Time, i.SampleGrad( PushTexture, uv, dx, dy ).r );
		float right = Motion( i.Position, i.Normal, wind, i.Time, i.SampleGrad( PushTexture, uv + float2( step.x, 0 ), dx, dy ).r );
		float above = Motion( i.Position, i.Normal, wind, i.Time, i.SampleGrad( PushTexture, uv - float2( 0, step.y ), dx, dy ).r );
		o.Normal = normalize( o.Normal + ( i.TangentU * ( right - center ) + i.TangentV * ( above - center ) ) * ( Amplitude * 0.125 ) );
	}
}
