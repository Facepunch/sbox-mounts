using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Sandbox.Mounting;

namespace Source1;

/// <summary>
/// A Titanfall 2 map (rBSP version 37). Lumps live in the .bsp or, when patched, in "map.bsp.XXXX.bsp_lump" files;
/// entities are split between the entity lump and "map_env/fx/script/snd/spawn.ent".
/// </summary>
internal sealed class RespawnBsp
{
	public const int Entities = 0x00, TexData = 0x02, Vertices = 0x03, Models = 0x0E, Normals = 0x1E, GameLump = 0x23,
		TexDataStrings = 0x2B, TexDataTable = 0x2C, VertsUnlit = 0x47, VertsLitFlat = 0x48, VertsLitBump = 0x49,
		VertsUnlitTs = 0x4A, MeshIndices = 0x4F, Meshes = 0x50, MeshBounds = 0x51, MaterialSorts = 0x52;

	private readonly R2.Mount _mount;
	private readonly string _path;
	private readonly byte[] _bsp;

	public RespawnBsp( R2.Mount mount, string path )
	{
		_mount = mount;
		_path = path;
		_bsp = mount.GetFileBytes( path );
		if ( _bsp.Length < 16 + 128 * 16 || BinaryPrimitives.ReadUInt32LittleEndian( _bsp ) != 0x50534272 )
			throw new InvalidDataException( $"{path}: not an rBSP." );
		if ( BinaryPrimitives.ReadUInt16LittleEndian( _bsp.AsSpan( 4 ) ) != 37 )
			throw new InvalidDataException( $"{path}: unsupported rBSP version." );
	}

	public (int Offset, int Length) LumpRange( int lump ) => (
		BinaryPrimitives.ReadInt32LittleEndian( _bsp.AsSpan( 16 + lump * 16 ) ),
		BinaryPrimitives.ReadInt32LittleEndian( _bsp.AsSpan( 20 + lump * 16 ) ) );

	public ReadOnlyMemory<byte> LumpMemory( int lump ) => ReadLumpMemory( lump, strict: false );

	internal RespawnWorldCollision.Map ReadWorldCollision()
	{
		try
		{
			return RespawnWorldCollision.Read( id => ReadLumpMemory( id, strict: true ).ToArray() );
		}
		catch ( InvalidDataException e )
		{
			throw new InvalidDataException( $"{_path}: invalid world CM: {e.Message}", e );
		}
	}

	private ReadOnlyMemory<byte> ReadLumpMemory( int lump, bool strict )
	{
		var patchPath = $"{_path}.{lump:x4}.bsp_lump";
		if ( _mount.TryOpenContentFile( patchPath, out var stream ) )
		{
			using ( stream )
			{
				var bytes = new byte[stream.Length];
				stream.ReadExactly( bytes );
				return bytes;
			}
		}
		var (offset, length) = LumpRange( lump );
		if ( length == 0 ) return ReadOnlyMemory<byte>.Empty;
		if ( length < 0 || offset < 0 || (long)offset + length > _bsp.Length )
		{
			if ( strict ) throw new InvalidDataException( $"Lump 0x{lump:X2} exceeds the BSP bounds." );
			return ReadOnlyMemory<byte>.Empty;
		}
		return _bsp.AsMemory( offset, length );
	}

	public T[] Lump<T>( int lump ) where T : unmanaged
	{
		var bytes = LumpMemory( lump ).Span;
		// Whole records only, as the engine reads them.
		var length = bytes.Length - bytes.Length % System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
		return LumpReader<T>.ReadLump( bytes[..length] );
	}

	public IEnumerable<string> EntityText()
	{
		yield return Encoding.UTF8.GetString( LumpMemory( Entities ).Span );
		var stem = _path[..^4];
		foreach ( var suffix in new[] { "_env", "_fx", "_script", "_snd", "_spawn" } )
			if ( _mount.TryOpenContentFile( $"{stem}{suffix}.ent", out var stream ) )
				using ( var reader = new StreamReader( stream ) )
					yield return reader.ReadToEnd();
	}

