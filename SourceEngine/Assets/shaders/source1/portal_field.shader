import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), TwoSided, Translucent, Blend( BlendMode.Additive ), NoDepthWrite]
public struct PortalField : ISurface
{
	[Srgb] Texture2D Pattern;
	[Srgb] Texture2D Detail;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState Tile;
	[Attribute( "Length" )] float Length;
	[Attribute( "Reverse" )] bool Reverse;
	bool Funnel;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Unlit = true;
		o.Additive = true;
		o.Fog = false;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		float along = i.Uv.x * Length;
		float across = i.Uv.y;
		if ( Funnel )
		{
			float x = along / 256.0 - i.Time * (Reverse ? -1.1 : 1.1);
			float phase = across * 3.0 - x;
			float spiral = pow( saturate( 0.5 + 0.5 * cos( phase * 6.283185 ) ), 18 );
			float grain = Pattern.Sample( Tile, float2( x, across ) ).r;
			float mist = Detail.Sample( Tile, float2( x * 0.7, phase ) ).r;
			float3 tint = Reverse ? float3( 1, 0.32, 0.04 ) : float3( 0.07, 0.39, 1 );
			return float4( tint * (0.065 + 0.26 * grain + 0.25 * mist + 0.36 * spiral), 1 );
		}

		float2 uv = float2( across, along / 128.0 );
		float3 light = Pattern.Sample( Tile, uv ).rgb;
		float noise = Detail.Sample( Tile, uv + float2( 0, -i.Time * 0.4 ) ).r;
		float rim = 1.0 - smoothstep( 0.0, 0.045, min( across, 1.0 - across ) );
		return float4( light * (0.6 + noise) + float3( 0.1, 0.62, 1 ) * (0.22 + rim), 1 );
#else
		return 0;
#endif
	}
}
