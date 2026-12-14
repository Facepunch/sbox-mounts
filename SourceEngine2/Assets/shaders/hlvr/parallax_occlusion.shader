import sbox.surface.v1;

public struct ParallaxVaryings
{
	public float2 Ray;
}

[VertexLayout( VertexLayout.Common ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct ParallaxOcclusion : ISurface
{
	typealias Varyings = ParallaxVaryings;
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D Height;
	float HeightMapScale;
	int LODThreshold = 4;
	int MinSamples = 8;
	int MaxSamples = 32;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;

	public void Vertex( inout WorldVertexInput v, inout Varyings output )
	{
		float3 view = normalize( v.Camera - v.Position );
		float2 tangent = float2( dot( view, v.TangentU ), dot( view, v.TangentV ) );
		output.Ray = tangent * ( length( tangent ) * HeightMapScale / max( dot( view, v.Normal ), 1e-5 ) );
	}

	float2 TraceHeight( SurfaceInput<Varyings> i, float2 uv, float2 dx, float2 dy )
	{
		uint width, height;
		Color.Get().GetDimensions( width, height );
		float2 dimensions = float2( width, height );
		float2 footprint = (dx * dx + dy * dy) * dimensions * dimensions;
		float lod = 0.5 * log2( max( 1.0, max( footprint.x, footprint.y ) ) );
		if ( lod > LODThreshold || HeightMapScale == 0 ) return uv;

		int samples = max( 1, int( lerp( float( MaxSamples ), float( MinSamples ), saturate( dot( i.CameraDirection, i.Normal ) ) ) ) );
		float step = rcp( float( samples ) );
		float2 ray = i.Varyings.Ray;
		float depth = 1, previousHeight = 1, sampled = 0;
		float2 cursor = uv;
		for ( int n = 0; n < samples; n++ )
		{
			sampled = i.SampleGrad( Height, cursor, dx, dy ).r;
			if ( sampled > depth ) break;
			previousHeight = sampled;
			cursor -= ray * step;
			depth -= step;
		}
		float currentGap = depth - sampled;
		float previousGap = depth + step - previousHeight;
		float crossing = previousGap == currentGap ? 0 : depth - step * currentGap / (previousGap - currentGap);
		return uv - ray * (1 - crossing) * ( lod > LODThreshold - 1 ? 1 - frac( lod ) : 1 );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float2 uv = TraceHeight( i, i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed, dx, dy );
		float4 color = i.SampleGrad( Color, uv, dx, dy );
		float3 normal = i.SampleGrad( Normal, uv, dx, dy ).rgb;
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = color.a;
		o.AmbientOcclusion = i.SampleGrad( AmbientOcclusion, uv, dx, dy ).r;
	}
}
