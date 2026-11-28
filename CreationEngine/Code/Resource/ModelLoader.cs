using System.Runtime.InteropServices;
using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds a model from the static geometry and collision of a NIF.
/// </summary>
public sealed partial class ModelLoader( BsaEntry entry ) : ResourceLoader<CreationMount>
{
	/// <summary>Skyrim has 64 units to a yard.</summary>
	const float Scale = 36f / 64f;

	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.Color] public Color32 Color;
	}

	protected override object Load()
	{
		var file = new NifFile( entry.Read() );
		var scene = new NifScene( file );
		var builder = Model.Builder.WithName( Path );
		var materials = new Dictionary<NifMaterial, Material>();

		foreach ( var shape in scene.Shapes )
		{
			if ( NifMaterial.Read( file, shape ) is not { } surface )
				continue;
			if ( !materials.TryGetValue( surface, out var material ) )
				materials[surface] = material = CreateMaterial( surface, $"{Path}_{materials.Count}" );

			var vertices = BuildVertices( shape, surface );
			var indices = shape.Indices;
			var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ) };
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Length, indices );
			builder.AddMesh( mesh );

			if ( surface.Blend == NifBlend.Opaque && !surface.IsEffect )
				builder.AddTraceMesh( vertices.Select( x => x.Position ).ToArray(), indices );
		}

		AddCollision( builder, scene.Collision );
		return builder.Create();
	}

	/// <summary>Skyrim faces +Y with +X to the right.</summary>
	static Vector3 ToDirection( Vector3 v ) => new( v.y, -v.x, v.z );
	static Vector3 ToPosition( Vector3 v ) => ToDirection( v ) * Scale;

	static Vertex[] BuildVertices( NifShape shape, NifMaterial surface )
	{
		bool hasColors = shape.Colors is not null && (surface.ShaderFlags2 & NifMaterial.Flags2.VertexColors) != 0;
		bool hasAlpha = shape.Colors is not null && (surface.ShaderFlags1 & NifMaterial.Flags1.VertexAlpha) != 0;

		var vertices = new Vertex[shape.Positions.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var color = shape.Colors?[i] ?? Color32.White;
			vertices[i] = new Vertex
			{
				Position = ToPosition( shape.Transform.Apply( shape.Positions[i] ) ),
				Normal = shape.Normals is { } normals ? ToDirection( shape.Transform.Rotate( normals[i] ) ).Normal : default,
				TexCoord = (shape.TexCoords?[i] ?? default) * surface.UvScale + surface.UvOffset,
				Color = new Color32( hasColors ? color.r : (byte)255, hasColors ? color.g : (byte)255, hasColors ? color.b : (byte)255, hasAlpha ? color.a : (byte)255 )
			};
		}

		if ( shape.Normals is null )
			ComputeNormals( vertices, shape.Indices );
		ComputeTangents( vertices, shape );
		return vertices;
	}

	static void ComputeNormals( Vertex[] vertices, int[] indices )
	{
		for ( int i = 0; i < indices.Length; i += 3 )
		{
			var origin = vertices[indices[i]].Position;
			var normal = Vector3.Cross( vertices[indices[i + 1]].Position - origin, vertices[indices[i + 2]].Position - origin );
			for ( int corner = 0; corner < 3; corner++ )
				vertices[indices[i + corner]].Normal += normal;
		}

		for ( int i = 0; i < vertices.Length; i++ )
			vertices[i].Normal = vertices[i].Normal.Normal;
	}

	static void ComputeTangents( Vertex[] vertices, NifShape shape )
	{
		var us = new Vector3[vertices.Length];
		var vs = new Vector3[vertices.Length];

		if ( shape.TangentsU is not null )
		{
			for ( int i = 0; i < vertices.Length; i++ )
			{
				us[i] = ToDirection( shape.Transform.Rotate( shape.TangentsU[i] ) );
				vs[i] = ToDirection( shape.Transform.Rotate( shape.TangentsV[i] ) );
			}
		}
		else
		{
			for ( int i = 0; i < shape.Indices.Length; i += 3 )
			{
				ref var a = ref vertices[shape.Indices[i]];
				ref var b = ref vertices[shape.Indices[i + 1]];
				ref var c = ref vertices[shape.Indices[i + 2]];
				var (edge1, edge2) = (b.Position - a.Position, c.Position - a.Position);
				var (uv1, uv2) = (b.TexCoord - a.TexCoord, c.TexCoord - a.TexCoord);
				float sign = uv1.x * uv2.y - uv1.y * uv2.x < 0 ? -1 : 1;
				for ( int corner = 0; corner < 3; corner++ )
				{
					us[shape.Indices[i + corner]] += (edge1 * uv2.y - edge2 * uv1.y) * sign;
					vs[shape.Indices[i + corner]] += (edge2 * uv1.x - edge1 * uv2.x) * sign;
				}
			}
		}

		for ( int i = 0; i < vertices.Length; i++ )
		{
			var normal = vertices[i].Normal;
			var tangent = (us[i] - normal * Vector3.Dot( normal, us[i] )).Normal;
			if ( tangent.IsNearlyZero() )
				tangent = Vector3.Cross( normal, MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;
			vertices[i].Tangent = new Vector4( tangent, Vector3.Dot( Vector3.Cross( normal, tangent ), vs[i] ) < 0 ? -1 : 1 );
		}
	}
}
