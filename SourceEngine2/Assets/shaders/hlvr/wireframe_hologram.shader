import sbox.surface.v1;

public struct HologramVaryings
{
	public float Rim;
	public float Fade;
}

[VertexLayout( VertexLayout.Common ), Translucent, NoDepthWrite, Blend( BlendMode.Additive ),
	ShaderFlag( "NoZPrepass" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct WireframeHologram : ISurface
{
	typealias Varyings = HologramVaryings;
	[Feature] bool DoNotCastShadows;
	float3 HologramColor = float3( 0.4, 0.7, 1 );
	float FresnelExponent = 5;
	float FadeStartDistance = 45;
	float FadeEndDistance = 90;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		float3 toCamera = v.Camera - v.Position;
		float distanceToCamera = length( toCamera );
		float facing = dot( v.Normal, toCamera / max( distanceToCamera, 0.00001 ) );
		values.Rim = pow( 1 - saturate( facing ), FresnelExponent );
		float range = FadeEndDistance - FadeStartDistance;
		values.Fade = range == 0 ? float( distanceToCamera < FadeStartDistance ) : 1 - saturate( ( distanceToCamera - FadeStartDistance ) / range );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Albedo = HologramColor * i.Varyings.Rim * i.Varyings.Fade;
		o.Unlit = true;
		o.Additive = true;
		o.Opacity = 0.2;
		o.Fog = FogEnabled;
	}
}
