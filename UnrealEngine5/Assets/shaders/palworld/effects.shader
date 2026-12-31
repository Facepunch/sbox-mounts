import sbox.surface.v1;

[Translucent, Blend( BlendMode.Alpha )]
public struct PalworldEffect : ISurface
{
	[Feature, TwoSided] bool RenderBackfaces;
	[TextureAttribute( "RepresentativeTexture" )] Texture2D Main;
	Texture2D Noise;
	Texture2D Distortion;
	Texture2D Dissolve;
	int Effect;
	float2 MainScale;
	float2 MainSpeed;
	float2 NoiseScale;
	float2 NoiseSpeed;
	float2 DistortionScale;
	float2 DistortionSpeed;
	float2 DistortionAmount;
	float2 MaskScale;
	float3 Color1;
	float3 Color2;
	float3 Color3;
	float3 RimColor;
	float RimPower;
	float MidPoint;
	float2 Range;
	float2 Alpha;
	float RootAlpha;
	float RootColor;
	float TimeScale;
	float StepSize;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float time = i.Time * TimeScale;
		float2 uv = i.Uv * MainScale + time * MainSpeed;
		float2 noiseUV = i.Uv * NoiseScale + time * NoiseSpeed;
		float2 dx = i.UvDdx, dy = i.UvDdy;
		float noise = i.SampleGrad( Noise, noiseUV, dx * NoiseScale, dy * NoiseScale ).r;
		float rim = pow( 1 - saturate( dot( i.View, i.Normal ) ), RimPower );
		float alpha;
		float3 color;
		if ( Effect == 5 ) // Aurora
		{
			float gradient = i.Sample( Dissolve, uv ).r;
			alpha = i.Sample( Main, uv ).r;
			color = lerp( 1, Color1, gradient ) * noise;
		}
		else if ( Effect == 4 ) // Waterfall
		{
			float main = i.SampleGrad( Main, uv, dx * MainScale, dy * MainScale ).r;
			alpha = smoothstep( Alpha.x, Alpha.y, main + noise );
			color = lerp( Color1, Color2, noise ) * lerp( Range.x, Range.y, main );
		}
		else if ( Effect == 2 ) // Twinkle
		{
			float pulse = sin( noise * 6.283185 + time );
			alpha = smoothstep( 1 - StepSize, 1, pulse ) * noise;
			color = Color1;
		}
		else if ( Effect == 3 ) // Two scrolling layers and a separate dissolve mask
		{
			float2 duv = i.Uv * DistortionScale + time * DistortionSpeed;
			float2 warp = i.SampleGrad( Distortion, duv, dx * DistortionScale, dy * DistortionScale ).rg - 0.5;
			float mask = i.SampleGrad( Dissolve, i.Uv * MaskScale, dx * MaskScale, dy * MaskScale ).r;
			float main = i.SampleGrad( Main, uv + warp * DistortionAmount, dx * MainScale, dy * MainScale ).r;
			color = (main * Color1 + noise * Color2) * mask;
			alpha = saturate( (main + noise) * mask );
		}
		else
		{
			float main = i.SampleGrad( Main, uv + (noise - 0.5) * DistortionAmount, dx * MainScale, dy * MainScale ).r;
			if ( Effect == 1 ) // Dream
			{
				alpha = main;
				color = main * Color1 + rim * RimColor;
			}
			else
			{
				float root = saturate( i.Uv.y );
				float heat = saturate( (main - Range.x) / max( Range.y - Range.x, 0.001 ) + root * RootColor );
				color = lerp( Color3, Color2, saturate( heat / MidPoint ) );
				color = lerp( color, Color1, saturate( (heat - MidPoint) / (1 - MidPoint) ) );
				color += rim * RimColor;
				alpha = smoothstep( Alpha.x, Alpha.y, main * root + root * RootAlpha );
			}
		}
		o.Albedo = 0;
		o.Emission = color * i.VertexTint.rgb;
		o.Opacity = alpha * i.VertexTint.a;
		o.Unlit = true;
	}
}
