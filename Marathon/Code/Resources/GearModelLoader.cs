using Marathon.Formats;

namespace Marathon;

/// <summary>
/// Builds an s&amp;box model from a gear model tag (weapons, attachments and other gear).
/// The solid geometry at the highest detail is kept, with its markings and glass; see GearModel.Part.
/// </summary>
internal sealed class GearModelLoader( uint tagHash ) : ResourceLoader<MarathonMount>
{
	/// <summary>Tiger works in metres, s&amp;box in inches.</summary>
	const float Scale = 39.37f;

	/// <summary>Markings lie exactly on the surface below; this keeps them from flickering.</summary>
	internal const float MarkingLift = 0.04f;

	protected override object Load()
	{
		var mount = Host;
		var model = GearModel.Read( mount.ReadTag( tagHash ) );
		var builder = Model.Builder.WithName( Path );
		var materials = new Dictionary<(uint Hash, int Paint), Material>();
		var owned = mount.OwnedMaterials( tagHash );
		mount.PrepareModels( (tagHash, 0, 0, null) );
		var solid = new List<Vector3>();

		foreach ( var mesh in model.Meshes )
		{
			var vb0Header = mount.ReadTag( mesh.VertexBuffers[0] );
			if ( vb0Header is null || BufferHeader.VertexStride( vb0Header ) != 24 )
			{
				Log.Warning( $"Marathon: {Path}: unsupported vertex stream 0" );
				continue;
			}

			var vb0 = mount.ReadTagData( mesh.VertexBuffers[0] );
			var uvHeader = mesh.VertexBuffers[1] != 0xFFFFFFFF ? mount.ReadTag( mesh.VertexBuffers[1] ) : null;
			var uvs = uvHeader is not null && BufferHeader.VertexStride( uvHeader ) == 4 ? mount.ReadTagData( mesh.VertexBuffers[1] ) : null;

			var ibHeader = mount.ReadTag( mesh.IndexBuffer );
			var ib = mount.ReadTagData( mesh.IndexBuffer );
			bool wide = BufferHeader.Is32Bit( ibHeader );

			var all = ReadVertices( model, vb0, uvs );
			int vertexCount = all.Length;
			var remap = new int[vertexCount];

			foreach ( var part in mesh.Parts )
			{
				if ( !part.IsDrawn && !part.IsOverlay ) continue;
				var hash = owned.Of( part );
				foreach ( var (paint, triangles) in mount.ByPaint( hash, part.IsOverlay, Triangles( ib, wide, part ), i => i < vertexCount ? all[i].TexCoord : default ) )
				{
					if ( triangles.Count == 0 ) continue;
					if ( !materials.TryGetValue( (hash, paint), out var material ) )
						materials[(hash, paint)] = material = mount.Material( hash, part.IsOverlay, paint );
					if ( material is null ) continue;

					// Pull out only the vertices this part uses.
					Array.Fill( remap, -1 );
					var vertices = new List<GearVertex>();
					var positions = new List<Vector3>();
					var indices = new List<int>( triangles.Count );
					foreach ( var index in triangles )
					{
						if ( index >= vertexCount ) { indices.Clear(); break; }
						int local = remap[index];
						if ( local < 0 )
						{
							remap[index] = local = vertices.Count;
							var v = all[index];
							if ( part.Stage == 2 ) v.Position += v.Normal * MarkingLift;
							vertices.Add( v );
							positions.Add( v.Position );
						}
						indices.Add( local );
					}
					if ( indices.Count == 0 ) continue;

					var m = new Mesh( material );
					m.CreateVertexBuffer( vertices.Count, vertices );
					m.CreateIndexBuffer( indices.Count, indices );
					m.Bounds = BBox.FromPoints( positions );
					builder.AddMesh( m );
					if ( part.IsDrawn ) solid.AddRange( positions );
				}
			}
		}

		// The game's own collision isn't read yet; a hull around the shape lets props be picked up and thrown.
		if ( solid.Count > 3 && Hull( solid ) is { } hull )
			builder.AddCollisionHull( hull );
		return MarathonMount.Holding( builder.Create() );
	}