	public static List<Dictionary<string, string>> ParseEntities( string text )
	{
		var entities = new List<Dictionary<string, string>>();
		Dictionary<string, string> current = null;
		var position = 0;
		string Token()
		{
			while ( position < text.Length && text[position] != '"' && text[position] != '{' && text[position] != '}' )
				position++;
			if ( position >= text.Length )
				return null;
			if ( text[position] != '"' )
				return text[position++].ToString();
			var end = text.IndexOf( '"', position + 1 );
			if ( end < 0 )
				return null;
			var token = text[(position + 1)..end];
			position = end + 1;
			return "\"" + token;
		}
		while ( Token() is { } token )
		{
			if ( token == "{" )
				current = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			else if ( token == "}" && current is not null )
			{
				entities.Add( current );
				current = null;
			}
			else if ( token[0] == '"' && current is not null && Token() is { } value && value[0] == '"' )
				current[token[1..]] = value[1..];
		}
		return entities;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public struct TexDataEntry
	{
		public Vector3 Reflectivity;
		public int NameIndex, Width, Height, ViewWidth, ViewHeight, Flags;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public struct ModelEntry
	{
		public Vector3 Mins, Maxs;
		public int FirstMesh, MeshCount;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public struct MeshEntry
	{
		public int FirstIndex;
		public ushort TriangleCount;
		public short FirstVertex, VertexCount;
		public byte VertexType, Unused;
		public int Styles;
		public short LuxelOriginX, LuxelOriginY;
		public byte LuxelMaxX, LuxelMaxY;
		public ushort MaterialSort;
		public uint Flags;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public struct MaterialSortEntry
	{
		public short TexData, Lightmap, Cubemap, LastVertexOffset;
		public int FirstVertex;
	}

	/// <summary>Each mesh's bounds (lump 0x51: centre, then half-extents, 32 bytes).</summary>
	public BBox[] MeshBoxes()
	{
		var data = LumpMemory( MeshBounds ).Span;
		var boxes = new BBox[data.Length / 32];
		for ( var i = 0; i < boxes.Length; i++ )
		{
			var centre = ReadVector3( data[(i * 32)..] );
			var extents = ReadVector3( data[(i * 32 + 16)..] );
			boxes[i] = new BBox( centre - extents, centre + extents );
		}
		return boxes;
	}

	public string[] TextureNames()
	{
		var strings = LumpMemory( TexDataStrings );
		var table = Lump<int>( TexDataTable );
		var entries = Lump<TexDataEntry>( TexData );
		var span = strings.Span;
		var result = new string[entries.Length];
		for ( var i = 0; i < entries.Length; i++ )
		{
			var slice = span[table[entries[i].NameIndex]..];
			var end = slice.IndexOf( (byte)0 );
			result[i] = Encoding.UTF8.GetString( end < 0 ? slice : slice[..end] ).Replace( '\\', '/' ).ToLowerInvariant();
		}
		return result;
	}

	/// <summary>
	/// Baked sky lightmap pages: headers (lump 0x53: type, width, height) and lump 0x62, which holds per page a colour
	/// plane then a direction plane, both RGBA8 (the world shader's lightmapTexture0 and lightmapTexture1).
	/// </summary>
	public (int Width, int Height, ReadOnlyMemory<byte> Color, ReadOnlyMemory<byte> Direction)[] LightmapPages() => Pages( 0x62 );

	/// <summary>
	/// The real-time-light lightmap (lump 0x69): per page the texels' light IDs, a uint each (a page index in the top byte,
	/// four 6-bit slots below it, 63 for empty; slots index lump 0x7A), then those four lights' baked visibilities (RGBA8),
	/// followed by an unused half-resolution RealTimeC plane that must be skipped between pages.
	/// </summary>
	public (int Width, int Height, ReadOnlyMemory<byte> Color, ReadOnlyMemory<byte> Direction)[] RealTimeLightPages() => Pages( 0x69, skipHalfPlane: true );

	/// <summary>World light indices for each real-time-light page's 63 slots (lump 0x7A, s_realTimeLightIDs).</summary>
	public ushort[] RealTimeLightTable() => Lump<ushort>( 0x7A );

	/// <summary>
	/// Light probes (lump 0x65), 48 bytes each: int16 ambientSH[3][4] and skyDirSunVis[4] (both / 8192: bounce light as
	/// linear SH per colour, the dominant sky direction scaled by how much sky is seen, and sun visibility), then up to four
	/// static lights (u8 weights at 32, int16 light slots at 36; see RespawnMapLoader.ProbeLightResolver).
	/// </summary>
	public ReadOnlyMemory<byte> LightProbes() => LumpMemory( 0x65 );

	/// <summary>
	/// Light probe sample points (lump 0x68, 20 bytes): a position and the probe (lump 0x65) lighting it. Probes with the
	/// same lighting are shared, so several points can name one probe.
	/// </summary>
	public (Vector3 Position, int Probe)[] LightProbeRefs()
	{
		var data = LumpMemory( 0x68 ).Span;
		var refs = new (Vector3, int)[data.Length / 20];
		for ( var i = 0; i < refs.Length; i++ )
			refs[i] = (ReadVector3( data[(i * 20)..] ), BinaryPrimitives.ReadInt32LittleEndian( data[(i * 20 + 12)..] ));
		return refs;
	}

	/// <summary>A world light (lump 0x36, version 3: Source's dworldlight_t plus three fields, 112 bytes).</summary>
	public readonly record struct WorldLight( Vector3 Origin, Vector3 Intensity, Vector3 Normal, int Type, float StopDot, float StopDot2,
		float Exponent, float Radius, float Linear, float Quadratic, int Flags );

	// emittype_t: 1 point, 2 spot, 3 sun (emit_skylight), 5 sky ambient.
	public const int PointLight = 1, SpotLight = 2, SunLight = 3, SkyAmbientLight = 5;

	public WorldLight[] WorldLights()
	{
		var data = LumpMemory( 0x36 ).Span;
		var lights = new WorldLight[data.Length / 112];
		for ( var i = 0; i < lights.Length; i++ )
		{
			var r = data.Slice( i * 112, 112 );
			static float F( ReadOnlySpan<byte> row, int offset ) => BinaryPrimitives.ReadSingleLittleEndian( row[offset..] );
			lights[i] = new WorldLight( ReadVector3( r ), ReadVector3( r[12..] ), ReadVector3( r[24..] ), BinaryPrimitives.ReadInt32LittleEndian( r[52..] ),
				F( r, 60 ), F( r, 64 ), F( r, 68 ), F( r, 72 ), F( r, 80 ), F( r, 84 ), BinaryPrimitives.ReadInt32LittleEndian( r[88..] ) );
		}
		return lights;
	}

	private (int Width, int Height, ReadOnlyMemory<byte> Color, ReadOnlyMemory<byte> Direction)[] Pages( int lump, bool skipHalfPlane = false )
	{
		var headers = LumpMemory( 0x53 ).Span;
		var data = LumpMemory( lump );
		var pages = new List<(int, int, ReadOnlyMemory<byte>, ReadOnlyMemory<byte>)>();
		var offset = 0;
		for ( var i = 0; i + 8 <= headers.Length; i += 8 )
		{
			int width = BinaryPrimitives.ReadUInt16LittleEndian( headers[(i + 4)..] );
			int height = BinaryPrimitives.ReadUInt16LittleEndian( headers[(i + 6)..] );
			if ( width == 0 || height == 0 )
				continue;
			var plane = width * height * 4;
			if ( (long)offset + plane * 2 > data.Length )
				break;
			pages.Add( (width, height, data.Slice( offset, plane ), data.Slice( offset + plane, plane )) );
			offset += plane * 2;
			if ( skipHalfPlane )
			{
				var halfPlane = Math.Max( 1, width / 2 ) * Math.Max( 1, height / 2 ) * 4;
				if ( (long)offset + halfPlane <= data.Length )
					offset += halfPlane;
			}
		}
		return pages.ToArray();
	}

	public readonly record struct StaticProp(
		Vector3 Origin,
		Angles Angles,
		float Scale,
		int Model,
		int Skin,
		byte SolidType,
		byte Flags,
		float FadeMaxDist,
		uint CollisionFlagsRemove );

	/// <summary>Static props from the "sprp" game lump (version 13: names, then three counts, then 64-byte props).</summary>
	public (string[] Models, StaticProp[] Props) StaticProps()
	{
		var lump = LumpMemory( GameLump ).Span;
		if ( lump.Length < 4 )
			return ([], []);
		var count = BinaryPrimitives.ReadInt32LittleEndian( lump );
		var lumpOffset = LumpRange( GameLump ).Offset;
		for ( var i = 0; i < count; i++ )
		{
			var entry = lump[(4 + i * 16)..];
			if ( BinaryPrimitives.ReadUInt32LittleEndian( entry ) != 0x73707270 || BinaryPrimitives.ReadUInt16LittleEndian( entry[6..] ) != 13 )
				continue;
			// Game lump offsets are absolute positions in the .bsp, even when the lump comes from a .bsp_lump file.
			var data = lump.Slice( BinaryPrimitives.ReadInt32LittleEndian( entry[8..] ) - lumpOffset, BinaryPrimitives.ReadInt32LittleEndian( entry[12..] ) );
			var names = new string[BinaryPrimitives.ReadInt32LittleEndian( data )];
			for ( var n = 0; n < names.Length; n++ )
			{
				var name = data.Slice( 4 + n * 128, 128 );
				var end = name.IndexOf( (byte)0 );
				names[n] = Encoding.UTF8.GetString( end < 0 ? name : name[..end] ).Replace( '\\', '/' );
			}
			var props = data[(4 + names.Length * 128)..];
			var result = new StaticProp[BinaryPrimitives.ReadInt32LittleEndian( props )];
			for ( var p = 0; p < result.Length; p++ )
			{
				var prop = props.Slice( 12 + p * 64, 64 );
				var origin = ReadVector3( prop );
				var angles = ReadVector3( prop[12..] );
				result[p] = new StaticProp(
					origin,
					new Angles( angles.x, angles.y, angles.z ),
					BinaryPrimitives.ReadSingleLittleEndian( prop[24..] ),
					BinaryPrimitives.ReadUInt16LittleEndian( prop[28..] ),
					BinaryPrimitives.ReadInt16LittleEndian( prop[32..] ),
					prop[30],
					prop[31],
					BinaryPrimitives.ReadSingleLittleEndian( prop[36..] ),
					BinaryPrimitives.ReadUInt32LittleEndian( prop[60..] ) );
			}
			return (names, result);
		}
		return ([], []);
	}

	internal static Vector3 ReadVector3( ReadOnlySpan<byte> data ) => new( BinaryPrimitives.ReadSingleLittleEndian( data ),
		BinaryPrimitives.ReadSingleLittleEndian( data[4..] ), BinaryPrimitives.ReadSingleLittleEndian( data[8..] ) );
	internal static Vector2 ReadVector2( ReadOnlySpan<byte> data ) => new( BinaryPrimitives.ReadSingleLittleEndian( data ),
		BinaryPrimitives.ReadSingleLittleEndian( data[4..] ) );
}

/// <summary>
/// Builds a map's scene, or with <paramref name="skybox"/> its 3D skybox: the room around the sky_camera, drawn by the map's
/// <see cref="Skybox3D"/> at the camera's skyscale.
/// </summary>
internal sealed partial class RespawnMapLoader( string path, bool skybox = false ) : SceneLoader<SourceGameMount>
{
	private R2.Mount Mount => (R2.Mount)Host;
	private readonly List<Model> _models = [];
	private readonly Dictionary<string, Model> _entityModels = new( StringComparer.OrdinalIgnoreCase );
	private Texture _thumbnail;
	private bool _thumbnailResolved;
	private readonly Dictionary<string, uint> _modelContents = new( StringComparer.OrdinalIgnoreCase );
	private readonly List<Material> _mapMaterials = [];
	private readonly List<Texture> _mapTextures = [];
	private BspProbeTextures _probeTextures;
	private static readonly List<RetainedMapResources> _retainedResources = [];
	private static readonly object _retainedLock = new();

	private sealed class RetainedMapResources( IEnumerable<Model> models, IEnumerable<Material> materials, IEnumerable<Texture> textures,
		Texture grading, BspProbeTextures probes )
	{
		public readonly Model[] Models = [.. models];
		public readonly Material[] Materials = [.. materials];
		public readonly Texture[] Textures = [.. textures];
		public readonly Texture Grading = grading;
		public readonly BspProbeTextures Probes = probes;
	}

	private const string AngelCityOceanMaterial = "world/homestead/homestead_test_water_slow_01";

	private string MapName => System.IO.Path.GetFileNameWithoutExtension( path ).ToLowerInvariant();

	/// <summary>The level's name in the game's menus: a campaign level's mission (#SP_*_CAMPAIGN_NAME), a multiplayer map's #MP_*.</summary>
	public override string Title => skybox ? null
		: R2.Mount.Localize( MapName.StartsWith( "sp_" ) ? $"#{MapName}_campaign_name" : $"#{MapName}" ) is { } title && !title.StartsWith( '#' ) ? title : null;

	/// <summary>
	/// The level's picture in the game's menus: a multiplayer map's lobby image (menu_private_match.nut's mapImages, three of
	/// them named apart from their map), a campaign level's mission select image from sp_levels, which only each mission's
	/// first map has, so the mission's other maps take its.
	/// </summary>
	protected override Texture GetThumbnail()
	{
		if ( _thumbnailResolved )
			return _thumbnail;
		var name = MapName;
		var image = name switch
		{
			"mp_angel_city" => "loadscreens/mp_angle_city_r2_lobby",
			"mp_lf_stacks" => "loadscreens/mp_stacks_lobby",
			"mp_lf_meadow" => "loadscreens/mp_meadow_lobby",
			_ when name.StartsWith( "mp_" ) => $"loadscreens/{name}_lobby",
			_ => MissionImage( name ),
		};
		var thumbnail = (image is null ? null : Mount.Assets?.LoadUiImage( image ))
			?? (!name.StartsWith( "mp_" ) ? Mount.Assets?.LoadUiImage( $"loadscreens/{name}_lobby" ) : null)
			?? Mount.Assets?.LoadLoadscreenTexture( name );
		_thumbnail = thumbnail;
		_thumbnailResolved = true;
		return thumbnail;
	}

	private string MissionImage( string level )
	{
		var levels = Mount.Assets?.ReadDataTable( "datatable/sp_levels.rpak" ) ?? [];
		var mission = levels.FirstOrDefault( row => row.GetValueOrDefault( "level" ) == level )?.GetValueOrDefault( "levelNum" );
		return levels.FirstOrDefault( row => row.GetValueOrDefault( "levelNum" ) == mission && !string.IsNullOrEmpty( row.GetValueOrDefault( "missionSelectImage" ) ) )
			?.GetValueOrDefault( "missionSelectImage" );
	}

	/// <summary>The 3D skybox: the sky room's bounds, the level's sky_camera, its scale, any other sky_cameras, and its entity.</summary>
	private readonly record struct SkyRoom( BBox Bounds, Vector3 Origin, float Scale, Vector3[] OtherCameras, Dictionary<string, string> Camera );

	/// <summary>
	/// The level's sky_camera. Maps can carry others for scripted moments (mp_angel_city's skybox_cam_intro); prefer
	/// skybox_cam_level, then any level-named camera, then one that isn't an intro/evac camera.
	/// </summary>
	private static Dictionary<string, string> FindSkyCamera( List<Dictionary<string, string>> entities )
	{
		var cameras = entities.Where( e => e.GetValueOrDefault( "classname" ) == "sky_camera" ).ToList();
		return cameras.FirstOrDefault( e => string.Equals( e.GetValueOrDefault( "targetname" ), "skybox_cam_level", StringComparison.OrdinalIgnoreCase ) )
			?? cameras.FirstOrDefault( e => e.GetValueOrDefault( "targetname" )?.Contains( "level", StringComparison.OrdinalIgnoreCase ) == true )
			?? cameras.FirstOrDefault( e => e.GetValueOrDefault( "targetname" ) is not { } name
				|| (!name.Contains( "intro", StringComparison.OrdinalIgnoreCase )
					&& !name.Contains( "evac", StringComparison.OrdinalIgnoreCase )
					&& !name.Contains( "dropship", StringComparison.OrdinalIgnoreCase )) )
			?? cameras.FirstOrDefault();
	}

	private const uint SkyMeshFlag = 0x4;
	private const uint VertexTypeMask = 0x600;

	private static bool IsPlayerSpawn( string classname ) =>
		classname is not null
		&& (classname.Equals( "info_player_start", StringComparison.OrdinalIgnoreCase )
			|| classname.StartsWith( "info_spawnpoint_human", StringComparison.OrdinalIgnoreCase )
			|| classname.StartsWith( "info_spawnpoint_pilot", StringComparison.OrdinalIgnoreCase ));

	private static Vector3[] CollectPlayerSpawns( List<Dictionary<string, string>> entities )
	{
		var spawns = new List<Vector3>();
		foreach ( var entity in entities )
		{
			if ( !IsPlayerSpawn( entity.GetValueOrDefault( "classname" ) ) )
				continue;
			if ( !entity.TryGetValue( "origin", out var rawOrigin ) || string.IsNullOrWhiteSpace( rawOrigin ) )
				continue;
			spawns.Add( ParseVector( rawOrigin ) );
		}
		return spawns.ToArray();
	}

	private static bool ContainsAnySpawn( BBox box, Vector3[] spawns )
	{
		foreach ( var spawn in spawns )
		{
			if ( box.Contains( spawn ) )
				return true;
		}
		return false;
	}

	/// <summary>
	/// Splits a sky mesh into connected components by shared vertex position index and returns the smallest
	/// positive-volume component bounds containing <paramref name="origin"/>, if any. Needed when a map batches
	/// the playable world's outer toolsskybox shell with the 3D skybox room into one MeshEntry (e.g. mp_colony02).
	/// </summary>
	private static BBox? FindContainingComponentBounds(
		RespawnBsp.MeshEntry mesh,
		Vector3 origin,
		Vector3[] positions,
		ushort[] indices,
		RespawnBsp.MaterialSortEntry[] sorts,
		ReadOnlyMemory<byte> vertexData,
		int stride )
	{
		if ( mesh.TriangleCount == 0 || mesh.MaterialSort >= sorts.Length )
			return null;

		var indexCount = mesh.TriangleCount * 3;
		if ( mesh.FirstIndex < 0 || (long)mesh.FirstIndex + indexCount > indices.Length )
			return null;

		var sort = sorts[mesh.MaterialSort];
		var localIds = new Dictionary<int, int>();
		var parent = new List<int>();
		var points = new List<Vector3>();

		int GetOrAddVertex( int posIndex )
		{
			if ( !localIds.TryGetValue( posIndex, out var id ) )
			{
				id = parent.Count;
				localIds.Add( posIndex, id );
				parent.Add( id );
				points.Add( positions[posIndex] );
			}
			return id;
		}

		int Find( int x )
		{
			var root = x;
			while ( parent[root] != root )
				root = parent[root];
			while ( parent[x] != root )
			{
				var next = parent[x];
				parent[x] = root;
				x = next;
			}
			return root;
		}

		void Union( int a, int b )
		{
			var ra = Find( a );
			var rb = Find( b );
			if ( ra != rb )
				parent[rb] = ra;
		}

		bool TryReadPositionIndex( int indexOffset, out int posIndex )
		{
			posIndex = 0;
			var vertex = sort.FirstVertex + indices[indexOffset];
			var byteOffset = (long)vertex * stride;
			if ( vertex < 0 || byteOffset + stride > vertexData.Length )
				return false;
			posIndex = BinaryPrimitives.ReadInt32LittleEndian( vertexData.Span[(int)byteOffset..] );
			return posIndex >= 0 && posIndex < positions.Length;
		}

		for ( var tri = 0; tri < mesh.TriangleCount; tri++ )
		{
			var baseIndex = mesh.FirstIndex + tri * 3;
			if ( !TryReadPositionIndex( baseIndex, out var p0 )
				|| !TryReadPositionIndex( baseIndex + 1, out var p1 )
				|| !TryReadPositionIndex( baseIndex + 2, out var p2 ) )
				continue;

			var a = GetOrAddVertex( p0 );
			var b = GetOrAddVertex( p1 );
			var c = GetOrAddVertex( p2 );
			Union( a, b );
			Union( b, c );
		}

		var componentBoxes = new Dictionary<int, BBox>();
		for ( var i = 0; i < points.Count; i++ )
		{
			var root = Find( i );
			var point = points[i];
			componentBoxes[root] = componentBoxes.TryGetValue( root, out var box )
				? box.AddPoint( point )
				: new BBox( point, point );
		}

		BBox? smallest = null;
		foreach ( var box in componentBoxes.Values )
		{
			if ( box.Volume <= 0 || !box.Contains( origin ) )
				continue;
			if ( smallest is null || box.Volume < smallest.Value.Volume )
				smallest = box;
		}
		return smallest;
	}

	private static BBox? FindSkyShell(
		RespawnBsp bsp,
		BBox[] meshBoxes,
		RespawnBsp.MeshEntry[] meshes,
		Vector3 origin,
		Vector3[] playerSpawns )
	{
		var candidateMeshes = new List<int>();
		var meshCount = Math.Min( meshBoxes.Length, meshes.Length );
		for ( var m = 0; m < meshCount; m++ )
		{
			if ( (meshes[m].Flags & SkyMeshFlag) != 0 && meshBoxes[m].Contains( origin ) )
				candidateMeshes.Add( m );
		}

		if ( candidateMeshes.Count == 0 )
			return null;

		var positions = bsp.Lump<Vector3>( RespawnBsp.Vertices );
		var indices = bsp.Lump<ushort>( RespawnBsp.MeshIndices );
		var sorts = bsp.Lump<RespawnBsp.MaterialSortEntry>( RespawnBsp.MaterialSorts );
		var vertexLumps = new Dictionary<uint, ReadOnlyMemory<byte>>();

		BBox? bestShell = null;
		foreach ( var m in candidateMeshes )
		{
			var mesh = meshes[m];
			var type = mesh.Flags & VertexTypeMask;
			var (lumpId, stride) = VertexLumps[type];
			if ( !vertexLumps.TryGetValue( type, out var vertexData ) )
				vertexLumps[type] = vertexData = bsp.LumpMemory( lumpId );

			var candidate = FindContainingComponentBounds( mesh, origin, positions, indices, sorts, vertexData, stride )
				?? meshBoxes[m];
			if ( ContainsAnySpawn( candidate, playerSpawns ) )
				continue;
			if ( bestShell is null || candidate.Volume < bestShell.Value.Volume )
				bestShell = candidate;
		}

		return bestShell;
	}

	/// <summary>
	/// The room the sky_camera sits in: the smallest sky-walled mesh (mesh flag 0x4, the toolsskybox shell) holding the
	/// camera, split by connected components when a map merges the world shell with the sky room, and rejecting any
	/// candidate containing player spawns. Failing that, the meshes whose bounds hold the camera and lie outside the
	/// playable world.
	/// </summary>
	private static SkyRoom? FindSkyRoom( RespawnBsp bsp, List<Dictionary<string, string>> entities, BBox[] meshBoxes, RespawnBsp.MeshEntry[] meshes )
	{
		var camera = FindSkyCamera( entities );
		if ( camera is null )
			return null;
		var origin = ParseVector( camera.GetValueOrDefault( "origin" ) );
		var otherCameras = entities
			.Where( e => !ReferenceEquals( e, camera ) && e.GetValueOrDefault( "classname" ) == "sky_camera" )
			.Select( e => ParseVector( e.GetValueOrDefault( "origin" ) ) )
			.ToArray();
		var scale = float.TryParse( camera.GetValueOrDefault( "skyscale" ) ?? camera.GetValueOrDefault( "scale" ), System.Globalization.NumberStyles.Float,
			System.Globalization.CultureInfo.InvariantCulture, out var s ) && s > 0 ? s : 16;
		var playerSpawns = CollectPlayerSpawns( entities );
		if ( FindSkyShell( bsp, meshBoxes, meshes, origin, playerSpawns ) is { } walls )
			return new SkyRoom( walls, origin, scale, otherCameras, camera );
		var worldspawn = entities.FirstOrDefault( e => e.GetValueOrDefault( "classname" ) == "worldspawn" );
		BBox? world = worldspawn?.GetValueOrDefault( "world_mins" ) is { } mins && worldspawn.GetValueOrDefault( "world_maxs" ) is { } maxs
			? new BBox( ParseVector( mins ), ParseVector( maxs ) ) : null;
		BBox? room = null;
		foreach ( var box in meshBoxes )
		{
			var invalidFallback = !box.Contains( origin )
				|| (world is { } w && w.Overlaps( box ))
				|| ContainsAnySpawn( box, playerSpawns );
			if ( invalidFallback )
				continue;
			room = room is { } r ? r.AddBBox( box ) : box;
		}
		return room is { } bounds && !ContainsAnySpawn( bounds, playerSpawns )
			? new SkyRoom( bounds, origin, scale, otherCameras, camera )
			: null;
	}

	protected override void BuildScene()
	{
		OnSceneUnloaded();
		Host.SetActiveContentMap( MapName );
		Mount.Assets?.SetPreferredMap( MapName );
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var (pakLoads, pakSeconds) = (RespawnAssets.PakLoads, RespawnAssets.PakSeconds);
		try
		{
			var bsp = new RespawnBsp( Mount, path );
			var entities = bsp.EntityText().SelectMany( RespawnBsp.ParseEntities ).ToList();
			var meshBoxes = bsp.MeshBoxes();
			var bspModels = bsp.Lump<RespawnBsp.ModelEntry>( RespawnBsp.Models );
			var sky = FindSkyRoom( bsp, entities, meshBoxes, bsp.Lump<RespawnBsp.MeshEntry>( RespawnBsp.Meshes ) );
			if ( skybox && sky is null )
				return;
			// The map leaves out the sky room; when one skybox shell wraps multiple sky_cameras (e.g. mp_nexus's
			// level and intro rooms), the 3D skybox keeps only what is nearest the level's sky_camera.
			bool InSkyRoom( Vector3 position ) => sky is { } room && room.Bounds.Contains( position );
			bool BelongsToSelectedSky( Vector3 position ) => sky is { } room
				&& room.Bounds.Contains( position )
				&& !room.OtherCameras.Any( other => position.DistanceSquared( other ) < position.DistanceSquared( room.Origin ) );
			bool Keep( Vector3 position ) => skybox ? BelongsToSelectedSky( position ) : !InSkyRoom( position );

			// The skybox is a separate scaled scene, not a second instance of world CM.
			var worldCollision = skybox ? null : bsp.ReadWorldCollision();
			var useRenderMeshCollision = !skybox && worldCollision is null;
			if ( useRenderMeshCollision )
				Log.Warning( $"{path}: no world CM; using render mesh collision for model 0." );

			var world = new GameObject( true, skybox ? "3d skybox content" : "worldspawn" );
			if ( skybox )
			{
				world.Tags.Add( "skybox" );
				world.AddComponent<RespawnSkyboxProjection>();
				world.AddComponent<RespawnSkyboxFog>().Configure( ResolveSkyboxFog( entities, bspModels, sky.Value ) );
			}
			var sunEntity = FindEnvironment( entities );
			var worldLights = bsp.WorldLights();
			var skyColor = SkyColor( worldLights, sunEntity );
			var replaceAngelCityOcean = !skybox && MapName.Equals( "mp_angel_city", StringComparison.OrdinalIgnoreCase );
			var models = BuildModels( bsp, skyColor, worldLights, useRenderMeshCollision, meshBoxes, mesh => mesh < meshBoxes.Length && Keep( meshBoxes[mesh].Center ),
				replaceAngelCityOcean, worldCollision?.Inline, out var worldAggregates, out var angelCityOceanBounds );
			var worldSeconds = timer.Elapsed.TotalSeconds;
			if ( (models.Length > 0 && models[0] is not null) || worldAggregates.Count > 0 )
			{
				var geometry = new GameObject( true, "world" ) { Parent = world, IsStatic = true };
				geometry.Tags.Add( "world" );
				if ( models.Length > 0 && models[0] is { } worldModel )
				{
					if ( worldModel.MeshCount > 0 )
						geometry.AddComponent<ModelRenderer>().Model = worldModel;
					if ( useRenderMeshCollision )
					{
						var worldCollider = geometry.AddComponent<ModelCollider>();
						worldCollider.Static = true;
						worldCollider.Model = worldModel;
					}
				}
				BuildWorldAggregates( geometry, worldAggregates );
			}
			if ( angelCityOceanBounds is { } oceanBounds )
				BuildAngelCityOcean( world, oceanBounds );
			if ( worldCollision is not null )
				BuildWorldCollision( bsp, world, worldCollision );
			if ( !skybox )
			{
				BuildLightProbeVolumes( bsp, world, skyColor, worldLights, Keep );
				BuildEnvironmentMaps( entities, world );
			}
			var staticProps = bsp.StaticProps();
			// Release the raw BSP buffer before loading static prop models, RPaks and the 3D skybox scene.
			bsp = null;

			BuildStaticProps( staticProps, world, Keep );
			var propSeconds = timer.Elapsed.TotalSeconds - worldSeconds;
			BuildEntities( entities, models, worldLights, sunEntity, skyColor, world, Keep );
			if ( !skybox )
			{
				BuildHeightFog( entities, bspModels, world );
				BuildColorCorrection( entities, bspModels, world );
			}
			if ( !skybox && sky is { } skyRoom )
			{
				var skyboxPath = $"mount://{Host.Ident}/{path}_skybox.scene";
				var go = new GameObject( true, "3d skybox" )
				{
					Parent = world,
					LocalPosition = -skyRoom.Origin * skyRoom.Scale,
					LocalScale = new Vector3( skyRoom.Scale )
				};
				var component = go.AddComponent<Skybox3D>( false );
				component.SkyboxScene = SceneFile.Load( skyboxPath ) ?? throw new InvalidOperationException( $"{path}: could not load skybox scene '{skyboxPath}'." );
				component.Enabled = true;
			}
			Log.Info( $"{path}{(skybox ? " skybox" : "")}: built in {timer.Elapsed.TotalSeconds:0.0}s (world {worldSeconds:0.0}s, static props {propSeconds:0.0}s, "
				+ $"{RespawnAssets.PakLoads - pakLoads} RPak loads taking {RespawnAssets.PakSeconds - pakSeconds:0.0}s)" );
		}
		finally
		{
			ClearPendingInlineCollision();
			if ( !skybox )
				Mount.Assets?.ReleaseMapCache();
		}
	}

	protected override void OnSceneUnloaded()
	{
		ReleaseRetiredResources();
		// Retire a whole generation together: old scenes can still draw through ModelRenderer,
		// AggregateRenderer or SceneModelInstances after the next map has started loading.
		var current = new RetainedMapResources( _models, _mapMaterials, _mapTextures, _gradingTexture, _probeTextures );
		if ( ResourcesInUse( current ) )
		{
			lock ( _retainedLock )
				_retainedResources.Add( current );
		}
		else
			Release( current );

		_mapMaterials.Clear();
		_mapTextures.Clear();
		_models.Clear();
		_entityModels.Clear();
		_modelContents.Clear();
		_worldPhysics.Clear();
		_inlineCollision.Clear();
		ClearPendingInlineCollision();
		_gradingTexture = null;
		_probeTextures = null;

		if ( !skybox )
		{
			Host.ClearActiveContentMap( MapName );
			Mount.Assets?.ClearPreferredMap( MapName );
			Mount.Assets?.ReleaseMapCache();
		}
	}

	private static void ReleaseRetiredResources()
	{
		lock ( _retainedLock )
		{
			for ( var i = _retainedResources.Count - 1; i >= 0; i-- )
			{
				if ( ResourcesInUse( _retainedResources[i] ) ) continue;
				Release( _retainedResources[i] );
				_retainedResources.RemoveAt( i );
			}
		}
	}

	private static void Release( RetainedMapResources resources )
	{
		foreach ( var material in resources.Materials )
			material.ReleaseCopy();
		foreach ( var texture in resources.Textures )
			texture.Dispose();
		resources.Grading?.Dispose();
		resources.Probes?.Dispose();
	}

	private static bool ResourcesInUse( RetainedMapResources resources )
	{
		if ( resources.Models.Length > 0 )
		{
			var owned = resources.Models.ToHashSet();
			if ( LiveScenes.Any( scene => SceneUsesModels( scene, owned ) ) )
				return true;
		}
		if ( resources.Grading is not null && LiveScenes.Any( scene => scene.GetComponentsInChildren<ColorGrading>( true ).Any( grading => grading.LookupTexture == resources.Grading ) ) )
			return true;
		return resources.Probes is not null && LiveScenes.Any( scene => scene.GetComponentsInChildren<LightProbeVolume>( true ).Any( volume => UsesProbeTextures( resources.Probes, volume ) ) );
	}

	private static bool SceneUsesModels( Scene scene, HashSet<Model> owned )
	{
		foreach ( var renderer in scene.GetComponentsInChildren<ModelRenderer>( true ) )
			if ( renderer.Model is { } model && owned.Contains( model ) ) return true;
		foreach ( var renderer in scene.GetComponentsInChildren<AggregateRenderer>( true ) )
			if ( renderer.Model is { } model && owned.Contains( model ) ) return true;
		foreach ( var collider in scene.GetComponentsInChildren<ModelCollider>( true ) )
			if ( collider.Model is { } model && owned.Contains( model ) ) return true;
		foreach ( var instancer in scene.GetComponentsInChildren<R2.RespawnPropInstancer>( true ) )
			foreach ( var batch in instancer.Batches )
				if ( batch.Model is { } model && owned.Contains( model ) ) return true;
		return false;
	}

	private static bool UsesProbeTextures( BspProbeTextures probes, LightProbeVolume volume ) =>
		probes.Contains( volume.Texture ) || probes.Contains( volume.IndicesTexture ) || probes.Contains( volume.ScalarsTexture );

	private Texture TrackTexture( Texture texture )
	{
		if ( texture is not null )
			_mapTextures.Add( texture );
		return texture;
	}

	private static readonly Dictionary<uint, (int Lump, int Stride)> VertexLumps = new()
	{
		[0x000] = (RespawnBsp.VertsLitFlat, 36),
		[0x200] = (RespawnBsp.VertsLitBump, 44),
		[0x400] = (RespawnBsp.VertsUnlit, 20),
		[0x600] = (RespawnBsp.VertsUnlitTs, 28),
	};

	private const float WorldAggregateChunkSize = 2048f;

	/// <summary>AggregateRenderer and SceneModelInstances require opaque depth-writing shaders; decals and water render on their own.</summary>
	private static bool CanUseGpuDrivenBatch( Material material ) =>
		!material.Flags.IsTranslucent
		&& material.ShaderName is not ("shaders/source1/r2_decal.shader" or "shaders/source1/r2_water.shader" or "shaders/source1/water.shader" or "shaders/water.shader");
	private readonly record struct WorldAggregate( Model Model, List<AggregateFragmentInfo> Fragments );

	private static void BuildWorldAggregates( GameObject geometry, List<WorldAggregate> aggregates )
	{
		foreach ( var aggregate in aggregates )
		{
			var child = new GameObject( true, aggregate.Model.ResourceName )
			{
				Parent = geometry,
				IsStatic = true
			};
			child.Tags.Add( "world" );
			var renderer = child.AddComponent<AggregateRenderer>( false );
			renderer.Fragments = aggregate.Fragments;
			renderer.Model = aggregate.Model;
			renderer.Enabled = true;
		}
	}

	/// <summary>Every BSP model; opaque world geometry is spatially chunked into <see cref="AggregateRenderer"/> fragments for GPU culling.</summary>
	private Model[] BuildModels( RespawnBsp bsp, Vector3 skyColor, RespawnBsp.WorldLight[] worldLights, bool worldRenderMeshCollision, BBox[] meshBoxes, Func<int, bool> includeMesh,
		bool replaceAngelCityOcean, IReadOnlyDictionary<int, IReadOnlyDictionary<uint, RespawnWorldCollision.Group>> inlineCollision,
		out List<WorldAggregate> worldAggregates, out BBox? angelCityOceanBounds )
	{
		worldAggregates = [];
		angelCityOceanBounds = null;
		var realTime = bsp.RealTimeLightPages();
		var lightTable = bsp.RealTimeLightTable();
		// Lazily create the world lights GPU texture only if at least one lightmap page actually uses realtime lights.
		var lightData = worldLights.Length > 0 && realTime.Length > 0 && lightTable.Length > 0
			? new Lazy<Texture>( () => TrackTexture( CreateWorldLightTexture( worldLights ) ) ) : null;
		// Pages become textures when a mesh first uses one, so the skybox doesn't upload the whole map's.
		var pages = bsp.LightmapPages();
		var lightmaps = pages.Select( ( page, i ) => new Lazy<Lightmap>( () => new Lightmap(
			TrackTexture( CreateLightmapTexture( page.Width, page.Height, page.Color.Span ) ),
			TrackTexture( CreateLightmapTexture( page.Width, page.Height, page.Direction.Span ) ),
			lightData is not null && i < realTime.Length ? TrackTexture( CreateLightIdTexture( page.Width, page.Height, realTime[i].Color.Span, lightTable, worldLights ) ) : null,
			lightData is not null && i < realTime.Length ? TrackTexture( CreateLightmapTexture( page.Width, page.Height, realTime[i].Direction.Span ) ) : null,
			lightData is not null && i < realTime.Length ? lightData.Value : null ) ) ).ToArray();
		var skyLight = new Color( skyColor.x, skyColor.y, skyColor.z );
		var names = bsp.TextureNames();
		var sorts = bsp.Lump<RespawnBsp.MaterialSortEntry>( RespawnBsp.MaterialSorts );
		var meshes = bsp.Lump<RespawnBsp.MeshEntry>( RespawnBsp.Meshes );
		var indices = bsp.Lump<ushort>( RespawnBsp.MeshIndices );
		var positions = bsp.Lump<Vector3>( RespawnBsp.Vertices );
		var normals = bsp.Lump<Vector3>( RespawnBsp.Normals );
		var vertexData = VertexLumps.ToDictionary( v => v.Key, v => bsp.LumpMemory( v.Value.Lump ) );
		var materials = new Dictionary<string, Material>();
		var waterVertexColorMaterials = new Dictionary<string, Material>();
		var variants = new Dictionary<(string Name, int Lightmap), Material>();
		var result = new List<Model>();

		foreach ( var (modelIndex, model) in bsp.Lump<RespawnBsp.ModelEntry>( RespawnBsp.Models ).Index() )
		{
			var useAggregates = !skybox && modelIndex == 0;
			var groups = new Dictionary<(string Name, int Lightmap), (List<Vertex> Vertices, List<int> Indices, Dictionary<long, int> Map)>();
			// Inline models with native CM never derive physics from render meshes; the latter lose tools clips and include water.
			var buildCollision = modelIndex == 0 ? worldRenderMeshCollision : !skybox && !HasUsableInlineCollision( inlineCollision, modelIndex );
			var aggregateGroups = new Dictionary<(string Name, int Lightmap), Dictionary<(int X, int Y), (List<Vertex> Vertices, List<int> Indices, Dictionary<long, int> Map)>>();
			var collision = (Positions: new List<Vector3>(), Indices: new List<int>());
			for ( var m = model.FirstMesh; m < model.FirstMesh + model.MeshCount && m < meshes.Length; m++ )
			{
				if ( !includeMesh( m ) )
					continue;
				var mesh = meshes[m];
				var sort = sorts[mesh.MaterialSort];
				var name = names[sort.TexData];
				if ( name.StartsWith( "tools/" ) )
					continue;
				var type = mesh.Flags & 0x600;
				var (_, stride) = VertexLumps[type];
				var data = vertexData[type];
				if ( modelIndex == 0 && replaceAngelCityOcean && name.Equals( AngelCityOceanMaterial, StringComparison.OrdinalIgnoreCase ) )
				{
					for ( var t = 0; t < mesh.TriangleCount * 3; t++ )
					{
						var vertex = sort.FirstVertex + indices[mesh.FirstIndex + t];
						var position = positions[BinaryPrimitives.ReadInt32LittleEndian( data.Span[(vertex * stride)..] )];
						angelCityOceanBounds = angelCityOceanBounds is { } bounds ? bounds.AddPoint( position ) : new BBox( position, position );
					}
					continue;
				}
				if ( !materials.TryGetValue( name, out var material ) )
					materials[name] = material = LoadWorldMaterial( name );
				if ( material is null || Mount.Assets?.IsEffectCard( material ) == true )
					continue;
				// Lit vertex types (flat, bump) carry RGBA8 vertex colour at +16 and lightmap coordinates at +20; unlit ones have none.
				var lit = type is 0x000 or 0x200;
				var isWater = Mount.Assets?.IsWaterMaterial( material ) == true;
				if ( isWater && lit )
				{
					if ( !waterVertexColorMaterials.TryGetValue( name, out var waterVertexColorMaterial ) )
						waterVertexColorMaterials[name] = waterVertexColorMaterial = CreateWorldWaterVertexColorMaterial( name ) ?? material;
					material = waterVertexColorMaterial;
				}
				var lightmap = lit && !isWater && sort.Lightmap >= 0 && sort.Lightmap < lightmaps.Length ? sort.Lightmap : -1;
				var key = (name, lightmap);
				if ( !variants.TryGetValue( key, out var variant ) )
					variants[key] = variant = isWater ? material : (lightmap < 0
						? CreateWorldVertexColorMaterial( name )
						: CreateLightmappedMaterial( name, lightmap, lightmaps[lightmap].Value, skyLight )) ?? material;

				(List<Vertex> Vertices, List<int> Indices, Dictionary<long, int> Map) group;
				if ( useAggregates && CanUseGpuDrivenBatch( variant ) && m < meshBoxes.Length )
				{
					var center = meshBoxes[m].Center;
					var cell = ((int)MathF.Floor( center.x / WorldAggregateChunkSize ), (int)MathF.Floor( center.y / WorldAggregateChunkSize ));
					if ( !aggregateGroups.TryGetValue( key, out var cells ) )
						aggregateGroups[key] = cells = [];
					if ( !cells.TryGetValue( cell, out group ) )
						cells[cell] = group = ([], [], []);
				}
				else if ( !groups.TryGetValue( key, out group ) )
				{
					groups[key] = group = ([], [], []);
				}
				for ( var t = 0; t < mesh.TriangleCount * 3; t++ )
				{
					var vertex = sort.FirstVertex + indices[mesh.FirstIndex + t];
					var vertexKey = ((long)type << 32) | (uint)vertex;
					if ( !group.Map.TryGetValue( vertexKey, out var mapped ) )
					{
						var record = data.Span[(vertex * stride)..];
						var position = positions[BinaryPrimitives.ReadInt32LittleEndian( record )];
						var normal = normals[BinaryPrimitives.ReadInt32LittleEndian( record[4..] )];
						var uv = RespawnBsp.ReadVector2( record[8..] );
						var vertexColor = lit ? new Color32( record[16], record[17], record[18], record[19] ) : Color32.White;
						var lightmapUv = lit ? RespawnBsp.ReadVector2( record[20..] ) : Vector2.Zero;
						mapped = group.Vertices.Count;
						group.Map.Add( vertexKey, mapped );
						group.Vertices.Add( new Vertex( position, normal, Vector3.Zero, new Vector4( uv.x, uv.y, 0, 0 ) )
						{
							Color = vertexColor,
							TexCoord1 = new Vector4( lightmapUv.x, lightmapUv.y, 0, 0 )
						} );
					}
					group.Indices.Add( mapped );
					// Respawn winds triangles the other way round from the engine; swap the last two corners.
					if ( t % 3 == 2 )
						(group.Indices[^1], group.Indices[^2]) = (group.Indices[^2], group.Indices[^1]);
				}
			}
			if ( groups.Count == 0 && aggregateGroups.Count == 0 )
			{
				result.Add( null );
				continue;
			}

			// Pack opaque world chunks into AggregateRenderer models (matching Source 1 Map.World.cs) for GPU culling.
			var maxFragments = AggregateRenderer.MaxFragments;
			var aggregateIndex = 0;
			foreach ( var (key, cells) in aggregateGroups )
			{
				var chunks = cells.Values.Where( c => c.Vertices.Count > 0 && c.Indices.Count > 0 ).ToArray();
				for ( var offset = 0; offset < chunks.Length; offset += maxFragments )
				{
					var batch = chunks.AsSpan( offset, Math.Min( maxFragments, chunks.Length - offset ) );
					var totalVerts = 0;
					var totalIndices = 0;
					foreach ( var chunk in batch )
					{
						totalVerts += chunk.Vertices.Count;
						totalIndices += chunk.Indices.Count;
					}
					var mergedVerts = new Vertex[totalVerts];
					var mergedIndices = new int[totalIndices];
					var fragments = new List<AggregateFragmentInfo>( batch.Length );
					BBox? totalBounds = null;
					var vertOffset = 0;
					var idxOffset = 0;
					foreach ( var chunk in batch )
					{
						var chunkSpan = CollectionsMarshal.AsSpan( chunk.Vertices );
						ComputeTangents( chunkSpan, chunk.Indices );
						chunkSpan.CopyTo( mergedVerts.AsSpan( vertOffset ) );
						CollectionsMarshal.AsSpan( chunk.Indices ).CopyTo( mergedIndices.AsSpan( idxOffset ) );
						var chunkBounds = new BBox( chunkSpan[0].Position, chunkSpan[0].Position );
						foreach ( var v in chunkSpan )
							chunkBounds = chunkBounds.AddPoint( v.Position );
						if ( buildCollision )
						{
							var colStart = collision.Positions.Count;
							foreach ( var v in chunkSpan )
								collision.Positions.Add( v.Position );
							foreach ( var idx in chunk.Indices )
								collision.Indices.Add( colStart + idx );
						}
						totalBounds = totalBounds?.AddBBox( chunkBounds ) ?? chunkBounds;
						fragments.Add( new AggregateFragmentInfo( chunkBounds ) );
						vertOffset += chunk.Vertices.Count;
						idxOffset += chunk.Indices.Count;
					}

					var mat = variants[key];
					var aggMesh = new Mesh( mat );
					aggMesh.CreateVertexBuffer( mergedVerts.Length, mergedVerts );
					aggMesh.CreateIndexBuffer( mergedIndices.Length, mergedIndices );
					aggMesh.Bounds = totalBounds!.Value;
					aggMesh.SetVertexRange( 0, batch[0].Vertices.Count );
					aggMesh.SetIndexRange( 0, batch[0].Indices.Count );
					vertOffset = batch[0].Vertices.Count;
					idxOffset = batch[0].Indices.Count;
					for ( var i = 1; i < batch.Length; i++ )
					{
						aggMesh.AddSubMesh( mat, idxOffset, batch[i].Indices.Count, vertOffset, batch[i].Vertices.Count );
						vertOffset += batch[i].Vertices.Count;
						idxOffset += batch[i].Indices.Count;
					}
					var aggModel = Model.Builder
						.WithName( $"source1/{Host.Ident}/{path}/world_agg_{aggregateIndex++}.vmdl" )
						.AddMesh( aggMesh )
						.WithViewBounds( totalBounds.Value )
						.Create();
					_models.Add( aggModel );
					worldAggregates.Add( new WorldAggregate( aggModel, fragments ) );
				}
			}

			// A .vmdl resource name lets the serialized scene find the model again; the loader keeps it alive.
			var builder = Model.Builder.WithName( $"source1/{Host.Ident}/{path}/{(skybox ? "skybox_" : "")}{(modelIndex == 0 ? "world" : $"brush_{modelIndex}")}.vmdl" );
			foreach ( var (key, group) in groups )
			{
				var vertices = CollectionsMarshal.AsSpan( group.Vertices );
				ComputeTangents( vertices, group.Indices );
				var renderMesh = new Mesh( variants[key] );
				renderMesh.CreateVertexBuffer( group.Vertices.Count, group.Vertices );
				renderMesh.CreateIndexBuffer( group.Indices.Count, group.Indices );
				var bounds = new BBox( vertices[0].Position, vertices[0].Position );
				foreach ( var vertex in vertices )
					bounds = bounds.AddPoint( vertex.Position );
				renderMesh.Bounds = bounds;
				builder.AddMesh( renderMesh );

				if ( !buildCollision ) continue;
				var start = collision.Positions.Count;
				foreach ( var vertex in vertices )
					collision.Positions.Add( vertex.Position );
				foreach ( var index in group.Indices )
					collision.Indices.Add( start + index );
			}
			if ( buildCollision && collision.Indices.Count > 0 )
				builder.AddCollisionMesh( collision.Positions, collision.Indices );
			var created = groups.Count > 0 || (buildCollision && collision.Indices.Count > 0) ? builder.Create() : null;
			if ( created is not null )
				_models.Add( created );
			result.Add( created );
		}
		return result.ToArray();
	}

	/// <summary>Replaces mp_angel_city's flat ocean plane locally with a finite <see cref="WaterBody"/>.</summary>
	private static void BuildAngelCityOcean( GameObject world, BBox oceanBounds )
	{
		var ocean = new GameObject( true, "ocean" )
		{
			Parent = world,
			LocalPosition = new Vector3( oceanBounds.Center.x, oceanBounds.Center.y, oceanBounds.Maxs.z )
		};
		var water = ocean.AddComponent<WaterBody>( false );
		water.Ocean = false;
		water.Size = new Vector2( oceanBounds.Size.x, oceanBounds.Size.y );
		water.Depth = 512f;
		water.Material = Material.Load( "materials/water/blue.water.vmat" );
		water.Waves = true;
		water.WaveHeight = 4f;
		water.WaveLength = 512f;
		water.WaveWidth = 512f;
		water.WaveSteepness = 0.25f;
		water.WaveSpeed = 0.75f;
		water.Reflections = WaterBody.ReflectionType.ScreenSpace;
		water.ReflectionEnvironment = WaterBody.EnvironmentMode.Sky;
		water.Enabled = true;
	}

	/// <summary>
	/// RPak material, else a VMT shipped in the VPKs. Names with neither are dev and effect surfaces (team edge
	/// detection, holo grids, debugempty) that need Respawn's own shaders; they are left out rather than drawn as errors.
	/// </summary>
	private Material LoadWorldMaterial( string name )
	{
		if ( Mount.LoadExternalMaterial( name ) is { } material )
			return material;
		// Its VPK VMT is a "Basic" one, which would now draw; the game draws nothing.
		if ( name.Equals( "debug/debugempty", StringComparison.OrdinalIgnoreCase ) )
			return null;
		var vmt = $"materials/{name}.vmt";
		return Host.GetContentPath( vmt ) is null ? HoloGrid( name ) : Host.LoadContentMaterial( vmt );
	}

	/// <summary>
	/// mp_wargames' holo_map_grid variants are in neither the paks nor the VPKs; only the light blue one has a VMT, so the
	/// others are it retinted (linear tints, its own being $color2 [1 1.7 2]).
	/// </summary>
	private Material HoloGrid( string name )
	{
		const string prefix = "world/utility/holo_map_grid_", blue = prefix + "light_blue";
		if ( !name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) || name.Equals( blue, StringComparison.OrdinalIgnoreCase )
			|| LoadWorldMaterial( blue ) is not { } source )
			return null;
		if ( name.Contains( "light_blue", StringComparison.OrdinalIgnoreCase ) )
			return source;
		var material = source.CreateCopy( $"source1/{Host.Ident}/materials/{name}.vmat" );
		_mapMaterials.Add( material );
		material.Set( "g_vSourceColorTint", name.Contains( "red", StringComparison.OrdinalIgnoreCase ) ? new Vector3( 4.6f, 0.15f, 0.1f ) : new Vector3( 4.6f, 1.2f, 0.1f ) );
		return material;
	}

	private static Texture CreateLightmapTexture( int width, int height, ReadOnlySpan<byte> rgba ) => new Texture2DBuilder()
		.WithFormat( ImageFormat.RGBA8888 )
		.WithSize( width, height )
		.WithData( rgba )
		.WithStaticUsage()
		.Finish();

	/// <summary>One lightmap page's textures, and the map's light data its real-time lights index.</summary>
	private sealed record Lightmap( Texture Color, Texture Direction, Texture LightIds, Texture LightVisibility, Texture Lights );

	/// <summary>A map-scoped RPak world material with vertex colors enabled, leaving shared prop materials untouched.</summary>
	private Material CreateWorldVertexColorMaterial( string name )
	{
		var normalized = RespawnAssets.NormalizeName( name );
		var baseResourceName = $"source1/{Host.Ident}/materials/{normalized}.vmat";
		var copyResourceName = $"source1/{Host.Ident}/{path}/world/{normalized}.vmat";
		var material = Mount.Assets?.CreateMaterialCopy( name, baseResourceName, copyResourceName );
		if ( material is null )
			return null;
		_mapMaterials.Add( material );
		material.SetFeature( "F_R2_VERTEX_COLOR", 1 );
		return material;
	}

	/// <summary>Enables BSP COLOR0 alpha for world water without affecting prop meshes that lack COLOR0.</summary>
	private Material CreateWorldWaterVertexColorMaterial( string name )
	{
		var normalized = RespawnAssets.NormalizeName( name );
		var baseResourceName = $"source1/{Host.Ident}/materials/{normalized}.vmat";
		var copyResourceName = $"source1/{Host.Ident}/{path}/world-water/{normalized}.vmat";
		var material = Mount.Assets?.CreateMaterialCopy( name, baseResourceName, copyResourceName );
		if ( material is null )
			return null;
		_mapMaterials.Add( material );
		material.SetFeature( "F_R2_VERTEX_ALPHA", 1 );
		return material;
	}

	/// <summary>An RPak material lit by one baked lightmap page. VMT fallbacks keep dynamic lighting.</summary>
	private Material CreateLightmappedMaterial( string name, int page, Lightmap lightmap, Color skyLight )
	{
		var normalized = RespawnAssets.NormalizeName( name );
		var baseResourceName = $"source1/{Host.Ident}/materials/{normalized}.vmat";
		var copyResourceName = $"source1/{Host.Ident}/{path}/lightmap{page}/{normalized}.vmat";
		var material = Mount.Assets?.CreateMaterialCopy( name, baseResourceName, copyResourceName );
		if ( material is null )
			return null;
		_mapMaterials.Add( material );
		material.SetFeature( "F_LIGHTMAP", 1 );
		material.SetFeature( "F_R2_VERTEX_COLOR", 1 );
		material.Set( "g_tLightmapColor", lightmap.Color );
		material.Set( "g_tLightmapDirection", lightmap.Direction );
		material.Set( "g_vSkyLightColor", new Vector3( skyLight.r, skyLight.g, skyLight.b ) );
		material.Set( "g_flLightmapScale", LightScale );
		var hasRealTime = lightmap.LightIds is not null;
		material.Set( "g_flR2HasRealTimeLights", hasRealTime ? 1f : 0f );
		material.Set( "g_tR2RealTimeLightIds", hasRealTime ? lightmap.LightIds : Texture.Black );
		material.Set( "g_tR2RealTimeLightVisibility", hasRealTime ? lightmap.LightVisibility : Texture.Black );
		material.Set( "g_tR2WorldLights", hasRealTime ? lightmap.Lights : Texture.Black );
		return material;
	}

	/// <summary>
	/// The map's world lights as the world shader's HardwareLight records, four RGBA32F texels per light (a row each):
	/// (pos, rcpMaxRadius), (color, kind: 1 inverse-square falloff, 2 spot, 4 not a real-time light), (spotDir, spotBias),
	/// (spotExpSel, attenLinear, attenQuadratic, rcpMaxRadiusSq). Respawn's lights carry their falloff as a window that
	/// reaches zero at their radius (1 + linear d + quadratic d²); flag 0x20 marks the inverse-square ones instead, whose
	/// intensities are in the thousands. Spots fade linearly from stopdot2 to stopdot, squared as their exponent nears 2.
	/// </summary>
	private static Texture CreateWorldLightTexture( RespawnBsp.WorldLight[] lights )
	{
		var data = new byte[lights.Length * 4 * 16];
		for ( var i = 0; i < lights.Length; i++ )
		{
			var light = lights[i];
			var radius = light.Radius > 0 ? light.Radius : 0;
			var rcp = radius > 0 ? 1 / radius : 0;
			var kind = (light.Flags & 0x20) != 0 ? 1 : 0;
			var spotDir = Vector3.Zero;
			var spotBias = 0f;
			if ( light.Type == RespawnBsp.SpotLight )
			{
				kind |= 2;
				var k = 1 / MathF.Max( light.StopDot - light.StopDot2, 1e-4f );
				spotDir = -light.Normal * k;
				spotBias = -light.StopDot2 * k;
			}
			if ( light.Type is not (RespawnBsp.PointLight or RespawnBsp.SpotLight) )
				kind |= 4; // the sun stays s&box's shadowed directional light; sky ambient is the lightmaps' sky term
			float[] texels =
			[
				light.Origin.x, light.Origin.y, light.Origin.z, rcp,
				light.Intensity.x, light.Intensity.y, light.Intensity.z, kind,
				spotDir.x, spotDir.y, spotDir.z, spotBias,
				Math.Clamp( light.Exponent - 1, 0, 1 ), light.Linear * radius, light.Quadratic * radius * radius, rcp * rcp,
			];
			for ( var t = 0; t < texels.Length; t++ )
				BinaryPrimitives.WriteSingleLittleEndian( data.AsSpan( (i * 16 + t) * 4 ), texels[t] );
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA32323232F ).WithSize( 4, lights.Length ).WithData( data ).WithStaticUsage().Finish();
	}

	/// <summary>
	/// A real-time-light page's light IDs resolved to world light indices, as the world shader resolves them: each texel's
	/// uint packs a page in its top byte and four 6-bit slots (63 empty) below; page * 63 + slot indexes the light table.
	/// Stored as 16-bit channels (65535 none) so the shader reads them exactly; lights that aren't real-time ones (the sun,
	/// sky ambient) are left out here, as the game's loop skips them.
	/// </summary>
	private static Texture CreateLightIdTexture( int width, int height, ReadOnlySpan<byte> ids, ushort[] table, RespawnBsp.WorldLight[] lights )
	{
		var data = new byte[width * height * 8];
		for ( var texel = 0; texel < width * height; texel++ )
		{
			var packed = BinaryPrimitives.ReadUInt32LittleEndian( ids[(texel * 4)..] );
			var page = (int)(packed >> 24);
			for ( var slot = 0; slot < 4; slot++ )
			{
				var field = (int)(packed >> (slot * 6)) & 63;
				var index = field == 63 || page * 63 + field >= table.Length ? ushort.MaxValue : table[page * 63 + field];
				if ( index < lights.Length && lights[index].Type is not (RespawnBsp.PointLight or RespawnBsp.SpotLight) )
					index = ushort.MaxValue;
				BinaryPrimitives.WriteUInt16LittleEndian( data.AsSpan( texel * 8 + slot * 2 ), index );
			}
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA16161616 ).WithSize( width, height ).WithData( data ).WithStaticUsage().Finish();
	}

	/// <summary>
	/// The sky's colour from the map's sky-ambient world light matching the chosen light_environment,
	/// falling back to the brightest sky-ambient light when no entity match is available.
	/// </summary>
	private static Vector3 SkyColor( RespawnBsp.WorldLight[] lights, Dictionary<string, string> environment )
	{
		var skyLights = lights.Where( light => light.Type == RespawnBsp.SkyAmbientLight ).ToArray();
		if ( skyLights.Length == 0 )
			return Vector3.Zero;
		if ( environment is not null )
		{
			if ( environment.ContainsKey( "origin" ) )
			{
				var origin = ParseVector( environment.GetValueOrDefault( "origin" ) );
				var nearest = skyLights.MinBy( light => light.Origin.DistanceSquared( origin ) );
				if ( nearest.Origin.DistanceSquared( origin ) <= 4f )
					return nearest.Intensity;
			}
			var index = LightEnvironmentIndex( environment );
			if ( index >= 0 && index < skyLights.Length )
				return skyLights[index].Intensity;
		}
		return skyLights.MaxBy( light => light.Intensity.x + light.Intensity.y + light.Intensity.z ).Intensity;
	}

	private static void ComputeTangents( Span<Vertex> vertices, List<int> indices )
	{
		var tangents = new Vector3[vertices.Length];
		for ( var i = 0; i + 2 < indices.Count; i += 3 )
		{
			var (a, b, c) = (vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
			var edge1 = b.Position - a.Position;
			var edge2 = c.Position - a.Position;
			var du1 = b.TexCoord0.x - a.TexCoord0.x;
			var dv1 = b.TexCoord0.y - a.TexCoord0.y;
			var du2 = c.TexCoord0.x - a.TexCoord0.x;
			var dv2 = c.TexCoord0.y - a.TexCoord0.y;
			var determinant = du1 * dv2 - du2 * dv1;
			if ( MathF.Abs( determinant ) < 1e-12f )
				continue;
			var tangent = (edge1 * dv2 - edge2 * dv1) / determinant;
			tangents[indices[i]] += tangent;
			tangents[indices[i + 1]] += tangent;
			tangents[indices[i + 2]] += tangent;
		}
		for ( var i = 0; i < vertices.Length; i++ )
		{
			var normal = vertices[i].Normal;
			var tangent = tangents[i] - normal * Vector3.Dot( normal, tangents[i] );
			if ( tangent.LengthSquared < 1e-12f )
				tangent = Vector3.Cross( MathF.Abs( normal.z ) > 0.9f ? Vector3.Forward : Vector3.Up, normal );
			vertices[i].Tangent = new Vector4( tangent.Normal, -1 );
		}
	}

	private const byte SolidNone = 0;
	private const byte StaticPropNoShadow = 0x10;
	private const int MinInstancedPropsPerModel = 2;
	private const float MinShadowCastingPropSize = 128f;
	private const float PropInstanceChunkSize = 2048f;
	private const float DrawDistanceBucketStep = 1000f;
	private const float DefaultGrassMaxDrawDistance = 2200f;
	private const float DefaultGroundFoliageMaxDrawDistance = 3200f;
	// Ground foliage and short-fade props use 2048u spatial chunks for AABB distance culling (SceneModelInstances.Fade is engine-internal).
	private const float MaxCullableDrawDistance = 4500f;

	private readonly record struct ChunkKey( int Model, bool CastShadows, int MaxDrawDistBucket, int CellX, int CellY );

	private sealed class ChunkBuilder( Model model, bool castShadows, float maxDrawDistance )
	{
		public readonly Model Model = model;
		public readonly bool CastShadows = castShadows;
		public readonly float MaxDrawDistance = maxDrawDistance;
		public readonly List<Transform> Transforms = [];
		public Vector3 BoundsMins = new( float.PositiveInfinity );
		public Vector3 BoundsMaxs = new( float.NegativeInfinity );
	}

	private sealed class StaticPropAsset( Model model, bool canInstance, float defaultFadeDistance, uint modelContents, PhyFile.Solid mergeableSolid, bool hasUnmergedPhysics )
	{
		public readonly Model Model = model;
		public readonly bool CanInstance = canInstance;
		public readonly float DefaultFadeDistance = defaultFadeDistance;
		public readonly uint ModelContents = modelContents;
		public readonly PhyFile.Solid MergeableSolid = mergeableSolid;
		public readonly bool HasUnmergedPhysics = hasUnmergedPhysics;
		public Model FallbackColliderModel;
		public bool FallbackColliderLoaded;
	}

	// Retail static-prop contents expansion (engine.dll 0x1801affc4..0x1801b0007).
	private static uint StaticPropContents( uint modelContents, uint flagsRemove )
	{
		var contents = modelContents;
		if ( contents == 0 || (contents & 1) != 0 ) contents = (contents & ~1u) | 0x00EB0280u;
		if ( (contents & 2) != 0 ) contents = (contents & 0xFFF7FFFDu) | 0x00E30240u;
		if ( (contents & 8) != 0 ) contents = (contents & 0xFFB7FFF7u) | 0x00A30240u;
		return contents & ~flagsRemove;
	}

	/// <summary>Static props, lit by the map's light probe volumes like everything else without lightmaps.</summary>
	private void BuildStaticProps( (string[] Models, RespawnBsp.StaticProp[] Props) staticProps, GameObject world, Func<Vector3, bool> keep )
	{
		var (names, props) = staticProps;
		if ( props.Length == 0 )
			return;
		var parent = new GameObject( true, "static_props" ) { Parent = world, IsStatic = true };

		var eligibleCounts = new int[names.Length];
		if ( !skybox )
		{
			for ( var p = 0; p < props.Length; p++ )
			{
				var prop = props[p];
				if ( IsInstanceEligible( prop, names.Length ) && keep( prop.Origin ) )
					eligibleCounts[prop.Model]++;
			}
		}

		var assets = new Dictionary<int, StaticPropAsset>();
		var collisionMerger = skybox ? null : new StaticPropCollisionMerger( this );
		var chunks = new Dictionary<ChunkKey, ChunkBuilder>();
		for ( var p = 0; p < props.Length; p++ )
		{
			var prop = props[p];
			if ( (uint)prop.Model >= names.Length || !keep( prop.Origin ) )
				continue;

			var modelPath = names[prop.Model];
			if ( !assets.TryGetValue( prop.Model, out var asset ) )
				assets[prop.Model] = asset = LoadStaticPropAsset( modelPath );
			if ( asset is null )
				continue;

			var scale = float.IsFinite( prop.Scale ) && prop.Scale > 0f ? prop.Scale : 1f;
			var rotation = prop.Angles.ToRotation();
			var castShadows = (prop.Flags & StaticPropNoShadow) == 0 && !IsGroundFoliageModel( modelPath ) && ShouldPropCastShadows( asset.Model, scale );
			var collisionContents = StaticPropContents( asset.ModelContents, prop.CollisionFlagsRemove );
			var wantsCollision = !skybox && prop.SolidType != SolidNone && collisionContents != 0 && HasActiveCollisionGroup( collisionContents );
			var mergedCollision = false;
			if ( wantsCollision && asset.MergeableSolid is not null )
				mergedCollision = collisionMerger.Add( asset.MergeableSolid, new Transform( prop.Origin, rotation, scale ), collisionContents );

			if ( !skybox && asset.CanInstance && IsInstanceEligible( prop, names.Length ) && eligibleCounts[prop.Model] >= MinInstancedPropsPerModel )
			{
				AddInstancedProp( chunks, prop, modelPath, asset.Model, asset.DefaultFadeDistance, scale, castShadows );
				if ( wantsCollision && !mergedCollision && asset.HasUnmergedPhysics )
				{
					var colliderModel = GetFallbackColliderModel( asset, modelPath );
					if ( colliderModel is not null )
					{
						var colGo = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( modelPath ) )
						{
							Parent = parent,
							IsStatic = true,
							WorldPosition = prop.Origin,
							WorldRotation = rotation,
							WorldScale = scale,
						};
						AttachStaticPropCollider( world, colGo, collisionContents, colliderModel );
					}
				}
				continue;
			}

			var go = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( modelPath ) )
			{
				Parent = parent,
				IsStatic = true,
				WorldPosition = prop.Origin,
				WorldRotation = rotation,
				WorldScale = scale,
			};
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = asset.Model;
			if ( !castShadows )
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			if ( prop.Skin > 0 )
				renderer.MaterialGroup = $"Skin {prop.Skin}";
			if ( wantsCollision && !mergedCollision && asset.HasUnmergedPhysics )
			{
				var colliderModel = GetFallbackColliderModel( asset, modelPath );
				if ( colliderModel is not null )
					AttachStaticPropCollider( world, go, collisionContents, colliderModel );
			}
		}

		collisionMerger?.Build( world, parent );

		if ( chunks.Count == 0 )
			return;

		var batches = new List<R2.RespawnPropInstancer.ChunkBatch>( chunks.Count );
		foreach ( var builder in chunks.Values )
		{
			batches.Add( new R2.RespawnPropInstancer.ChunkBatch
			{
				Model = builder.Model,
				CastShadows = builder.CastShadows,
				MaxDrawDistance = builder.MaxDrawDistance,
				BoundsMins = builder.BoundsMins,
				BoundsMaxs = builder.BoundsMaxs,
				Transforms = builder.Transforms.ToArray()
			} );
		}

		var instancer = parent.AddComponent<R2.RespawnPropInstancer>( false );
		instancer.Batches = batches;
		instancer.Enabled = true;
	}

	private static bool IsInstanceEligible( RespawnBsp.StaticProp prop, int modelCount ) =>
		(uint)prop.Model < modelCount && prop.Skin == 0;

	private static bool ShouldPropCastShadows( Model model, float scale )
	{
		var size = model.Bounds.Size * scale;
		return MathF.Max( size.x, MathF.Max( size.y, size.z ) ) >= MinShadowCastingPropSize;
	}

	private static bool IsGrassModel( string modelPath ) =>
		modelPath.StartsWith( "models/foliage/grass", StringComparison.OrdinalIgnoreCase )
		|| modelPath.StartsWith( "models/foliage/plant_grass", StringComparison.OrdinalIgnoreCase );

	private static bool IsGroundFoliageModel( string modelPath ) =>
		IsGrassModel( modelPath )
		|| modelPath.StartsWith( "models/foliage/bush", StringComparison.OrdinalIgnoreCase )
		|| modelPath.StartsWith( "models/foliage/plant_", StringComparison.OrdinalIgnoreCase )
		|| modelPath.StartsWith( "models/foliage/fern", StringComparison.OrdinalIgnoreCase )
		|| modelPath.StartsWith( "models/foliage/ivy", StringComparison.OrdinalIgnoreCase );

	private static int QuantizeDrawDistance( float fadeMaxDist, float modelDefaultFade, string modelPath )
	{
		var distance = float.IsFinite( fadeMaxDist ) && fadeMaxDist > 0f
			? fadeMaxDist
			: float.IsFinite( modelDefaultFade ) && modelDefaultFade > 0f
				? modelDefaultFade
				: IsGrassModel( modelPath )
					? DefaultGrassMaxDrawDistance
					: IsGroundFoliageModel( modelPath ) ? DefaultGroundFoliageMaxDrawDistance : 0f;
		if ( distance <= 0f || distance >= MaxCullableDrawDistance )
			return 0;
		var bucket = (int)(MathF.Ceiling( distance / DrawDistanceBucketStep ) * DrawDistanceBucketStep);
		return bucket >= MaxCullableDrawDistance ? 0 : bucket;
	}

	private static void AddInstancedProp(
		Dictionary<ChunkKey, ChunkBuilder> chunks,
		RespawnBsp.StaticProp prop,
		string modelPath,
		Model model,
		float modelDefaultFade,
		float scale,
		bool castShadows )
	{
		var maxDistBucket = QuantizeDrawDistance( prop.FadeMaxDist, modelDefaultFade, modelPath );
		// Non-fade-culled props keep one SceneModelInstances per (model, shadows) for GPU-driven culling; fade-culled foliage chunks by 2048u.
		var cellX = maxDistBucket > 0 ? (int)MathF.Floor( prop.Origin.x / PropInstanceChunkSize ) : 0;
		var cellY = maxDistBucket > 0 ? (int)MathF.Floor( prop.Origin.y / PropInstanceChunkSize ) : 0;
		var key = new ChunkKey( prop.Model, castShadows, maxDistBucket, cellX, cellY );
		if ( !chunks.TryGetValue( key, out var builder ) )
			chunks[key] = builder = new ChunkBuilder( model, castShadows, maxDistBucket );

		builder.Transforms.Add( new Transform( prop.Origin, prop.Angles.ToRotation(), scale ) );
		var modelRadius = MathF.Max( model.Bounds.Mins.Length, model.Bounds.Maxs.Length );
		var extent = new Vector3( modelRadius * scale );
		builder.BoundsMins = Vector3.Min( builder.BoundsMins, prop.Origin - extent );
		builder.BoundsMaxs = Vector3.Max( builder.BoundsMaxs, prop.Origin + extent );
	}

	private static void AttachStaticPropCollider( GameObject world, GameObject go, uint contents, Model model )
	{
		var collider = go.AddComponent<ModelCollider>( false );
		collider.Static = true;
		collider.Model = model;
		ClassifyPropCollision( world, go, collider, contents );
		collider.Enabled = true;
	}

	/// <summary>
	/// Loads a rigid (unskinned, zero-bone) model for a static prop so both <see cref="SceneModelInstances"/> and
	/// fallback <see cref="ModelRenderer"/> props qualify for Borealis GPU-driven resident culling and batching.
	/// </summary>
	private StaticPropAsset LoadStaticPropAsset( string name )
	{
		if ( Host.GetContentPath( name ) is null )
			return null;
		SourceModel source = null;
		Model model = null;
		try
		{
			source = Host.ReadSourceModel( name, animated: false );
			model = source.BuildRigid( $"source1/{Host.Ident}/{path}/staticprop/{name}.vmdl", includePhysics: false );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or ArgumentOutOfRangeException )
		{
			Log.Warning( $"{path}: static prop model '{name}' could not be read; falling back to Model.Load: {e.Message}" );
		}

		var modelContents = source?.Source.Mdl.Contents ?? 0;
		if ( source is not null )
			_modelContents[name] = modelContents;
		if ( model is not { IsValid: true, IsError: false, MeshCount: > 0 } )
		{
			// A valid model with no meshes left contained only hidden effect-card submeshes.
			if ( source is not null && model is { IsValid: true, IsError: false } )
				return null;
			model = LoadModel( name );
			if ( model is null )
				return null;
			return new StaticPropAsset( model, canInstance: false, source?.Source.Mdl.DefaultFadeDistance ?? 0f, modelContents, mergeableSolid: null, hasUnmergedPhysics: model.Physics is { Parts.Count: > 0 } );
		}
		if ( Mount.Assets is { } assets && model.Materials.Any() && model.Materials.All( assets.IsEffectCard ) )
			return null;
		_models.Add( model );
		// SceneModelInstances only renders opaque depth-writing meshes; decals, translucent and water props use ModelRenderer.
		var canInstance = model.Materials.All( CanUseGpuDrivenBatch );
		var physics = source.Source.Physics;
		var mergeableSolid = physics is { Solids.Count: 1, Constraints.Count: 0 } ? physics.Solids[0] : null;
		var hasUnmergedPhysics = physics is { Solids.Count: > 0 } && mergeableSolid is null;
		return new StaticPropAsset( model, canInstance, source.Source.Mdl.DefaultFadeDistance, modelContents, mergeableSolid, hasUnmergedPhysics );
	}

	private Model GetFallbackColliderModel( StaticPropAsset asset, string modelPath )
	{
		if ( !asset.FallbackColliderLoaded )
		{
			asset.FallbackColliderLoaded = true;
			asset.FallbackColliderModel = asset.Model.Physics is { Parts.Count: > 0 } ? asset.Model : LoadModel( modelPath );
		}
		return asset.FallbackColliderModel;
	}

	/// <summary>
	/// A map-scoped model, or null when it's missing or only atmosphere effect cards (see RespawnAssets.IsEffectCard).
	/// Building it here rather than Model.Load keeps retail and map-mod versions of the same path apart in the native resource cache.
	/// </summary>
	private Model LoadModel( string name )
	{
		if ( _entityModels.TryGetValue( name, out var cached ) )
			return cached;
		// Some entities name dev models the game doesn't ship (models/dev/mp_titan_spawn.mdl).
		if ( Host.GetContentPath( name ) is null )
			return null;
		Model model;
		try
		{
			var source = Host.ReadSourceModel( name, animated: true );
			model = source.Build( $"source1/{Host.Ident}/{path}/entity/{name}.vmdl" );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or ArgumentOutOfRangeException )
		{
			Log.Warning( $"{path}: model '{name}' could not be read: {e.Message}" );
			_entityModels[name] = null;
			return null;
		}
		if ( model is not { IsValid: true, IsError: false, MeshCount: > 0 }
			|| (Mount.Assets is { } assets && model.Materials.Any() && model.Materials.All( assets.IsEffectCard )) )
			model = null;
		else
			_models.Add( model );
		_entityModels[name] = model;
		return model;
	}

	private uint LoadModelContents( string name )
	{
		if ( _modelContents.TryGetValue( name, out var contents ) )
			return contents;
		if ( Host.GetContentPath( name ) is null )
			return 0;
		try
		{
			contents = Host.ReadSourceModel( name, animated: false ).Source.Mdl.Contents;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or ArgumentOutOfRangeException )
		{
			Log.Warning( $"{path}: model contents could not be read from '{name}': {e.Message}" );
			return 0;
		}
		_modelContents[name] = contents;
		return contents;
	}

	/// <summary>
	/// An npc_soldier placed at load, as the grunt for its model (or team: 2 IMC, 3 Militia) with its additionalequipment.
	/// </summary>
	private void BuildNpc( Dictionary<string, string> entity, GameObject parent, string classname, string model )
	{
		var prefab = classname switch
		{
			"npc_spectre" => "spectre",
			"npc_stalker" => "stalker",
			"npc_prowler" => "prowler",
			"npc_super_spectre" => "reaper",
			_ => System.IO.Path.GetFileNameWithoutExtension( model ).ToLowerInvariant() switch
			{
				"imc_grunt_smg" => "imc_grunt_smg",
				"imc_grunt_shotgun" => "imc_grunt_shotgun",
				"mlt_grunt_rifle" => "militia_grunt",
				_ => entity.GetValueOrDefault( "teamnumber" ) == "3" ? "militia_grunt" : "imc_grunt",
			},
		};
		var a = ParseVector( entity.GetValueOrDefault( "angles" ) );
		var go = new GameObject( true, entity.GetValueOrDefault( "targetname" ) ?? classname )
		{
			Parent = parent,
			WorldPosition = ParseVector( entity.GetValueOrDefault( "origin" ) ),
			WorldRotation = Rotation.FromYaw( a.y ),
		};
		var spawn = go.AddComponent<R2.NpcSpawn>();
		spawn.Prefab = $"mount://{Host.Ident}/entities/npcs/{prefab}.prefab";
		spawn.Weapon = entity.GetValueOrDefault( "additionalequipment" );
	}

	private static Vector3 ParseVector( string text )
	{
		var parts = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		float Part( int i ) => i < parts.Length && float.TryParse( parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 0;
		return new Vector3( Part( 0 ), Part( 1 ), Part( 2 ) );
	}

	/// <summary>
	/// A light entity's "r g b brightness" as Source turns it linear (TexLightToLinear: (c / 255)^2.2 * brightness / 255),
	/// which is what the map's own world light records hold (sp_beacon's sun: 255 237 211 1530 is 6, 5.11, 3.96).
	/// </summary>
	private static Color ParseColor( string text, float scale )
	{
		var c = ParseVector( text );
		var parts = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		var brightness = parts.Length > 3 && float.TryParse( parts[3], System.Globalization.CultureInfo.InvariantCulture, out var b ) ? b / 255f : 1f;
		float Linear( float v ) => MathF.Pow( Math.Clamp( v, 0, 255 ) / 255f, 2.2f );
		return new Color( Linear( c.x ), Linear( c.y ), Linear( c.z ) ) * brightness * scale;
	}

	// Calibration knob: Respawn light colours carry a 0-255 brightness (a map sun is ~1000-2000); this maps sun, sky
	// and baked lightmap alike onto s&box intensities so their balance is kept.
	private const float LightScale = 0.5f;

	private static int LightEnvironmentIndex( Dictionary<string, string> entity ) =>
		entity.TryGetValue( "lightEnvironmentIndex", out var text )
		&& int.TryParse( text.AsSpan().TrimStart( '*' ), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index )
			? index : -1;

	/// <summary>
	/// Maps can carry multiple light_environments, with local rooms (such as MP intro pods or SP areas) scoped by
	/// light_environment_volume entities referencing their lightEnvironmentIndex. Prefer an unscoped default over any
	/// volume-bound light so darker levels (such as mp_wargames) do not inherit a brighter intro pod sun.
	/// </summary>
	private static Dictionary<string, string> FindEnvironment( List<Dictionary<string, string>> entities )
	{
		var localIndices = entities
			.Where( e => string.Equals( e.GetValueOrDefault( "classname" ), "light_environment_volume", StringComparison.OrdinalIgnoreCase ) )
			.Select( LightEnvironmentIndex )
			.Where( index => index >= 0 )
			.ToHashSet();
		var lights = entities
			.Where( e => string.Equals( e.GetValueOrDefault( "classname" ), "light_environment", StringComparison.OrdinalIgnoreCase ) )
			.ToList();
		var defaults = lights.Where( e => !localIndices.Contains( LightEnvironmentIndex( e ) ) ).ToList();
		var candidates = defaults.Count > 0 ? defaults : lights;
		return candidates.MaxBy( e => ParseColor( e.GetValueOrDefault( "_light" ), 1 ) is var c ? c.r + c.g + c.b : 0 );
	}

	private void BuildEntities( List<Dictionary<string, string>> entities, Model[] models, RespawnBsp.WorldLight[] worldLights, Dictionary<string, string> sunEntity, Vector3 skyColor, GameObject world, Func<Vector3, bool> keep )
	{
		var sun = new GameObject( true, "light_environment" ) { Parent = world };
		var angles = ParseVector( sunEntity?.GetValueOrDefault( "angles" ) );
		sun.WorldRotation = sunEntity is null ? Rotation.From( 50, 135, 0 ) : new Angles( angles.x, angles.y, 0 ).ToRotation();
		var light = sun.AddComponent<DirectionalLight>();
		light.LightColor = sunEntity is null ? Color.White * 3 : ParseColor( sunEntity.GetValueOrDefault( "_light" ), LightScale );
		light.SkyColor = skyColor.LengthSquared > 0f
			? new Color( skyColor.x, skyColor.y, skyColor.z ) * LightScale
			: sunEntity?.GetValueOrDefault( "_ambient" ) is { } fallbackSky ? ParseColor( fallbackSky, LightScale ) : new Color( 0.22f, 0.28f, 0.36f ) * LightScale;
		if ( !skybox )
		{
			// Light probe volumes give what they light (static props, dynamic models) the sun as indexed light 0; mixed shadows
			// keep the cascades on it. Lightmapped world surfaces aren't probe-lit and take it as a dynamic light.
			light.BakeLightIndex = 0;
			light.MixedShadows = true;
			// Mixed shadows skip static casters by default; the lightmaps hold no sun, so static props must still cast into it.
			light.IncludeStaticShadowCasters = true;
		}
		else
		{
			light.Shadows = false;
		}
		// Main world lighting comes from baked lightmaps, LightProbeVolumes and DirectionalLight.SkyColor;
		// adding an AmbientLight on top washes out shadows on characters and props to flat grey.
		if ( skybox || worldLights.Length == 0 )
		{
			var ambient = sun.AddComponent<AmbientLight>();
			ambient.Color = sunEntity?.GetValueOrDefault( "_ambient" ) is { } ambientText ? ParseColor( ambientText, LightScale ) : light.SkyColor;
		}
		if ( !skybox )
			BuildSky2D( world );

		var dynamic = new GameObject( true, "entities" ) { Parent = world };
		var propsByGuid = new Dictionary<string, GameObject>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entity in entities )
		{
			var classname = entity.GetValueOrDefault( "classname" ) ?? "";
			var model = entity.GetValueOrDefault( "model" );
			var isIgnoredEntity = classname.StartsWith( "trigger_", StringComparison.OrdinalIgnoreCase )
				|| classname.StartsWith( "func_window_hint", StringComparison.OrdinalIgnoreCase )
				|| classname.StartsWith( "info_", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "script_ref", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "fog_volume", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "color_correction_volume", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "light_environment_volume", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "envmap_volume", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "sky_camera", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "script_marvin_job", StringComparison.OrdinalIgnoreCase );
			if ( string.IsNullOrEmpty( model ) || isIgnoredEntity
				|| !keep( ParseVector( entity.GetValueOrDefault( "origin" ) ) ) )
				continue;
			// Spawners are templates the level's scripts spawn from as it plays; nothing stands there at load.
			if ( entity.GetValueOrDefault( "spawner" ) == "1" )
				continue;
			if ( classname is "npc_soldier" or "npc_spectre" or "npc_stalker" or "npc_prowler" or "npc_super_spectre" && !skybox )
			{
				BuildNpc( entity, dynamic, classname, model );
				continue;
			}

			var isDynamicProp = IsDynamicPropClass( classname );
			var isFuncBrush = classname.Equals( "func_brush", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "func_brush_lightweight", StringComparison.OrdinalIgnoreCase );
			if ( (isDynamicProp || isFuncBrush) && IsHiddenEntity( entity ) )
				continue;
			var isNavmeshSeparator = isFuncBrush && string.Equals( entity.GetValueOrDefault( "editorclass" ), "func_brush_navmesh_separator", StringComparison.OrdinalIgnoreCase );
			var wantsCollider = !skybox && ShouldAddCollider( entity, isFuncBrush, isNavmeshSeparator );

			var normalizedModel = model.Replace( '\\', '/' );
			var inlineIndex = 0;
			var isInlineModel = model.StartsWith( '*' );
			Model resource;
			if ( isInlineModel )
			{
				if ( !int.TryParse( model.AsSpan( 1 ), out inlineIndex ) || inlineIndex <= 0 || inlineIndex >= models.Length )
					continue;
				resource = models[inlineIndex];
				// Invisible AI navmesh separators are toggled by campaign VScript (NavmeshSeparatorThink) and would permanently block doorways.
				if ( isNavmeshSeparator && resource is null )
					continue;
				if ( resource is null && (!wantsCollider || !HasInlineCollision( inlineIndex )) )
					continue;
			}
			else if ( model.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) )
			{
				resource = LoadModel( normalizedModel );
				if ( resource is null )
					continue;
			}
			else
			{
				continue;
			}

			var a = ParseVector( entity.GetValueOrDefault( "angles" ) );
			var go = new GameObject( true, entity.GetValueOrDefault( "targetname" ) ?? classname )
			{
				Parent = dynamic,
				WorldPosition = ParseVector( entity.GetValueOrDefault( "origin" ) ),
				WorldRotation = new Angles( a.x, a.y, a.z ).ToRotation(),
			};
			if ( TryParseScale( entity, out var scale ) )
				go.WorldScale = scale;
			var sequence = isDynamicProp && resource is not null && (resource.BoneCount > 0 || ModelClips.Of( resource ).Count > 0)
				? SelectDynamicPropSequence( entity, resource )
				: null;
			if ( resource is not null )
			{
				ModelRenderer renderer = sequence is not null ? go.AddComponent<SkinnedModelRenderer>() : go.AddComponent<ModelRenderer>();
				renderer.Model = resource;
				if ( TryParseInt( entity, "skin", out var skin ) && skin > 0 )
					renderer.MaterialGroup = $"Skin {skin}";
				if ( IsEntityTrue( entity.GetValueOrDefault( "disableshadows" ) ) )
					renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				if ( sequence is not null )
					go.AddComponent<PropAnimation>().Sequence = sequence;
			}

			if ( wantsCollider )
			{
				var isStaticCollider = sequence is null;
				if ( isInlineModel && HasInlineCollision( inlineIndex ) )
				{
					AttachInlineCollision( world, go, inlineIndex, isStaticCollider );
				}
				else if ( resource?.Physics is { Parts.Count: > 0 } )
				{
					var contents = isInlineModel ? (uint)BspContents.Solid : LoadModelContents( normalizedModel );
					if ( contents == 0 ) contents = (uint)BspContents.Solid;
					if ( HasActiveCollisionGroup( contents ) )
					{
						var collider = go.AddComponent<ModelCollider>( false );
						collider.Static = isStaticCollider;
						collider.Model = resource;
						ClassifyPropCollision( world, go, collider, contents );
						collider.Enabled = true;
					}
				}
			}
			if ( entity.TryGetValue( "link_guid", out var guid ) && !string.IsNullOrWhiteSpace( guid ) )
				propsByGuid[guid.Trim()] = go;
		}

		BuildRotators( entities, propsByGuid, keep );
		BuildRopes( entities, world, keep );
		if ( !skybox )
		{
			BuildParticles( entities, world, keep );
			BuildAudio( entities, world, keep );
			BuildSpawns( entities, models, world, keep );
		}
	}

	private static bool IsDynamicPropClass( string classname ) =>
		classname.Equals( "prop_dynamic", StringComparison.OrdinalIgnoreCase )
		|| classname.Equals( "prop_dynamic_lightweight", StringComparison.OrdinalIgnoreCase )
		|| classname.Equals( "prop_dynamic_override", StringComparison.OrdinalIgnoreCase );

	private static bool IsHiddenEntity( Dictionary<string, string> entity ) =>
		IsEntityTrue( entity.GetValueOrDefault( "StartDisabled" ) )
		|| (TryParseInt( entity, "rendermode", out var renderMode ) && renderMode == 10);

	private static bool ShouldAddCollider( Dictionary<string, string> entity, bool isFuncBrush, bool isNavmeshSeparator )
	{
		if ( isFuncBrush && TryParseInt( entity, "Solidity", out var solidity ) && solidity == 1 )
			return false;
		if ( isNavmeshSeparator && !IsEntityTrue( entity.GetValueOrDefault( "startDisconnected" ) ) )
			return false;
		if ( !isFuncBrush && TryParseInt( entity, "solid", out var solid ) && solid == 0
			&& !IsEntityTrue( entity.GetValueOrDefault( "collide_human" ) )
			&& !IsEntityTrue( entity.GetValueOrDefault( "collide_titan" ) ) )
			return false;
		return true;
	}

	private static string SelectDynamicPropSequence( Dictionary<string, string> entity, Model model )
	{
		var clips = ModelClips.Of( model );
		if ( clips.Count == 0 )
			return null;

		var sequences = ModelSequences.Of( model );
		foreach ( var key in new[] { "DefaultAnim", "animation", "sequence" } )
		{
			var requested = entity.GetValueOrDefault( key );
			if ( string.IsNullOrWhiteSpace( requested ) )
				continue;
			if ( sequences.Get( requested.Trim() ) is { } matched && clips.ContainsKey( matched.Name ) )
				return matched.Name;
		}

		var candidates = sequences.All
			.Where( s => !s.Delta && clips.ContainsKey( s.Name ) && !s.Name.Equals( "bindpose", StringComparison.OrdinalIgnoreCase ) )
			.ToArray();
		var preferred = candidates.FirstOrDefault( s =>
			s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "spin", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "loop", StringComparison.OrdinalIgnoreCase ) );
		return (preferred ?? candidates.FirstOrDefault())?.Name;
	}

