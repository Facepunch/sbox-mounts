using Marathon.Formats;

namespace Marathon;

/// <summary>Turns the pieces of a map into s&amp;box models, on worker threads. Several can be made at once, but
/// the engine's list of resources only takes additions from the main thread, so the last step is left to that.</summary>
internal static class MapModels
{
	public const float Metre = 39.37f;

	/// <summary>Render stages; see GearModel.</summary>
	const int Solid = 0, Markings = 2, Glass = 8;

	/// <summary>
	/// s&amp;box picks a level of detail by 50 over the width in pixels of a ball one unit across. This is that number
	/// for a metre away, on a screen 1920 pixels wide with a view of 90 degrees.
	/// </summary>
	const float PerMetre = 100 * Metre / 1920;

	/// <summary>A piece of scenery. Beyond its last level of detail comes an empty one, so the graphics card hides it by itself.</summary>
	/// <param name="fine">With the levels of detail that are only seen from close by. They hold most of a map's triangles, so pieces are first
	/// made without: the next level stands in for them.</param>
	/// <returns>The piece, and within how many metres it should be made again with its finest level (0 for never).</returns>
	public static async Task<(ModelBuilder Builder, float Detail)?> Scenery( MarathonMount mount, uint tag, bool fine )
	{
		var mesh = StaticMesh.Read( mount.ReadTag( tag ), mount.ReadTag );
		if ( mesh is null ) return null;

		var buffers = new Dictionary<uint, (byte[] Data, int Length)>();
		(byte[] Data, int Length) Read( uint header )
		{
			if ( !buffers.TryGetValue( header, out var known ) ) buffers[header] = known = header == 0xFFFFFFFF ? default : mount.BorrowTagData( header );
			return known;
		}
		try { return await Scenery( mount, tag, mesh, fine, Read ); }
		finally { foreach ( var (data, _) in buffers.Values ) if ( data is not null ) System.Buffers.ArrayPool<byte>.Shared.Return( data ); }
	}

	/// <summary>From how far away in metres a piece is last seen (0 for always), and how far it reaches from its place. Null if there is nothing to see.</summary>
	public static (float Reach, float Radius)? Sight( MarathonMount mount, uint tag )
	{
		if ( StaticMesh.Read( mount.ReadTag( tag ), mount.ReadTag ) is not { } mesh ) return null;
		int levels = 0;
		foreach ( var part in mesh.Parts ) if ( part.Stage == Solid ) levels |= part.Levels;
		return levels == 0 ? null : (Ends( mesh, System.Numerics.BitOperations.Log2( (uint)levels ) ), mesh.Offset.Length + mesh.Scale * 1.733f);
	}

	/// <summary>How far away in metres its last level of detail ends; 0 for never.</summary>
	static float Ends( StaticMesh mesh, int last ) => last < 7 && mesh.Distances[last] is > 0 and < 5000 ? mesh.Distances[last] : 0;

	/// <summary>See <see cref="Game.MapQuality"/>; for the map being made.</summary>
	public static float Coarse, Far;
	public static int MostLevels = 8;

	/// <summary>A finest level that ends nearer than this, in metres, isn't made at all. The mount's own limit; about half of them end at 1 m.</summary>
	const float LeastDetail = 2;

