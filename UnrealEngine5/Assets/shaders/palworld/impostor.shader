import sbox.surface.v1;

public struct AtlasFrame
{
	public float2 UV;
	public float3 Forward;
	public float3 Right;
}

// Pal's octahedral impostors store the proxy in the XY plane around the bake pivot.
public struct PalworldImpostor : ISurface
{
	typealias Varyings = AtlasFrame;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D LinearColor;
	bool UseLinearColor;
	Texture2D Normal;
	float3 Pivot;
	float Size;
	float Frames;
	float3 Tint;
	float Roughness;
	float AlphaTestReference;

	public void Vertex( inout WorldVertexInput v, inout AtlasFrame frame )
	{
		// Recover the instance axes before replacing the proxy's tangent frame.
		float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
		float3x3 basis = mul( transpose( float3x3( v.ObjectTangent.xyz, bitangent, v.ObjectNormal ) ),
			float3x3( v.TangentU, v.TangentV, v.Normal ) );
		frame.Forward = basis[0];
		frame.Right = basis[1];
		float scale = length( v.Position - v.ObjectOrigin ) / max( length( v.ObjectPosition ), 0.001 );
		float3 center = v.ObjectOrigin + mul( Pivot, basis ) * scale;
		float3 view = normalize( v.Camera - center );
		float3 right = normalize( cross( basis[2], view ) + basis[1] * 0.00001 );
		float3 up = cross( view, right );
		float2 local = v.Uv * (10 * Frames);
		v.Position = center + (right * (local.x - 0.5) + up * (0.5 - local.y)) * Size * scale;
		v.Normal = view;
		v.TangentU = right;
		v.TangentV = -up;

		float3 n = mul( basis, view ) * float3( 1, -1, 1 ) / dot( abs( view ), 1.0.xxx );
		float2 oct = n.z >= 0 ? n.xy : (1 - abs( n.yx )) * sign( n.xy );
		float2 cell = round( (oct * 0.5 + 0.5) * (Frames - 1) );
		frame.UV = (cell + local) / Frames;
	}

	public void Evaluate( SurfaceInput<AtlasFrame> i, inout SurfaceOutput o )
	{
		float4 color = UseLinearColor ? i.SampleGrad( LinearColor, i.Varyings.UV, i.VaryingsDdx.UV, i.VaryingsDdy.UV )
			: i.SampleGrad( Color, i.Varyings.UV, i.VaryingsDdx.UV, i.VaryingsDdy.UV );
		float3 n = i.SampleGrad( Normal, i.Varyings.UV, i.VaryingsDdx.UV, i.VaryingsDdy.UV ).rgb * 2 - 1;
		o.Albedo = color.rgb * Tint * i.VertexTint.rgb;
		float3 up = cross( i.Varyings.Forward, i.Varyings.Right );
		o.Normal = normalize( n.x * i.Varyings.Forward - n.y * i.Varyings.Right + n.z * up );
		o.Roughness = Roughness;
		o.Opacity = color.a * i.VertexTint.a;
		o.AlphaTestReference = AlphaTestReference;
	}
}
