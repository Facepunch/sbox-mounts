import sbox.surface.v1;

public struct XenPaint
{
	public float4 Weight : TEXCOORD4;
	public float4 Width : TEXCOORD5;
	public float3 Projection;
	public float2 DetailUv;
	public float3 GlowCenter : TEXCOORD6;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.VertexPaintTint ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "translucent", "Translucent" ), ShaderFlagOf( "alphatest", "AlphaTest" )]
public struct XenFoliage : ISurface
{
	typealias Varyings = XenPaint;

	[Feature] bool Blend;
	[Srgb] Texture2D ColorB;
	Texture2D NormalB;
	Texture2D BlendMask;
	float BlendUVScale = 1;
	float TriplanarScale = 64;
	float MetalnessB;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D MaskParameters;
	Texture2D SelfIllumFlowWaveform;

	[Feature] bool DetailTexture;
	Texture2D Detail;
	Texture2D NormalDetail;
	Texture2D DetailMask;
	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float DetailNormalStrength = 1;

	[Feature] bool MetalnessTexture;
	[Feature] bool XenGlow;
	Texture2D XenGlowMask;
	[Color] float3 XenGlowColor = float3( 0.1, 0.2, 0.5 );
	float XenGlowRadius = 24;
	float XenGlowPower = 1;
	float XenGlowUserBrightness;

