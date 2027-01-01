import sbox.surface.v1;

// Unreal's default material also covers primitives and empty mesh slots without usable UVs.
public struct GridCoordinates
{
	public float3 Position;
}

public struct UnrealGrid : ISurface
{
	typealias Varyings = GridCoordinates;
	[TextureAttribute( "RepresentativeTexture" )] Texture2D Grid;
	Texture2D Normal;

	public void Vertex( inout WorldVertexInput v, inout GridCoordinates grid )
	{
		// One texture tile contains two one-metre squares per axis.
		grid.Position = v.Position * (2.54 / 200.0);
	}

	public void Evaluate( SurfaceInput<GridCoordinates> i, inout SurfaceOutput o )
	{
		float3 n = abs( i.FaceNormal );
		float3 u = n.x > max( n.y, n.z ) ? float3( 0, 1, 0 ) : float3( 1, 0, 0 );
		float3 v = n.z >= max( n.x, n.y ) ? float3( 0, 1, 0 ) : float3( 0, 0, 1 );
		float2x3 axes = float2x3( u, v );
		float2 uv = mul( axes, i.Varyings.Position );
		float2 dx = mul( axes, i.VaryingsDdx.Position );
		float2 dy = mul( axes, i.VaryingsDdy.Position );
		float4 grid = i.SampleGrad( Grid, uv, dx, dy );
		float2 slope = i.SampleGrad( Normal, uv * 2, dx * 2, dy * 2 ).rg * 2 - 1;
		o.Normal = normalize( i.Normal + slope.x * u + slope.y * v );
		o.Albedo = lerp( 0.18, 0.4, grid.g ) * grid.a * i.VertexTint.rgb;
		o.Roughness = grid.r;
	}
}