	/// <summary>The outermost points in evenly spread directions; null for something flat or tiny.</summary>
	static List<Vector3> Hull( List<Vector3> points )
	{
		var size = BBox.FromPoints( points ).Size;
		if ( MathF.Min( size.x, MathF.Min( size.y, size.z ) ) < 0.1f ) return null;
		const int Directions = 48;
		var hull = new HashSet<Vector3>();
		for ( int d = 0; d < Directions; d++ )
		{
			// Points of a Fibonacci sphere.
			float z = 1 - (2 * d + 1f) / Directions, r = MathF.Sqrt( 1 - z * z ), a = d * 2.399963f;
			var direction = new Vector3( MathF.Cos( a ) * r / size.x, MathF.Sin( a ) * r / size.y, z / size.z );
			var best = points[0];
			float most = float.MinValue;
			foreach ( var p in points )
			{
				float along = Vector3.Dot( p, direction );
				if ( along > most ) { most = along; best = p; }
			}
			hull.Add( best );
		}
		return hull.Count > 3 ? hull.ToList() : null;
	}

	internal static GearVertex[] ReadVertices( GearModel model, byte[] vb0, byte[] uvs )
	{
		var all = new GearVertex[vb0.Length / 24];
		for ( int i = 0; i < all.Length; i++ ) all[i] = ReadVertex( model, vb0, uvs, i );
		return all;
	}

	internal static GearVertex ReadVertex( GearModel model, byte[] vb0, byte[] uvs, int i )
	{
		int o = i * 24;
		float S( int c ) => BitConverter.ToInt16( vb0, o + c * 2 ) / 32767f;

		var position = new Vector3(
			S( 0 ) * model.PositionScale.X + model.PositionOffset.X,
			S( 1 ) * model.PositionScale.Y + model.PositionOffset.Y,
			S( 2 ) * model.PositionScale.Z + model.PositionOffset.Z ) * Scale;
		var normal = new Vector3( S( 4 ), S( 5 ), S( 6 ) ).Normal;
		var tangent = new Vector4( new Vector3( S( 8 ), S( 9 ), S( 10 ) ).Normal, S( 11 ) < 0 ? -1 : 1 );

		var uv = Vector2.Zero;
		if ( uvs is not null && i * 4 + 4 <= uvs.Length )
		{
			uv = new Vector2(
				BitConverter.ToInt16( uvs, i * 4 ) / 32767f * model.UvScaleX + model.UvOffsetX,
				BitConverter.ToInt16( uvs, i * 4 + 2 ) / 32767f * model.UvScaleY + model.UvOffsetY );
		}

		return new GearVertex( position, normal, tangent, uv );
	}

	const uint LensMaterial = 0x80AB6668;

	/// <summary>
	/// An optic's lens: the part drawn in render stage 15, which the game uses as a mask to show
	/// the view through the sight. Null for anything without one.
	/// </summary>
	internal static BBox? Lens( GearModel model, GearModel.Mesh mesh, byte[] vb0, byte[] ib, bool wide )
	{
		var points = mesh.Parts.Where( p => p.Stage == 15 && p.Material == LensMaterial && (p.LodMask & 1) != 0 )
			.SelectMany( p => Triangles( ib, wide, p ) ).Where( i => i < vb0.Length / 24 )
			.Select( i => ReadVertex( model, vb0, null, i ).Position ).ToList();
		return points.Count > 0 ? BBox.FromPoints( points ) : null;
	}

