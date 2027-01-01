// Cruelty Squad's fish (Materials/fish_material.tres): coloured by their vertices, with no texture, and lit by the level's
// sun alone (ambient_light_disabled), which CrueltySquadLevelAnimator passes in: what's turned away from it is black.
import sbox.surface.v1;

public struct CrueltySquadVertexColorVaryings
{
	public float4 Paint : COLOR0;
}

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Stream( Stream.Color ), TwoSided]
public struct CrueltySquadVertexColor : ISurface
{
	typealias Varyings = CrueltySquadVertexColorVaryings;

	[Attribute( "CsqSun" )] float3 CsqSun = float3( 1, 1, 1 );        // linear
	[Attribute( "CsqSunDir" )] float3 CsqSunDir = float3( 0, 0, 1 );   // towards it

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Albedo = i.Varyings.Paint.rgb * CsqSun * saturate( dot( i.Normal, CsqSunDir ) );
		o.Unlit = true;
	}
}
