import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct SourcePbr : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;

	[Opacity, Srgb, Input( Inputs.SourceColor, "Material", 10, 10 ), Suffix( Inputs.SourceColor, "_color" ), InputDefault( Inputs.SourceColor, 1, 1, 1, 1 ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGBA, Inputs.SourceColor )] Texture2D Color;
	[Input( Inputs.SourceNormal, "Material", 10, 20 ), InputSpace( Inputs.SourceNormal, ColorSpace.Linear ), Suffix( Inputs.SourceNormal, "_normal" ), InputDefault( Inputs.SourceNormal, 0.5, 0.5, 1 ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGB, Inputs.SourceNormal )] Texture2D Normal;
	[Input( Inputs.SourceMrao, "Material", 10, 30 ), InputSpace( Inputs.SourceMrao, ColorSpace.Linear ), Suffix( Inputs.SourceMrao, "_mrao" ), InputDefault( Inputs.SourceMrao, 0, 0.5, 1 ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGB, Inputs.SourceMrao )] Texture2D Mrao;
	[Srgb, Input( Inputs.SourceEmission, "Material", 10, 40 ), InputSpace( Inputs.SourceEmission, ColorSpace.Srgb ), Suffix( Inputs.SourceEmission, "_emission" ), InputDefault( Inputs.SourceEmission, 0, 0, 0 ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGB, Inputs.SourceEmission )] Texture2D Emission;

	float SourceAlphaTestReference = 0.5;
	float SourceHasNormal;
	float SourceNormalXY;
	float SourceHasMrao;
	float SourceHasEmission;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		o.Albedo = color.rgb * i.VertexTint.rgb;
		o.Opacity = color.a;
		o.AlphaTestReference = SourceAlphaTestReference;

		if ( SourceHasNormal > 0 )
		{
			float3 texel = i.Sample( Normal, i.Uv ).rgb;
			float3 normal = SourceNormalXY > 0 ? ComputeNormalFromRGTexture( texel.xy ) : texel * 2 - 1;
			o.Normal = TransformNormal( normal, i.Normal, i.TangentU, i.TangentV );
		}

		float3 mrao = SourceHasMrao > 0 ? i.Sample( Mrao, i.Uv ).rgb : float3( 0, 0.5, 1 );
		o.Metalness = mrao.r;
		o.Roughness = mrao.g;
		o.AmbientOcclusion = mrao.b;
		if ( SourceHasEmission > 0 )
			o.Emission = i.Sample( Emission, i.Uv ).rgb;
	}
}