	static async Task<(ModelBuilder Builder, float Detail)?> Scenery( MarathonMount mount, uint tag, StaticMesh mesh, bool fine, Func<uint, (byte[] Data, int Length)> Buffer )
	{
		var solid = mesh.Parts.Where( p => p.Stage == Solid && p.Levels != 0 ).ToArray();
		if ( solid.Length == 0 ) return null;
		int last = Enumerable.Range( 0, 8 ).Last( i => solid.Any( p => (p.Levels >> i & 1) != 0 ) );
		var builder = Model.Builder.WithName( $"marathon_scenery_{tag:x8}" );
		bool any = false;
		// The first level that is still seen from this far away. Those before it are left out, and it is seen from right before the piece.
		int From( float least )
		{
			int level = 0;
			while ( level < last && mesh.Distances[level] < least && solid.Any( p => (p.Levels >> level + 1 & 1) != 0 ) ) level++;
			return level;
		}
		int near = From( Coarse ), first = fine ? near : Math.Max( near, From( Far ) );
		if ( !fine && first == 0 && solid.Any( p => (p.Levels & 2) != 0 ) && mesh.Parts.Any( p => p.Stage is Solid or Markings or Glass && p.Levels == 1 ) ) first = 1;
		int left = (1 << first) - 1;
		// What only is in levels that are never made would be missing for good.
		int Levels( StaticMesh.Part p ) => (p.Levels & ~left) is > 0 and var rest ? rest
			: first == near && !solid.Any( o => o.Material == p.Material && (o.Levels & ~left) != 0 ) ? 1 << first : 0;
		var kept = Worthwhile( mesh.Parts.Where( p => p.Stage is Solid or Markings or Glass ).Select( p => (Levels( p ), p.Primitive == 5 ? p.Count : p.Count / 3) ).ToArray(), first, last );
		int seen = kept.Aggregate( 0, ( all, level ) => all | 1 << level );
		foreach ( var part in mesh.Parts.Where( p => p.Stage is Solid or Markings or Glass && (Levels( p ) & seen) != 0 ) )
		{
			bool overlay = part.Stage != Solid;
			float lift = part.Stage == Markings ? GearModelLoader.MarkingLift : 0;
			var (vertices, uvs, indices) = (Buffer( part.Vertices ), Buffer( part.TexCoords ), Buffer( part.IndexBuffer ));
			if ( vertices.Data is null || indices.Data is null ) continue;
			bool wide = BufferHeader.Is32Bit( mount.ReadTag( part.IndexBuffer ) );
			if ( !_lists.TryTake( out var list ) ) list = new();
			var triangles = GearModelLoader.Triangles( indices.Data, wide, new GearModel.Part( part.Material, part.Primitive, part.First, part.Count, 1, 0, 0 ), indices.Length, list );
			foreach ( var (paint, group) in mount.ByPaint( part.Material, overlay, triangles, i => TexCoord( mesh, uvs, i ) ) )
			{
				if ( await Material( mount, part.Material, overlay, paint ) is not { } material ) continue;
				if ( Make( material, group, vertices.Length / 16, i => Vertex( mesh, vertices.Data, uvs, i, lift ) ) is not { } made ) continue;
				for ( int i = 0; i < kept.Count; i++ ) if ( (Levels( part ) >> kept[i] & 1) != 0 ) builder.AddMesh( made, i );
				any = true;
			}
			_lists.Add( list );
		}
		if ( !any ) return null;
		for ( int i = 1; i < kept.Count; i++ ) builder.WithLodDistance( i, mesh.Distances[kept[i] - 1] * PerMetre );
		if ( Ends( mesh, last ) > 0 ) builder.WithLodDistance( kept.Count, mesh.Distances[last] * PerMetre );
		return (builder, first > near && mesh.Distances[first - 1] > LeastDetail ? mesh.Distances[first - 1] : 0);
	}

	/// <summary>
	/// The levels of detail worth having. The renderer keeps a list entry for every level of every part of every model and goes
	/// over all of them whenever anything is added or switched, so a level has to save a good share of the triangles before it.
	/// </summary>
	static List<int> Worthwhile( (int Levels, int Triangles)[] parts, int first, int last )
	{
		float saves = MostLevels < 8 ? 0.4f : 0.6f;
		const int Few = 200;
		int Triangles( int level ) => parts.Where( p => (p.Levels >> level & 1) != 0 ).Sum( p => p.Triangles );
		var kept = new List<int> { first };
		int before = Triangles( first );
		for ( int level = first + 1; level <= last; level++ )
		{
			int now = Triangles( level );
			// An empty level hides the piece for a stretch; nothing may stand in for that.
			if ( now > 0 && before > 0 && (before < Few || now > before * saves || kept.Count >= MostLevels) ) continue;
			kept.Add( level );
			before = now;
		}
		return kept;
	}

	/// <summary>A material, worked out on a worker thread and created on the main one; everyone else who needs it waits for the same.</summary>
	static Task<Material> Material( MarathonMount mount, uint hash, bool blended = false, int paint = 0 )
	{
		lock ( mount.MapMaterials )
			return mount.MapMaterials.TryGetValue( (hash, paint), out var known ) ? known : mount.MapMaterials[(hash, paint)] = Make( mount, hash, blended, paint );
	}

	static async Task<Material> Make( MarathonMount mount, uint hash, bool blended, int paint )
	{
		bool rough = await GameTask.RunInThreadAsync( () => mount.Prepare( hash, blended, paint, true ) );
		await GameTask.MainThread();
		// Each takes the main thread a millisecond or so, and a new corner of a map brings dozens at once.
		while ( !Hurry && _frame == Time.Now && _spent > Budget ) await GameTask.Yield();
		if ( _frame != Time.Now ) (_frame, _spent) = (Time.Now, 0);
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var material = mount.Material( hash, blended, paint );
		material?.Set( "NoTangents", 1f );
		_spent += clock.Elapsed.TotalMilliseconds;
		if ( rough && material is not null ) mount.RoughMaterials.Enqueue( (hash, blended, paint, material) );
		return material;
	}

