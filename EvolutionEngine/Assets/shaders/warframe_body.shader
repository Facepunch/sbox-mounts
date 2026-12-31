// A glow or a layer over a whole character, such as fire, frost or poison. It is drawn a little outside of the character's own
// model. The pictures come from the front and the side, in the pose that the model was made in, so they work for any model and
// stay on it.
import sbox.surface.v1;
#include "warframe_glow.slangh"

public struct BodyVaryings
{
	public float3 Pose;         // where it is in the pose the model was made in, in metres
	public float3 Outward;      // away from the middle of the body, which says from which side the picture comes
}

[VertexLayout( VertexLayout.Standard ), Translucent, Blend( BlendMode.Premultiplied ), NoDepthWrite]
public struct WarframeBody : ISurface
{
	typealias Varyings = BodyVaryings;

	[Srgb] Texture2D First;
	[Srgb] Texture2D Second;
	bool UseSecond;
	float4 Scale = 1;           // how often each repeats per metre, in xy and zw
	float4 Pan;                 // how far each moves per second
	float Contrast = 1;         // makes thin lines of a soft picture

	float3 LowColor;            // the colours of dark, middle and bright parts
	float3 Tint = 0.5;
	float3 HighColor = 1;
	float Brightness = 1;
	float Cover;                // how much of the character it hides where the picture is bright: 0 only adds light
	int Fresnel;                // 0 none, 1 fades at the silhouette, 2 is only there
	float FresnelPower = 1;
	float Fade = 1;
	float Offset = 0.15;        // how far outside of the model it is, in inches

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		values.Pose = v.ObjectPosition / InchesPerMeter;
		values.Outward = normalize( float3( v.ObjectPosition.xy, 0 ) + 0.0001 );
		v.Position += normalize( v.Normal ) * Offset;
	}

	float Picture( SurfaceInput<Varyings> i, MaterialTexture2D source, float2 side, float2 scale, float2 pan )
	{
		float2 move = frac( pan * i.Time );
		float3 fromSide = i.Sample( source, i.Varyings.Pose.yz * scale + move ).rgb;
		float3 fromFront = i.Sample( source, i.Varyings.Pose.xz * scale + move ).rgb;
		return dot( fromSide * side.x + fromFront * side.y, 1.0 / 3 );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 side = abs( i.Varyings.Outward.xy );
		side /= side.x + side.y + 0.0001;

		float value = Picture( i, First, side, Scale.xy, Pan.xy );
		if ( UseSecond ) value += Picture( i, Second, side, Scale.zw, Pan.zw );
		value = pow( saturate( value ), Contrast );

		float mask = Fade * i.VertexTint.a;
		if ( Fresnel != 0 )
		{
			float facing = saturate( abs( dot( normalize( i.Normal ), i.View ) ) );
			mask *= pow( Fresnel == 2 ? 1 - facing : facing, max( FresnelPower, 0.01 ) );
		}

		float3 color = value < 0.5 ? lerp( LowColor, Tint, value * 2 ) : lerp( Tint, HighColor, value * 2 - 1 );
		o.Unlit = true;
		o.Albedo = 0;
		o.Emission = color * Brightness * mask;
		o.Opacity = saturate( value * 2 ) * mask * Cover;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return ShadeGlow( lighting, o );
	}
}