	[Feature] bool SelfIllum;
	[Feature, ParameterKey( "SelfIllumCustomFlowTimer" )] bool UseCustomFlowTimer;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Color] float3 ColorTint = 1;
	[Color] float3 SelfIllumTint = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float SelfIllumBrightness;
	float SelfIllumOverallScale = 1;
	float SelfIllumFlowAmount;
	float SelfIllumFlowFrequency = 1;
	float SelfIllumFlowSpeed;
	float SelfIllumCustomFlowTimer;
	float AmbientOcclusionDirectDiffuse = 1;
	float AmbientOcclusionDirectSpecular = 1;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;

	public void Vertex( inout WorldVertexInput v, inout XenPaint paint )
	{
		// Combined map geometry carries each original prop origin in TEXCOORD6.
		if ( XenGlow ) paint.GlowCenter += v.ObjectOrigin - v.Camera;
		if ( DetailTexture )
		{
			float s, c;
			sincos( radians( DetailTexCoordRotation ), s, c );
			float2 uv = v.Uv * TexCoordScale + TexCoordOffset - 0.5;
			paint.DetailUv = mul( float2x2( c, -s, s, c ), uv ) * DetailTexCoordScale + 0.5 + DetailTexCoordOffset;
		}
		if ( Blend )
		{
			paint.Width.x = max( paint.Width.x * 0.5, 0.1 );
			paint.Projection = v.Position / TriplanarScale;
		}
	}

	static float2 PlaneUv( float3 p, int axis )
	{
		return axis == 0 ? -p.yz : axis == 1 ? p.xz : p.xy;
	}

	static float3 UnpackHemiOctahedron( float2 packed )
	{
		float2 xy = float2( packed.x + packed.y - 1.00392163, packed.x - packed.y );
		return normalize( float3( xy, 1 - abs( xy.x ) - abs( xy.y ) ) );
	}

	public void Evaluate( SurfaceInput<XenPaint> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float4 color = i.Sample( Color, uv );
		float3 normal = i.Sample( Normal, uv ).rgb;
		float4 masks = i.Sample( MaskParameters, uv );

		o.Albedo = color.rgb * i.VertexTint.rgb * SrgbGammaToLinear( ColorTint );
		float3 tangentNormal = UnpackHemiOctahedron( normal.rg );
		float fade = saturate( (256 - i.ViewDistance) / 32 );
		if ( DetailTexture && fade > 0 )
		{
			float amount = i.Sample( DetailMask, uv ).r * fade;
			float2 detailUv = i.Varyings.DetailUv, dx = i.VaryingsDdx.DetailUv, dy = i.VaryingsDdy.DetailUv;
			float3 detail = i.SampleGrad( Detail, detailUv, dx, dy ).rgb * (254.0 / 255.0);
			float3 baseGamma = pow( o.Albedo, 1.0 / 2.2 );
			float3 overlay = lerp( 1 - 2 * (1 - baseGamma) * (1 - detail), 2 * baseGamma * detail, step( baseGamma, 0.5 ) );
			o.Albedo = lerp( o.Albedo, pow( overlay, 2.2 ), amount );

			float3 bump = UnpackHemiOctahedron( i.SampleGrad( NormalDetail, detailUv, dx, dy ).rg );
			bump = lerp( float3( 0, 0, 1 ), bump, amount * DetailNormalStrength );
			tangentNormal = float3( tangentNormal.xy + bump.xy * tangentNormal.z, tangentNormal.z ) * bump.z;
		}
		o.Normal = TransformNormal( tangentNormal, i.Normal, i.TangentU, i.TangentV );
		o.Roughness = normal.b;
		o.Metalness = MetalnessTexture ? color.a : 0;
		o.AmbientOcclusion = masks.a;
		o.AmbientOcclusionDirectDiffuse = AmbientOcclusionDirectDiffuse;
		o.AmbientOcclusionDirectSpecular = AmbientOcclusionDirectSpecular;
		o.Opacity = i.VertexTint.a * ( AlphaTest || Translucent ? color.a : 1 );
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;

		float weight = 0;
		if ( Blend )
		{
			float mask = i.SampleGrad( BlendMask, uv * BlendUVScale, i.UvDdx * BlendUVScale, i.UvDdy * BlendUVScale ).r;
			float width = i.Varyings.Width.x;
			weight = smoothstep( saturate( mask - width ), saturate( mask + width ), i.Varyings.Weight.x );
		}
		if ( weight > 0 )
		{
			float3 axes = pow( abs( i.Normal ), 16 );
			axes /= dot( axes, 1.0.xxx );
			float3 albedo = 0, perturbation = 0;
			float roughness = 0;
			for ( int axis = 0; axis < 3; ++axis )
			{
				if ( axes[axis] == 0 ) continue;
				float2 plane = PlaneUv( i.Varyings.Projection, axis );
				float2 dx = PlaneUv( i.VaryingsDdx.Projection, axis );
				float2 dy = PlaneUv( i.VaryingsDdy.Projection, axis );
				albedo += axes[axis] * i.SampleGrad( ColorB, plane, dx, dy ).rgb;
				float3 packed = i.SampleGrad( NormalB, plane, dx, dy ).rgb;
				float3 n = UnpackHemiOctahedron( packed.rg );
				// Each projected plane contributes only its tangent perturbation.
				float3 offset = axis == 0 ? float3( -n.x, 0, n.y ) : axis == 1 ? float3( n.x, 0, -n.y ) : float3( n.x, -n.y, 0 );
				perturbation += axes[axis] * offset;
				roughness += axes[axis] * packed.b;
			}
			o.Albedo = lerp( o.Albedo, albedo, weight );
			o.Normal = normalize( lerp( o.Normal, i.Normal + perturbation, weight ) );
			o.Roughness = lerp( o.Roughness, roughness, weight );
			o.Metalness = lerp( o.Metalness, MetalnessB, weight );
		}

		if ( SelfIllum )
		{
			float time = UseCustomFlowTimer ? SelfIllumCustomFlowTimer : i.Time;
			float phase = time * SelfIllumFlowSpeed + masks.b * exp2( SelfIllumFlowFrequency );
			float wave = i.Sample( SelfIllumFlowWaveform, float2( phase, 0 ) ).r;
			float intensity = SelfIllumOverallScale * exp2( SelfIllumBrightness ) * lerp( 1, wave, SelfIllumFlowAmount );
			o.Emission = SrgbGammaToLinear( SelfIllumTint ) * i.VertexTint.rgb * ( masks.r * intensity * (1 - weight) );
		}
		if ( XenGlow && XenGlowUserBrightness > 0 && XenGlowPower > 0 && XenGlowRadius > 0 && weight < 1 )
		{
			float3 center = i.Varyings.GlowCenter;
			float3 offset = center - i.View * dot( center, i.View );
			float falloff = 1 - dot( offset, offset ) / (XenGlowRadius * XenGlowRadius);
			if ( falloff > 0 )
			{
				// The retail beam uses the sixteenth power of the sphere's normalized half-chord.
				float pulse = 0.15 + 0.05 * sin( i.Time * 2 );
				float intensity = pow( falloff, 8 ) * pulse * XenGlowPower * XenGlowUserBrightness;
				o.Emission += i.Sample( XenGlowMask, uv ).rgb * SrgbGammaToLinear( XenGlowColor ) * (intensity * (1 - weight));
			}
		}
	}
}