	/// <summary>While a map loads, nothing waits for the sake of a smooth picture.</summary>
	public static bool Hurry;
	/// <summary>Milliseconds a frame for making materials.</summary>
	const double Budget = 1.5;
	static float _frame;
	static double _spent;

	/// <summary>Works out one of the rough materials properly, and hands over what puts it to use on the main thread. False when there are none left.</summary>
	public static async Task<bool> Refine( MarathonMount mount, Action<Action> done )
	{
		if ( !mount.RoughMaterials.TryDequeue( out var rough ) ) return false;
		var bake = await GameTask.RunInThreadAsync( () => MaterialBake.Of( mount, rough.Hash, GearModelLoader.MaterialTextures( mount, rough.Hash ), rough.Blended, rough.Paint, fine: true ) );
		if ( bake is { Hidden: false } ) done( () => { if ( rough.Material.IsValid() ) MaterialBuilder.Apply( mount, rough.Material, bake ); } );
		return true;
	}

	static Vector2 TexCoord( StaticMesh mesh, (byte[] Data, int Length) uvs, int i ) => uvs.Data is null || i * 4 + 4 > uvs.Length ? default
		: new Vector2( BitConverter.ToInt16( uvs.Data, i * 4 ), BitConverter.ToInt16( uvs.Data, i * 4 + 2 ) ) / 32767f * mesh.UvScale + mesh.UvOffset;

	/// <summary>16 bytes: a position, then a rotation whose X axis is the normal and Y axis the tangent.</summary>
	static MapVertex Vertex( StaticMesh mesh, byte[] vertices, (byte[] Data, int Length) uvs, int i, float lift )
	{
		float S( int c ) => BitConverter.ToInt16( vertices, i * 16 + c * 2 ) / 32767f;
		var frame = new Rotation( S( 4 ), S( 5 ), S( 6 ), S( 7 ) ).Normal;
		return new MapVertex( (new Vector3( S( 0 ), S( 1 ), S( 2 ) ) * mesh.Scale + mesh.Offset) * Metre + frame * Vector3.Forward * lift, frame * Vector3.Forward, TexCoord( mesh, uvs, i ) );
	}

	/// <summary>The blend maps of every tile of ground in one texture, and where in it each is.</summary>
	public sealed class BlendMaps
	{
		const int Side = 64;
		public Texture Texture;
		readonly Dictionary<uint, int> _numbers = new();
		readonly List<byte[]> _pictures = new();
		int _row = 1;

		public static BlendMaps Read( MarathonMount mount, IEnumerable<uint> tiles )
		{
			var maps = new BlendMaps();
			foreach ( uint tag in tiles )
				foreach ( var (map, _) in TerrainTile.Read( mount.ReadTag( tag ) ).Groups )
					if ( !maps._numbers.ContainsKey( map ) && mount.TextureInfo( map ) is { Format: 28, Width: Side, Height: Side } && mount.ReadTagData( map ) is { Length: >= Side * Side * 4 } picture )
					{
						maps._numbers[map] = maps._pictures.Count;
						maps._pictures.Add( picture );
					}
			maps._row = Math.Max( 1, (int)MathF.Ceiling( MathF.Sqrt( maps._pictures.Count ) ) );
			return maps;
		}

		/// <summary>Only on the main thread.</summary>
		public void Create()
		{
			int width = _row * Side;
			var all = new byte[width * width * 4];
			for ( int i = 0; i < _pictures.Count; i++ )
				for ( int y = 0; y < Side; y++ )
					Array.Copy( _pictures[i], y * Side * 4, all, ((i / _row * Side + y) * width + i % _row * Side) * 4, Side * 4 );
			Texture = Sandbox.Texture.Create( width, width, ImageFormat.RGBA8888 ).WithData( all ).Finish();
			_pictures.Clear();
		}

		public Vector2 Place( uint map, Vector2 uv ) => _numbers.TryGetValue( map, out int i ) ? (new Vector2( i % _row, i / _row ) + new Vector2( Math.Clamp( uv.x, 0, 1 ), Math.Clamp( uv.y, 0, 1 ) )) / _row : default;
	}

