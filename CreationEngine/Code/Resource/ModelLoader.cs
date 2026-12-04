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

	/// <summary>A surface as it is in this model.</summary>
	protected virtual SurfaceMaterial Customize( SurfaceMaterial surface ) => surface;

	/// <summary>What the model is made of.</summary>
	protected virtual NifScene ReadScene( NifFile file ) => new( file );

	/// <summary>What a surface is made of, which has to be kept.</summary>
	protected internal virtual Material MaterialFor( SurfaceMaterial surface ) => Host.MaterialFor( surface );

	/// <summary>
	/// A part of the model that has a surface of its own.
	/// </summary>
	internal sealed class Shape
	{
		public required SurfaceMaterial Surface { get; init; }
		public required Vertex[] Vertices { get; init; }
		public required int[] Indices { get; init; }
		public required BBox Bounds { get; init; }
	}

	internal sealed record Contents( IReadOnlyList<Shape> Shapes, NifCollision Collision );

	/// <summary>The body group of what's solid, in models that aren't all so.</summary>
	const string SolidGroup = "Solid";

	/// <summary>The body group of water, in models that aren't all so. It comes after what's solid.</summary>
	const string WaterGroup = "Water";

	const int MaxLods = 8;

	/// <summary>Which body groups of models are to be seen once what's solid is drawn by other means.</summary>
	internal const ulong WithoutSolid = ~1UL;

	volatile WeakReference<Contents> prepared;

	/// <summary>How many indices each mesh has, once it's loaded.</summary>
	internal IReadOnlyList<int> IndexCounts { get; private set; } = [];

	/// <summary>How many meshes are solid, once it's loaded.</summary>
	internal int SolidCount { get; private set; }

	/// <summary>The body groups of water, once it's loaded, or 0 if there's none or nothing else.</summary>
	internal ulong WaterGroups { get; private set; }

	/// <summary>
	/// What the model is made out of, which can be read on any thread. It's read again if nothing has kept it.
	/// </summary>
	internal Contents Read()
	{
		if ( prepared is not { } weak || !weak.TryGetTarget( out var contents ) )
			prepared = new WeakReference<Contents>( contents = ReadContents() );
		return contents;
	}

	/// <summary>
	/// Read it ahead of time, which can be done on any thread. Gives back the surfaces it has.
	/// </summary>
	/// <param name="kept">What has to be kept for that to be of any use.</param>
	/// <param name="needsContents">Whether what it's made out of is needed even if the model is loaded.</param>
	internal IEnumerable<SurfaceMaterial> Prepare( ICollection<object> kept, bool needsContents )
	{
		if ( Loaded is { } model )
		{
			kept.Add( model );
			if ( !needsContents )
				return [];
		}

		var contents = Read();
		kept.Add( contents );
		return contents.Shapes.Select( x => x.Surface );
	}

	Contents ReadContents()
	{
		var file = Host.OpenNif( entry );
		var scene = ReadScene( file );
		var shapes = new List<Shape>();
		foreach ( var shape in scene.Shapes )
		{
			if ( file.Format.ReadMaterial( file, shape ) is not { } surface || !Includes( shape, surface ) )
				continue;
			surface = Customize( surface );

			var vertices = BuildVertices( Host.Units, shape, surface, UsesVertexAlpha( surface ) );
			shapes.Add( new Shape { Surface = surface, Vertices = vertices, Indices = shape.Indices, Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ) } );
		}
		return new Contents( shapes, scene.Collision );
	}

	protected override Model Create()
	{
		var contents = Read();
		IndexCounts = contents.Shapes.Select( x => x.Indices.Length ).ToArray();
		SolidCount = contents.Shapes.Count( x => x.Surface.IsSolid );
		bool isMixed = SolidCount > 0 && SolidCount < contents.Shapes.Count;
		int waterCount = contents.Shapes.Count( x => x.Surface.IsWater );
		bool hasWater = waterCount > 0 && waterCount < contents.Shapes.Count;
		WaterGroups = !hasWater ? 0 : isMixed ? 2UL : 1UL;

		var builder = Model.Builder.WithName( Path );
		var materials = new List<Material>();
		// Body groups are numbered by the order they're added in.
		IEnumerable<Shape> shapes = hasWater ? contents.Shapes.OrderBy( x => x.Surface.IsSolid ? 0 : x.Surface.IsWater ? 1 : 2 ) : contents.Shapes;
		foreach ( var shape in shapes )
		{
			var (surface, vertices, indices) = (shape.Surface, shape.Vertices, shape.Indices);
			var material = MaterialFor( surface );
			materials.Add( material );
			var mesh = new Mesh( material ) { Bounds = shape.Bounds };
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Length, indices );
			if ( isMixed && surface.IsSolid || hasWater && surface.IsWater )
			{
				// Those in groups are only seen at the level they're added to, unlike others.
				for ( int lod = 0; lod < MaxLods; lod++ )
					builder.AddMesh( mesh, lod, surface.IsSolid ? SolidGroup : WaterGroup, 0 );
			}
			else
			{
				builder.AddMesh( mesh );
			}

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
		if ( shape.ReflectionNormals is not null )
			SetReflectionNormals( vertices, shape );
		return vertices;
	}

	/// <summary>
	/// Vertex colors are where to find these, in the space of each vertex so that they move along with it.
	/// </summary>
	static void SetReflectionNormals( Vertex[] vertices, NifShape shape )
	{
		for ( int i = 0; i < vertices.Length; i++ )
		{
			ref var vertex = ref vertices[i];
			var tangent = new Vector3( vertex.Tangent.x, vertex.Tangent.y, vertex.Tangent.z );
			var normal = Units.ToDirection( shape.Transform.Rotate( shape.ReflectionNormals[i] ) ).Normal;
			vertex.Color = new Color32(
				Encode( Vector3.Dot( normal, tangent ) ),
				Encode( Vector3.Dot( normal, Vector3.Cross( vertex.Normal, tangent ) * vertex.Tangent.w ) ),
				Encode( Vector3.Dot( normal, vertex.Normal ) ),
				vertex.Color.a );
		}

		static byte Encode( float value ) => (byte)Math.Clamp( MathF.Round( (value + 1) / 2 * 255 ), 0, 255 );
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