	private static void BuildRotators( List<Dictionary<string, string>> entities, Dictionary<string, GameObject> propsByGuid, Func<Vector3, bool> keep )
	{
		if ( propsByGuid.Count == 0 )
			return;

		foreach ( var entity in entities )
		{
			if ( !TryParseFloat( entity, "rotate_forever_speed", out var speed ) || MathF.Abs( speed ) <= 0.001f )
				continue;

			var isRotator = string.Equals( entity.GetValueOrDefault( "editorclass" ), "script_rotator", StringComparison.OrdinalIgnoreCase )
				|| (string.Equals( entity.GetValueOrDefault( "classname" ), "script_mover_lightweight", StringComparison.OrdinalIgnoreCase )
					&& entity.ContainsKey( "rotation_axis" ));
			if ( !isRotator || !entity.ContainsKey( "origin" ) )
				continue;

			var pivot = ParseVector( entity.GetValueOrDefault( "origin" ) );
			if ( !keep( pivot ) )
				continue;

			var angles = ParseVector( entity.GetValueOrDefault( "angles" ) );
			var moverRotation = new Angles( angles.x, angles.y, angles.z ).ToRotation();
			var axisName = entity.GetValueOrDefault( "rotation_axis" ) ?? "yaw";
			var delay = TryParseFloat( entity, "start_delay", out var parsedDelay ) ? parsedDelay : 0f;
			var useLocalRotation = IsEntityTrue( entity.GetValueOrDefault( "use_local_rotation" ) );

			foreach ( var (key, value) in entity )
			{
				if ( !key.StartsWith( "link_to_guid_", StringComparison.OrdinalIgnoreCase ) || string.IsNullOrWhiteSpace( value ) )
					continue;
				if ( !propsByGuid.TryGetValue( value.Trim(), out var target ) || !target.IsValid() )
					continue;

				var basis = useLocalRotation ? target.WorldRotation : moverRotation;
				var axis = axisName.ToLowerInvariant() switch
				{
					"pitch" => basis.Right,
					"roll" => basis.Forward,
					_ => basis.Up,
				};
				if ( target.Components.Get<ModelCollider>() is { } rotatorCollider )
					rotatorCollider.Static = false;
				foreach ( var child in target.Children )
				{
					if ( child.Components.Get<PhysicsCollider>() is not { } rotatorPhysics ) continue;
					rotatorPhysics.Static = false;
					child.IsStatic = false;
				}
				target.AddComponent<RespawnRotator>().Configure( pivot, axis, speed, delay );
			}
		}
	}

