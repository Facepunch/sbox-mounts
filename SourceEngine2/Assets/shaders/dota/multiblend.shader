import sbox.surface.v1;

public struct TerrainPaint
{
	public float3 Weights : TEXCOORD1;
	public float3 Softness : TEXCOORD2;
	public float3 Tint : TEXCOORD3;
	public float2 Projection;
	public float3 WorldUv;
}

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct Multiblend : ISurface
{
	typealias Varyings = TerrainPaint;
	[Feature] bool WorldspaceUvs;
	[Feature] bool TwoLayerBlend;
	[Feature] bool NormalMap;
	[Feature, ParameterKey( "Specular" )] bool HasSpecular;
	[Feature, ParameterKey( "TintMask" )] bool HasTintMask;
	Texture2D TintMasks;
	Texture2D ParallaxMask;
	float SpecularIntensity = 1;

	[Srgb] Texture2D Color0;
	Texture2D Normal0;
	Texture2D Specular0;
	[Feature, ParameterKey( "ParallaxMapOn_0" )] bool Parallax0;
	float ParallaxStrength0 = 0.1;
	float TexCoordScale0 = 1;
	float TexCoordRotate0;
	float2 TexCoordOffset0;
	float2 TexCoordScroll0;
	float3 ColorTint0 = 1;
	float3 ColorTintB0 = 1;

	[Srgb] Texture2D Color1;
	Texture2D Normal1;
	Texture2D Specular1;
	[Feature, ParameterKey( "ParallaxMapOn_1" )] bool Parallax1;
	float ParallaxStrength1 = 0.1;
	float TexCoordScale1 = 1;
	float TexCoordRotate1;
	float2 TexCoordOffset1;
	float2 TexCoordScroll1;
	float3 ColorTint1 = 1;
	float3 ColorTintB1 = 1;

	[Srgb] Texture2D Color2;
	Texture2D Normal2;
	Texture2D Specular2;
	[Feature, ParameterKey( "ParallaxMapOn_2" )] bool Parallax2;
	float ParallaxStrength2 = 0.1;
	float TexCoordScale2 = 1;
	float TexCoordRotate2;
	float2 TexCoordOffset2;
	float2 TexCoordScroll2;
	float3 ColorTint2 = 1;
	float3 ColorTintB2 = 1;

	[Srgb] Texture2D Color3;
	Texture2D Normal3;
	Texture2D Specular3;
	[Feature, ParameterKey( "ParallaxMapOn_3" )] bool Parallax3;
	float ParallaxStrength3 = 0.1;
	float TexCoordScale3 = 1;
	float TexCoordRotate3;
	float2 TexCoordOffset3;
	float2 TexCoordScroll3;
	float3 ColorTint3 = 1;
	float3 ColorTintB3 = 1;

	public void Vertex( inout WorldVertexInput v, inout Varyings paint )
	{
		paint.Tint = SrgbGammaToLinear( paint.Tint );
		paint.Softness = max( paint.Softness * 0.5, 0.0001 );
		if ( WorldspaceUvs )
		{
			float3 normal = abs( v.Normal );
			float dominant = max( normal.x, max( normal.y, normal.z ) );
			paint.Projection = float2( dominant - normal.y < 0.01, dominant - normal.z < 0.01 );
			paint.WorldUv = v.Position * float3( 1, -1, -1 ) / 128;
		}
	}

	float2 Rotate( float2 uv, float2 axis )
	{
		return float2( uv.x * axis.x - uv.y * axis.y, uv.x * axis.y + uv.y * axis.x );
	}

	float4 SamplePlane( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 uv, float2 dx, float2 dy, float2 axis, float2 offset )
	{
		return i.SampleGrad( texture, Rotate( uv - 0.5, axis ) + 0.5 + offset, Rotate( dx, axis ), Rotate( dy, axis ) );
	}

	struct LayerOffsets
	{
		float2 top;
		float2 sideX;
		float2 sideY;
	}

	LayerOffsets ProjectLayer( SurfaceInput<Varyings> i, float2 axis, float2 offset, int channel, float strength )
	{
		LayerOffsets layer;
		layer.top = layer.sideX = layer.sideY = offset;
		if ( strength == 0 ) return layer;

		float3 ray = -i.View * strength;
		if ( !WorldspaceUvs )
		{
			float height = SamplePlane( i, ParallaxMask, i.Uv, i.UvDdx, i.UvDdy, axis, offset )[channel];
			layer.top += Rotate( float2( dot( ray, i.TangentU ), dot( ray, i.TangentV ) ) * height, axis );
			return layer;
		}

		float3 uv = i.Varyings.WorldUv;
		float3 dx = i.VaryingsDdx.WorldUv;
		float3 dy = i.VaryingsDdy.WorldUv;
		float2 blend = saturate( i.Varyings.Projection * 2 );
		if ( blend.y > 0 )
		{
			float height = SamplePlane( i, ParallaxMask, uv.xy, dx.xy, dy.xy, axis, offset )[channel];
			layer.top += Rotate( float2( ray.x, -ray.y ) * height, axis );
		}
		if ( blend.y < 1 && blend.x < 1 )
		{
			float height = SamplePlane( i, ParallaxMask, float2( -uv.y, uv.z ), float2( -dx.y, dx.z ), float2( -dy.y, dy.z ), axis, offset )[channel];
			layer.sideX += Rotate( float2( ray.y, -ray.z ) * height, axis );
		}
		if ( blend.y < 1 && blend.x > 0 )
		{
			float height = SamplePlane( i, ParallaxMask, uv.xz, dx.xz, dy.xz, axis, offset )[channel];
			layer.sideY += Rotate( float2( ray.x, -ray.z ) * height, axis );
		}
		return layer;
	}

	float4 SampleLayer( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 axis, LayerOffsets offset )
	{
		if ( !WorldspaceUvs ) return SamplePlane( i, texture, i.Uv, i.UvDdx, i.UvDdy, axis, offset.top );
		float3 uv = i.Varyings.WorldUv;
		float3 dx = i.VaryingsDdx.WorldUv;
		float3 dy = i.VaryingsDdy.WorldUv;
		float2 blend = saturate( i.Varyings.Projection * 2 );
		if ( blend.y == 1 ) return SamplePlane( i, texture, uv.xy, dx.xy, dy.xy, axis, offset.top );
		float4 sides = SamplePlane( i, texture, float2( -uv.y, uv.z ), float2( -dx.y, dx.z ), float2( -dy.y, dy.z ), axis, offset.sideX );
		if ( blend.x > 0 ) sides = lerp( sides, SamplePlane( i, texture, uv.xz, dx.xz, dy.xz, axis, offset.sideY ), blend.x );
		return blend.y > 0 ? lerp( sides, SamplePlane( i, texture, uv.xy, dx.xy, dy.xy, axis, offset.top ), blend.y ) : sides;
	}

	float2 LayerAxis( float scale, float angle )
	{
		float sn, cs;
		sincos( radians( angle ), sn, cs );
		return float2( cs, sn ) * scale;
	}

	struct Layer
	{
		float4 color;
		float2 normal;
		float2 specular;
	}

	Layer ReadLayer( SurfaceInput<Varyings> i, int channel, float2 axis, LayerOffsets offset,
		MaterialTexture2D color, MaterialTexture2D normal, MaterialTexture2D specular, float3 tint, float3 tintB )
	{
		Layer layer;
		layer.color = SampleLayer( i, color, axis, offset );
		if ( HasTintMask ) tint = lerp( tintB, tint, SampleLayer( i, TintMasks, axis, offset )[channel] );
		layer.color.rgb *= tint;
		layer.normal = NormalMap ? SampleLayer( i, normal, axis, offset ).ag : 0;
		layer.specular = HasSpecular ? SampleLayer( i, specular, axis, offset ).rg : 0;
		return layer;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 axis0 = LayerAxis( TexCoordScale0, TexCoordRotate0 );
		LayerOffsets offset0 = ProjectLayer( i, axis0, TexCoordOffset0 + i.Time * TexCoordScroll0, 0, Parallax0 ? ParallaxStrength0 : 0 );
		Layer layer0 = ReadLayer( i, 0, axis0, offset0, Color0, Normal0, Specular0, ColorTint0, ColorTintB0 );
		float2 axis1 = LayerAxis( TexCoordScale1, TexCoordRotate1 );
		LayerOffsets offset1 = ProjectLayer( i, axis1, TexCoordOffset1 + i.Time * TexCoordScroll1, 1, Parallax1 ? ParallaxStrength1 : 0 );
		Layer layer1 = ReadLayer( i, 1, axis1, offset1, Color1, Normal1, Specular1, ColorTint1, ColorTintB1 );
		Layer layer2 = (Layer)0, layer3 = (Layer)0;
		if ( !TwoLayerBlend )
		{
			float2 axis2 = LayerAxis( TexCoordScale2, TexCoordRotate2 );
			LayerOffsets offset2 = ProjectLayer( i, axis2, TexCoordOffset2 + i.Time * TexCoordScroll2, 2, Parallax2 ? ParallaxStrength2 : 0 );
			layer2 = ReadLayer( i, 2, axis2, offset2, Color2, Normal2, Specular2, ColorTint2, ColorTintB2 );
			float2 axis3 = LayerAxis( TexCoordScale3, TexCoordRotate3 );
			LayerOffsets offset3 = ProjectLayer( i, axis3, TexCoordOffset3 + i.Time * TexCoordScroll3, 3, Parallax3 ? ParallaxStrength3 : 0 );
			layer3 = ReadLayer( i, 3, axis3, offset3, Color3, Normal3, Specular3, ColorTint3, ColorTintB3 );
		}

		float3 heights = float3( layer1.color.a, layer2.color.a, layer3.color.a );
		float3 weights = smoothstep( saturate( heights - i.Varyings.Softness ), saturate( heights + i.Varyings.Softness ), i.Varyings.Weights );
		if ( TwoLayerBlend ) weights.yz = 0;
		weights.y = min( weights.y, 1 - weights.x );
		weights.z = min( weights.z, 1 - weights.x - weights.y );
		float4 w = float4( 1 - dot( weights, float3( 1 ) ), weights );
		o.Albedo = ( layer0.color.rgb * w.x + layer1.color.rgb * w.y + layer2.color.rgb * w.z + layer3.color.rgb * w.w ) * i.Varyings.Tint * i.VertexTint.rgb;
		if ( NormalMap )
		{
			float2 packed = layer0.normal * w.x + layer1.normal * w.y + layer2.normal * w.z + layer3.normal * w.w;
			o.Normal = TransformNormal( ComputeNormalFromRGTexture( packed ), i.Normal, i.TangentU, i.TangentV );
		}
		o.Specular = HasSpecular;
		if ( HasSpecular )
		{
			float2 mask = layer0.specular * w.x + layer1.specular * w.y + layer2.specular * w.z + layer3.specular * w.w;
			o.SpecularScale = mask.r * SpecularIntensity;
			o.Emission = mask.g * o.Albedo;
		}
	}
};
