using System;
using System.Text;

namespace Quake;

internal sealed partial class AliasModel( string game, string file, Vector3? partPoint = null ) : ResourceLoader<GameMount>
{
	internal bool Rotates => (Effects & 8) != 0;
	internal int Effects { get; private set; }
	internal byte[] Palette => Host.GetPalette( game );
	private struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	protected override object Load()
	{
		using var reader = new BinaryReader( Host.GetFileStream( game, file ) );
		if ( reader.ReadInt32() != 0x4F504449 || reader.ReadInt32() != 6 )
			throw new InvalidDataException( $"Invalid Quake model {file}" );

		Vector3 ReadVector() => new( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
		var scale = ReadVector();
		var origin = ReadVector();
		reader.BaseStream.Position += 16;
		int skins = reader.ReadInt32(), width = reader.ReadInt32(), height = reader.ReadInt32();
		int points = reader.ReadInt32(), triangles = reader.ReadInt32(), frames = reader.ReadInt32();
		reader.ReadInt32(); // Sync type
		Effects = reader.ReadInt32();
		reader.ReadSingle(); // Model size
		if ( skins < 1 || width < 1 || height < 1 || points < 1 || triangles < 1 || frames < 1 ||
			(long)width * height * skins > reader.BaseStream.Length || 12L * points + 16L * triangles > reader.BaseStream.Length )
			throw new InvalidDataException( $"Invalid Quake model dimensions in {file}" );

		var materials = new Material[skins];
		var modelPath = Host.AssetPath( game, file, "vmdl" );
		for ( int i = 0; i < skins; i++ )
		{
			SkipSkin( reader, checked(width * height), reader.BaseStream.Length );
			string path = $"{modelPath}/{i}.vmat";
			materials[i] = Material.Load( path );
			if ( materials[i] is not { IsError: false } ) throw new InvalidDataException( $"Missing Quake model skin {path}" );
		}

		var uv = new Vector2[points];
		var seam = new bool[points];
		for ( int i = 0; i < points; i++ )
		{
			seam[i] = reader.ReadInt32() != 0;
			uv[i] = new( (reader.ReadInt32() + 0.5f) / width, (reader.ReadInt32() + 0.5f) / height );
		}

		var indices = new int[checked(triangles * 3)];
		var trace = new int[indices.Length];
		var corners = new Dictionary<(int Point, bool Back), int>();
		for ( int i = 0; i < indices.Length; i += 3 )
		{
			bool back = reader.ReadInt32() == 0;
			for ( int j = 2; j >= 0; j-- )
			{
				int point = reader.ReadInt32();
				if ( (uint)point >= points ) throw new InvalidDataException( "Invalid model triangle" );
				var key = (point, back && seam[point]);
				if ( !corners.TryGetValue( key, out var index ) ) corners.Add( key, index = corners.Count );
				indices[i + j] = index;
				trace[i + j] = point;
			}
		}

		var mesh = new Mesh( materials[0] );
		var vertices = new Vertex[corners.Count];
		var source = new int[corners.Count];
		foreach ( var ((point, back), i) in corners )
		{
			source[i] = point;
			vertices[i].Uv = uv[point] + (back ? new Vector2( 0.5f, 0 ) : Vector2.Zero);
			vertices[i].Bones = default;
			vertices[i].Weights = new( 255, 0, 0, 0 );
		}

		Span<byte> frameName = stackalloc byte[16];
		var bytes = new byte[checked(points * 4)];
		var bind = new Vector3[points];
		var deltas = new MorphDelta[vertices.Length];
		var poses = new List<Pose>();
		var bounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };
		for ( int frame = 0; frame < frames; frame++ )
		{
			float[] ends = null;
			if ( reader.ReadInt32() != 0 )
			{
				int count = reader.ReadInt32();
				reader.BaseStream.Position += 8;
				if ( count < 1 || (long)count * (bytes.Length + 28L) > reader.BaseStream.Length - reader.BaseStream.Position )
					throw new InvalidDataException( "Invalid frame group" );
				ends = new float[count];
				for ( int i = 0; i < count; i++ ) ends[i] = reader.ReadSingle();
			}
			for ( int sub = 0; sub < (ends?.Length ?? 1); sub++ )
			{
				reader.BaseStream.Position += 8;
				reader.BaseStream.ReadExactly( frameName );
				int end = frameName.IndexOf( (byte)0 );
				var name = Encoding.ASCII.GetString( end < 0 ? frameName : frameName[..end] );
				reader.BaseStream.ReadExactly( bytes );
				bool first = poses.Count == 0;
				for ( int i = 0; i < vertices.Length; i++ )
				{
					int p = source[i] * 4;
					var position = origin + new Vector3( bytes[p], bytes[p + 1], bytes[p + 2] ) * scale;
					int normalIndex = bytes[p + 3];
					if ( normalIndex >= Anorms.Values.Length ) throw new InvalidDataException( "Invalid model normal" );
					var normal = Anorms.Values[normalIndex];
					bounds = bounds.AddPoint( position );
					if ( first )
					{
						bind[source[i]] = vertices[i].Position = position;
						vertices[i].Normal = normal;
					}
					else deltas[i] = new( i, position - vertices[i].Position, normal - vertices[i].Normal );
				}

				if ( first )
				{
					if ( partPoint is { } point )
						return BuildPart( mesh, vertices, indices, source, bind, point );
					mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
					mesh.CreateIndexBuffer( indices.Length, indices );
				}
				else mesh.AddMorph( Channel( poses.Count ), deltas );
				var duration = ends is null ? 0.1f : ends[sub] - (sub == 0 ? 0 : ends[sub - 1]);
				if ( !float.IsFinite( duration ) || duration <= 0 ) throw new InvalidDataException( "Invalid frame interval" );
				poses.Add( new( name, duration, frame ) );
			}
		}

		mesh.Bounds = bounds;
		var builder = Model.Builder.WithName( Path ).AddMesh( mesh ).AddTraceMesh( bind, trace );
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, bounds );
		if ( skins > 1 )
			for ( int i = 0; i < skins; i++ ) builder.AddMaterialGroup( $"Skin {i}" ).AddMaterials( [materials[i]] );
		animation = poses.ToArray();
		return builder.Create();
	}

	private Model BuildPart( Mesh mesh, Vertex[] vertices, int[] indices, int[] source, Vector3[] positions, Vector3 point )
	{
		var roots = Enumerable.Range( 0, positions.Length ).ToArray();
		int Root( int i )
		{
			while ( roots[i] != i ) i = roots[i] = roots[roots[i]];
			return i;
		}
		for ( int i = 0; i < indices.Length; i += 3 )
		{
			var root = Root( source[indices[i]] );
			roots[Root( source[indices[i + 1]] )] = root;
			roots[Root( source[indices[i + 2]] )] = root;
		}
		var island = Root( Enumerable.Range( 0, positions.Length ).MinBy( i => positions[i].DistanceSquared( point ) ) );
		var part = indices.Where( i => Root( source[i] ) == island ).ToArray();
		var bounds = new BBox( vertices[part[0]].Position );
		foreach ( int i in part ) bounds = bounds.AddPoint( vertices[i].Position );
		mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( part.Length, part );
		mesh.Bounds = bounds;
		return Model.Builder.WithName( Path ).AddMesh( mesh ).Create();
	}

}