	/// <summary>One tile of ground.</summary>
	/// <param name="level">Level of detail, 0 the finest; the last there is if it has fewer.</param>
	public static async Task<ModelBuilder> Ground( MarathonMount mount, uint tag, BlendMaps blends, int level )
	{
		var tile = TerrainTile.Read( mount.ReadTag( tag ) );
		var (vertices, normals, indices) = (mount.ReadTagData( tile.Vertices ), mount.ReadTagData( tile.Normals ), mount.ReadTagData( tile.Indices ));
		if ( vertices is null || normals is null || indices is null ) return null;
		bool wide = BufferHeader.Is32Bit( mount.ReadTag( tile.Indices ) );

		MapVertex Vertex( int i, int group )
		{
			float S( int c ) => BitConverter.ToInt16( normals, i * 12 + c * 2 ) / 32767f;
			float H( int c ) => (float)BitConverter.ToHalf( normals, i * 12 + 8 + c * 2 );
			var normal = new Vector3( S( 0 ), S( 1 ), S( 2 ) ).Normal;
			var (map, uv) = group < tile.Groups.Count ? tile.Groups[group] : default;
			return new MapVertex( tile.Position( vertices, i ) * Metre, normal,
				blends.Place( map, new Vector2( H( 0 ) * uv.x + uv.z, H( 1 ) * uv.y + uv.w ) ) );
		}

		var builder = Model.Builder.WithName( $"marathon_ground_{tag:x8}" );
		bool any = false;
		// A group without this level keeps its last.
		int LevelOf( TerrainTile.Part p ) => Math.Min( level, tile.Parts.Where( x => x.Group == p.Group ).Max( x => x.Level ) );
		foreach ( var part in tile.Parts.Where( p => p.Level == LevelOf( p ) ).GroupBy( p => (p.Material, p.Group) ) )
		{
			var triangles = part.SelectMany( p => GearModelLoader.Triangles( indices, wide, new GearModel.Part( p.Material, 5, p.First, p.Count, 1, 0, 0 ) ) ).ToList();
			Task<Material> making;
			lock ( mount.MapMaterials )
				if ( !mount.MapMaterials.TryGetValue( (part.Key.Material, Soil), out making ) ) mount.MapMaterials[(part.Key.Material, Soil)] = making = MakeGround( mount, part.Key.Material, blends );
			if ( await making is not { } material || Make( material, triangles, Math.Min( vertices.Length / 8, normals.Length / 12 ), i => Vertex( i, part.Key.Group ) ) is not { } made ) continue;
			builder.AddMesh( made );
			any = true;
		}
		return any ? builder : null;
	}

	/// <summary>Stands for the paint of a material of the ground.</summary>
	const int Soil = -1;

	static async Task<Material> MakeGround( MarathonMount mount, uint hash, BlendMaps blends )
	{
		var bake = await GameTask.RunInThreadAsync( () =>
		{
			try { return GroundBake.Make( mount, hash ); }
			catch ( Exception e ) { Log.Info( $"Marathon: ground {hash:x8} couldn't be run: {e.Message}" ); return null; }
		} );
		await GameTask.MainThread();
		return bake?.Build( mount, hash, blends.Texture );
	}

	/// <summary>Lists of triangles to use again.</summary>
	static readonly System.Collections.Concurrent.ConcurrentBag<List<int>> _lists = new();

	/// <summary>What <see cref="Make(Material, List{int}, int, Func{int, MapVertex})"/> works in, kept by each thread for the next mesh.</summary>
	[ThreadStatic] static Dictionary<int, int> _numbers;
	[ThreadStatic] static List<MapVertex> _vertices;
	[ThreadStatic] static List<int> _indices;

	/// <summary>A mesh of just the vertices its triangles use.</summary>
	static Mesh Make( Material material, List<int> triangles, int count, Func<int, MapVertex> read )
	{
		var remap = _numbers ??= new();
		var vertices = _vertices ??= new();
		var indices = _indices ??= new();
		remap.Clear();
		vertices.Clear();
		indices.Clear();
		foreach ( int index in triangles )
		{
			if ( index < 0 || index >= count ) return null;
			if ( !remap.TryGetValue( index, out int local ) )
			{
				remap[index] = local = vertices.Count;
				vertices.Add( read( index ) );
			}
			indices.Add( local );
		}
		if ( indices.Count == 0 ) return null;
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		var bounds = BBox.FromPositionAndSize( vertices[0].Position );
		foreach ( var v in vertices ) bounds = bounds.AddPoint( v.Position );
		mesh.Bounds = bounds;
		return mesh;
	}
}

/// <summary>A point of a map's meshes. Without tangents, which marathon.shader works out itself: the engine keeps every mesh in memory twice.</summary>
public struct MapVertex( Vector3 position, Vector3 normal, Vector2 texcoord )
{
	[VertexLayout.Position]
	public Vector3 Position = position;

	[VertexLayout.Normal]
	public Vector3 Normal = normal;

	[VertexLayout.TexCoord]
	public Vector2 TexCoord = texcoord;
}
