// For what glows, fades or flows instead of being lit. The same material works for models, and for lines and trails, whose
// vertices are in world space. The engine's own lines set the attribute SamplerIndex to the sampler they use, and their texture
// coordinates go along them in y. A ribbon that the mount makes sets it to 0. Its texture coordinates go along it in x, and the
// second ones have how far a point is along it in x, from 0 at the front.
import sbox.surface.v1;
#include "sbox/engine.slangh"
#include "warframe_glow.slangh"

public struct FxVaryings
{
	public float4 Color : COLOR0;   // a mask on models, the colour on lines
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), Stream( Stream.SecondaryUv ), Translucent, Blend( BlendMode.Premultiplied ), NoDepthWrite]
public struct WarframeFx : ISurface
{
	typealias Varyings = FxVaryings;

	[Feature, TwoSided] bool RenderBackfaces;
	[Attribute( "SamplerIndex" )] int LineSampler = -1;   // only set for lines
	bool LineAlongY;            // the texture of a beam goes along it in y instead of x
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState ClampSampler;

	// Moves the vertices of models, in the axes of the engine
	int VertexEffect;           // 0 none, 1 scale, 2 move along the normal
	float VertexFade = 1;
	bool VertexUseGreen;
	float3 VertexFrom;
	float3 VertexTo = 1;

	[Srgb] Texture2D First;
	[Srgb] Texture2D Second;
	[Srgb] Texture2D Third;
	float4 FirstChannel;        // which channel holds the picture: all zero uses the colours as they are
	float4 SecondChannel;
	float4 ThirdChannel;
	float4 FirstUv = float4( 1, 1, 0, 0 );   // scale in xy and offset in zw
	float4 SecondUv = float4( 1, 1, 0, 0 );
	float4 ThirdUv = float4( 1, 1, 0, 0 );
	float4 Pan;                 // movement per second of the first and the second
	float4 PanThird;
	float TimeScale = 1;
	float CustomTime;
	int Combine;                // 0 only the first, 1 add, 2 multiply, 3 add two and multiply by the third, 4 add three
	float3 Strengths = 1;

	Texture2D Ripple;
	float4 RippleUv = float4( 0, 0, 1, 1 );  // movement in xy and scale in zw
	float4 RippleAmount;        // how far it moves the first and the second

	int ColorMode;              // 0 as the texture, 1 from low to high by brightness, 2 from a texture by brightness
	float3 LowColor;
	float3 HighColor = 1;
	[Srgb] Texture2D ColorRamp;
	float ColorRampY;
	float3 Tint = 1;
	float Brightness = 1;
	bool AlphaFromTexture;      // instead of from the brightness
	float AlphaScale = 1;
	float Cover;                // how much of the background it hides: 0 only adds light
	float Fade = 1;

	bool UseRedMask;
	float BlueThreshold = 1;
	int Fresnel;                // 0 none, 1 fades at the silhouette, 2 fades where it faces the camera
	float FresnelPower = 1;
	Texture2D FresnelRamp;      // shades it from the silhouette to the middle
	bool UseFresnelRamp;
	float3 FresnelRampParams = float3( 1, 0, 0 );   // scale, offset and least strength
	int SoftClip;               // 0 none, 1 fades close to what is behind it, 2 shows only there
	float2 SoftClipParams = float2( 1, 0 );         // hardness per metre, and bias
	float2 SoftClipGlow = float2( 0, 1 );           // how much light touching something adds, and how close it has to be
	float2 DistanceFade;        // metres from the camera where it starts to show, and where it shows fully
	float ClipThreshold;
	float2 SmoothThreshold = float2( -1, 0 );
	float2 EdgeFade;            // fades at the edges of the texture coordinates
	float2 FrontGlow = float2( 0, 1 );              // for trails: extra light at the front, and how fast it ends
	float LeadIn;               // for trails: the part of the length over which it fades in

	public float3 Displace( VertexSurfaceInput v )
	{
		if ( LineSampler >= 0 || VertexEffect == 0 ) return v.Position;
		float amount = VertexUseGreen ? v.MeshColor.g : 1;
		float3 change = lerp( VertexFrom, VertexTo, VertexFade );
		return VertexEffect == 2 ? v.Position + normalize( v.Normal ) * change * amount : v.Position * lerp( 1, change, amount );
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( LineSampler < 0 ) return;
		v.Position = v.ObjectPosition;
		v.Normal = v.ObjectNormal;
	}

	float4 Read( SurfaceInput<Varyings> i, MaterialTexture2D source, float4 channel, float2 uv )
	{
		float4 value = i.Sample( source, uv );
		return any( channel > 0 ) ? float4( dot( value, channel ).xxx, value.a ) : value;
	}