	private void BuildParticles( List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var brushes = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		var targets = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entity in entities )
		{
			if ( entity.TryGetValue( "model", out var model ) && model.StartsWith( '*' ) )
				brushes.TryAdd( model, entity );
			if ( entity.TryGetValue( "targetname", out var name ) && entity.ContainsKey( "origin" ) )
				targets.TryAdd( name.Trim(), entity );
		}

		var restoreGroundFog = MapName == "mp_angel_city";
		var placements = new List<R2.RespawnMapParticles.Placement>();
		foreach ( var entity in entities )
		{
			if ( !string.Equals( entity.GetValueOrDefault( "classname" ), "info_particle_system", StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( !IsEntityTrue( entity.GetValueOrDefault( "start_active", "1" ) ) || IsEntityTrue( entity.GetValueOrDefault( "in_skybox" ) ) )
				continue;

			var effect = entity.GetValueOrDefault( "effect_name" )?.Trim();
			if ( string.IsNullOrEmpty( effect ) )
				continue;
			var groundFog = restoreGroundFog && effect.StartsWith( "env_ground_fog_", StringComparison.OrdinalIgnoreCase );
			if ( !groundFog && effect.Contains( "fog", StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( !TryPlacement( entity, out var transform ) || !keep( transform.Position ) )
				continue;

			// The mounted travel operator accepts one named endpoint (CP1).
			Vector3? end = null;
			if ( entity.TryGetValue( "cpoint1", out var point ) && targets.TryGetValue( point.Trim(), out var target )
				&& TryPlacement( target, out var endpoint ) )
				end = endpoint.Position;

			placements.Add( new() { Effect = effect, Transform = transform, EndPoint = end } );
		}

		if ( placements.Count > 0 )
			world.AddComponent<R2.RespawnMapParticles>().Placements = placements;

		bool TryPlacement( Dictionary<string, string> entity, out Transform transform )
		{
			transform = Transform.Zero;
			var remaining = brushes.Count;
			while ( entity.TryGetValue( "origin", out var origin ) )
			{
				var angles = ParseVector( entity.GetValueOrDefault( "angles" ) );
				var local = new Transform( ParseVector( origin ), new Angles( angles.x, angles.y, angles.z ).ToRotation() );
				transform = local.ToWorld( transform );
				var parent = entity.GetValueOrDefault( "parentBrushModel" );
				if ( string.IsNullOrWhiteSpace( parent ) ) return true;
				if ( remaining-- == 0 || !brushes.TryGetValue( parent.Trim(), out entity ) ) return false;
			}
			return false;
		}
	}

	private const float DefaultAmbientRadius = 1024f;
	private const float DefaultSoundscapeRadius = 2048f;

	private void BuildAudio( List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var emitters = new List<RespawnMapAudio.Emitter>();
		var zones = new List<RespawnMapAudio.SoundscapeZone>();
		IReadOnlyDictionary<string, string> soundscapes = null;

		foreach ( var entity in entities )
		{
			var classname = entity.GetValueOrDefault( "classname" );
			if ( string.IsNullOrEmpty( classname ) || !entity.ContainsKey( "origin" ) )
				continue;

			var origin = ParseVector( entity.GetValueOrDefault( "origin" ) );
			if ( !keep( origin ) )
				continue;

			if ( classname.Equals( "ambient_generic", StringComparison.OrdinalIgnoreCase ) )
			{
				var enabled = entity.GetValueOrDefault( "enabled" );
				if ( enabled is "0" || string.Equals( enabled, "false", StringComparison.OrdinalIgnoreCase ) )
					continue;
				var soundName = entity.GetValueOrDefault( "soundName" );
				if ( string.IsNullOrWhiteSpace( soundName ) )
					continue;

				var radius = TryParseFloat( entity, "radius", out var parsedRadius ) && parsedRadius > 0f ? parsedRadius : DefaultAmbientRadius;
				var rawVolume = TryParseFloat( entity, "volume", out var parsedVolume ) ? parsedVolume : 10f;
				var volume = Math.Clamp( rawVolume / 10f, 0.05f, 1f );
				emitters.Add( new RespawnMapAudio.Emitter( soundName.Trim(), origin, radius, volume ) );
			}
			else if ( classname.Equals( "trigger_soundscape", StringComparison.OrdinalIgnoreCase ) )
			{
				var startDisabled = entity.GetValueOrDefault( "StartDisabled" );
				if ( startDisabled is "1" || string.Equals( startDisabled, "true", StringComparison.OrdinalIgnoreCase ) )
					continue;
				var playEvent = entity.GetValueOrDefault( "play_event" );
				if ( string.IsNullOrWhiteSpace( playEvent ) )
					continue;

				var radius = TryParseFloat( entity, "triggerNearbyRadius", out var parsedRadius ) && parsedRadius > 0f ? parsedRadius : DefaultSoundscapeRadius;
				soundscapes ??= RespawnSoundscapes.Load( Mount );
				var eventName = playEvent.Trim();
				var soundName = soundscapes.TryGetValue( eventName, out var mapped ) && !string.IsNullOrWhiteSpace( mapped ) ? mapped : eventName;
				zones.Add( new RespawnMapAudio.SoundscapeZone( soundName, origin, radius ) );
			}
		}

		if ( emitters.Count == 0 && zones.Count == 0 )
			return;

		new GameObject( true, "map_audio" ) { Parent = world }
			.AddComponent<RespawnMapAudio>()
			.Configure( emitters, zones );
	}

	private static readonly Color DefaultRopeColor = new( 0.22f, 0.22f, 0.24f );

	private void BuildRopes( List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var targetsByName = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entity in entities )
		{
			if ( entity.TryGetValue( "targetname", out var name ) && !string.IsNullOrWhiteSpace( name ) )
				targetsByName[name.Trim()] = entity;
		}

		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var textures = new Dictionary<string, Texture>( StringComparer.OrdinalIgnoreCase );
		GameObject ropesRoot = null;

		foreach ( var entity in entities )
		{
			var classname = entity.GetValueOrDefault( "classname" );
			if ( !string.Equals( classname, "move_rope", StringComparison.OrdinalIgnoreCase )
				&& !string.Equals( classname, "keyframe_rope", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var next = entity.GetValueOrDefault( "NextKey" )?.Trim();
			if ( string.IsNullOrEmpty( next ) || !targetsByName.TryGetValue( next, out var target ) )
				continue;
			if ( !entity.ContainsKey( "origin" ) || !target.ContainsKey( "origin" ) )
				continue;

			var start = ParseVector( entity.GetValueOrDefault( "origin" ) );
			var end = ParseVector( target.GetValueOrDefault( "origin" ) );
			if ( !keep( start ) && !keep( end ) )
				continue;

			var delta = end - start;
			if ( delta.Length < 1f )
				continue;

			var dedupKey = $"{MathF.Round( start.x, 1 )},{MathF.Round( start.y, 1 )},{MathF.Round( start.z, 1 )}->{next}";
			if ( !seen.Add( dedupKey ) )
				continue;

			var width = TryParseFloat( entity, "Width", out var parsedWidth ) ? parsedWidth : 2f;
			if ( width <= 0f )
				continue;

			var isZipline = IsEntityTrue( entity.GetValueOrDefault( "Zipline" ) );
			var slack = TryParseFloat( entity, "Slack", out var parsedSlack ) ? parsedSlack : 0f;
			var tautZipline = isZipline && slack <= 0f;
			var restLength = tautZipline ? delta.Length : MathF.Max( 0f, (int)delta.Length + slack - 100f );
			var localPoints = tautZipline ? [Vector3.Zero, delta] : HangingCable( delta, slack );

			ropesRoot ??= new GameObject( true, "ropes" ) { Parent = world };
			var go = new GameObject( ropesRoot, false, entity.GetValueOrDefault( "targetname" ) ?? (isZipline ? "zipline" : "cable") )
			{
				WorldPosition = start,
			};
			var line = go.AddComponent<LineRenderer>();
			line.UseVectorPoints = true;
			line.Width = width * 0.5f;
			line.Opaque = true;
			line.CastShadows = true;

			var materialName = entity.GetValueOrDefault( "RopeMaterial" ) ?? ((TryParseInt( entity, "RopeShader", out var shader ) ? shader : 0) switch
			{
				0 => "cable/cable",
				1 => "cable/rope",
				_ => "cable/chain",
			});
			var texture = TryLoadRopeTexture( materialName, textures );
			if ( texture.IsValid() )
			{
				var textureScale = TryParseFloat( entity, "TextureScale", out var ts ) ? ts : 4f;
				var scrollSpeed = TryParseFloat( entity, "ScrollSpeed", out var ss ) ? ss : 0f;
				line.Color = Color.White;
#pragma warning disable CS0618
				line.Texturing = line.Texturing with
				{
					Texture = texture,
					WorldSpace = true,
					UnitsPerTexture = MathF.Max( 0.1f, textureScale ) * texture.Height / 4f,
					Scroll = scrollSpeed,
				};
#pragma warning restore CS0618
			}
			else
			{
				line.Color = DefaultRopeColor;
			}

			var cable = go.AddComponent<SourceMapCable>();
			cable.NoWind = isZipline || IsEntityTrue( entity.GetValueOrDefault( "NoWind" ) );
			cable.Collide = !isZipline && IsEntityTrue( entity.GetValueOrDefault( "Collide" ) );
			cable.RestLength = restLength;
			cable.NodeCount = tautZipline ? 2 : (TryParseInt( entity, "Type", out var ropeType ) ? ropeType : -1) switch { -1 => 5, 0 => 10, 1 => 4, _ => 2 };
			cable.LocalPoints = localPoints;
			cable.Subdivision = tautZipline ? 0 : Math.Clamp( TryParseInt( entity, "Subdiv", out var subdiv ) ? subdiv : 2, 0, 7 );

			if ( isZipline && !skybox )
			{
				go.Tags.Add( "r2_zipline" );
				var zipline = go.AddComponent<RespawnZipline>();
				zipline.Start = start;
				zipline.End = end;
				zipline.AutoDetachDistance = Math.Clamp( TryParseFloat( entity, "ZiplineAutoDetachDistance", out var detach ) ? detach : 150f, 0f, 1000f );
			}

			go.Enabled = true;
		}
	}

	private Texture TryLoadRopeTexture( string materialName, Dictionary<string, Texture> cache )
	{
		if ( string.IsNullOrWhiteSpace( materialName ) )
			return null;
		var vmtPath = VmtFile.NormalizePath( materialName, ".vmt" );
		if ( cache.TryGetValue( vmtPath, out var cached ) )
			return cached;

		Texture loaded = null;
		if ( Host.GetContentPath( vmtPath ) is not null )
		{
			try
			{
				var vmt = VmtFile.Load( vmtPath, file => Host.OpenContentFile( file ) );
				var parameters = new VmtParameters( VmtFile.SelectParameters( vmt ), vmtPath );
				var baseTexture = parameters.String( "$basetexture" );
				if ( !string.IsNullOrWhiteSpace( baseTexture ) )
				{
					var resource = Host.GetContentPath( VmtFile.NormalizePath( baseTexture, ".vtf" ) );
					if ( resource is not null )
					{
						var texture = Texture.Load( $"{resource}.vtex", false );
						if ( texture.IsValid() )
							loaded = texture;
					}
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException )
			{
				Log.Trace( $"{path}: rope material '{materialName}' was not loaded: {e.Message}" );
			}
		}

		cache[vmtPath] = loaded;
		return loaded;
	}

	private static List<Vector3> HangingCable( Vector3 delta, float slack )
	{
		double length = (int)delta.Length + slack - 100;
		double horizontal = Math.Sqrt( (double)delta.x * delta.x + (double)delta.y * delta.y );
		if ( length <= delta.Length || horizontal < 0.001 )
			return [Vector3.Zero, delta];

		double ratio = Math.Sqrt( length * length - (double)delta.z * delta.z ) / horizontal;
		double low = 0, high = 1;
		while ( Math.Sinh( high ) / high < ratio )
			high *= 2;
		for ( var i = 0; i < 32; i++ )
		{
			var mid = (low + high) * 0.5;
			if ( Math.Sinh( mid ) / mid < ratio ) low = mid;
			else high = mid;
		}
		double a = horizontal / (low + high);
		double center = horizontal * 0.5 - a * Math.Atanh( delta.z / length );
		double offset = Math.Cosh( center / a );
		List<Vector3> points = [Vector3.Zero];
		for ( var i = 1; i < 32; i++ )
		{
			var t = i / 32f;
			points.Add( new Vector3( delta.x * t, delta.y * t, (float)(a * (Math.Cosh( (horizontal * t - center) / a ) - offset)) ) );
		}
		points.Add( delta );
		return points;
	}

	private static void BuildSpawns( List<Dictionary<string, string>> entities, Model[] models, GameObject world, Func<Vector3, bool> keep )
	{
		var seen = new HashSet<(float X, float Y, float Z)>();
		var count = 0;

		foreach ( var entity in entities )
		{
			var classname = entity.GetValueOrDefault( "classname" );
			if ( !string.Equals( classname, "info_spawnpoint_human_start", StringComparison.OrdinalIgnoreCase )
				&& !string.Equals( classname, "info_spawnpoint_human", StringComparison.OrdinalIgnoreCase )
				&& !string.Equals( classname, "info_player_start", StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( !entity.ContainsKey( "origin" ) )
				continue;

			var origin = ParseVector( entity.GetValueOrDefault( "origin" ) );
			if ( !keep( origin ) )
				continue;
			if ( !seen.Add( (MathF.Round( origin.x, 1 ), MathF.Round( origin.y, 1 ), MathF.Round( origin.z, 1 )) ) )
				continue;

			var a = ParseVector( entity.GetValueOrDefault( "angles" ) );
			new GameObject( true, entity.GetValueOrDefault( "targetname" ) ?? classname )
			{
				Parent = world,
				WorldPosition = origin,
				WorldRotation = new Angles( a.x, a.y, a.z ).ToRotation(),
			}.AddComponent<SpawnPoint>();
			count++;
		}

		if ( count > 0 )
			return;

		var fallback = models.Length > 0 && models[0] is { } worldModel
			? worldModel.Bounds.Center + Vector3.Up * 128f
			: Vector3.Up * 128f;
		new GameObject( true, "spawn_fallback" ) { Parent = world, WorldPosition = fallback }.AddComponent<SpawnPoint>();
	}

	private static bool IsEntityTrue( string value ) =>
		value is "1" || string.Equals( value, "true", StringComparison.OrdinalIgnoreCase );

	private static bool TryParseScale( Dictionary<string, string> entity, out float scale )
	{
		if ( TryParseFloat( entity, "modelscale", out scale ) && scale > 0f )
			return true;
		return TryParseFloat( entity, "scale", out scale ) && scale > 0f;
	}

	private static bool TryParseFloat( Dictionary<string, string> entity, string key, out float value )
	{
		value = 0f;
		return entity.TryGetValue( key, out var text )
			&& float.TryParse( text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value )
			&& float.IsFinite( value );
	}

	private static bool TryParseInt( Dictionary<string, string> entity, string key, out int value )
	{
		value = 0;
		return entity.TryGetValue( key, out var text )
			&& int.TryParse( text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value );
	}
}
