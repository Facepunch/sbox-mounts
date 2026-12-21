import sbox.surface.v1;

static float3 membraneWrapColor;
static float4 membraneWrapParameters;

public struct LayerPaint
{
	public float4 Blend : TEXCOORD4;
	public float4 Edge : TEXCOORD5;
	public float4 Color : COLOR0;
	public float3 GlowCenter : TEXCOORD6;
	public float3 ProjectionOffset;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.VertexPaintTint ), StreamWhen( Stream.Color, XenFoliage ),
	ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct SimpleBlendToTriplanar : ISurface
{
	typealias Varyings = LayerPaint;

	[Srgb] Texture2D ColorA;
	[Srgb] Texture2D ColorB;
	Texture2D NormalA;
	Texture2D NormalB;
	Texture2D Mask;
	Texture2D TriplanarMask;
	Texture2D EmissiveMask;
	Texture2D HandInteractionGlow;
	[Attribute( "D_XEN_EXCITED" )] bool g_bXenExcited;
	[Attribute( "XenExcitation" )] float g_flXenExcitation;
	[Attribute( "XenDepression" )] float g_flXenDepression;
	bool RespondsToXenExcitation = true;
	[Color] float3 XenHandGlowColor = float3( 0.2, 0.6, 1 );
	float XenHandGlowStrength = 1;
	[Feature] bool XenFoliage;
	float XenMovementScale = 1;
	float3 XenWorldSpaceMotionScale = 1;
	[Color] float3 XenGlowColor;
	float XenGlowPower = 1;
	float DiffuseWrap = 1;
	float DiffuseExponent = 1;
	[Color] float3 DiffuseWrapColor = float3( 1, 0.5, 0.3 );
	float XenGlowRadius = 24;
	float XenGlowUserBrightness;
	[Feature] bool MaskUsesTriplanarBlending;
	float TriplanarScale = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float MetalnessA;
	float MetalnessB;
	float FadeExponent = 1;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout LayerPaint paint )
	{
		if ( XenFoliage )
		{
			paint.GlowCenter += v.ObjectOrigin - v.Camera;
			float slow = sin( dot( v.Position, float3( 0.31, 0.23, 0.13 ) ) + v.Time );
			float fast = sin( dot( v.Position, float3( 0.51, 0.93, 0.73 ) ) + v.Time * 16 );
			// The membrane moves its projected texture coordinates while its silhouette stays fixed.
			float movement = XenMovementScale;
			if ( g_bXenExcited && RespondsToXenExcitation ) movement += 0.2 * saturate( g_flXenExcitation );
			paint.ProjectionOffset = v.Normal * XenWorldSpaceMotionScale * movement
				* (0.75 + 0.25 * slow + 0.00625 * fast) * (4 * saturate( 6 * paint.Color.r ));
		}
		paint.Edge.x = max( 0.5 * paint.Edge.x, 0.1 );
	}

	void Project( SurfaceInput<LayerPaint> i, float2 uv, float2 dx, float2 dy, float weight, float3 axisU, float3 axisV,
		inout float4 color, inout float3 normal, inout float roughness, inout float mask, inout float glowMask )
	{
		if ( weight <= 0 ) return;
		color += weight * i.SampleGrad( ColorB, uv, dx, dy );
		float4 packed = i.SampleGrad( NormalB, uv, dx, dy );
		float2 xy = float2( packed.r + packed.g - 256.0 / 255.0, packed.r - packed.g );
		float3 detail = normalize( float3( xy, 1.0 - abs( xy.x ) - abs( xy.y ) ) );
		normal += weight * ( detail.x * axisU + detail.y * axisV );
		roughness += weight * packed.b;
		if ( XenFoliage && XenGlowUserBrightness > 0 )
			glowMask += weight * i.SampleGrad( EmissiveMask, uv, dx, dy ).a;
		if ( MaskUsesTriplanarBlending || XenFoliage )
			mask += weight * i.SampleGrad( TriplanarMask, uv, dx, dy ).r;
	}

	public void Evaluate( SurfaceInput<LayerPaint> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float3 pos = (i.Position + ( XenFoliage ? i.Varyings.ProjectionOffset : 0 )) / TriplanarScale;
		float3 px = ddx( i.PositionFromOrigin ) / TriplanarScale, py = ddy( i.PositionFromOrigin ) / TriplanarScale;
		if ( XenFoliage )
		{
			px += i.VaryingsDdx.ProjectionOffset / TriplanarScale;
			py += i.VaryingsDdy.ProjectionOffset / TriplanarScale;
		}
		float3 weights = pow( abs( i.Normal ), 16.0 );
		weights /= dot( weights, float3( 1, 1, 1 ) );

		float4 projectedColor = 0;
		float3 projectedNormal = i.Normal;
		float projectedRoughness = 0;
		float glowMask = 0;
		float mask = MaskUsesTriplanarBlending || XenFoliage ? 0 : i.SampleGrad( Mask, uv, dx, dy ).r;
		Project( i, -pos.yz, -px.yz, -py.yz, weights.x, float3( -1, 0, 0 ), float3( 0, 0, 1 ), projectedColor, projectedNormal, projectedRoughness, mask, glowMask );
		Project( i, pos.xz, px.xz, py.xz, weights.y, float3( 1, 0, 0 ), float3( 0, 0, -1 ), projectedColor, projectedNormal, projectedRoughness, mask, glowMask );
		Project( i, pos.xy, px.xy, py.xy, weights.z, float3( 1, 0, 0 ), float3( 0, -1, 0 ), projectedColor, projectedNormal, projectedRoughness, mask, glowMask );

		float edge = i.Varyings.Edge.x;
		float blend = smoothstep( saturate( mask - edge ), saturate( mask + edge ), i.Varyings.Blend.x );
		float4 color = lerp( i.SampleGrad( ColorA, uv, dx, dy ), projectedColor, blend );
		float4 normal = i.SampleGrad( NormalA, uv, dx, dy );
		o.Albedo = color.rgb;
		o.AmbientOcclusion = color.a;
		o.Normal = normalize( lerp( i.NormalFromHemiOctahedron( normal.rg ), normalize( projectedNormal ), blend ) );
		o.Roughness = lerp( normal.b, projectedRoughness, blend );
		o.Metalness = lerp( MetalnessA, MetalnessB, blend );
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Fog = FogEnabled;
		if ( XenFoliage )
		{
			float scale = rcp( 1 + DiffuseWrap );
			membraneWrapParameters = float4( DiffuseWrap, DiffuseExponent, scale, (1 + DiffuseExponent) * 0.5 * scale );
			membraneWrapColor = (1 - blend) * DiffuseWrapColor * o.Albedo * (1 - o.Metalness);
		}
		if ( XenFoliage && ( g_bXenExcited || ( XenGlowUserBrightness > 0 && XenGlowRadius > 0 ) ) )
		{
			float3 center = i.Varyings.GlowCenter;
			float3 offset = center - i.View * dot( center, i.View );
			float distanceSquared = dot( offset, offset );
			float excitation = RespondsToXenExcitation ? saturate( g_flXenExcitation ) : 0;
			if ( XenGlowUserBrightness > 0 && XenGlowRadius > 0 )
			{
				float falloff = saturate( 1 - distanceSquared / (XenGlowRadius * XenGlowRadius) );
				float pulse = 0.15 + 0.05 * sin( i.Time * 2 );
				float baseMask = i.SampleGrad( EmissiveMask, uv, dx, dy ).g;
				if ( g_bXenExcited ) baseMask *= 30 * (1 + excitation);
				float emission = lerp( baseMask, glowMask, blend );
				o.Emission = SrgbGammaToLinear( XenGlowColor ) * (emission * pow( falloff, 8 ) * pulse * XenGlowPower * XenGlowUserBrightness);
			}
			if ( g_bXenExcited && RespondsToXenExcitation )
			{
				float3 origin = center + i.Camera;
				float seed = frac( origin.x + origin.y );
				if ( seed > 0.99 ) seed = 0;
				float depression = 2 * saturate( g_flXenDepression ) - seed;
				float band = smoothstep( 0.60, 0.82, depression ) * (1 - smoothstep( 0.80, 0.83, depression ));
				float amount = lerp( 2 * seed * band, 1, excitation );
				float mask = i.SampleGrad( HandInteractionGlow, uv, dx, dy ).r;
				float facing = pow( saturate( dot( i.View, i.Normal ) ), 8 );
				float pulse = 0.5 + 0.05 * sin( distanceSquared * 0.005 + i.Time * 22 );
				float3 tint = normalize( SrgbGammaToLinear( XenHandGlowColor ) * XenHandGlowStrength + 0.01 );
				o.Emission += tint * (0.15 * amount * mask * facing * pulse);
			}
		}
	}

	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		if ( !XenFoliage ) return 0;
		float cosine = dot( o.Normal, light.Direction );
		float4 wrap = membraneWrapParameters;
		float wrapped = pow( max( 0, (cosine + wrap.x) * wrap.z ), wrap.y ) * wrap.w;
		return membraneWrapColor * (wrapped - saturate( cosine )) * light.Color * (light.Attenuation * light.Visibility);
	}
}