	float4 Picture( SurfaceInput<Varyings> i, float2 uv )
	{
		float time = i.Time * TimeScale + CustomTime;
		float2 ripple = 0;
		if ( any( RippleAmount != 0 ) ) ripple = i.Sample( Ripple, uv * RippleUv.zw + frac( RippleUv.xy * time ) ).rg * 2 - 1;

		float4 color = Read( i, First, FirstChannel, uv * FirstUv.xy + FirstUv.zw + frac( Pan.xy * time ) + ripple * RippleAmount.xy ) * Strengths.x;
		if ( Combine == 0 ) return color;

		float4 second = Read( i, Second, SecondChannel, uv * SecondUv.xy + SecondUv.zw + frac( Pan.zw * time ) + ripple * RippleAmount.zw ) * Strengths.y;
		if ( Combine == 2 ) return color * second;
		color += second;
		if ( Combine == 1 ) return color;

		float4 third = Read( i, Third, ThirdChannel, uv * ThirdUv.xy + ThirdUv.zw + frac( PanThird.xy * time ) ) * Strengths.z;
		return Combine == 4 ? color + third : color * third;
	}

	float FresnelMask( SurfaceInput<Varyings> i )
	{
		float facing = abs( dot( normalize( i.Normal ), i.View ) );
		float mask = 1;
		if ( Fresnel != 0 )
		{
			float fresnel = pow( max( facing, 0.0001 ), FresnelPower );
			mask = Fresnel == 2 ? 1 - fresnel : fresnel;
		}
		if ( UseFresnelRamp )
			mask *= saturate( i.Sample( FresnelRamp, float2( facing * FresnelRampParams.x + FresnelRampParams.y, 0.5 ), ClampSampler ).r + FresnelRampParams.z );
		return mask;
	}

	// How far it is in front of what is behind it, from 0 where they touch to 1.
	float Softness( SurfaceInput<Varyings> i )
	{
#if ( PROGRAM == VFX_PROGRAM_PS )
		// Nothing is behind it in the sky, where there is no position.
		if ( Depth::GetNormalized( i.ScreenPosition.xy ) <= 0.0000001 ) return 1;
#endif
		float behind = dot( i.ScenePosition - i.Position, -i.View ) / InchesPerMeter;
		return saturate( (behind - SoftClipParams.y) * SoftClipParams.x );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		bool isLine = LineSampler >= 0;
		bool isEngineLine = LineSampler > 0;
		float2 uv = isEngineLine ? i.Uv.yx : i.Uv;
		float along = isEngineLine ? uv.x : i.Uv2.x;
		if ( isLine && LineAlongY ) uv = uv.yx;

		// The colours of the vertices are masks. Lines have none.
		float4 vertexMask = isLine ? 1 : i.Varyings.Color;
		float4 vertexColor = isLine ? float4( SrgbGammaToLinear( i.Varyings.Color.rgb ), i.Varyings.Color.a ) : i.VertexTint;

		float4 color = Picture( i, uv );
		float mask = Fade * vertexColor.a;
		if ( UseRedMask ) mask *= vertexMask.r;
		if ( vertexMask.b > BlueThreshold + 0.004 ) mask = 0;
		if ( Fresnel != 0 || UseFresnelRamp ) mask *= FresnelMask( i );

		if ( SoftClip != 0 )
		{
			float soft = Softness( i );
			float glow = SoftClipGlow.x * pow( 1 - soft, max( SoftClipGlow.y, 0.01 ) );
			// The glow is where the rest fades, so it makes up for that.
			mask *= max( SoftClip == 2 ? 1 - soft : soft, saturate( glow ) );
			color.rgb += glow;
		}
		if ( DistanceFade.y > DistanceFade.x )
			mask *= saturate( (distance( i.Position, i.Camera ) / InchesPerMeter - DistanceFade.x) / (DistanceFade.y - DistanceFade.x) );

		float2 edge = saturate( 4 * uv * (1 - uv) );
		mask *= lerp( 1, edge.x, EdgeFade.x ) * lerp( 1, edge.y, EdgeFade.y );
		if ( LeadIn > 0 ) mask *= saturate( along / LeadIn );

		float brightness = max( color.r, max( color.g, color.b ) );
		if ( brightness < ClipThreshold ) mask = 0;
		mask *= smoothstep( SmoothThreshold.x, SmoothThreshold.y, brightness );

		// Without a texture's own alpha, dark parts let the background through.
		float amount = AlphaFromTexture ? saturate( color.a ) : brightness;
		float3 light = color.rgb;
		if ( ColorMode == 2 ) light = i.Sample( ColorRamp, float2( saturate( brightness ), ColorRampY ), ClampSampler ).rgb * amount;
		else if ( ColorMode == 1 ) light = lerp( LowColor, HighColor, saturate( brightness ) ) * amount;
		else if ( AlphaFromTexture ) light *= amount;
		light *= Tint * Brightness * (1 + FrontGlow.x * pow( saturate( 1 - along ), FrontGlow.y ));

		o.Unlit = true;
		o.Albedo = 0;
		o.Emission = light * vertexColor.rgb * mask;
		o.Opacity = saturate( amount * AlphaScale ) * mask * Cover;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return ShadeGlow( lighting, o );
	}
}
