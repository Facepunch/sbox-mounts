using System.Runtime.InteropServices;
using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds a model from the static geometry and collision of a NIF.
/// </summary>
public partial class ModelLoader( ArchiveEntry entry ) : WeakLoader<Model>
{
	[StructLayout( LayoutKind.Sequential )]
	internal struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.Color] public Color32 Color;
	}

	/// <summary>Whether a shape is part of the model.</summary>
	protected virtual bool Includes( NifShape shape, SurfaceMaterial surface ) => !surface.IsInvisible;

	/// <summary>What the model is made of.</summary>
	protected virtual NifScene ReadScene( NifFile file ) => new( file );

	/// <summary>What a surface is made of.</summary>
	protected virtual Material MaterialFor( SurfaceMaterial surface ) => Host.MaterialFor( surface );

	sealed record Contents( IReadOnlyList<(SurfaceMaterial Surface, Vertex[] Vertices, int[] Indices)> Shapes, NifCollision Collision );

	volatile WeakReference<Contents> prepared;

	/// <summary>How many indices each mesh has, once it's loaded.</summary>
	internal IReadOnlyList<int> IndexCounts { get; private set; } = [];

	/// <summary>
	/// Read it ahead of time, which can be done on any thread. Gives back the surfaces it has.
	/// </summary>
	/// <param name="kept">What has to be kept for that to be of any use.</param>
	internal IEnumerable<SurfaceMaterial> Prepare( ICollection<object> kept )
	{
		if ( Loaded is { } model )
		{
			kept.Add( model );
			return [];
		}

		if ( prepared is not { } weak || !weak.TryGetTarget( out var contents ) )
			prepared = new WeakReference<Contents>( contents = ReadContents() );
		kept.Add( contents );
		return contents.Shapes.Select( x => x.Surface );
	}

	Contents ReadContents()
	{
		var file = Host.OpenNif( entry );
		var scene = ReadScene( file );
		var shapes = new List<(SurfaceMaterial, Vertex[], int[])>();
		foreach ( var shape in scene.Shapes )
		{
			if ( file.Format.ReadMaterial( file, shape ) is { } surface && Includes( shape, surface ) )
				shapes.Add( (surface, BuildVertices( Host.Units, shape, surface, UsesVertexAlpha( surface ) ), shape.Indices) );
		}
		return new Contents( shapes, scene.Collision );
	}

	protected override Model Create()
	{
		var contents = prepared is { } weak && weak.TryGetTarget( out var read ) ? read : ReadContents();
		prepared = null;
		IndexCounts = contents.Shapes.Select( x => x.Indices.Length ).ToArray();

		var builder = Model.Builder.WithName( Path );
		var materials = new List<Material>();
		foreach ( var (surface, vertices, indices) in contents.Shapes )
		{
			var material = MaterialFor( surface );
			materials.Add( material );
			var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ) };
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Length, indices );
			builder.AddMesh( mesh );

			if ( surface.IsSolid )
				builder.AddTraceMesh( vertices.Select( x => x.Position ).ToArray(), indices );
		}

		AddCollision( builder, contents.Collision );
		var model = builder.Create();
		Dependencies.Keep( model, materials );
		return model;
	}

	/// <summary>Whether a surface's material makes use of the alpha of its vertices.</summary>
	protected virtual bool UsesVertexAlpha( SurfaceMaterial surface ) => surface.HasVertexAlpha;

	internal static Vertex[] BuildVertices( Units units, NifShape shape, SurfaceMaterial surface ) => BuildVertices( units, shape, surface, surface.HasVertexAlpha );

	static Vertex[] BuildVertices( Units units, NifShape shape, SurfaceMaterial surface, bool usesAlpha )
	{
		bool hasColors = shape.Colors is not null && surface.HasVertexColors;
		bool hasAlpha = shape.Colors is not null && usesAlpha;

		var (uvScale, uvOffset) = surface.MovesTexCoords ? (Vector2.One, Vector2.Zero) : (surface.UvScale, surface.UvOffset);

		var vertices = new Vertex[shape.Positions.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var color = shape.Colors?[i] ?? Color32.White;
			vertices[i] = new Vertex
			{
				Position = units.ToPosition( shape.Transform.Apply( shape.Positions[i] ) ),
				Normal = shape.Normals is { } normals ? Units.ToDirection( shape.Transform.Rotate( normals[i] ) ).Normal : default,
				TexCoord = (shape.TexCoords?[i] ?? default) * uvScale + uvOffset,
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
				us[i] = Units.ToDirection( shape.Transform.Rotate( shape.TangentsU[i] ) );
				vs[i] = Units.ToDirection( shape.Transform.Rotate( shape.TangentsV[i] ) );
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
