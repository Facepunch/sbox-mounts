namespace DungeonKeeper2;

/// <summary>The part of a model drawn with one material, in world units and axes.</summary>
sealed record KmfSurface( KmfMaterial Material, KmfSprite Sprite, SimpleVertex[] Vertices, int[] Indices );

static class KmfGeometry
{
	/// <summary>
	/// The game's space to ours. Both are right handed, the game with y forward and z down, so this
	/// is a rotation and keeps models the way round they were made.
	/// </summary>
	public static Vector3 Position( Vector3 position ) => Direction( position ) * GameMount.TileSize;

	public static Vector3 Direction( Vector3 direction ) => new( direction.y, direction.x, -direction.z );

	/// <summary>A model's surfaces on its first frame. Surfaces the game never draws are left out.</summary>
	public static List<KmfSurface> Build( KmfFile kmf, Vector3 offset = default )
	{
		var surfaces = new List<KmfSurface>( kmf.Sprites.Length );

		foreach ( var sprite in kmf.Sprites )
		{
			if ( sprite.Triangles.Length < 3 || sprite.Material < 0 || sprite.Material >= kmf.Materials.Length )
				continue;

			var material = kmf.Materials[sprite.Material];
			if ( material.Flags.HasFlag( KmfMaterialFlags.Invisible ) )
				continue;

			var vertices = new SimpleVertex[sprite.Vertices.Length];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var vertex = sprite.Vertices[i];
				vertices[i] = new SimpleVertex( Position( kmf.GetPosition( vertex.Position, 0 ) ) + offset, Direction( vertex.Normal ), Vector3.Zero, vertex.TexCoord );
			}

			// The game winds its triangles clockwise
			var indices = new int[sprite.Triangles.Length];
			for ( int i = 0; i + 2 < indices.Length; i += 3 )
			{
				indices[i] = sprite.Triangles[i + 2];
				indices[i + 1] = sprite.Triangles[i + 1];
				indices[i + 2] = sprite.Triangles[i];
			}

			surfaces.Add( new KmfSurface( material, sprite, vertices, indices ) );
		}

		return surfaces;
	}

	/// <summary>How far a surface's vertices have moved from the first frame on a later one.</summary>
	public static MorphDelta[] BuildMorph( KmfFile kmf, KmfSurface surface, int frame )
	{
		var deltas = new List<MorphDelta>();

		for ( int i = 0; i < surface.Vertices.Length; i++ )
		{
			int position = surface.Sprite.Vertices[i].Position;
			var delta = Position( kmf.GetPosition( position, frame ) - kmf.GetPosition( position, 0 ) );

			if ( delta.LengthSquared > 0.0001f )
				deltas.Add( new MorphDelta( i, delta, Vector3.Zero ) );
		}

		return deltas.ToArray();
	}
}

/// <summary>
/// A model from the mesh archive. An animated one becomes a model with a morph for each frame after
/// its first, which <see cref="KeeperVertexAnimation"/> plays back: the game animates vertices, it has
/// no skeletons.
/// </summary>
sealed class ModelLoader( string name ) : ResourceLoader<GameMount>
{
	static readonly MorphDelta[] NoMovement = [new( 0, Vector3.Zero, Vector3.Zero )];

	protected override object Load()
	{
		var kmf = Host.ReadModel( name ) ?? throw new FileNotFoundException( $"No model named '{name}'" );

		var builder = Model.Builder.WithName( Path );
		var tracePositions = new List<Vector3>();
		var traceIndices = new List<int>();

		if ( kmf.Type == KmfType.Group )
		{
			// A group places other models. Pieces that are missing or groups themselves are skipped.
			foreach ( var element in kmf.Elements )
			{
				var part = Host.ReadModel( element.Name );
				if ( part is not null && part.Type != KmfType.Group )
					AddMeshes( builder, part, KmfGeometry.Position( element.Position ), tracePositions, traceIndices );
			}
		}
		else
		{
			AddMeshes( builder, kmf, Vector3.Zero, tracePositions, traceIndices );
		}

		if ( traceIndices.Count == 0 )
			return null;

		// A box is enough to stand a prop on the floor, and flat pieces have no volume for a hull
		var bounds = BBox.FromPoints( tracePositions );
		builder.AddCollisionBox( Vector3.Max( bounds.Size * 0.5f, Vector3.One ), bounds.Center );
		builder.AddTraceMesh( tracePositions, traceIndices );

		return builder.Create();
	}

	void AddMeshes( ModelBuilder builder, KmfFile kmf, Vector3 offset, List<Vector3> tracePositions, List<int> traceIndices )
	{
		foreach ( var surface in KmfGeometry.Build( kmf, offset ) )
		{
			var mesh = new Mesh( Host.GetMaterial( surface.Material ) );
			mesh.CreateVertexBuffer( surface.Vertices.Length, surface.Vertices );
			mesh.CreateIndexBuffer( surface.Indices.Length, surface.Indices );
			mesh.Bounds = BBox.FromPoints( surface.Vertices.Select( x => x.position ) );

			for ( int frame = 1; frame < kmf.FrameCount; frame++ )
			{
				// Every frame gets a morph, moving or not, so the model's morphs count its frames
				var deltas = KmfGeometry.BuildMorph( kmf, surface, frame );
				mesh.AddMorph( KeeperVertexAnimation.MorphName( frame ), deltas.Length > 0 ? deltas : NoMovement );
			}

			builder.AddMesh( mesh );

			int first = tracePositions.Count;
			tracePositions.AddRange( surface.Vertices.Select( x => x.position ) );
			traceIndices.AddRange( surface.Indices.Select( x => x + first ) );
		}
	}
}