	/// <summary>Expands a part's index range to a triangle list (strips use 0xFFFF / 0xFFFFFFFF restarts).</summary>
	internal static List<int> Triangles( byte[] ib, bool wide, GearModel.Part part, int length = -1, List<int> into = null )
	{
		int size = wide ? 4 : 2;
		int count = (length < 0 ? ib.Length : length) / size;
		int start = Math.Clamp( part.IndexStart, 0, count );
		int end = Math.Clamp( part.IndexStart + part.IndexCount, 0, count );
		int Index( int k ) => wide ? (int)BitConverter.ToUInt32( ib, k * 4 ) : BitConverter.ToUInt16( ib, k * 2 );
		bool Restart( int v ) => wide ? v == -1 : v == 0xFFFF;

		var result = into ?? new List<int>();
		result.Clear();
		result.EnsureCapacity( Math.Max( 0, part.Primitive == 3 ? end - start : (end - start) * 3 ) );
		if ( part.Primitive == 3 )
		{
			for ( int k = start; k + 2 < end; k += 3 )
			{
				result.Add( Index( k ) );
				result.Add( Index( k + 1 ) );
				result.Add( Index( k + 2 ) );
			}
			return result;
		}

		// Triangle strip: winding alternates, and restarts at each restart index.
		int stripStart = start;
		for ( int k = start; k < end; k++ )
		{
			if ( Restart( Index( k ) ) ) { stripStart = k + 1; continue; }
			if ( k - stripStart < 2 ) continue;

			int a = Index( k - 2 ), b = Index( k - 1 ), c = Index( k );
			if ( a == b || b == c || a == c ) continue;
			if ( ((k - stripStart) & 1) != 0 ) { result.Add( b ); result.Add( a ); result.Add( c ); }
			else { result.Add( a ); result.Add( b ); result.Add( c ); }
		}
		return result;
	}

	/// <summary>Class of a material's texture table elements: { u32 tag, pad, u64 hash }.</summary>
	const uint TextureTableClass = 0x8080013F;

	/// <summary>
	/// The texture headers in a material's texture table, by slot (0xFFFFFFFF where a slot holds
	/// something else, such as a sampler). A slot names its texture either by tag hash or, when
	/// the texture lives in another package, by 64-bit hash.
	/// </summary>
	internal static uint[] MaterialTextures( MarathonMount Host, uint materialHash )
	{
		var d = Host.ReadTag( materialHash );
		if ( d is null ) return [];

		// The pixel stage's table, or the compute stage's. The vertex stage can have one too (at 0x98), for what sways.
		foreach ( int field in new[] { 0x2B8, 0x340 } )
		{
			if ( field + 16 > d.Length ) continue;
			long count = BitConverter.ToInt64( d, field ), at = field + 8 + BitConverter.ToInt64( d, field + 8 );
			if ( count < 1 || count > 64 || at < 0 || at + 16 + count * 16 > d.Length || BitConverter.ToUInt32( d, (int)at + 8 ) != TextureTableClass ) continue;

			var result = new uint[count];
			for ( int slot = 0; slot < count; slot++ )
			{
				int e = (int)at + 16 + slot * 16;
				var tag = BitConverter.ToUInt32( d, e );
				var hash = BitConverter.ToUInt64( d, e + 8 );
				result[slot] = Host.TagKind( tag ) == (32, 1) ? tag : hash != 0 && Host.Hash64.TryGetValue( hash, out var resolved ) ? resolved : 0xFFFFFFFF;
			}
			return result;
		}
		return [];
	}

	internal static uint MaterialTexture( MarathonMount Host, uint materialHash, int slot )
	{
		var textures = MaterialTextures( Host, materialHash );
		return slot < textures.Length ? textures[slot] : 0xFFFFFFFF;
	}
}

public struct GearVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord )
{
	[VertexLayout.Position]
	public Vector3 Position = position;

	[VertexLayout.Normal]
	public Vector3 Normal = normal;

	[VertexLayout.Tangent]
	public Vector4 Tangent = tangent;

	[VertexLayout.TexCoord]
	public Vector2 TexCoord = texcoord;
}
