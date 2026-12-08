import sbox.surface.v1;

public struct EnvironmentCoordinates
{
	public float3 Reflection;
}

[Features( FeatureSet.Sbox )]
public struct TextureEnvironmentMap : ISurface
{
	public typealias Varyings = EnvironmentCoordinates;

	[Srgb] Texture2D Environment;
	[Srgb] TextureCube EnvironmentCube;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState CubeSampler;
	[Feature, Specialize] bool Cube;
	[Specialize] bool CameraSpace;

	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;
	[Color] float3 ColorTint = 1;
	float OpacityScale = 1;

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		// UE2 generates the reflection vector per vertex, then interpolates it across the triangle.
		values.Reflection = reflect( normalize( v.Position - v.Camera ), normalize( v.Normal ) );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 direction = i.Varyings.Reflection;
		if ( CameraSpace )
		{
			float4 view = mul( i.ProjectionToView, mul( i.WorldToProjection, float4( direction, 0 ) ) );
			direction = float3( view.xy, dot( direction, i.CameraDirection ) );
		}
		else direction.y = -direction.y;

		float3 reflected = Cube ? i.Sample( EnvironmentCube, direction, CubeSampler ).rgb : i.Sample( Environment, direction.xy ).rgb;
		o.Albedo = reflected * SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb;
		o.Opacity = OpacityScale * i.VertexTint.a;
	}
}
