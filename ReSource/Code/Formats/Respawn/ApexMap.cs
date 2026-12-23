using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Sandbox.Rendering;
using Sandbox.Volumes;

namespace Respawn;

/// <summary>
/// Reads an Apex Legends rBSP (v52/v54) and its external lumps and entity partitions from wrapped RPak files.
/// </summary>
internal sealed class ApexBsp
{
	public const int Entities = 0x00;
	public const int TexData = 0x02;
	public const int Vertices = 0x03;
	public const int Models = 0x0E;
	public const int TexDataStrings = 0x0F;
	public const int CollisionMasks = 0x10;
	public const int BvhNodes = 0x12;
	public const int BvhLeaves = 0x13;
	public const int PackedVertices = 0x14;
	public const int TerrainGrid = 0x15;
	public const int TerrainHeights = 0x16;
	public const int Normals = 0x1E;
	public const int GameLump = 0x23;
	public const int Cubemaps = 0x2A;
	public const int WaterBodies = 0x2C;
	public const int WaterNodes = 0x2D;
	public const int WaterBodyVerts = 0x2E;
	public const int WaterBodyIndices = 0x2F;
	public const int WaterWaveData = 0x30;
	public const int WorldLightsLump = 0x36;
	public const int VertsUnlit = 0x47;
	public const int VertsLitFlat = 0x48;
	public const int VertsLitBump = 0x49;
	public const int VertsUnlitTs = 0x4A;
	public const int MeshIndices = 0x4F;
	public const int Meshes = 0x50;
	public const int MeshBounds = 0x51;
	public const int MaterialSorts = 0x52;
	public const int LightmapHeaders = 0x53;
	public const int LightmapDataSky = 0x62;
	public const int LightProbesLump = 0x65;
	public const int LightProbeRefsLump = 0x68;
	public const int LightmapDataRtl = 0x69;
	public const int LightmapRtlPage = 0x7A;
	public const int LevelInfo = 0x7B;

	private readonly Dictionary<string, byte[]> _wraps;
	private readonly string _bspKey;
	private readonly byte[] _header;
	private readonly Dictionary<int, byte[]> _lumpCache = [];

	public int Version { get; }
	public bool HasExternalLumps { get; }

	public ApexBsp( Dictionary<string, byte[]> wraps, string mapName )
	{
		_wraps = wraps;
		_bspKey = wraps.Keys.FirstOrDefault( k => k.EndsWith( $"/{mapName}.bsp", StringComparison.OrdinalIgnoreCase )
			|| k.Equals( $"{mapName}.bsp", StringComparison.OrdinalIgnoreCase ) )
			?? wraps.Keys.FirstOrDefault( k => k.EndsWith( ".bsp", StringComparison.OrdinalIgnoreCase ) )
			?? throw new FileNotFoundException( $"Apex Legends BSP for '{mapName}' was not found in its map RPaks." );

		_header = wraps[_bspKey];
		if ( _header.Length < 2064 || _header[0] != 'r' || _header[1] != 'B' || _header[2] != 'S' || _header[3] != 'P' )
			throw new InvalidDataException( $"{_bspKey}: not a valid rBSP header." );

		Version = BinaryPrimitives.ReadUInt16LittleEndian( _header.AsSpan( 4 ) );
		HasExternalLumps = (BinaryPrimitives.ReadUInt16LittleEndian( _header.AsSpan( 6 ) ) & 1) != 0;
	}

	private (int Offset, int Length) LumpRange( int index ) => (
		BinaryPrimitives.ReadInt32LittleEndian( _header.AsSpan( 16 + index * 16 ) ),
		BinaryPrimitives.ReadInt32LittleEndian( _header.AsSpan( 20 + index * 16 ) )
	);

	public byte[] Lump( int index )
	{
		if ( _lumpCache.TryGetValue( index, out var cached ) )
			return cached;

		var (offset, length) = LumpRange( index );
		if ( length <= 0 )
			return _lumpCache[index] = [];

		byte[] data = [];
		var extKey = $"{_bspKey}.{index:X4}.bsp_lump.client";
		if ( _wraps.TryGetValue( extKey, out var ext ) )
		{
			// Uncompressed wraps can carry 2 leading bytes when not trimmed; slice to the BSP header's exact length.
			data = ext.Length > length ? ext.AsSpan( ext.Length - length, length ).ToArray() : ext;
		}
		else if ( !HasExternalLumps && offset >= 0 && offset + length <= _header.Length )
		{
			data = _header.AsSpan( offset, length ).ToArray();
		}

		return _lumpCache[index] = data;
	}

	public T[] Lump<T>( int index ) where T : unmanaged
	{
		var raw = Lump( index );
		var size = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
		var length = raw.Length - raw.Length % size;
		return length <= 0 ? [] : LumpReader<T>.ReadLump( raw, 0, length );
	}

	public IEnumerable<string> EntityText()
	{
		var embedded = Lump( Entities );
		if ( embedded.Length > 0 )
			yield return Encoding.UTF8.GetString( embedded );

		var prefix = _bspKey[..^4];
		foreach ( var (key, bytes) in _wraps )
		{
			if ( key.StartsWith( prefix, StringComparison.OrdinalIgnoreCase )
				&& key.EndsWith( ".ent", StringComparison.OrdinalIgnoreCase )
				&& bytes.Length > 0 )
			{
				yield return Encoding.UTF8.GetString( bytes );
			}
		}
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public readonly struct ModelEntry
	{
		public readonly Vector3 Mins;
		public readonly Vector3 Maxs;
		public readonly int FirstMesh;
		public readonly int MeshCount;
		private readonly long _pad0, _pad1, _pad2, _pad3;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public readonly struct TexDataEntry
	{
		public readonly int NameOffset;
		public readonly int Width;
		public readonly int Height;
		public readonly int Flags;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public readonly struct MaterialSortEntry
	{
		public readonly short TexData;
		public readonly short Lightmap;
		public readonly short Cubemap;
		public readonly short LastVertexOffset;
		public readonly int FirstVertex;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public readonly struct MeshEntry
	{
		public readonly int FirstIndex;
		public readonly ushort TriangleCount;
		public readonly short FirstVertexRelative;
		public readonly short LastVertexOffset;
		public readonly byte VertexType;
		public readonly byte Unused;
		public readonly uint LightStyles;
		public readonly short LuxelOriginX;
		public readonly short LuxelOriginY;
		public readonly byte LuxelOffsetMaxX;
		public readonly byte LuxelOffsetMaxY;
		public readonly short MaterialSort;
		public readonly uint Flags;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public readonly struct WaterBodyEntry
	{
		public readonly Vector3 Origin;
		public readonly float WaterHeight;
		public readonly Vector3 Mins;
		public readonly Vector3 Maxs;
		public readonly int FirstNode;
		public readonly int NodeCount;
		public readonly int FirstVert;
		public readonly int FirstIndex;
		public readonly int VertCount;
		public readonly int IndexCount;
		public readonly ulong BodyId;
		public readonly float WaveUvScale;
		public readonly float NodeExtent;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	public readonly struct WaterNodeEntry
	{
		public readonly Vector3 Center;
		public readonly Vector2 Uv;
		public readonly uint Flags;
	}

	public string[] TextureNames()
	{
		var strings = Lump( TexDataStrings );
		var entries = Lump<TexDataEntry>( TexData );
		var names = new string[entries.Length];
		for ( var i = 0; i < entries.Length; i++ )
		{
			var start = entries[i].NameOffset;
			if ( start < 0 || start >= strings.Length )
			{
				names[i] = "";
				continue;
			}
			var end = Array.IndexOf( strings, (byte)0, start );
			names[i] = Encoding.UTF8.GetString( strings, start, (end < 0 ? strings.Length : end) - start )
				.Replace( '\\', '/' ).ToLowerInvariant();
		}
		return names;
	}

	public BBox[] MeshBoxes()
	{
		var data = Lump( MeshBounds );
		var boxes = new BBox[data.Length / 32];
		for ( var i = 0; i < boxes.Length; i++ )
		{
			var centre = RespawnBsp.ReadVector3( data.AsSpan( i * 32 ) );
			var extents = RespawnBsp.ReadVector3( data.AsSpan( i * 32 + 16 ) );
			boxes[i] = new BBox( centre - extents, centre + extents );
		}
		return boxes;
	}

	public RespawnBsp.WorldLight[] WorldLights()
	{
		var data = Lump( WorldLightsLump );
		var lights = new RespawnBsp.WorldLight[data.Length / 112];
		for ( var i = 0; i < lights.Length; i++ )
		{
			var start = i * 112;
			var r = data.AsSpan( start, 112 );
			float F( int ofs ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( start + ofs ) );
			lights[i] = new RespawnBsp.WorldLight(
				RespawnBsp.ReadVector3( r ),
				RespawnBsp.ReadVector3( r[12..] ),
				RespawnBsp.ReadVector3( r[24..] ),
				BinaryPrimitives.ReadInt32LittleEndian( r[52..] ),
				F( 60 ), F( 64 ), F( 68 ), F( 72 ), F( 80 ), F( 84 ),
				BinaryPrimitives.ReadInt32LittleEndian( r[88..] ) );
		}
		return lights;
	}

	public (int Width, int Height, uint Type, byte[] Color, byte[] Direction)[] LightmapPages() => Pages( LightmapDataSky );

	public ushort[] RealTimeLightTable() => Lump<ushort>( LightmapRtlPage );

	public byte[] LightProbes() => Lump( LightProbesLump );

	public (Vector3 Position, int Probe)[] LightProbeRefs()
	{
		var data = Lump( LightProbeRefsLump );
		var refs = new (Vector3, int)[data.Length / 20];
		for ( var i = 0; i < refs.Length; i++ )
			refs[i] = (RespawnBsp.ReadVector3( data.AsSpan( i * 20 ) ), BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( i * 20 + 12 ) ));
		return refs;
	}

	/// <summary>
	/// Apex BSP v47-v54 real-time light pages (lump 0x69): 6 bytes/texel = w*h*4 uint32 light IDs followed by
	/// w*h*2 bytes of BC5 (ATI2N) visibility stored as two vertically stacked w x h halves (w x 2h).
	/// </summary>
	public (int Width, int Height, byte[] Ids, byte[] VisibilityBc5)[] RealTimeLightPages()
	{
		var headers = Lump( LightmapHeaders );
		var data = Lump( LightmapDataRtl );
		if ( data.Length == 0 || headers.Length < 8 )
			return [];
		var pages = new List<(int, int, byte[], byte[])>();
		var offset = 0;
		for ( var i = 0; i + 8 <= headers.Length; i += 8 )
		{
			int width = BinaryPrimitives.ReadUInt16LittleEndian( headers.AsSpan( i + 4 ) );
			int height = BinaryPrimitives.ReadUInt16LittleEndian( headers.AsSpan( i + 6 ) );
			if ( width <= 0 || height <= 0 )
				break;
			var idBytes = width * height * 4;
			var visBytes = width * height * 2;
			if ( offset + idBytes + visBytes > data.Length )
				break;
			pages.Add( (width, height, data.AsSpan( offset, idBytes ).ToArray(), data.AsSpan( offset + idBytes, visBytes ).ToArray()) );
			offset += idBytes + visBytes;
		}
		return pages.ToArray();
	}

	public (uint DecalStart, uint TransparentStart, uint SkyStart) LevelInfoRanges()
	{
		var info = Lump( LevelInfo );
		if ( info.Length < 12 )
			return (0, 0, 0);
		var decal = BinaryPrimitives.ReadUInt32LittleEndian( info.AsSpan( 0 ) );
		var transparent = BinaryPrimitives.ReadUInt32LittleEndian( info.AsSpan( 4 ) );
		var sky = BinaryPrimitives.ReadUInt32LittleEndian( info.AsSpan( 8 ) );
		return decal <= transparent && transparent <= sky ? (decal, transparent, sky) : (0, 0, 0);
	}

	private (int Width, int Height, uint Type, byte[] Color, byte[] Direction)[] Pages( int lump )
	{
		var headers = Lump( LightmapHeaders );
		var data = Lump( lump );
		var pages = new List<(int, int, uint, byte[], byte[])>();
		var offset = 0;
		for ( var i = 0; i + 8 <= headers.Length; i += 8 )
		{
			var type = BinaryPrimitives.ReadUInt32LittleEndian( headers.AsSpan( i ) );
			int width = BinaryPrimitives.ReadUInt16LittleEndian( headers.AsSpan( i + 4 ) );
			int height = BinaryPrimitives.ReadUInt16LittleEndian( headers.AsSpan( i + 6 ) );
			if ( width <= 0 || height <= 0 )
				break;
			var plane = width * height * 4;
			if ( offset + plane * 2 > data.Length )
				break;
			pages.Add( (width, height, type, data.AsSpan( offset, plane ).ToArray(), data.AsSpan( offset + plane, plane ).ToArray()) );
			offset += plane * 2;
		}
		return pages.ToArray();
	}

	public (string[] Models, RespawnBsp.StaticProp[] Props, byte[] Flags) StaticProps()
	{
		var lump = Lump( GameLump );
		if ( lump.Length < 20 )
			return ([], [], []);

		var count = BinaryPrimitives.ReadInt32LittleEndian( lump );
		var lumpOffset = LumpRange( GameLump ).Offset;
		for ( var i = 0; i < count && 4 + (i + 1) * 16 <= lump.Length; i++ )
		{
			var entry = lump.AsSpan( 4 + i * 16 );
			if ( BinaryPrimitives.ReadUInt32LittleEndian( entry ) != 0x73707270 )
				continue;

			var rawOfs = BinaryPrimitives.ReadInt32LittleEndian( entry[8..] );
			var length = BinaryPrimitives.ReadInt32LittleEndian( entry[12..] );
			var relOfs = rawOfs >= lumpOffset && rawOfs - lumpOffset < lump.Length ? rawOfs - lumpOffset : rawOfs;
			if ( relOfs < 0 || relOfs + length > lump.Length )
				continue;

			var data = lump.AsSpan( relOfs, length );
			var dictCount = BinaryPrimitives.ReadInt32LittleEndian( data );
			if ( dictCount < 0 || 4 + dictCount * 128 + 12 > data.Length )
				continue;

			var names = new string[dictCount];
			for ( var n = 0; n < dictCount; n++ )
			{
				var name = data.Slice( 4 + n * 128, 128 );
				var end = name.IndexOf( (byte)0 );
				names[n] = Encoding.UTF8.GetString( end < 0 ? name : name[..end] ).Replace( '\\', '/' );
			}

			var props = data[(4 + dictCount * 128)..];
			var propCount = BinaryPrimitives.ReadInt32LittleEndian( props );
			if ( propCount <= 0 || 12 + propCount * 64 > props.Length )
				return (names, [], []);

			var result = new RespawnBsp.StaticProp[propCount];
			var flags = new byte[propCount];
			for ( var p = 0; p < propCount; p++ )
			{
				var prop = props.Slice( 12 + p * 64, 64 );
				var origin = RespawnBsp.ReadVector3( prop );
				var angles = RespawnBsp.ReadVector3( prop[12..] );
				result[p] = new RespawnBsp.StaticProp(
					origin,
					new Angles( angles.x, angles.y, angles.z ),
					BinaryPrimitives.ReadSingleLittleEndian( prop[24..] ),
					BinaryPrimitives.ReadUInt16LittleEndian( prop[28..] ),
					prop[30],
					BinaryPrimitives.ReadInt16LittleEndian( prop[32..] ) );
				flags[p] = prop[31];
			}
			return (names, result, flags);
		}
		return ([], [], []);
	}
}

/// <summary>Builds an Apex Legends map scene (or its 3D skybox) from rBSP v52/v54 data.</summary>
internal sealed class ApexMapLoader( string mapName, bool skybox = false ) : SceneLoader<R5.ApexMount>
{
	private static ApexMapLoader _activeMainLoader;
	private readonly List<Model> _models = [];
	private readonly ConcurrentDictionary<string, (Model Model, bool HasPhysics, ApexModelBuilder.HlodSource Hlod)> _propModels = new( StringComparer.OrdinalIgnoreCase );

	public override string Title => skybox ? null : FormatMapTitle( mapName );

	protected override Texture GetThumbnail() => skybox ? null : Host.Assets?.LoadMapThumbnail( mapName );

	private static string FormatMapTitle( string name ) => name.ToLowerInvariant() switch
	{
		"mp_lobby" => "Lobby",
		"mp_rr_freedm_skulltown" => "Skulltown",
		"mp_rr_thunderdome" => "Thunderdome",
		"mp_rr_canyonlands_staging_mu1" => "Firing Range",
		"mp_rr_canyonlands_hu_avt" => "Kings Canyon",
		"mp_rr_desertlands_mu5" => "World's Edge",
		"mp_rr_desertlands_holiday" => "World's Edge (Holiday)",
		"mp_rr_olympus_mu3" => "Olympus",
		"mp_rr_olympus_mu3_uh_winter" => "Olympus (Winter)",
		"mp_rr_district_mu1" => "E-District",
		"mp_rr_district_mu1_night" => "E-District (Night)",
		"mp_rr_district_mu1_uh" => "E-District (UH)",
		"mp_rr_divided_moon_mu1" => "Broken Moon",
		"mp_rr_divided_moon_mu1_uh" => "Broken Moon (UH)",
		"mp_rr_tropic_island_mu2_landscape" => "Storm Point",
		"mp_rr_tropic_island_mu2_hopscotch" => "Storm Point (Hopscotch)",
		_ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase( name.Replace( "mp_rr_", "" ).Replace( "mp_", "" ).Replace( '_', ' ' ) ),
	};

	private readonly record struct SkyRoom( BBox Bounds, Vector3 Origin, float Scale );

	private static Dictionary<string, string> FindSkyCamera( List<Dictionary<string, string>> entities )
	{
		var cameras = entities.Where( e => e.GetValueOrDefault( "classname" ) == "sky_camera" ).ToList();
		return cameras.FirstOrDefault( e => e.GetValueOrDefault( "targetname" ) == "skybox_cam_level" ) ?? cameras.FirstOrDefault();
	}

	private static SkyRoom? FindSkyRoom( List<Dictionary<string, string>> entities, BBox[] meshBoxes, ApexBsp.MeshEntry[] meshes )
	{
		var camera = FindSkyCamera( entities );
		if ( camera is null )
			return null;
		var origin = ParseVector( camera.GetValueOrDefault( "origin" ) );
		var scale = float.TryParse( camera.GetValueOrDefault( "skyscale" ) ?? camera.GetValueOrDefault( "scale" ),
			NumberStyles.Float, CultureInfo.InvariantCulture, out var s ) && s > 0 ? s : 16f;

		var shell = Enumerable.Range( 0, Math.Min( meshBoxes.Length, meshes.Length ) )
			.Where( m => (meshes[m].Flags & 4) != 0 && meshBoxes[m].Contains( origin )
				&& meshBoxes[m].Size.x <= 12000f && meshBoxes[m].Size.y <= 12000f && meshBoxes[m].Size.z <= 12000f )
			.Select( m => meshBoxes[m] )
			.OrderBy( box => box.Volume )
			.Cast<BBox?>()
			.FirstOrDefault();
		if ( shell is { } walls )
			return new SkyRoom( walls, origin, scale );
		// Fallback for maps like Firing Range whose sky_camera sits in an open skybox region without a small toolsskybox box.
		return new SkyRoom( new BBox( origin - new Vector3( 3072f ), origin + new Vector3( 3072f ) ), origin, scale );
	}

	private static (Vector3 SkyAmbient, RespawnBsp.WorldLight Sun, bool HasSun) ResolveMasterEnvironmentLights( RespawnBsp.WorldLight[] worldLights )
	{
		// Compiled worldlights are strictly ordered: numEnvs emit_skyambient entries,
		// followed by numEnvs emit_skylight entries, then point/spot fixtures.
		// Environment 0 is the map's global master environment (*0).
		var numEnvs = 0;
		while ( numEnvs < worldLights.Length && worldLights[numEnvs].Type == RespawnBsp.SkyAmbientLight )
			numEnvs++;

		var skyAmbient = numEnvs > 0
			? worldLights[0].Intensity
			: worldLights.Where( l => l.Type == RespawnBsp.SkyAmbientLight ).Select( l => l.Intensity ).FirstOrDefault();

		if ( numEnvs > 0 && numEnvs < worldLights.Length && worldLights[numEnvs].Type == RespawnBsp.SunLight
			&& worldLights[numEnvs].Intensity.LengthSquared > 1e-6f )
			return (skyAmbient, worldLights[numEnvs], true);

		foreach ( var wl in worldLights )
		{
			if ( wl.Type == RespawnBsp.SunLight && wl.Intensity.LengthSquared > 1e-6f )
				return (skyAmbient, wl, true);
		}
		return (skyAmbient, default, false);
	}

	private static float ComputeWorldLightRadius( RespawnBsp.WorldLight light )
	{
		if ( light.Radius >= 1f )
			return light.Radius;
		var mag = light.Intensity.Length;
		if ( light.Quadratic != 0f )
		{
			var disc = light.Linear * light.Linear - 4f * light.Quadratic * (1f - mag / 0.03f);
			return disc >= 0f ? MathF.Max( 0f, (MathF.Sqrt( disc ) - light.Linear) / (2f * light.Quadratic) ) : 2000f;
		}
		if ( light.Linear != 0f )
			return MathF.Max( 1f, (mag / 0.03f - 1f) / light.Linear );
		return 2000f;
	}

	private static float SrgbChannelToLinear( float s ) =>
		s <= 0.04045f ? s / 12.92f : MathF.Pow( (s + 0.055f) / 1.055f, 2.4f );

	private static Color Srgb255ToLinear( Vector3 rgb255 ) => new(
		SrgbChannelToLinear( Math.Clamp( rgb255.x, 0f, 255f ) / 255f ),
		SrgbChannelToLinear( Math.Clamp( rgb255.y, 0f, 255f ) / 255f ),
		SrgbChannelToLinear( Math.Clamp( rgb255.z, 0f, 255f ) / 255f ),
		1f );

	protected override void BuildScene()
	{
		if ( !skybox )
		{
			// Release the previously loaded map's Model & prop caches immediately so switching between
			// giant BR maps never retains multiple GBs of stale Models/Textures until OOM.
			if ( _activeMainLoader is not null && !ReferenceEquals( _activeMainLoader, this ) )
			{
				_activeMainLoader._models.Clear();
				_activeMainLoader._propModels.Clear();
			}
			_activeMainLoader = this;
		}
		_models.Clear();
		_propModels.Clear();

		if ( Host.Assets is not { } assets )
			return;

		var timer = System.Diagnostics.Stopwatch.StartNew();
		assets.EnsureMapLoaded( mapName );
		var wraps = assets.LoadMapWraps( mapName );
		var bsp = new ApexBsp( wraps, mapName );
		var entities = bsp.EntityText().SelectMany( RespawnBsp.ParseEntities ).ToList();
		var meshBoxes = bsp.MeshBoxes();
		var meshes = bsp.Lump<ApexBsp.MeshEntry>( ApexBsp.Meshes );
		var sky = FindSkyRoom( entities, meshBoxes, meshes );
		if ( skybox && sky is null )
			return;

		bool Keep( Vector3 position ) => skybox == (sky is { } room && room.Bounds.Contains( position ));

		var world = new GameObject( true, skybox ? "3d skybox content" : "worldspawn" );
		if ( skybox )
			world.Tags.Add( "skybox" );

		var worldLights = bsp.WorldLights();
		var (skyColor, masterSun, hasMasterSun) = ResolveMasterEnvironmentLights( worldLights );
		var sunMaxHint = hasMasterSun ? MathF.Max( masterSun.Intensity.x, MathF.Max( masterSun.Intensity.y, masterSun.Intensity.z ) ) : 0f;
		var isNightHint = mapName.Contains( "night", StringComparison.OrdinalIgnoreCase )
			|| (sunMaxHint > 0f && sunMaxHint < 0.59f);
		var worldLightData = worldLights.Length > 0 ? CreateWorldLightTexture( worldLights ) : null;

		var hasWorldBvh = !skybox && bsp.Lump( ApexBsp.BvhNodes ).Length >= 64 && bsp.Lump( ApexBsp.BvhLeaves ).Length >= 4;
		var models = BuildWorldModels( assets, bsp, meshes, meshBoxes, skyColor, worldLights, worldLightData, m => m < meshBoxes.Length && Keep( meshBoxes[m].Center ), out var worldChunks, out var worldBounds, skipWorld0Collision: hasWorldBvh, isNight: isNightHint );
		var worldSec = timer.Elapsed.TotalSeconds;

		HashSet<int> bvhPropIds = null;
		var builtBvhCol = hasWorldBvh && BuildWorldBvhCollision( bsp, world, Keep, out bvhPropIds );
		if ( worldChunks.Count > 0 )
		{
			var geometry = new GameObject( true, "world" ) { Parent = world, IsStatic = true };
			geometry.Tags.Add( "world" );
			// Detect main playable elevation band so floating character-select/victory rooms (e.g. Z > 8500 on Firing Range)
			// never cast giant directional sun shadows down across the playable arena when backing away!
			var mainMaxZ = worldChunks.OrderBy( c => c.Bounds.Maxs.z ).ElementAt( Math.Max( 0, (int)(worldChunks.Count * 0.65f) ) ).Bounds.Maxs.z;
			for ( var ci = 0; ci < worldChunks.Count; ci++ )
			{
				var chunkModel = worldChunks[ci];
				var chunkGo = new GameObject( true, $"world_chunk_{ci}" ) { Parent = geometry, IsStatic = true };
				chunkGo.Tags.Add( "world" );
				var chunkRenderer = chunkGo.AddComponent<ModelRenderer>();
				chunkRenderer.Model = chunkModel;
				// Cast two-sided shadows on playable world geometry so direct sunlight never leaks through single-sided indoor roofs;
				// disable shadows on isolated floating sky-high staging/podium rooms far above the map.
				if ( !skybox )
				{
					var isFloatingRoom = chunkModel.Bounds.Mins.z > mainMaxZ + 2500f;
					chunkRenderer.RenderType = isFloatingRoom ? ModelRenderer.ShadowRenderType.Off : ModelRenderer.ShadowRenderType.TwoSided;
				}
				if ( !builtBvhCol && !skybox )
					chunkGo.AddComponent<ModelCollider>().Model = chunkModel;
			}
		}
		else if ( models.Length > 0 && models[0] is { } worldModel )
		{
			var geometry = new GameObject( true, "world" ) { Parent = world, IsStatic = true };
			geometry.Tags.Add( "world" );
			var worldRenderer = geometry.AddComponent<ModelRenderer>();
			worldRenderer.Model = worldModel;
			if ( !skybox )
				worldRenderer.RenderType = ModelRenderer.ShadowRenderType.TwoSided;
			if ( !builtBvhCol && !skybox )
				geometry.AddComponent<ModelCollider>().Model = worldModel;
		}

		if ( !skybox )
		{
			BuildHeightfieldTerrain( assets, bsp, world );
			BuildDynamicWater( assets, bsp, entities, world, Keep );
		}

		var growTowers = !skybox ? BuildGrowTowerPivots( bsp, entities, world, Keep ) : null;
		var movingTrain = !skybox ? BuildMovingTrain( bsp, entities, models, world, Keep ) : null;
		var supplyShips = !skybox ? BuildSupplyShips( assets, bsp, entities, models, world, Keep, worldBounds ) : null;
		BuildStaticProps( assets, bsp, world, Keep, growTowers, bvhPropIds, movingTrain, supplyShips );
		var propSec = timer.Elapsed.TotalSeconds - worldSec;

		worldBounds = worldBounds?.Grow( 1024f ) ?? (models.Length > 0 && models[0] is { } wm ? wm.Bounds.Grow( 1024f ) : (BBox?)null);
		var hasProbes = !skybox && BuildLightProbeVolumes( bsp, world, skyColor, worldLights, Keep, worldBounds );
		if ( !skybox )
		{
			BuildEnvironmentMaps( assets, bsp, entities, world, Keep, worldBounds );
			BuildWorldLights( worldLights, entities, world, Keep, worldBounds, isNightHint );
			BuildZiplines( assets, entities, world, Keep );
			BuildParticleSystems( assets, bsp, entities, world, Keep );
			BuildMapAudio( Host.Miles, entities, world, Keep );
			world.AddComponent<R5.ApexMapBootstrap>();
		}
		var envSec = timer.Elapsed.TotalSeconds - worldSec - propSec;

		BuildEntities( assets, bsp, entities, models, worldLights, skyColor, world, Keep, hasProbes, movingTrain, supplyShips, growTowers );
		if ( !skybox )
			BuildMapGameplayEntities( assets, bsp, entities, world, Keep );

		if ( !skybox && sky is { } skyRoom )
			BuildInWorldSkybox( assets, bsp, entities, meshes, meshBoxes, skyColor, worldLights, worldLightData, world, skyRoom );

		if ( !skybox )
		{
			assets.EnsurePropSeqIndex();
			assets.ReleaseMapWraps( mapName );
			assets.ReleaseMapBuildBuffers( mapName );
		}
		// Release redundant build-time model caches once the scene & static-prop registry own all Model references.
		_models.Clear();
		_propModels.Clear();

		Log.Info( $"Apex Legends {mapName}{(skybox ? " skybox" : "")}: built in {timer.Elapsed.TotalSeconds:0.0}s (world {worldSec:0.0}s, props {propSec:0.0}s, env {envSec:0.0}s)" );
	}

	/// <summary>
	/// Mounts the 3D skybox vista directly in the main scene at world scale (-skyRoom.Origin * Scale, Scale)
	/// instead of Source 2's background-only Skybox3D pass, so the playable map and 3D skybox share true 32-bit
	/// Reversed-Z hardware depth testing (the map never renders on top of foreground skybox cliffs/lava/water!).
	/// </summary>
	private void BuildInWorldSkybox( ApexAssets assets, ApexBsp bsp, List<Dictionary<string, string>> entities,
		ApexBsp.MeshEntry[] meshes, BBox[] meshBoxes, Vector3 skyColor, RespawnBsp.WorldLight[] worldLights,
		Texture worldLightData, GameObject world, SkyRoom skyRoom )
	{
		var skyRoot = new GameObject( true, "3d skybox" )
		{
			Parent = world,
			IsStatic = true,
			LocalPosition = -skyRoom.Origin * skyRoom.Scale,
			LocalScale = new Vector3( skyRoom.Scale ),
		};
		skyRoot.Tags.Add( "skybox" );

		var skyUvScale = skyRoom.Scale > 0.01f ? 1f / skyRoom.Scale : 1f;
		var skyModels = BuildWorldModels( assets, bsp, meshes, meshBoxes, skyColor, worldLights, worldLightData,
			m => m < meshBoxes.Length && skyRoom.Bounds.Contains( meshBoxes[m].Center ),
			out _, out _, skipWorld0Collision: true, disableFog: true, chunkWorldOverride: false, worldUvScale: skyUvScale );
		if ( skyModels.Length > 0 && skyModels[0] is { } skyWorldModel )
		{
			var geo = new GameObject( true, "skybox_world" ) { Parent = skyRoot, IsStatic = true };
			geo.Tags.Add( "skybox" );
			var mr = geo.AddComponent<ModelRenderer>();
			mr.Model = skyWorldModel;
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		var (names, props, _) = bsp.StaticProps();
		if ( props.Length > 0 )
		{
			var propsRoot = new GameObject( true, "skybox_static_props" ) { Parent = skyRoot, IsStatic = true };
			var loaded = new Dictionary<int, Model>();
			for ( var p = 0; p < props.Length; p++ )
			{
				var prop = props[p];
				if ( (uint)prop.Model >= names.Length || !skyRoom.Bounds.Contains( prop.Origin ) )
					continue;
				var mn = names[prop.Model];
				if ( IsHiddenPropModel( mn ) || mn.Contains( "_dummy_col", StringComparison.OrdinalIgnoreCase ) || mn.Contains( "_col_only", StringComparison.OrdinalIgnoreCase ) )
					continue;
				if ( !loaded.TryGetValue( prop.Model, out var mdl ) )
					loaded[prop.Model] = mdl = LoadPropModel( assets, mn, disableFog: true, worldUvScale: skyUvScale ).Model;
				if ( mdl is null )
					continue;
				var scale = prop.Scale > 0 ? prop.Scale : 1f;
				var go = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( mn ) )
				{
					Parent = propsRoot,
					IsStatic = true,
					LocalPosition = prop.Origin,
					LocalRotation = prop.Angles.ToRotation(),
					LocalScale = new Vector3( scale ),
				};
				go.Tags.Add( "skybox" );
				var mr = go.AddComponent<ModelRenderer>();
				mr.Model = mdl;
				mr.RenderType = ModelRenderer.ShadowRenderType.Off;
				if ( prop.Skin > 0 )
					mr.MaterialGroup = $"Skin {prop.Skin}";
			}
		}

		foreach ( var entity in entities )
		{
			var classname = entity.GetValueOrDefault( "classname" ) ?? "";
			var model = entity.GetValueOrDefault( "model" );
			if ( string.IsNullOrEmpty( model ) || !VisibleEntityClasses.Contains( classname ) || IsHiddenEntity( entity ) )
				continue;
			var origin = ParseVector( entity.GetValueOrDefault( "origin" ) );
			if ( !skyRoom.Bounds.Contains( origin ) )
				continue;
			Model resource = null;
			if ( model.StartsWith( '*' ) )
				resource = int.TryParse( model.AsSpan( 1 ), out var idx ) && idx > 0 && idx < skyModels.Length ? skyModels[idx] : null;
			else if ( model.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) || model.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) )
				resource = LoadPropModel( assets, model, disableFog: true, worldUvScale: skyUvScale ).Model;
			if ( resource is null )
				continue;
			var a = ParseVector( entity.GetValueOrDefault( "angles" ) );
			var scale = float.TryParse( entity.GetValueOrDefault( "modelscale" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var sc ) && sc > 0 ? sc : 1f;
			var go = new GameObject( true, entity.GetValueOrDefault( "targetname" ) ?? classname )
			{
				Parent = skyRoot,
				IsStatic = true,
				LocalPosition = origin,
				LocalRotation = new Angles( a.x, a.y, a.z ).ToRotation(),
				LocalScale = new Vector3( scale ),
			};
			go.Tags.Add( "skybox" );
			var mr = go.AddComponent<ModelRenderer>();
			mr.Model = resource;
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
	}

	[StructLayout( LayoutKind.Sequential )]
	private struct ApexWorldVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord( 0 )] public Vector2 TexCoord0;
		[VertexLayout.TexCoord( 1 )] public Vector2 TexCoord1;
		[VertexLayout.Color] public Color32 Color;
	}

	private readonly record struct LightmapPageSet( Texture Color, Texture Direction, Texture LightIds, Texture LightVisibility, Texture WorldLights, bool IsHdr );

	private static readonly Dictionary<uint, (int Lump, int Stride)> VertexLumps = new()
	{
		[0x000] = (ApexBsp.VertsLitFlat, 28),
		[0x200] = (ApexBsp.VertsLitBump, 32),
		[0x400] = (ApexBsp.VertsUnlit, 20),
		[0x600] = (ApexBsp.VertsUnlitTs, 24),
	};

	// Uniform linear radiance calibration matching Source 2's unnormalized diffuse BRDF and ACES tonemapper
	// while keeping Sun, Sky, Lightmaps, LightProbeVolumes, RealTimeLights, and Fog in exact 1:1 ratio.
	private const float LightScale = 0.5f;

	private static readonly byte[] SrgbToLinearByte = CreateSrgbToLinearLut();
	private static byte[] CreateSrgbToLinearLut()
	{
		var lut = new byte[256];
		for ( var i = 0; i < 256; i++ )
		{
			var s = i / 255f;
			var lin = s <= 0.04045f ? s / 12.92f : MathF.Pow( (s + 0.055f) / 1.055f, 2.4f );
			lut[i] = (byte)Math.Clamp( (int)MathF.Round( lin * 255f ), 0, 255 );
		}
		return lut;
	}

	private Model[] BuildWorldModels( ApexAssets assets, ApexBsp bsp, ApexBsp.MeshEntry[] meshes, BBox[] meshBoxes, Vector3 skyColor,
		RespawnBsp.WorldLight[] worldLights, Texture worldLightData, Func<int, bool> includeMesh,
		out List<Model> worldChunks, out BBox? worldBounds, bool skipWorld0Collision = false, bool disableFog = false, bool? chunkWorldOverride = null, float worldUvScale = 1f, bool isNight = false )
	{
		worldChunks = [];
		worldBounds = null;
		var pages = bsp.LightmapPages();
		var realTime = bsp.RealTimeLightPages();
		var lightTable = bsp.RealTimeLightTable();
		var hasRtl = realTime.Length > 0 && lightTable.Length > 0 && worldLightData is not null;

		var lightmaps = pages.Select( ( page, idx ) => new Lazy<LightmapPageSet>( () =>
		{
			// Apex Legends BSP v52/v54 (LmapHdr type 0x80B / 0x1080B) stores LmapSky plane 0 as DXGI_FORMAT_R9G9B9E5_SHAREDEXP linear HDR.
			var isHdr = (page.Type & 0x800u) != 0 || bsp.Version >= 52;
			return new LightmapPageSet(
				isHdr ? CreateHdrLightmapColorTexture( page.Width, page.Height, page.Color ) : CreateLightmapColorTexture( page.Width, page.Height, page.Color ),
				CreateLightmapTexture( page.Width, page.Height, page.Direction ),
				hasRtl && idx < realTime.Length ? CreateLightIdTexture( page.Width, page.Height, realTime[idx].Ids, lightTable, worldLights ) : null,
				hasRtl && idx < realTime.Length ? CreateBc5VisibilityTexture( page.Width, page.Height, realTime[idx].VisibilityBc5 ) : null,
				worldLightData,
				isHdr );
		} ) ).ToArray();
		var skyLight = new Color( skyColor.x, skyColor.y, skyColor.z );
		// Only apply night lightmap scale & indirect floor on genuine night maps (e.g. E-District Night: sunMax=0.584),
		// never on overcast daytime maps like World's Edge (sunMax=0.60).
		var night = isNight;
		var (decalStart, transparentStart, _) = bsp.LevelInfoRanges();

		var names = bsp.TextureNames();
		var sorts = bsp.Lump<ApexBsp.MaterialSortEntry>( ApexBsp.MaterialSorts );
		var indices = bsp.Lump<ushort>( ApexBsp.MeshIndices );
		var positions = bsp.Lump<Vector3>( ApexBsp.Vertices );
		var normals = bsp.Lump<Vector3>( ApexBsp.Normals );
		var vertexData = VertexLumps.ToDictionary( v => v.Key, v => bsp.Lump( v.Value.Lump ) );
		var materials = new Dictionary<string, Material>( StringComparer.OrdinalIgnoreCase );
		var variants = new Dictionary<(string Name, int Lightmap, bool Decal), Material>();
		var result = new List<Model>();

		foreach ( var (modelIndex, model) in bsp.Lump<ApexBsp.ModelEntry>( ApexBsp.Models ).Index() )
		{
			// Split world geometry (model 0, non-skybox) into 8192u spatial chunks so s&box frustum- and shadow-culls
			// ~75-85% of giant Battle Royale maps every frame instead of drawing one 80,000u monolithic model!
			var chunkWorld = chunkWorldOverride ?? (modelIndex == 0 && !skybox);
			const float WorldChunkSize = 8192f;
			var chunkGroups = new Dictionary<(int Cx, int Cy), Dictionary<(string Name, int Lightmap, bool Solid, bool Decal), (List<ApexWorldVertex> Vertices, List<int> Indices, Dictionary<long, int> Map, bool HasTangents)>>();

			for ( var m = model.FirstMesh; m < model.FirstMesh + model.MeshCount && m < meshes.Length; m++ )
			{
				if ( !includeMesh( m ) )
					continue;
				var mesh = meshes[m];
				if ( mesh.TriangleCount == 0 || (uint)mesh.MaterialSort >= sorts.Length )
					continue;
				var sort = sorts[mesh.MaterialSort];
				if ( (uint)sort.TexData >= names.Length )
					continue;
				var name = names[sort.TexData];
				if ( string.IsNullOrEmpty( name ) || ApexAssets.IsHiddenMaterialName( name ) )
					continue;

				if ( !materials.TryGetValue( name, out var material ) )
				{
					material = assets.LoadMaterial( name, $"respawn/r5/materials/{ApexAssets.NormalizeMaterialName( name )}.vmat" );
					materials[name] = material;
				}
				if ( material is null || assets.IsEffectCard( material ) )
					continue;

				var type = mesh.Flags & 0x600;
				if ( !VertexLumps.TryGetValue( type, out var vl ) )
					continue;
				var data = vertexData[type];
				if ( data.Length < vl.Stride )
					continue;

				// Both LitFlat (0x000, 28B) and LitBump (0x200, 32B) carry lightmap UVs at +20 in Apex v52/v54.
				// Skip baked lightmaps on water so water tiles never show rectangular lightmap grid seams.
				var isWaterMat = assets.IsWaterSurface( material );
				var hasLightmapUv = type is 0x000 or 0x200;
				var hasPrecomputedTangent = type is 0x200 or 0x600;
				var atmosphere = ApexAssets.IsAtmosphereEffectCardName( name );
				var isLavaMat = name.Contains( "lava", StringComparison.OrdinalIgnoreCase );
				var isWorldDecal = !isWaterMat && !isLavaMat && !atmosphere && (
					(modelIndex == 0 && decalStart > 0 && (uint)m >= decalStart && (uint)m < transparentStart)
					|| name.Contains( "decal", StringComparison.OrdinalIgnoreCase ));
				var lightmap = !atmosphere && !isWaterMat && hasLightmapUv && sort.Lightmap >= 0 && sort.Lightmap < lightmaps.Length ? sort.Lightmap : -1;
				var matKey = (name, lightmap, isWorldDecal);
				if ( !variants.ContainsKey( matKey ) )
				{
					var variant = lightmap < 0
						? material
						: CreateLightmappedMaterial( material, lightmaps[lightmap].Value, skyLight, night );
					var copied = lightmap >= 0;
					if ( isWorldDecal && variant is not null )
					{
						if ( !copied ) { variant = variant.CreateCopy(); copied = true; }
						variant.SetFeature( "F_R2DECAL", 1 );
					}
					if ( disableFog && variant is not null )
					{
						if ( !copied ) { variant = variant.CreateCopy(); copied = true; }
						variant.Set( "g_bFogEnabled", false );
					}
					if ( MathF.Abs( worldUvScale - 1f ) > 1e-4f && variant is not null )
					{
						if ( !copied ) { variant = variant.CreateCopy(); copied = true; }
						variant.Set( "g_flR5WorldUvScale", worldUvScale );
					}
					variants[matKey] = variant;
				}

				// Skip Rubikon collision on decals, transparent overlays, water, glass, and non-solid surfaces.
				var isNonSolidMat = isWaterMat
					|| isWorldDecal
					|| atmosphere
					|| name.Contains( "foliage", StringComparison.OrdinalIgnoreCase )
					|| name.Contains( "atmosphere", StringComparison.OrdinalIgnoreCase );
				var isSolid = !isNonSolidMat && (modelIndex != 0 || decalStart == 0 || (uint)m < decalStart);
				var chunkKey = chunkWorld && m < meshBoxes.Length
					? ((int)MathF.Floor( meshBoxes[m].Center.x / WorldChunkSize ), (int)MathF.Floor( meshBoxes[m].Center.y / WorldChunkSize ))
					: (0, 0);
				if ( !chunkGroups.TryGetValue( chunkKey, out var groups ) )
					chunkGroups[chunkKey] = groups = [];
				var groupKey = (name, lightmap, isSolid, isWorldDecal);
				if ( !groups.TryGetValue( groupKey, out var group ) )
					groups[groupKey] = group = ([], [], [], hasPrecomputedTangent);
				else if ( !hasPrecomputedTangent && group.HasTangents )
					groups[groupKey] = group = (group.Vertices, group.Indices, group.Map, false);

				for ( var t = 0; t < mesh.TriangleCount * 3 && mesh.FirstIndex + t < indices.Length; t++ )
				{
					var vertex = sort.FirstVertex + indices[mesh.FirstIndex + t];
					if ( vertex < 0 || (vertex + 1) * vl.Stride > data.Length )
						continue;

					var vertexKey = ((long)type << 32) | (uint)vertex;
					if ( !group.Map.TryGetValue( vertexKey, out var mapped ) )
					{
						var record = data.AsSpan( vertex * vl.Stride, vl.Stride );
						var posIdx = BinaryPrimitives.ReadInt32LittleEndian( record );
						var nmlIdx = BinaryPrimitives.ReadInt32LittleEndian( record[4..] );
						if ( (uint)posIdx >= positions.Length || (uint)nmlIdx >= normals.Length )
							continue;

						var position = positions[posIdx];
						var normal = normals[nmlIdx];
						// Lift coplanar BSP world decals ~0.48u along their surface normal so road stripes, crosswalks,
						// and wall decals never Z-fight against underlying concrete from ground or elevated aerial views.
						if ( isWorldDecal && normal.LengthSquared > 1e-4f )
							position += normal.Normal * 0.48f;
						var uv = RespawnBsp.ReadVector2( record[8..] );
						var color = new Color32( record[16], record[17], record[18], record[19] );
						// Unpainted BSP faces emit default RGB=(0,0,0) while preserving blend alpha; treat exact (0,0,0) as neutral white
						// so _vc walls/trims (e.g. Storm Point IMC interiors) never collapse to pitch black.
						if ( color.r == 0 && color.g == 0 && color.b == 0 )
							color = new Color32( 255, 255, 255, color.a );
						var lmapUv = hasLightmapUv ? RespawnBsp.ReadVector2( record[20..] ) : Vector2.Zero;
						var tangent = new Vector4( 0, 0, 0, -1 );
						if ( hasPrecomputedTangent )
						{
							var tanRef = BinaryPrimitives.ReadUInt32LittleEndian( record[(vl.Stride - 4)..] );
							var tanIdx = (int)(tanRef & 0x7FFFFFFFu);
							if ( (uint)tanIdx < normals.Length )
							{
								var tv = normals[tanIdx];
								tangent = new Vector4( tv.x, tv.y, tv.z, (tanRef & 0x80000000u) != 0 ? -1f : 1f );
							}
						}
						mapped = group.Vertices.Count;
						group.Map.Add( vertexKey, mapped );
						group.Vertices.Add( new ApexWorldVertex
						{
							Position = position,
							Normal = normal,
							Tangent = tangent,
							TexCoord0 = uv,
							TexCoord1 = lmapUv,
							Color = color,
						} );
					}
					group.Indices.Add( mapped );
					if ( t % 3 == 2 )
						(group.Indices[^1], group.Indices[^2]) = (group.Indices[^2], group.Indices[^1]);
				}
			}

			if ( chunkGroups.Count == 0 )
			{
				result.Add( null );
				continue;
			}

			Model BuildChunkModel( string chunkName, Dictionary<(string Name, int Lightmap, bool Solid, bool Decal), (List<ApexWorldVertex> Vertices, List<int> Indices, Dictionary<long, int> Map, bool HasTangents)> groups )
			{
				var builder = Model.Builder.WithName( chunkName );
				var collisionPositions = new List<Vector3>();
				var collisionIndices = new List<int>();
				var added = false;
				foreach ( var (key, group) in groups )
				{
					if ( group.Vertices.Count == 0 || group.Indices.Count < 3 )
						continue;
					var verts = CollectionsMarshal.AsSpan( group.Vertices );
					if ( !group.HasTangents )
						ComputeTangents( verts, group.Indices );
					var renderMesh = new Mesh( variants[(key.Name, key.Lightmap, key.Decal)] );
					renderMesh.CreateVertexBuffer<ApexWorldVertex>( group.Vertices.Count, group.Vertices );
					renderMesh.CreateIndexBuffer( group.Indices.Count, group.Indices );
					var bounds = new BBox( verts[0].Position, verts[0].Position );
					foreach ( var v in verts )
						bounds = bounds.AddPoint( v.Position );
					renderMesh.Bounds = bounds;
					builder.AddMesh( renderMesh );
					added = true;

					if ( key.Solid && !skybox && !(modelIndex == 0 && skipWorld0Collision) )
					{
						var start = collisionPositions.Count;
						foreach ( var v in verts )
							collisionPositions.Add( v.Position );
						foreach ( var idx in group.Indices )
							collisionIndices.Add( start + idx );
					}
				}
				if ( !added )
					return null;
				if ( collisionPositions.Count > 0 && collisionIndices.Count >= 3 )
					builder.AddCollisionMesh( collisionPositions, collisionIndices );
				var created = builder.Create();
				_models.Add( created );
				return created;
			}

			if ( chunkWorld )
			{
				var ci = 0;
				Model firstChunk = null;
				foreach ( var (_, groups) in chunkGroups )
				{
					var chunk = BuildChunkModel( $"respawn/r5/maps/{mapName}/world_chunk_{ci++}.vmdl", groups );
					if ( chunk is null )
						continue;
					firstChunk ??= chunk;
					worldChunks.Add( chunk );
					worldBounds = worldBounds is { } wb ? wb.AddBBox( chunk.Bounds ) : chunk.Bounds;
				}
				result.Add( firstChunk );
			}
			else
			{
				var created = BuildChunkModel( $"respawn/r5/maps/{mapName}/{(skybox ? "skybox_" : "")}{(modelIndex == 0 ? "world" : $"brush_{modelIndex}")}.vmdl", chunkGroups[(0, 0)] );
				if ( modelIndex == 0 && created is not null )
					worldBounds = created.Bounds;
				result.Add( created );
			}
		}

		return result.ToArray();
	}

	/// <summary>Converts a non-negative finite float into IEEE 754 binary16 (SB500-safe, no System.Half dependency).</summary>
	private static ushort FloatToHalf( float value )
	{
		if ( !(value > 0f) )
			return 0;
		var bits = (uint)BitConverter.SingleToInt32Bits( value );
		var exp = (int)((bits >> 23) & 0xFFu) - 127 + 15;
		var mant = bits & 0x7FFFFFu;
		if ( exp >= 31 )
			return 0x7BFF; // max finite half (65504)
		if ( exp <= 0 )
		{
			if ( exp < -10 )
				return 0;
			mant = (mant | 0x800000u) >> (1 - exp);
			return (ushort)(mant >> 13);
		}
		return (ushort)((exp << 10) | (int)(mant >> 13));
	}

	/// <summary>
	/// Decodes Apex BSP v52/v54 LmapSky plane 0 (<c>DXGI_FORMAT_R9G9B9E5_SHAREDEXP</c>) into linear HDR float16 RGBA.
	/// </summary>
	private static Texture CreateHdrLightmapColorTexture( int width, int height, byte[] r9g9b9e5 )
	{
		var pixels = width * height;
		var halfBytes = new byte[pixels * 8];
		const ushort oneHalf = 0x3C00; // 1.0 in IEEE 754 float16
		Span<float> expScale = stackalloc float[32];
		for ( var e = 0; e < 32; e++ )
			expScale[e] = MathF.Pow( 2f, e - 24 );
		for ( var i = 0; i < pixels && (i + 1) * 4 <= r9g9b9e5.Length; i++ )
		{
			var u = BinaryPrimitives.ReadUInt32LittleEndian( r9g9b9e5.AsSpan( i * 4 ) );
			var scale = expScale[(int)((u >> 27) & 31u)];
			var r = MathF.Min( (u & 0x1FFu) * scale, 64f );
			var g = MathF.Min( ((u >> 9) & 0x1FFu) * scale, 64f );
			var b = MathF.Min( ((u >> 18) & 0x1FFu) * scale, 64f );
			var dst = i * 8;
			BinaryPrimitives.WriteUInt16LittleEndian( halfBytes.AsSpan( dst ), FloatToHalf( r ) );
			BinaryPrimitives.WriteUInt16LittleEndian( halfBytes.AsSpan( dst + 2 ), FloatToHalf( g ) );
			BinaryPrimitives.WriteUInt16LittleEndian( halfBytes.AsSpan( dst + 4 ), FloatToHalf( b ) );
			BinaryPrimitives.WriteUInt16LittleEndian( halfBytes.AsSpan( dst + 6 ), oneHalf );
		}
		return new Texture2DBuilder()
			.WithFormat( ImageFormat.RGBA16161616F )
			.WithSize( width, height )
			.WithData( halfBytes )
			.WithStaticUsage()
			.Finish();
	}

	/// <summary>Converts LmapSky color RGB from sRGB to linear while keeping the RGBM multiplier alpha linear.</summary>
	private static Texture CreateLightmapColorTexture( int width, int height, byte[] rgba )
	{
		var linear = new byte[rgba.Length];
		for ( var i = 0; i + 3 < rgba.Length; i += 4 )
		{
			linear[i] = SrgbToLinearByte[rgba[i]];
			linear[i + 1] = SrgbToLinearByte[rgba[i + 1]];
			linear[i + 2] = SrgbToLinearByte[rgba[i + 2]];
			linear[i + 3] = rgba[i + 3];
		}
		return CreateLightmapTexture( width, height, linear );
	}

	private static Texture CreateLightmapTexture( int width, int height, byte[] rgba ) => new Texture2DBuilder()
		.WithFormat( ImageFormat.RGBA8888 )
		.WithSize( width, height )
		.WithData( rgba )
		.WithStaticUsage()
		.Finish();

	private static Texture CreateBc5VisibilityTexture( int width, int height, byte[] bc5 ) => new Texture2DBuilder()
		.WithFormat( ImageFormat.ATI2N )
		.WithSize( width, height * 2 )
		.WithData( bc5 )
		.WithStaticUsage()
		.Finish();

	private static Texture CreateWorldLightTexture( RespawnBsp.WorldLight[] lights )
	{
		var data = new byte[lights.Length * 4 * 16];
		for ( var i = 0; i < lights.Length; i++ )
		{
			var light = lights[i];
			var isLocal = light.Type is RespawnBsp.PointLight or RespawnBsp.SpotLight;
			var radius = isLocal ? ComputeWorldLightRadius( light ) : MathF.Max( light.Radius, 0f );
			var rcp = radius > 0f ? 1f / radius : 0f;
			var kind = (light.Flags & 0x20) != 0 ? 1 : 0;
			var spotDir = Vector3.Zero;
			var spotBias = 0f;
			var spotExp = light.Exponent == 0f ? 1f : light.Exponent;
			if ( light.Type == RespawnBsp.SpotLight )
			{
				kind |= 2;
				var delta = light.StopDot - light.StopDot2;
				var k = spotExp <= 0.5f || delta < 1e-10f ? 100000f : 1f / delta;
				spotDir = -light.Normal * k;
				spotBias = -light.StopDot2 * k;
			}
			if ( !isLocal )
				kind |= 4;
			var attenLin = light.Linear * radius;
			var attenQuad = light.Quadratic * radius * radius;
			if ( isLocal && (kind & 1) == 0 )
			{
				var sum = attenLin + attenQuad;
				if ( MathF.Abs( sum ) > 1e-5f )
				{
					var norm = -1.0000005f / sum;
					attenLin *= norm;
					attenQuad *= norm;
				}
			}
			var inten = light.Intensity;
			// PBR inverse-square fixtures (0x20) store luminous flux in lumens (world inches^2); convert lumens -> candela
			// via 1/(4*pi) so RealTimeLights on lightmapped BSP floors/walls (e.g. Olympus Rift rim & Hammond Labs) match
			// physical irradiance instead of blowing out 12x too bright into neon red or pure white washes.
			if ( (kind & 1) != 0 )
				inten *= 0.07957747f;
			float[] texels =
			[
				light.Origin.x, light.Origin.y, light.Origin.z, rcp,
				inten.x, inten.y, inten.z, kind,
				spotDir.x, spotDir.y, spotDir.z, spotBias,
				Math.Clamp( spotExp - 1f, 0f, 1f ), attenLin, attenQuad, rcp * rcp,
			];
			for ( var t = 0; t < texels.Length; t++ )
				BinaryPrimitives.WriteSingleLittleEndian( data.AsSpan( (i * 16 + t) * 4 ), texels[t] );
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA32323232F ).WithSize( 4, lights.Length ).WithData( data ).WithStaticUsage().Finish();
	}

	private static Texture CreateLightIdTexture( int width, int height, byte[] ids, ushort[] table, RespawnBsp.WorldLight[] lights )
	{
		var data = new byte[width * height * 8];
		for ( var texel = 0; texel < width * height; texel++ )
		{
			var packed = BinaryPrimitives.ReadUInt32LittleEndian( ids.AsSpan( texel * 4 ) );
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

	// Approximate diffuse bounce in shadowed areas where s&box has no probe contribution.
	private static Color NightFill( Color sky )
	{
		var luma = 0.2126f * sky.r + 0.7152f * sky.g + 0.0722f * sky.b;
		var fill = Color.Lerp( new Color( luma, luma, luma ), sky, 0.35f ) * 0.45f;
		return new Color( Math.Clamp( fill.r, 0.025f, 0.09f ), Math.Clamp( fill.g, 0.03f, 0.11f ), Math.Clamp( fill.b, 0.04f, 0.15f ) );
	}

	private static Material CreateLightmappedMaterial( Material baseMaterial, LightmapPageSet lightmap, Color skyLight, bool night )
	{
		if ( baseMaterial is null )
			return null;
		var material = baseMaterial.CreateCopy();
		material.SetFeature( "F_LIGHTMAP", 1 );
		// Lightmapped world geometry uses per-texel baked lightmaps instead of LightProbeVolume.
		material.Attributes.Set( "NeedsLightProbe", false );
		material.Attributes.Set( "UsesBakedLightingFromProbe", false );
		material.Set( "g_tLightmapColor", lightmap.Color );
		material.Set( "g_tLightmapDirection", lightmap.Direction );
		material.Set( "g_vSkyLightColor", new Vector3( skyLight.r, skyLight.g, skyLight.b ) );
		// Use the same uniform LightScale as LightProbeVolumes and DirectionalLight so lightmapped
		// world geometry and probe-lit props match seamlessly with accurate shadow depth.
		material.Set( "g_flLightmapScale", LightScale );
		material.Set( "g_flR5HdrLightmap", lightmap.IsHdr ? 1f : 0f );
		// Gentle indirect ambient bounce floor prevents dark interior BSP walls/floors/pillars with near-zero
		// baked lightmap texels from crushing to pitch black next to probe-lit interior props.
		var fill = NightFill( skyLight );
		var floorScale = night ? 0.55f : 0.45f;
		material.Set( "g_vR5IndirectFloor", new Vector3( fill.r, fill.g, fill.b ) * floorScale );
		if ( lightmap.LightIds is not null && lightmap.LightVisibility is not null && lightmap.WorldLights is not null )
		{
			material.Set( "g_tR2RealTimeLightIds", lightmap.LightIds );
			material.Set( "g_tR2RealTimeLightVisibility", lightmap.LightVisibility );
			material.Set( "g_tR2WorldLights", lightmap.WorldLights );
		}
		return material;
	}

	private static void ComputeTangents( Span<ApexWorldVertex> vertices, List<int> indices )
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
			var det = du1 * dv2 - du2 * dv1;
			if ( MathF.Abs( det ) < 1e-12f )
				continue;
			var tangent = (edge1 * dv2 - edge2 * dv1) / det;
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

	// Apex BSP v47-v54 light probes are 44 bytes (same first 44 bytes as Titanfall 2's 48-byte probes).
	private const int ProbeHashCell = 512, ProbeSize = 44;
	private static readonly Vector3[] CubeAxes = [new( 1, 0, 0 ), new( -1, 0, 0 ), new( 0, 1, 0 ), new( 0, -1, 0 ), new( 0, 0, 1 ), new( 0, 0, -1 )];

	private bool BuildLightProbeVolumes( ApexBsp bsp, GameObject world, Vector3 skyColor, RespawnBsp.WorldLight[] worldLights, Func<Vector3, bool> keep, BBox? worldBounds )
	{
		var probes = bsp.LightProbes();
		var refs = bsp.LightProbeRefs()
			.Where( r => keep( r.Position ) && r.Probe >= 0 && (long)r.Probe * ProbeSize + ProbeSize <= probes.Length
				&& (worldBounds is not { } wb || wb.Contains( r.Position )) )
			.ToArray();
		if ( refs.Length == 0 )
			return false;

		var listed = Enumerable.Range( 0, worldLights.Length ).Where( i => worldLights[i].Type != RespawnBsp.SkyAmbientLight ).ToArray();
		int Resolve( int slot ) => (uint)slot < listed.Length && worldLights[listed[slot]].Type is RespawnBsp.PointLight or RespawnBsp.SpotLight ? listed[slot] : -1;

		// Filter out dead/buried all-zero probes inside solid geometry and compute the map's natural open-sky
		// irradiance cube from well-lit outdoor probes so empty ocean/sky/vista voxels never collapse to black.
		Span<Vector3> openSkyCube = stackalloc Vector3[6];
		Span<Vector3> tmpCube = stackalloc Vector3[6];
		var openSkyCount = 0;
		var liveRefs = new bool[refs.Length];
		var anyLive = false;
		for ( var i = 0; i < refs.Length; i++ )
		{
			var probe = probes.AsSpan( refs[i].Probe * ProbeSize, ProbeSize );
			var sunVis = Math.Clamp( BinaryPrimitives.ReadInt16LittleEndian( probe[30..] ) / 8192f, 0f, 1f );
			var skyZ = BinaryPrimitives.ReadInt16LittleEndian( probe[28..] ) / 8192f;
			var nonZero = sunVis > 0f || probe[32] != 0 || probe[33] != 0 || probe[34] != 0 || probe[35] != 0;
			if ( !nonZero )
			{
				for ( var w = 0; w < 15; w++ )
				{
					if ( BinaryPrimitives.ReadInt16LittleEndian( probe[(w * 2)..] ) != 0 )
					{
						nonZero = true;
						break;
					}
				}
			}
			liveRefs[i] = nonZero;
			anyLive |= nonZero;

			if ( sunVis >= 0.75f && skyZ >= 0.45f )
			{
				ProbeCube( probe, refs[i].Position, skyColor, worldLights, Resolve, tmpCube );
				for ( var f = 0; f < 6; f++ )
					openSkyCube[f] += tmpCube[f];
				openSkyCount++;
			}
		}

		if ( openSkyCount >= 8 )
		{
			var inv = 1f / openSkyCount;
			for ( var f = 0; f < 6; f++ )
				openSkyCube[f] *= inv;
		}
		else
		{
			var baseSky = skyColor * LightScale;
			openSkyCube[0] = baseSky * 0.50f;
			openSkyCube[1] = baseSky * 0.50f;
			openSkyCube[2] = baseSky * 0.50f;
			openSkyCube[3] = baseSky * 0.50f;
			openSkyCube[4] = baseSky;
			openSkyCube[5] = baseSky * 0.22f;
		}

		// Exclude sparse underground staging/podium or sky-high outlier probes (< 1% tails separated by > 4000u)
		// from forcing giant 32768u bricks over the playable island (e.g. Storm Point z=-30000 bunkers).
		var zValues = new float[refs.Length];
		for ( var i = 0; i < refs.Length; i++ )
			zValues[i] = refs[i].Position.z;
		Array.Sort( zValues );
		var p02Z = zValues[(int)(zValues.Length * 0.02)];
		var p98Z = zValues[Math.Min( zValues.Length - 1, (int)(zValues.Length * 0.98) )];
		var bandMinZ = p02Z - 3072f;
		var bandMaxZ = p98Z + 3072f;

		var hash = new Dictionary<(int, int, int), List<int>>();
		static (int, int, int) Key( Vector3 p, float size ) => ((int)MathF.Floor( p.x / size ), (int)MathF.Floor( p.y / size ), (int)MathF.Floor( p.z / size ));
		static (int, int, int) KeyAniso( Vector3 p, float sizeXy, float sizeZ ) => ((int)MathF.Floor( p.x / sizeXy ), (int)MathF.Floor( p.y / sizeXy ), (int)MathF.Floor( p.z / sizeZ ));
		for ( var i = 0; i < refs.Length; i++ )
		{
			if ( anyLive && !liveRefs[i] )
				continue;
			var key = Key( refs[i].Position, ProbeHashCell );
			if ( !hash.TryGetValue( key, out var list ) )
				hash[key] = list = [];
			list.Add( i );
		}

		// Pick the finest anisotropic brick grid (<= 192 bricks) so huge BR maps keep <= 820u XY / 512-682u Z cells
		// instead of exploding to 32768u cubes with 2730u blocky terrain voxels.
		var brickXy = refs.Length > 80000 ? 8192f : refs.Length > 28000 ? 4096f : 2048f;
		var brickZ = MathF.Min( brickXy, 8192f );
		HashSet<(int, int, int)> bricks;
		while ( true )
		{
			bricks = [];
			for ( var i = 0; i < refs.Length; i++ )
			{
				var pos = refs[i].Position;
				if ( pos.z < bandMinZ || pos.z > bandMaxZ )
					continue;
				bricks.Add( KeyAniso( pos, brickXy, brickZ ) );
			}
			if ( bricks.Count <= 192 || brickXy >= 32768f )
				break;
			brickXy *= 2f;
			brickZ = MathF.Min( brickXy * 0.5f, 16384f );
		}

		// Scale per-brick voxel resolution to keep cell sizes crisp (<= ~1024u XY, <= ~682u Z) on giant maps
		// while building in under a second.
		var cellsXy = brickXy >= 16384f ? 16 : 12;
		var cellsZ = 12;
		var counts = new Vector3Int( cellsXy, cellsXy, cellsZ );

		// Gather up to 2 nearest live probes with vertical Z-distance weighted more strongly so buried cave probes
		// never bleed up through terrain onto open-air trees, beaches, or coastlines.
		int GatherNearest( Vector3 p, Span<int> outIdx, Span<float> outDistSq )
		{
			var (cx, cy, cz) = Key( p, ProbeHashCell );
			var count = 0;
			var maxFoundSq = float.MaxValue;
			for ( var ring = 0; ring <= 2; ring++ )
			{
				for ( var x = -ring; x <= ring; x++ )
					for ( var y = -ring; y <= ring; y++ )
						for ( var z = -ring; z <= ring; z++ )
						{
							if ( Math.Max( Math.Abs( x ), Math.Max( Math.Abs( y ), Math.Abs( z ) ) ) != ring
								|| !hash.TryGetValue( (cx + x, cy + y, cz + z), out var list ) )
								continue;
							foreach ( var i in list )
							{
								var d = refs[i].Position - p;
								// Emphasize vertical separation (2.25x Z) to isolate caves/interiors from open surfaces.
								var metricSq = d.x * d.x + d.y * d.y + (d.z * 2.25f) * (d.z * 2.25f);
								if ( count < outIdx.Length )
								{
									var pos = count++;
									while ( pos > 0 && metricSq < outDistSq[pos - 1] )
									{
										outDistSq[pos] = outDistSq[pos - 1];
										outIdx[pos] = outIdx[pos - 1];
										pos--;
									}
									outDistSq[pos] = metricSq;
									outIdx[pos] = i;
									maxFoundSq = outDistSq[count - 1];
								}
								else if ( metricSq < maxFoundSq )
								{
									var pos = count - 1;
									while ( pos > 0 && metricSq < outDistSq[pos - 1] )
									{
										outDistSq[pos] = outDistSq[pos - 1];
										outIdx[pos] = outIdx[pos - 1];
										pos--;
									}
									outDistSq[pos] = metricSq;
									outIdx[pos] = i;
									maxFoundSq = outDistSq[count - 1];
								}
							}
						}
				if ( count > 0 && outDistSq[0] <= (ring * ProbeHashCell) * (ring * ProbeHashCell) )
					break;
			}
			return count;
		}

		var textures = new BspProbeTextures( $"respawn/r5/{mapName}" );
		var root = new GameObject( false, "light probe volumes" ) { Parent = world };
		var createdVolumes = new List<LightProbeVolume>( bricks.Count + 1 );
		Span<Vector3> cube = stackalloc Vector3[6];
		Span<Vector3> accumCube = stackalloc Vector3[6];
		ReadOnlySpan<int> sunLight = [0, -1, -1, -1];
		Span<float> sunStrength = stackalloc float[4];
		Span<int> nearIdx = stackalloc int[2];
		Span<float> nearDistSq = stackalloc float[2];

		// Global open-sky fallback volume (Priority = -1) covering the entire world, ocean, and 3D skybox vista so
		// surfaces outside detailed playable bricks never hit a hard brick edge or collapse to black ambient.
		{
			var fbCounts = new Vector3Int( 2, 2, 2 );
			var fbData = new BspProbeTextureData( fbCounts );
			sunStrength[0] = 1f;
			for ( var i = 0; i < 8; i++ )
				fbData.Write( i, openSkyCube, sunLight, sunStrength );
			var fbGo = new GameObject( false, "light probes global sky" ) { Parent = root, LocalPosition = Vector3.Zero };
			var fbVol = fbGo.AddComponent<LightProbeVolume>();
			fbVol.Priority = -1;
			fbVol.Bounds = new BBox( new Vector3( -600000f, -600000f, -200000f ), new Vector3( 600000f, 600000f, 200000f ) );
			textures.Add( fbVol, fbCounts, fbData );
			createdVolumes.Add( fbVol );
			fbGo.Enabled = true;
		}

		// Sample texels face-to-face across [mins, mins + brickSize] and expand Bounds by +0.5*sampleStep per side
		// so texel 0 sits exactly on `mins` and texel N-1 sits exactly on `mins + brickSize`.
		// Adjacent bricks therefore evaluate the exact same world coordinates at every shared face (zero brick seams!).
		var sampleStepXy = brickXy / Math.Max( 1, cellsXy - 1 );
		var sampleStepZ = brickZ / Math.Max( 1, cellsZ - 1 );
		var blendDistStart = MathF.Max( 512f, sampleStepXy * 0.75f );
		var blendDistSpan = MathF.Max( 640f, sampleStepXy );

		foreach ( var (bx, by, bz) in bricks )
		{
			var mins = new Vector3( bx * brickXy, by * brickXy, bz * brickZ );
			var data = new BspProbeTextureData( counts );
			for ( var z = 0; z < cellsZ; z++ )
				for ( var y = 0; y < cellsXy; y++ )
					for ( var x = 0; x < cellsXy; x++ )
					{
						var pos = mins + new Vector3( x * sampleStepXy, y * sampleStepXy, z * sampleStepZ );
						var found = GatherNearest( pos, nearIdx, nearDistSq );
						if ( found > 0 )
						{
							accumCube.Clear();
							var totalW = 0f;
							var accumSun = 0f;
							var bestDistSq = float.MaxValue;
							var bestRefZ = refs[nearIdx[0]].Position.z;
							for ( var k = 0; k < found; k++ )
							{
								var rIdx = nearIdx[k];
								var realDistSq = refs[rIdx].Position.DistanceSquared( pos );
								if ( realDistSq < bestDistSq )
								{
									bestDistSq = realDistSq;
									bestRefZ = refs[rIdx].Position.z;
								}
								var w = 1f / (nearDistSq[k] + 4096f);
								var probe = probes.AsSpan( refs[rIdx].Probe * ProbeSize, ProbeSize );
								ProbeCube( probe, pos, skyColor, worldLights, Resolve, tmpCube );
								var sv = Math.Clamp( BinaryPrimitives.ReadInt16LittleEndian( probe[30..] ) / 8192f, 0f, 1f );
								for ( var f = 0; f < 6; f++ )
									accumCube[f] += tmpCube[f] * w;
								accumSun += sv * w;
								totalW += w;
							}
							var invW = 1f / MathF.Max( totalW, 1e-6f );
							for ( var f = 0; f < 6; f++ )
								cube[f] = accumCube[f] * invW;
							var sunVis = accumSun * invW;

							// Smoothly transition into natural open-sky irradiance far from any baked probe (ocean, shoreline)
							// or high above ground probes (vista clouds, upper sky), eliminating dark rectangular brick patches.
							var dist = MathF.Sqrt( bestDistSq );
							var distT = Math.Clamp( (dist - blendDistStart) / blendDistSpan, 0f, 1f );
							var altT = Math.Clamp( (pos.z - bestRefZ - 384f) / 512f, 0f, 1f );
							var skyBlend = MathF.Max( distT, altT );
							if ( skyBlend > 0f )
							{
								for ( var f = 0; f < 6; f++ )
									cube[f] = Vector3.Lerp( cube[f], openSkyCube[f], skyBlend );
								sunStrength[0] = sunVis + (1f - sunVis) * skyBlend;
							}
							else
							{
								sunStrength[0] = sunVis;
							}
						}
						else
						{
							openSkyCube.CopyTo( cube );
							sunStrength[0] = 1f;
						}
						data.Write( x + cellsXy * (y + cellsXy * z), cube, sunLight, sunStrength );
					}
			var center = mins + new Vector3( brickXy * 0.5f, brickXy * 0.5f, brickZ * 0.5f );
			var half = new Vector3( (brickXy + sampleStepXy) * 0.5f, (brickXy + sampleStepXy) * 0.5f, (brickZ + sampleStepZ) * 0.5f );
			var go = new GameObject( false, $"light probes {bx} {by} {bz}" ) { Parent = root, LocalPosition = center };
			var volume = go.AddComponent<LightProbeVolume>();
			volume.Priority = 0;
			volume.Bounds = new BBox( -half, half );
			textures.Add( volume, counts, data );
			createdVolumes.Add( volume );
			go.Enabled = true;
		}
		textures.Finish();
		var probeBindings = new Dictionary<string, R5.ApexLightProbeBinder.VolumeBinding>( createdVolumes.Count, StringComparer.OrdinalIgnoreCase );
		foreach ( var v in createdVolumes )
			probeBindings[v.GameObject.Name] = new R5.ApexLightProbeBinder.VolumeBinding( v.Texture, v.IndicesTexture, v.ScalarsTexture, v.AtlasZOffset, v.AtlasZScale );
		R5.ApexLightProbeBinder.Register( mapName, textures, probeBindings );
		var probeBinder = root.AddComponent<R5.ApexLightProbeBinder>();
		probeBinder.MapName = mapName;
		root.Enabled = true;
		return true;
	}

	private static void ProbeCube( ReadOnlySpan<byte> probe, Vector3 position, Vector3 skyColor, RespawnBsp.WorldLight[] worldLights, Func<int, int> resolve, Span<Vector3> cube )
	{
		Span<float> v = stackalloc float[16];
		for ( var i = 0; i < v.Length; i++ )
			v[i] = BinaryPrimitives.ReadInt16LittleEndian( probe[(i * 2)..] ) / 8192f;
		// Keep original L0 ambient average per channel so outdoor shadowed faces never crush to literal 0.0.
		var rawL0 = new Vector3( MathF.Max( 0f, v[3] ), MathF.Max( 0f, v[7] ), MathF.Max( 0f, v[11] ) );
		// Mild contrast-preserving L1/L0 SH conditioning (clamped k <= 1.45 so L0 never collapses to zero).
		for ( var c = 0; c < 3; c++ )
		{
			var vx = v[c * 4];
			var vy = v[c * 4 + 1];
			var vz = v[c * 4 + 2];
			var vw = v[c * 4 + 3];
			var lenSq = vx * vx + vy * vy + vz * vz;
			if ( vw * vw < lenSq && vw > 1e-6f )
			{
				var len = MathF.Sqrt( lenSq );
				var k = MathF.Min( len / vw, 1.45f );
				v[c * 4] = vx * k;
				v[c * 4 + 1] = vy * k;
				v[c * 4 + 2] = vz * k;
				v[c * 4 + 3] = (2f - k) * len;
			}
		}
		var skyDir = new Vector3( v[12], v[13], v[14] );
		Span<float> sh = stackalloc float[3];
		for ( var face = 0; face < 6; face++ )
		{
			var n = CubeAxes[face];
			sh[0] = MathF.Max( rawL0.x * 0.22f, n.x * v[0] + n.y * v[1] + n.z * v[2] + v[3] );
			sh[1] = MathF.Max( rawL0.y * 0.22f, n.x * v[4] + n.y * v[5] + n.z * v[6] + v[7] );
			sh[2] = MathF.Max( rawL0.z * 0.22f, n.x * v[8] + n.y * v[9] + n.z * v[10] + v[11] );
			var strength2 = skyDir.LengthSquared;
			var facing = Vector3.Dot( n, skyDir );
			var skyVis = Math.Clamp( (MathF.Max( strength2, facing ) + facing) * MathF.Sqrt( strength2 ) * 0.5f, 0, 1 );
			cube[face] = (new Vector3( sh[0], sh[1], sh[2] ) + skyColor * skyVis) * LightScale;
		}
		for ( var slot = 0; slot < 4; slot++ )
		{
			var index = BinaryPrimitives.ReadInt16LittleEndian( probe[(36 + slot * 2)..] );
			var light = index >= 0 ? resolve( index ) : -1;
			if ( light < 0 || probe[32 + slot] == 0 )
				continue;
			var color = LightReaching( worldLights[light], position, out var dir ) * (probe[32 + slot] / 255f * LightScale);
			// Soft-knee cap individual probe fixture contributions so a probe sitting centimeters from an indoor
			// ceiling fixture (e.g. Hammond Labs) never spikes a 1000u LightProbeVolume voxel into blinding white-blue.
			var cMax = MathF.Max( color.x, MathF.Max( color.y, color.z ) );
			if ( cMax > 1.4f )
				color *= (1.4f + MathF.Log( 1f + (cMax - 1.4f) ) * 0.35f) / cMax;
			for ( var face = 0; face < 6; face++ )
				cube[face] += color * MathF.Max( 0, Vector3.Dot( CubeAxes[face], dir ) );
		}
	}

	private static Vector3 LightReaching( RespawnBsp.WorldLight light, Vector3 position, out Vector3 direction )
	{
		var toLight = light.Origin - position;
		var dist2 = toLight.LengthSquared;
		direction = toLight / MathF.Sqrt( MathF.Max( dist2, 1e-6f ) );
		var radius = ComputeWorldLightRadius( light );
		var rcp = radius > 0f ? 1f / radius : 0f;
		float falloff;
		if ( (light.Flags & 0x20) != 0 )
		{
			var w = MathF.Max( 1f - rcp * rcp * dist2 * (rcp * rcp * dist2), 0f );
			// Convert lumens -> candela via 1/(4*pi) and include a soft fixture-radius distance floor (96u^2)
			// so probes placed right next to an indoor bulb never produce 100x+ HDR spikes.
			falloff = (w * w * 0.07957747f) / (dist2 + 9216f);
		}
		else
		{
			var attenLin = light.Linear * radius;
			var attenQuad = light.Quadratic * radius * radius;
			var sum = attenLin + attenQuad;
			if ( MathF.Abs( sum ) > 1e-5f )
			{
				var norm = -1.0000005f / sum;
				attenLin *= norm;
				attenQuad *= norm;
			}
			var x2 = Math.Clamp( MathF.Max( dist2 * rcp * rcp, rcp * rcp ), 0f, 1f );
			falloff = 1f + attenLin * MathF.Sqrt( x2 ) + attenQuad * x2;
		}
		if ( light.Type == RespawnBsp.SpotLight )
		{
			var spotExp = light.Exponent == 0f ? 1f : light.Exponent;
			var delta = light.StopDot - light.StopDot2;
			var k = spotExp <= 0.5f || delta < 1e-10f ? 100000f : 1f / delta;
			var cone = Math.Clamp( -light.StopDot2 * k + Vector3.Dot( -light.Normal * k, direction ), 0f, 1f );
			falloff *= float.Lerp( cone, cone * cone, Math.Clamp( spotExp - 1f, 0f, 1f ) );
		}
		return light.Intensity * MathF.Max( falloff, 0f );
	}

	private void BuildWorldLights( RespawnBsp.WorldLight[] worldLights, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep, BBox? worldBounds, bool isNightMap )
	{
		if ( worldLights.Length == 0 )
			return;

		// Spawn real PointLight & SpotLight components for the top local lights so static/dynamic props,
		// rocks, weapons, and players receive Apex's colored indoor/neon/stadium lighting (non-shadowed for 144+ FPS).
		// The env partition and compiled lump describe the same fixtures. Preserve the
		// compiled indices used by the baked visibility lists and prioritize live fixtures.
		static (int, int, int, int) Key( int type, Vector3 p ) =>
			(type, (int)MathF.Round( p.x ), (int)MathF.Round( p.y ), (int)MathF.Round( p.z ));
		var realtime = new HashSet<(int, int, int, int)>();
		foreach ( var e in entities )
		{
			var cls = e.GetValueOrDefault( "classname" );
			if ( cls is not ("light" or "light_spot") || e.GetValueOrDefault( "realtime" ) != "1"
				|| !e.TryGetValue( "origin", out var origin ) )
				continue;
			realtime.Add( Key( cls == "light" ? RespawnBsp.PointLight : RespawnBsp.SpotLight, ParseVector( origin ) ) );
		}
		var candidates = new List<(RespawnBsp.WorldLight Light, float Score, bool Realtime)>();
		foreach ( var wl in worldLights )
		{
			if ( wl.Type is not (RespawnBsp.PointLight or RespawnBsp.SpotLight) )
				continue;
			if ( !keep( wl.Origin ) || (worldBounds is { } wb && !wb.Contains( wl.Origin )) )
				continue;
			var radius = Math.Clamp( ComputeWorldLightRadius( wl ), 32f, 2400f );
			var isPbrCandela = (wl.Flags & 0x20) != 0;
			var lum = wl.Intensity.x * 0.2126f + wl.Intensity.y * 0.7152f + wl.Intensity.z * 0.0722f;
			// Normalize inverse-square candela fixtures (0x20) by effective mid-range irradiance so scoring is apples-to-apples.
			var effLum = isPbrCandela ? lum / MathF.Max( radius * radius * 0.04f, 64f ) : lum;
			if ( effLum < 0.04f || !float.IsFinite( effLum ) )
				continue;
			candidates.Add( (wl, effLum * radius, realtime.Contains( Key( wl.Type, wl.Origin ) )) );
		}
		if ( candidates.Count == 0 )
			return;

		candidates.Sort( ( a, b ) => a.Realtime == b.Realtime ? b.Score.CompareTo( a.Score ) : b.Realtime.CompareTo( a.Realtime ) );
		// Props and world surfaces already receive baked local lighting from LightProbeVolumes + Lightmaps + RealTimeLights.
		// Keep daytime dynamic local lights subtle and spatially sparse so indoor chambers (e.g. Olympus Hammond Labs)
		// never blow out to pure white or leak across rooms, while keeping night maps rich and vibrant.
		var maxCap = isNightMap ? 1.85f : 0.48f;
		var dayAtten = isNightMap ? 1.0f : 0.35f;
		var maxRadius = isNightMap ? 1800f : 1050f;
		var cellSize = isNightMap ? 512f : 896f;
		var maxPerCell = isNightMap ? 2 : 1;

		var root = new GameObject( true, "world_lights" ) { Parent = world, IsStatic = true };
		var spawned = 0;
		var maxLocalLights = isNightMap ? 128 : 80;
		var cellCounts = new Dictionary<(int, int, int), int>();

		foreach ( var (wl, _, _) in candidates )
		{
			if ( spawned >= maxLocalLights )
				break;
			var cell = ((int)MathF.Floor( wl.Origin.x / cellSize ), (int)MathF.Floor( wl.Origin.y / cellSize ), (int)MathF.Floor( wl.Origin.z / cellSize ));
			var existing = cellCounts.GetValueOrDefault( cell );
			if ( existing >= maxPerCell )
				continue;
			cellCounts[cell] = existing + 1;
			var radius = Math.Clamp( ComputeWorldLightRadius( wl ), 32f, maxRadius );
			var isPbrCandela = (wl.Flags & 0x20) != 0;
			// Inverse-square fixtures (0x20) store intensity in candela-inches^2 (thousands), whereas window fixtures
			// store normalized peak irradiance; convert both consistently to Source 2's normalized light range.
			var unitScale = isPbrCandela ? 1f / MathF.Max( radius * radius * 0.08f, 128f ) : 0.45f;
			var fixtureScale = Math.Clamp( radius / 180f, 0.25f, 1f );
			var col = wl.Intensity * (LightScale * dayAtten * unitScale * fixtureScale);
			var maxC = MathF.Max( col.x, MathF.Max( col.y, col.z ) );
			if ( maxC > maxCap )
				col *= (maxCap + MathF.Log( 1f + (maxC - maxCap) ) * 0.25f) / maxC;
			var lightColor = new Color( col.x, col.y, col.z, 1f );

			var go = new GameObject( true, wl.Type == RespawnBsp.SpotLight ? $"spot_{spawned}" : $"point_{spawned}" )
			{
				Parent = root,
				IsStatic = true,
				WorldPosition = wl.Origin,
			};

			if ( wl.Type == RespawnBsp.SpotLight )
			{
				var dir = wl.Normal.LengthSquared > 1e-4f ? wl.Normal.Normal : Vector3.Down;
				go.WorldRotation = Rotation.LookAt( dir, MathF.Abs( dir.z ) > 0.9f ? Vector3.Forward : Vector3.Up );
				var spot = go.AddComponent<SpotLight>();
				spot.LightColor = lightColor;
				spot.Radius = radius;
				spot.Attenuation = 2.4f;
				var outerDeg = Math.Clamp( MathF.Acos( Math.Clamp( wl.StopDot2, -1f, 1f ) ) * (180f / MathF.PI), 12f, 85f );
				var innerDeg = Math.Clamp( MathF.Acos( Math.Clamp( wl.StopDot, -1f, 1f ) ) * (180f / MathF.PI), 4f, outerDeg * 0.55f );
				spot.ConeOuter = outerDeg;
				spot.ConeInner = innerDeg;
				spot.Shadows = false;
			}
			else
			{
				var pt = go.AddComponent<PointLight>();
				pt.LightColor = lightColor;
				pt.Radius = radius;
				pt.Attenuation = 2.4f;
				pt.Shadows = false;
			}
			spawned++;
		}
	}

	private static void BuildParticleSystems( ApexAssets assets, ApexBsp bsp, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var root = new GameObject( true, "particle_systems" ) { Parent = world };
		var spawnedFx = 0;
		var warmedFx = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		const int MaxWorldParticles = 350;

		void SpawnVfx( string effectName, Vector3 pos, Rotation rot, float warmup = 1.5f, Color? tint = null )
		{
			if ( string.IsNullOrWhiteSpace( effectName ) || !keep( pos ) || !assets.HasEffect( effectName ) )
				return;
			// Pre-warm unique map effect trees, particle materials, and embedded 3D effect models during map load
			// so flying near an emitter never stalls a live frame on RPak decompression, model building, or GPU uploads.
			if ( warmedFx.Add( effectName ) )
				R5.ApexVfxPlayer.PreloadWorldEffect( assets, effectName );
			var go = new GameObject( true, $"fx_{effectName}" )
			{
				Parent = root,
				WorldPosition = pos,
				WorldRotation = rot,
			};
			var vfx = go.AddComponent<R5.ApexVfxPlayer>();
			vfx.EffectName = effectName;
			vfx.IsWorldMapEffect = true;
			vfx.Loop = true;
			vfx.WarmupSeconds = warmup;
			if ( tint is { } c )
				vfx.ColorTint = c;
			spawnedFx++;
		}

		// 1. Map-scripted landmark VFX (Pathfinder Fight Night ring barrier, Olympus Rift center lightning)
		foreach ( var e in entities )
		{
			var sn = e.GetValueOrDefault( "script_name" ) ?? "";
			if ( string.IsNullOrEmpty( sn ) ) continue;
			if ( sn.Equals( "path_tt_box_ring_shield_empty", StringComparison.OrdinalIgnoreCase ) )
			{
				// P_arena_shield & arena_shield_ropes_MDL already bake Olympus's ring yaw (302.40° = 122.4° + 180°)
				// inside Stage 2 Render models LocalAngles, so spawn at Rotation.Identity to align 1:1 with the 8 posts.
				var pos = ParseVector( e.GetValueOrDefault( "origin" ) );
				SpawnVfx( "P_arena_shield", pos, Rotation.Identity, warmup: 1.0f, tint: new Color( 0.08f, 0.56f, 1.0f, 0.92f ) );
				SpawnVfx( "arena_shield_ropes_MDL", pos, Rotation.Identity, warmup: 1.0f, tint: new Color( 0.14f, 0.72f, 1.0f, 1.0f ) );
			}
			else if ( sn.Equals( "rift_center_lightning", StringComparison.OrdinalIgnoreCase ) )
			{
				var pos = ParseVector( e.GetValueOrDefault( "origin" ) );
				var a = ParseVector( e.GetValueOrDefault( "angles" ) );
				SpawnVfx( "oly_rift_center_nrg_ring1", pos, new Angles( a.x, a.y, a.z ).ToRotation(), warmup: 2.0f );
			}
		}

		// 2. Authored map info_particle_system entities powered by EFCT v38 GPU-batched simulation.
		// Spawn landmark/portal/phase/tower/waterfall effects first (uncapped) so large maps with 1,000+ ambient
		// dust/leaf emitters (e.g. Olympus's 1,372 active systems) never starve Phase Runner portal rings!
		static bool IsPriorityLandmarkEffect( string fx ) =>
			fx.Contains( "portal", StringComparison.OrdinalIgnoreCase )
			|| fx.Contains( "phase_", StringComparison.OrdinalIgnoreCase )
			|| fx.Contains( "rift_center", StringComparison.OrdinalIgnoreCase )
			|| fx.Contains( "rift_outer", StringComparison.OrdinalIgnoreCase )
			|| fx.Contains( "holo_", StringComparison.OrdinalIgnoreCase )
			|| fx.Contains( "waterfall", StringComparison.OrdinalIgnoreCase )
			|| fx.Contains( "geyser", StringComparison.OrdinalIgnoreCase )
			|| fx.Contains( "harvester", StringComparison.OrdinalIgnoreCase );

		for ( var pass = 0; pass < 2; pass++ )
		{
			var priorityPass = pass == 0;
			foreach ( var e in entities )
			{
				if ( !priorityPass && spawnedFx >= MaxWorldParticles )
					break;
				if ( !string.Equals( e.GetValueOrDefault( "classname" ), "info_particle_system", StringComparison.OrdinalIgnoreCase ) )
					continue;
				if ( e.GetValueOrDefault( "start_active" ) == "0" )
					continue;
				var effectName = e.GetValueOrDefault( "effect_name" );
				if ( string.IsNullOrWhiteSpace( effectName ) )
					continue;
				if ( IsPriorityLandmarkEffect( effectName ) != priorityPass )
					continue;
				// Skip prematch/podium bursts, LTM arena walls, and screen-space sky sun flares.
				if ( effectName.Contains( "podium", StringComparison.OrdinalIgnoreCase )
					|| effectName.Contains( "confetti", StringComparison.OrdinalIgnoreCase )
					|| effectName.Contains( "arena_v_", StringComparison.OrdinalIgnoreCase )
					|| effectName.StartsWith( "P_sun_", StringComparison.OrdinalIgnoreCase ) )
					continue;

				var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
				if ( !keep( origin ) )
					continue;

				var a = ParseVector( e.GetValueOrDefault( "angles" ) );
				var warm = ParseFloat( e.GetValueOrDefault( "warmup_time" ), 1.5f );
				SpawnVfx( effectName, origin, new Angles( a.x, a.y, a.z ).ToRotation(), Math.Clamp( warm, 0.25f, 2.5f ) );
			}
		}
	}

	private void BuildMapAudio( ApexMilesBank miles, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		if ( miles is null || Application.IsDedicatedServer || Application.IsHeadless )
			return;

		var data = new R5.ApexMapAudioData();
		R5.ApexSoundscapeVolumeData bestFallback = null;

		// Index soundscape_floor vertical elevation markers by their linked trigger_soundscape GUID.
		var floorsByTargetGuid = new Dictionary<string, List<float>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( !string.Equals( e.GetValueOrDefault( "classname" ), "soundscape_floor", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var z = ParseVector( e.GetValueOrDefault( "origin" ) ).z;
			foreach ( var (k, v) in e )
			{
				if ( !k.StartsWith( "link_to_guid_", StringComparison.OrdinalIgnoreCase ) || string.IsNullOrWhiteSpace( v ) )
					continue;
				if ( !floorsByTargetGuid.TryGetValue( v, out var list ) )
					floorsByTargetGuid[v] = list = [];
				list.Add( z );
			}
		}

		foreach ( var e in entities )
		{
			var cls = e.GetValueOrDefault( "classname" );
			if ( string.Equals( cls, "trigger_soundscape", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( e.GetValueOrDefault( "StartDisabled" ) == "1" )
					continue;
				var playEvent = e.GetValueOrDefault( "play_event" );
				if ( string.IsNullOrWhiteSpace( playEvent ) || !miles.HasEvent( playEvent ) )
					continue;

				var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
				var angVec = ParseVector( e.GetValueOrDefault( "angles" ) );
				var rot = new Angles( angVec.x, angVec.y, angVec.z ).ToRotation();

				if ( !TryParseTriggerCollHulls( e, out var localHulls ) )
				{
					var minsStr = e.GetValueOrDefault( "*trigger_bounds_mins" ) ?? e.GetValueOrDefault( "mins" );
					var maxsStr = e.GetValueOrDefault( "*trigger_bounds_maxs" ) ?? e.GetValueOrDefault( "maxs" );
					if ( string.IsNullOrEmpty( minsStr ) || string.IsNullOrEmpty( maxsStr ) )
						continue;
					var bMins = ParseVector( minsStr );
					var bMaxs = ParseVector( maxsStr );
					if ( bMaxs.x <= bMins.x || bMaxs.y <= bMins.y || bMaxs.z <= bMins.z )
						continue;
					localHulls = [new BBox( bMins, bMaxs )];
				}

				var worldBounds = ComputeTransformedBounds( localHulls, origin, rot );
				var diag = worldBounds.Size.Length;
				if ( diag < 20000f && !keep( worldBounds.Center ) )
					continue;

				var priority = int.TryParse( e.GetValueOrDefault( "priority" ), out var p ) ? p : 0;
				var blendMode = e.GetValueOrDefault( "blend_mode" ) ?? "mix";
				var isAdd = string.Equals( blendMode, "add", StringComparison.OrdinalIgnoreCase );
				var blendWeight = Math.Clamp( ParseFloat( e.GetValueOrDefault( "blend_weight" ), 1f ), 0.05f, 2f );
				var fadeDist = Math.Clamp( ParseFloat( e.GetValueOrDefault( "fade_dist" ), 0f ), 0f, 4000f );
				var fadeTimeScale = Math.Clamp( ParseFloat( e.GetValueOrDefault( "fade_time_scale" ), 1f ), 0.25f, 4f );
				var sz = worldBounds.Size;
				var volEst = MathF.Max( 1f, sz.x ) * MathF.Max( 1f, sz.y ) * MathF.Max( 1f, sz.z );
				var isGlobal = !isAdd && (diag >= 25000f || priority <= -500);

				var vol = new R5.ApexSoundscapeVolumeData
				{
					PlayEvent = playEvent,
					Priority = priority,
					IsAdditive = isAdd,
					BlendWeight = blendWeight,
					FadeDist = fadeDist,
					FadeTimeScale = fadeTimeScale,
					Origin = origin,
					InvRotation = rot.Inverse,
					LocalHulls = localHulls,
					WorldBounds = worldBounds,
					VolumeEstimate = volEst,
					IsGlobalFallback = isGlobal,
					FloorOcclusionBase = ParseFloat( e.GetValueOrDefault( "floor_occlusion_base" ), 0f ),
					FloorOcclusionStep = ParseFloat( e.GetValueOrDefault( "floor_occlusion_incremental" ), 0f ),
					ListenerRoofAboveOnly = e.GetValueOrDefault( "listener_roof_above_only" ) == "1",
				};
				if ( e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } scGuid
					&& floorsByTargetGuid.TryGetValue( scGuid, out var flist ) && flist.Count > 0 )
				{
					flist.Sort();
					vol.FloorHeights = flist.ToArray();
				}
				data.Soundscapes.Add( vol );

				if ( isGlobal && (bestFallback is null || vol.Priority < bestFallback.Priority
					|| (vol.Priority == bestFallback.Priority && vol.VolumeEstimate > bestFallback.VolumeEstimate)) )
				{
					bestFallback = vol;
				}
			}
			else if ( string.Equals( cls, "ambient_generic", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( e.GetValueOrDefault( "enabled" ) == "0" || e.GetValueOrDefault( "StartDisabled" ) == "1" )
					continue;
				var soundName = e.GetValueOrDefault( "soundName" );
				if ( string.IsNullOrWhiteSpace( soundName ) || !miles.HasEvent( soundName ) )
					continue;

				var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
				if ( !keep( origin ) )
					continue;

				var angVec = ParseVector( e.GetValueOrDefault( "angles" ) );
				var rot = new Angles( angVec.x, angVec.y, angVec.z ).ToRotation();
				var radius = ParseFloat( e.GetValueOrDefault( "radius" ), 0f );

				List<Vector3> segStarts = null;
				List<Vector3> segEnds = null;
				var bounds = new BBox( origin, origin );
				foreach ( var (k, v) in e )
				{
					if ( !k.StartsWith( "polyline_segment_", StringComparison.OrdinalIgnoreCase ) )
						continue;
					if ( TryParsePolylineSegment( v, out var localA, out var localB ) )
					{
						var worldA = origin + rot * localA;
						var worldB = origin + rot * localB;
						segStarts ??= [];
						segEnds ??= [];
						segStarts.Add( worldA );
						segEnds.Add( worldB );
						bounds = bounds.AddPoint( worldA ).AddPoint( worldB );
					}
				}

				data.Emitters.Add( new R5.ApexAmbientEmitterData
				{
					SoundName = soundName,
					Origin = origin,
					SegStarts = segStarts?.ToArray(),
					SegEnds = segEnds?.ToArray(),
					WorldBounds = bounds,
					RadiusOverride = radius,
				} );
			}
		}

		if ( data.Soundscapes.Count == 0 && data.Emitters.Count == 0 )
			return;

		data.GlobalFallback = bestFallback;
		R5.ApexMapAudioRegistry.Set( mapName, data );
		world.AddComponent<R5.ApexMapAudio>().MapName = mapName;
		Log.Info( $"Apex Legends {mapName}: registered {data.Soundscapes.Count} soundscape volumes and {data.Emitters.Count} ambient emitters" );
	}

	private static bool TryParseTriggerCollHulls( Dictionary<string, string> entity, out BBox[] localHulls )
	{
		localHulls = null;
		if ( !entity.ContainsKey( "*coll0" ) )
			return false;

		using var ms = new MemoryStream();
		for ( var i = 0; ; i++ )
		{
			if ( !entity.TryGetValue( $"*coll{i}", out var b64 ) || string.IsNullOrEmpty( b64 ) )
				break;
			try
			{
				var chunk = Convert.FromBase64String( b64 );
				ms.Write( chunk, 0, chunk.Length );
			}
			catch ( FormatException )
			{
				break;
			}
		}

		var blob = ms.ToArray();
		if ( blob.Length < 0x80 )
			return false;

		var bvhOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian( blob.AsSpan( 0x14 ) );
		if ( bvhOffset < 0x64 || bvhOffset > blob.Length )
			bvhOffset = blob.Length;

		var sEnd = Array.IndexOf( blob, (byte)0, 0x44 );
		var startOff = sEnd > 0x44 && sEnd < bvhOffset ? ((sEnd + 4) & ~3) : 0x64;
		var hulls = new List<BBox>( 4 );

		for ( var off = startOff; off + 26 <= bvhOffset; off += 4 )
		{
			var hdr = BinaryPrimitives.ReadUInt32LittleEndian( blob.AsSpan( off ) );
			var b2 = (hdr >> 16) & 0xFFu;
			var b3 = (hdr >> 24) & 0xFFu;
			if ( b3 > 1u || b2 > 32u )
				continue;

			var vCount = (int)(hdr & 0xFF);
			var fCount = (int)((hdr >> 8) & 0xFF);
			if ( vCount < 4 || vCount > 128 || fCount < 4 || fCount > 128 )
				continue;

			var scBits = BinaryPrimitives.ReadUInt32LittleEndian( blob.AsSpan( off + 16 ) );
			if ( (scBits & 0x007FFFFFu) != 0 )
				continue;

			var sc = BitConverter.Int32BitsToSingle( unchecked((int)scBits) );
			if ( !float.IsFinite( sc ) || sc <= 1e-9f || sc >= 1e-2f )
				continue;

			var vertsEnd = off + 20 + vCount * 6;
			if ( vertsEnd > bvhOffset )
				continue;

			var cx = BinaryPrimitives.ReadSingleLittleEndian( blob.AsSpan( off + 4 ) );
			var cy = BinaryPrimitives.ReadSingleLittleEndian( blob.AsSpan( off + 8 ) );
			var cz = BinaryPrimitives.ReadSingleLittleEndian( blob.AsSpan( off + 12 ) );
			if ( !float.IsFinite( cx ) || !float.IsFinite( cy ) || !float.IsFinite( cz )
				|| MathF.Abs( cx ) > 1e6f || MathF.Abs( cy ) > 1e6f || MathF.Abs( cz ) > 1e6f )
				continue;

			var scale = sc * 65536f;
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			for ( var v = 0; v < vCount; v++ )
			{
				var vo = off + 20 + v * 6;
				var vx = cx + BinaryPrimitives.ReadInt16LittleEndian( blob.AsSpan( vo ) ) * scale;
				var vy = cy + BinaryPrimitives.ReadInt16LittleEndian( blob.AsSpan( vo + 2 ) ) * scale;
				var vz = cz + BinaryPrimitives.ReadInt16LittleEndian( blob.AsSpan( vo + 4 ) ) * scale;
				if ( vx < min.x ) min.x = vx;
				if ( vx > max.x ) max.x = vx;
				if ( vy < min.y ) min.y = vy;
				if ( vy > max.y ) max.y = vy;
				if ( vz < min.z ) min.z = vz;
				if ( vz > max.z ) max.z = vz;
			}

			if ( max.x > min.x && max.y > min.y && max.z > min.z )
				hulls.Add( new BBox( min, max ) );

			off = ((vertsEnd + 3) & ~3) - 4;
		}

		if ( hulls.Count == 0 )
			return false;

		localHulls = hulls.ToArray();
		return true;
	}

	private static BBox ComputeTransformedBounds( BBox[] localHulls, Vector3 origin, Rotation rot )
	{
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		for ( var i = 0; i < localHulls.Length; i++ )
		{
			var b = localHulls[i];
			for ( var c = 0; c < 8; c++ )
			{
				var corner = new Vector3(
					(c & 1) != 0 ? b.Maxs.x : b.Mins.x,
					(c & 2) != 0 ? b.Maxs.y : b.Mins.y,
					(c & 4) != 0 ? b.Maxs.z : b.Mins.z );
				var wp = origin + rot * corner;
				if ( wp.x < min.x ) min.x = wp.x;
				if ( wp.x > max.x ) max.x = wp.x;
				if ( wp.y < min.y ) min.y = wp.y;
				if ( wp.y > max.y ) max.y = wp.y;
				if ( wp.z < min.z ) min.z = wp.z;
				if ( wp.z > max.z ) max.z = wp.z;
			}
		}
		return new BBox( min, max );
	}

	private static bool TryParsePolylineSegment( string text, out Vector3 a, out Vector3 b )
	{
		a = default;
		b = default;
		if ( string.IsNullOrWhiteSpace( text ) )
			return false;
		var l1 = text.IndexOf( '(' );
		var r1 = l1 >= 0 ? text.IndexOf( ')', l1 + 1 ) : -1;
		var l2 = r1 >= 0 ? text.IndexOf( '(', r1 + 1 ) : -1;
		var r2 = l2 >= 0 ? text.IndexOf( ')', l2 + 1 ) : -1;
		if ( l1 < 0 || r1 <= l1 || l2 <= r1 || r2 <= l2 )
			return false;
		a = ParseVector( text.Substring( l1 + 1, r1 - l1 - 1 ) );
		b = ParseVector( text.Substring( l2 + 1, r2 - l2 - 1 ) );
		return true;
	}

	private void BuildColorCorrection( ApexAssets assets, List<Dictionary<string, string>> entities, GameObject world, GameObject ppGo, Func<Vector3, bool> keep )
	{
		var isLobbyMap = mapName.Contains( "lobby", StringComparison.OrdinalIgnoreCase );
		bool IsSkippedLobbyCc( Dictionary<string, string> e )
		{
			if ( isLobbyMap ) return false;
			var tn = e.GetValueOrDefault( "targetname" ) ?? "";
			var fn = e.GetValueOrDefault( "filename" ) ?? "";
			return tn.Contains( "podium", StringComparison.OrdinalIgnoreCase )
				|| tn.Contains( "character_select", StringComparison.OrdinalIgnoreCase )
				|| tn.Contains( "gladcard", StringComparison.OrdinalIgnoreCase )
				|| fn.Contains( "podium", StringComparison.OrdinalIgnoreCase )
				|| fn.Contains( "lobby", StringComparison.OrdinalIgnoreCase )
				|| fn.Contains( "menu", StringComparison.OrdinalIgnoreCase );
		}

		var ccEntities = entities.Where( e =>
			(string.Equals( e.GetValueOrDefault( "classname" ), "color_correction", StringComparison.OrdinalIgnoreCase )
				|| string.Equals( e.GetValueOrDefault( "classname" ), "color_correction_volume", StringComparison.OrdinalIgnoreCase ))
			&& e.GetValueOrDefault( "StartDisabled" ) != "1"
			&& !string.IsNullOrWhiteSpace( e.GetValueOrDefault( "filename" ) )
			&& !IsSkippedLobbyCc( e ) ).ToList();

		if ( ccEntities.Count == 0 )
			return;

		bool IsGlobalCc( Dictionary<string, string> e )
		{
			if ( !string.Equals( e.GetValueOrDefault( "classname" ), "color_correction", StringComparison.OrdinalIgnoreCase ) )
				return false;
			var minF = ParseFloat( e.GetValueOrDefault( "minfalloff" ), -1f );
			var maxF = ParseFloat( e.GetValueOrDefault( "maxfalloff" ), -1f );
			return minF < 0f || maxF < 0f || MathF.Abs( maxF - minF ) < 1e-3f;
		}

		// 1. Global map color correction (.raw_hdr PQ LUT) via runtime-applied ColorGrading on the global PostProcessVolume.
		var globals = ccEntities.Where( IsGlobalCc )
			.OrderByDescending( e => ((int)ParseFloat( e.GetValueOrDefault( "spawnflags" ), 0f ) & 1) != 0 )
			.ToList();
		foreach ( var g in globals )
		{
			var weight = Math.Clamp( ParseFloat( g.GetValueOrDefault( "maxweight" ), 1f ), 0f, 1f );
			if ( weight <= 0.001f )
				continue;
			var filename = g.GetValueOrDefault( "filename" );
			if ( assets.LoadColorLookup( filename ) is null )
				continue;
			var applier = ppGo.AddComponent<ApexColorGrading>();
			applier.LookupPath = filename;
			applier.BlendFactor = weight;
			break;
		}

		// 2. Local radial or box color correction volumes.
		foreach ( var e in ccEntities )
		{
			if ( IsGlobalCc( e ) )
				continue;
			var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
			if ( !keep( origin ) )
				continue;
			var weight = Math.Clamp( ParseFloat( e.GetValueOrDefault( "maxweight" ), 1f ), 0f, 1f );
			if ( weight <= 0.001f )
				continue;
			var filename = e.GetValueOrDefault( "filename" );
			if ( assets.LoadColorLookup( filename ) is null )
				continue;

			SceneVolume shape;
			float blendDist = 0f;
			Rotation rot = Rotation.Identity;
			if ( string.Equals( e.GetValueOrDefault( "classname" ), "color_correction_volume", StringComparison.OrdinalIgnoreCase ) )
			{
				var minsStr = e.GetValueOrDefault( "*trigger_bounds_mins" ) ?? e.GetValueOrDefault( "mins" );
				var maxsStr = e.GetValueOrDefault( "*trigger_bounds_maxs" ) ?? e.GetValueOrDefault( "maxs" );
				var bounds = new BBox( ParseVector( minsStr ), ParseVector( maxsStr ) );
				if ( bounds.Size.LengthSquared < 1f )
					continue;
				var a = ParseVector( e.GetValueOrDefault( "angles" ) );
				rot = new Angles( a.x, a.y, a.z ).ToRotation();
				shape = new SceneVolume { Type = SceneVolume.VolumeTypes.Box, Box = bounds };
			}
			else
			{
				var minF = ParseFloat( e.GetValueOrDefault( "minfalloff" ), 0f );
				var maxF = ParseFloat( e.GetValueOrDefault( "maxfalloff" ), 1000f );
				if ( minF < 0f || maxF <= minF )
					continue;
				shape = new SceneVolume { Type = SceneVolume.VolumeTypes.Sphere, Sphere = new Sphere( Vector3.Zero, maxF ) };
				blendDist = maxF - minF;
			}

			var volGo = new GameObject( false, e.GetValueOrDefault( "targetname" ) ?? "color_correction" )
			{
				Parent = world,
				IsStatic = true,
				LocalPosition = origin,
				LocalRotation = rot,
			};
			var vol = volGo.AddComponent<PostProcessVolume>();
			vol.SceneVolume = shape;
			vol.Priority = 2;
			vol.BlendDistance = blendDist;
			var applier = volGo.AddComponent<ApexColorGrading>();
			applier.LookupPath = filename;
			applier.BlendFactor = weight;
			volGo.Enabled = true;
		}
	}

	/// <summary>
	/// Wires directional sun cloud-mask projection (<c>light_environment.cloudmask</c> + <c>cloudoffset</c>) and
	/// authored global + local wind zones (<c>wind_volume</c> / <c>wind_volume_brush</c>) onto a serializable
	/// <see cref="ApexMapEnvironment"/> component.
	/// </summary>
	private void BuildCloudMaskAndWind( ApexAssets assets, ApexBsp bsp, Dictionary<string, string> sunEntity, Vector3 sunDir,
		List<Dictionary<string, string>> entities, GameObject sunGo )
	{
		string cloudMaskPath = null;
		var rowU = Vector4.Zero;
		var rowV = Vector4.Zero;

		if ( sunEntity is not null
			&& sunEntity.GetValueOrDefault( "cloudmask" ) is { Length: > 0 } rawMask
			&& sunEntity.GetValueOrDefault( "cloudoffset" ) is { Length: > 0 } rawOffset )
		{
			var parts = rawOffset.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			if ( parts.Length >= 4
				&& float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var ox )
				&& float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var oy )
				&& float.TryParse( parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var oz )
				&& float.TryParse( parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var scale )
				&& scale > 1f
				&& assets.LoadCloudMaskTexture( rawMask ) is not null )
			{
				var dir = sunDir.LengthSquared > 1e-4f ? sunDir.Normal : Vector3.Down;
				var horiz = MathF.Sqrt( dir.x * dir.x + dir.y * dir.y );
				var yaw = MathF.Atan2( dir.y, dir.x );
				var pitch = MathF.Atan2( -dir.z, horiz );
				var sy = MathF.Sin( yaw );
				var cy = MathF.Cos( yaw );
				var sp = MathF.Sin( pitch );
				var cp = MathF.Cos( pitch );

				// Orthogonal light-space right/up basis matching orthographic shadow projection:
				// u = dot(right, worldPos - offset) / scale, v = -dot(up, worldPos - offset) / scale.
				var right = new Vector3( sy, -cy, 0f );
				var up = new Vector3( sp * cy, sp * sy, cp );
				var offset = new Vector3( ox, oy, oz );
				var invScale = 1f / scale;
				rowU = new Vector4( right.x * invScale, right.y * invScale, right.z * invScale, -Vector3.Dot( right, offset ) * invScale );
				rowV = new Vector4( -up.x * invScale, -up.y * invScale, -up.z * invScale, Vector3.Dot( up, offset ) * invScale );
				cloudMaskPath = rawMask;
			}
		}

		// Resolve global dominant wind + all local wind_volume / wind_volume_brush zones.
		var windGlobal = Vector4.Zero;
		var windVolumes = new List<ApexWindVolumeData>();
		var bspModels = bsp.Lump<ApexBsp.ModelEntry>( ApexBsp.Models );
		var windEnts = entities.Where( e =>
			(e.GetValueOrDefault( "classname" ) is "wind_volume" or "wind_volume_brush")
			&& e.GetValueOrDefault( "enabled" ) != "0"
			&& e.GetValueOrDefault( "windDir" ) is { Length: > 0 } ).ToList();
		if ( windEnts.Count > 0 )
		{
			var bestWind = windEnts.OrderBy( e => ParseFloat( e.GetValueOrDefault( "sortPriority" ), 0f ) ).First();
			var wDir = ParseVector( bestWind.GetValueOrDefault( "windDir" ) ).WithZ( 0f );
			if ( wDir.LengthSquared > 1e-4f )
			{
				wDir = wDir.Normal;
				var wSpeed = Math.Clamp( ParseFloat( bestWind.GetValueOrDefault( "windSpeed" ), 10f ) / 10f, 0.5f, 2.0f );
				windGlobal = new Vector4( wDir.x, wDir.y, wSpeed, 1f );
			}

			foreach ( var we in windEnts )
			{
				var wd = ParseVector( we.GetValueOrDefault( "windDir" ) ).WithZ( 0f );
				if ( wd.LengthSquared < 1e-4f ) continue;
				wd = wd.Normal;
				var ws = Math.Clamp( ParseFloat( we.GetValueOrDefault( "windSpeed" ), 10f ) / 10f, 0.1f, 2.5f );
				var prio = (int)ParseFloat( we.GetValueOrDefault( "sortPriority" ), 0f );
				var orig = ParseVector( we.GetValueOrDefault( "origin" ) );
				BBox lb;
				if ( TryResolveVolumeHulls( we, bspModels, out _, out var vBounds ) )
				{
					lb = vBounds;
				}
				else if ( we.GetValueOrDefault( "volumeSize" ) is { Length: > 0 } vsStr )
				{
					var sc = MathF.Max( ParseFloat( we.GetValueOrDefault( "scale" ), 1f ), 0.1f );
					var half = ParseVector( vsStr ) * (0.5f * sc);
					if ( half.x < 1f || half.y < 1f || half.z < 1f ) continue;
					lb = new BBox( -half, half );
				}
				else continue;

				if ( lb.Size.LengthSquared < 100f ) continue;
				windVolumes.Add( new ApexWindVolumeData
				{
					Origin = orig,
					LocalBounds = lb,
					WindDir = new Vector2( wd.x, wd.y ),
					WindSpeed = ws,
					Priority = prio,
				} );
			}
		}

		if ( cloudMaskPath is null && windGlobal.w < 0.5f )
			return;

		var env = sunGo.AddComponent<ApexMapEnvironment>();
		env.MapName = mapName;
		env.CloudMaskPath = cloudMaskPath;
		env.CloudMaskRowU = rowU;
		env.CloudMaskRowV = rowV;
		env.CloudMaskStrength = 1f;
		env.WindGlobal = windGlobal;
		env.WindVolumes = windVolumes;
	}

	/// <summary>
	/// Spawns local <see cref="PostProcessVolume"/> auto-exposure overrides for playable <c>exposure_volume</c>
	/// brush zones (caves, interiors, tunnels) linked to named <c>env_exposure</c> controllers.
	/// </summary>
	private void BuildExposureVolumes( ApexBsp bsp, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep, bool isNightMap )
	{
		var exposuresByName = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "classname" ) != "env_exposure" || e.GetValueOrDefault( "StartDisabled" ) == "1" )
				continue;
			var tn = e.GetValueOrDefault( "targetname" );
			if ( string.IsNullOrWhiteSpace( tn )
				|| tn.Contains( "podium", StringComparison.OrdinalIgnoreCase )
				|| tn.Contains( "character_select", StringComparison.OrdinalIgnoreCase )
				|| tn.Contains( "gladcard", StringComparison.OrdinalIgnoreCase ) )
				continue;
			exposuresByName.TryAdd( tn, e );
		}
		if ( exposuresByName.Count == 0 )
			return;

		var bspModels = bsp.Lump<ApexBsp.ModelEntry>( ApexBsp.Models );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "classname" ) != "exposure_volume" )
				continue;
			var target = e.GetValueOrDefault( "target" );
			if ( string.IsNullOrWhiteSpace( target ) || !exposuresByName.TryGetValue( target, out var expEnt ) )
				continue;
			var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
			if ( !keep( origin ) )
				continue;

			BBox bounds;
			var model = e.GetValueOrDefault( "model" ) ?? "";
			if ( model.StartsWith( '*' ) && int.TryParse( model.AsSpan( 1 ), out var mi ) && mi > 0 && mi < bspModels.Length )
			{
				bounds = new BBox( bspModels[mi].Mins, bspModels[mi].Maxs );
			}
			else
			{
				var minsStr = e.GetValueOrDefault( "*trigger_bounds_mins" ) ?? e.GetValueOrDefault( "mins" );
				var maxsStr = e.GetValueOrDefault( "*trigger_bounds_maxs" ) ?? e.GetValueOrDefault( "maxs" );
				bounds = new BBox( ParseVector( minsStr ), ParseVector( maxsStr ) );
			}
			if ( bounds.Size.LengthSquared < 1f )
				continue;

			var expAutoMin = ParseFloat( expEnt.GetValueOrDefault( "auto_min" ), 0.65f );
			var expAutoMax = ParseFloat( expEnt.GetValueOrDefault( "auto_max" ), 3.5f );
			var expComp = ParseFloat( expEnt.GetValueOrDefault( "auto_compensation" ), -0.45f );
			var expSpeed = ParseFloat( expEnt.GetValueOrDefault( "auto_speed" ), 0.12f );
			var compFactor = MathF.Pow( 2f, Math.Clamp( expComp, -2.5f, 2.0f ) );
			var minExp = Math.Clamp( expAutoMin * compFactor, 0.25f, 2.5f );
			var maxExp = Math.Clamp( expAutoMax * compFactor, minExp, isNightMap ? 1.5f : 4.0f );

			var volGo = new GameObject( false, target )
			{
				Parent = world,
				IsStatic = true,
				LocalPosition = origin,
			};
			var vol = volGo.AddComponent<PostProcessVolume>();
			vol.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Box, Box = bounds };
			vol.Priority = 2;
			vol.BlendDistance = 256f;
			var tm = volGo.AddComponent<Tonemapping>();
			tm.Mode = Tonemapping.TonemappingMode.ACES;
			tm.AutoExposureEnabled = true;
			tm.MinimumExposure = minExp;
			tm.MaximumExposure = maxExp;
			tm.ExposureCompensation = Math.Clamp( expComp, -2.5f, 2.0f );
			tm.Rate = Math.Clamp( expSpeed > 0f ? expSpeed * 12f : 1.5f, 0.5f, 4.0f );
			volGo.Enabled = true;
		}
	}

	private void BuildEnvironmentMaps( ApexAssets assets, ApexBsp bsp, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep, BBox? worldBounds )
	{
		var cubemapLump = bsp.Lump( ApexBsp.Cubemaps );
		var probeOrigins = new List<(int Index, Vector3 Pos)>();
		if ( cubemapLump.Length >= 16 )
		{
			var stride = bsp.Version >= 52 && cubemapLump.Length % 24 == 0 ? 24 : 16;
			var count = cubemapLump.Length / stride;
			for ( var i = 0; i < count; i++ )
			{
				var ofs = i * stride;
				var pos = new Vector3(
					BinaryPrimitives.ReadInt32LittleEndian( cubemapLump.AsSpan( ofs ) ),
					BinaryPrimitives.ReadInt32LittleEndian( cubemapLump.AsSpan( ofs + 4 ) ),
					BinaryPrimitives.ReadInt32LittleEndian( cubemapLump.AsSpan( ofs + 8 ) ) );
				probeOrigins.Add( (i, pos) );
			}
		}

		// Helper to read envmap_volume bounds (Apex .ent stores `mins`/`maxs` or `*trigger_bounds_mins`/`*trigger_bounds_maxs`).
		static BBox VolumeBounds( Dictionary<string, string> vol )
		{
			var minsStr = vol.GetValueOrDefault( "*trigger_bounds_mins" ) ?? vol.GetValueOrDefault( "mins" );
			var maxsStr = vol.GetValueOrDefault( "*trigger_bounds_maxs" ) ?? vol.GetValueOrDefault( "maxs" );
			var b = new BBox( ParseVector( minsStr ), ParseVector( maxsStr ) );
			if ( b.Size.LengthSquared < 1f )
				b = new BBox( new Vector3( -512f ), new Vector3( 512f ) );
			return b;
		}

		static bool IsHiddenLobbyVolume( string target )
		{
			return target.Contains( "character_select", StringComparison.OrdinalIgnoreCase )
				|| target.Contains( "victory", StringComparison.OrdinalIgnoreCase )
				|| target.Contains( "gladcard", StringComparison.OrdinalIgnoreCase );
		}

		var allVolumes = entities
			.Where( e => e.GetValueOrDefault( "classname" ) == "envmap_volume" && keep( ParseVector( e.GetValueOrDefault( "origin" ) ) ) )
			.ToList();

		var root = new GameObject( false, "envmap volumes" ) { Parent = world };
		var isNightEnv = mapName.Contains( "night", StringComparison.OrdinalIgnoreCase );
		var envTintScale = isNightEnv ? 1.05f : 1.15f;
		var wb = worldBounds ?? new BBox( new Vector3( -65536f ), new Vector3( 65536f ) );
		var probeByIdx = new Dictionary<int, Vector3>( probeOrigins.Count );
		foreach ( var (idx, p) in probeOrigins )
			probeByIdx[idx] = p;

		// 1. Global outdoor runtime-baked Source 2 HDR GGX cubemap covering the entire map.
		// Pick an open sky-visible artist-placed env_cubemap origin so the cubemap captures skybox + terrain + buildings cleanly.
		var globalPos = wb.Center.WithZ( wb.Center.z + MathF.Min( wb.Size.z * 0.25f, 1024f ) );
		var foundGlobal = false;
		var bestGlobalScore = float.MinValue;
		foreach ( var vol in allVolumes )
		{
			var target = vol.GetValueOrDefault( "target" ) ?? "";
			if ( IsHiddenLobbyVolume( target )
				|| target.Contains( "shadow", StringComparison.OrdinalIgnoreCase )
				|| target.Contains( "interior", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var origin = ParseVector( vol.GetValueOrDefault( "origin" ) );
			var vb = VolumeBounds( vol );
			var candidate = origin + vb.Center;
			var idxText = vol.GetValueOrDefault( "cubeMapIndex" ) ?? vol.GetValueOrDefault( "cubemapID" );
			if ( int.TryParse( idxText, out var parsedIdx ) && probeByIdx.TryGetValue( parsedIdx, out var authoredPos ) && keep( authoredPos ) )
				candidate = authoredPos;
			var score = vb.Volume + (target.Contains( "world", StringComparison.OrdinalIgnoreCase ) ? 1e18f : 0f);
			if ( score > bestGlobalScore )
			{
				bestGlobalScore = score;
				globalPos = candidate;
				foundGlobal = true;
			}
		}
		if ( !foundGlobal && probeOrigins.Count > 0 )
		{
			var playableProbes = probeOrigins.Where( p => keep( p.Pos ) ).ToList();
			if ( playableProbes.Count > 0 )
			{
				// Prefer a high open-air probe near horizontal center so it sees sky + buildings without clipping indoors.
				var centerXy = new Vector2( wb.Center.x, wb.Center.y );
				var best = playableProbes
					.OrderByDescending( p => p.Pos.z - (new Vector2( p.Pos.x, p.Pos.y ) - centerXy).Length * 0.08f )
					.First();
				globalPos = best.Pos;
			}
		}

		// On large open-air outdoor maps, elevate the global sky cubemap above terrain peaks so
		// distant ocean/water surfaces reflect open sky instead of interior canyon walls.
		if ( wb.Size.x > 8000f || wb.Size.y > 8000f )
			globalPos = new Vector3( globalPos.x, globalPos.y, MathF.Max( globalPos.z, wb.Maxs.z + 512f ) );

		var globalBoundsPad = new Vector3( 250000f );
		var globalGo = new GameObject( false, "envmap_global_runtime" )
		{
			Parent = root,
			WorldPosition = globalPos,
		};
		var globalProbe = globalGo.AddComponent<EnvmapProbe>();
		globalProbe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		globalProbe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		globalProbe.Resolution = EnvmapProbe.CubemapResolution.Medium;
		globalProbe.Projection = SceneCubemap.ProjectionMode.Sphere;
		globalProbe.ContactHardening = false;
		globalProbe.TintColor = (Color.White * envTintScale).WithAlpha( 1f );
		globalProbe.Bounds = new BBox( wb.Mins - globalBoundsPad - globalPos, wb.Maxs + globalBoundsPad - globalPos );
		globalProbe.ZNear = 32f;
		globalProbe.ZFar = 65536f;
		globalProbe.MaxDistance = 500000f;
		globalProbe.Feathering = 1024f;
		globalProbe.Priority = 0;
		globalProbe.DelayBetweenUpdates = 0f;
		globalProbe.FrameInterval = 1;
		globalProbe.RenderExcludeTags.Add( "player" );
		globalProbe.RenderExcludeTags.Add( "viewmodel" );
		globalProbe.Enabled = false;
		var globalBinder = globalGo.AddComponent<R5.ApexEnvmapBinder>();
		globalBinder.MapName = mapName;
		globalBinder.TintScale = envTintScale;
		globalBinder.BakeDelay = 0.15f;
		globalBinder.HighRes = true;
		globalBinder.CaptureZFar = 65536f;
		globalGo.Enabled = true;

		// 2. Prioritized localized runtime-baked EnvmapProbes for indoor rooms, hangars, tunnels & landmarks.
		// Keep total <= 4 (1 global + up to 3 local) so Borealis has ample pass-constant headroom even on 340-light BR maps like Olympus.
		var localVolumes = allVolumes
			.Where( v =>
			{
				var target = v.GetValueOrDefault( "target" ) ?? "";
				if ( IsHiddenLobbyVolume( target ) || target.Contains( "world", StringComparison.OrdinalIgnoreCase ) )
					return false;
				var vb = VolumeBounds( v );
				return vb.Size.Length >= 128f;
			} )
			.OrderByDescending( v => int.TryParse( v.GetValueOrDefault( "priority" ), out var pri ) ? pri : 0 )
			.ThenByDescending( v => VolumeBounds( v ).Volume )
			.Take( 3 )
			.ToList();

		var placedPositions = new List<Vector3> { globalPos };
		var localCount = 0;
		foreach ( var volume in localVolumes )
		{
			var origin = ParseVector( volume.GetValueOrDefault( "origin" ) );
			var targetName = volume.GetValueOrDefault( "target" ) ?? "";
			var vb = VolumeBounds( volume );
			var worldMins = origin + vb.Mins;
			var worldMaxs = origin + vb.Maxs;
			var worldBox = new BBox( worldMins, worldMaxs );

			// Place the cubemap camera at Respawn's authored env_cubemap point inside the volume when available.
			var bakePos = origin + vb.Center;
			var idxText = volume.GetValueOrDefault( "cubeMapIndex" ) ?? volume.GetValueOrDefault( "cubemapID" );
			if ( int.TryParse( idxText, out var parsedIdx ) && probeByIdx.TryGetValue( parsedIdx, out var exactPos ) && worldBox.Contains( exactPos ) )
			{
				bakePos = exactPos;
			}
			else
			{
				var bestDistSq = float.MaxValue;
				foreach ( var (_, p) in probeOrigins )
				{
					if ( !worldBox.Contains( p ) )
						continue;
					var d2 = (p - bakePos).LengthSquared;
					if ( d2 < bestDistSq )
					{
						bestDistSq = d2;
						bakePos = p;
					}
				}
			}

			var localBounds = new BBox( worldMins - bakePos, worldMaxs - bakePos );
			var minAxis = MathF.Min( localBounds.Size.x, MathF.Min( localBounds.Size.y, localBounds.Size.z ) );
			var go = new GameObject( false, targetName.Length > 0 ? $"envmap {targetName}" : $"envmap_local_{localCount}" )
			{
				Parent = root,
				WorldPosition = bakePos,
			};
			var probe = go.AddComponent<EnvmapProbe>();
			probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
			probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
			probe.Resolution = EnvmapProbe.CubemapResolution.Small;
			probe.Projection = SceneCubemap.ProjectionMode.Box;
			probe.ContactHardening = minAxis <= 4096f;
			probe.Bounds = localBounds;
			probe.Priority = 10 + (int.TryParse( volume.GetValueOrDefault( "priority" ), out var priority ) ? Math.Clamp( priority, 0, 90 ) : 0);
			probe.Feathering = Math.Clamp( minAxis * 0.15f, 32f, 256f );
			probe.ZNear = 16f;
			probe.ZFar = 32768f;
			probe.MaxDistance = MathF.Max( 16384f, localBounds.Size.Length * 2.5f );
			probe.DelayBetweenUpdates = 0f;
			probe.FrameInterval = 1;
			probe.TintColor = (Color.White * envTintScale).WithAlpha( 1f );
			probe.RenderExcludeTags.Add( "player" );
			probe.RenderExcludeTags.Add( "viewmodel" );
			probe.Enabled = false;

			var binder = go.AddComponent<R5.ApexEnvmapBinder>();
			binder.MapName = mapName;
			binder.TintScale = envTintScale;
			binder.BakeDelay = 0.25f + localCount * 0.06f;
			binder.HighRes = false;
			binder.CaptureZFar = 32768f;

			go.Enabled = true;
			placedPositions.Add( bakePos );
			localCount++;
		}

		// 3. If a map has few authored envmap_volumes, supplement up to 3 local probes with spatially spaced Lump 0x2A env_cubemap points.
		const int minTargetLocalProbes = 3;
		const float minSpacingSq = 1536f * 1536f;
		var extraCount = 0;
		if ( localCount < minTargetLocalProbes )
		{
			foreach ( var (idx, pos) in probeOrigins )
			{
				if ( localCount + extraCount >= minTargetLocalProbes )
					break;
				if ( !keep( pos ) )
					continue;
				var tooClose = false;
				foreach ( var placed in placedPositions )
				{
					if ( (placed - pos).LengthSquared < minSpacingSq )
					{
						tooClose = true;
						break;
					}
				}
				if ( tooClose )
					continue;

				var go = new GameObject( false, $"envmap_probe_{idx}" )
				{
					Parent = root,
					WorldPosition = pos,
				};
				var probe = go.AddComponent<EnvmapProbe>();
				probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
				probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
				probe.Resolution = EnvmapProbe.CubemapResolution.Small;
				probe.Projection = SceneCubemap.ProjectionMode.Box;
				probe.ContactHardening = true;
				probe.TintColor = (Color.White * envTintScale).WithAlpha( 1f );
				probe.Bounds = new BBox( new Vector3( -2048f ), new Vector3( 2048f ) );
				probe.Feathering = 256f;
				probe.ZNear = 16f;
				probe.ZFar = 32768f;
				probe.MaxDistance = 24000f;
				probe.Priority = 1;
				probe.DelayBetweenUpdates = 0f;
				probe.FrameInterval = 1;
				probe.RenderExcludeTags.Add( "player" );
				probe.RenderExcludeTags.Add( "viewmodel" );
				probe.Enabled = false;

				var binder = go.AddComponent<R5.ApexEnvmapBinder>();
				binder.MapName = mapName;
				binder.TintScale = envTintScale;
				binder.BakeDelay = 0.25f + (localCount + extraCount) * 0.06f;
				binder.HighRes = false;
				binder.CaptureZFar = 32768f;

				go.Enabled = true;
				placedPositions.Add( pos );
				extraCount++;
			}
		}

		root.Enabled = true;
		Log.Info( $"Apex Legends {mapName}: scheduled 1 global + {localCount} volume + {extraCount} localized Source 2 runtime-baked EnvmapProbes." );
	}

	/// <summary>
	/// Builds visual Catmull-Rom cable/rail geometry for all ziplines and ziprails on the map (single batched model)
	/// and attaches <see cref="R5.ApexZiplineNetwork"/> so players can ride any zipline or ziprail with Use (E).
	/// </summary>
	private void BuildZiplines( ApexAssets assets, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var byLinkGuid = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } lg )
				byLinkGuid[lg] = e;
		}

		var lines = new List<R5.ApexZiplineNetwork.LineData>();
		var railVerts = new List<Vertex>();
		var railIndices = new List<int>();

		foreach ( var e in entities )
		{
			if ( !string.Equals( e.GetValueOrDefault( "classname" ), "zipline", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
			if ( !keep( origin ) )
				continue;

			// Collect ordered _zipline_rest_point_0..N points from the entity keyvalues.
			var restMap = new SortedDictionary<int, Vector3>();
			foreach ( var (k, v) in e )
			{
				if ( k.StartsWith( "_zipline_rest_point_", StringComparison.OrdinalIgnoreCase )
					&& int.TryParse( k.AsSpan( "_zipline_rest_point_".Length ), out var idx ) && idx >= 0 )
					restMap[idx] = ParseVector( v );
			}

			Dictionary<string, string> endEnt = null;
			var railPts = new List<Vector3>();
			var railTangentTypes = new List<int>();
			if ( e.GetValueOrDefault( "link_to_guid_0" ) is { Length: > 0 } targetGuid && byLinkGuid.TryGetValue( targetGuid, out var linked ) )
			{
				var lcn = linked.GetValueOrDefault( "classname" ) ?? "";
				if ( lcn.Equals( "zipline_end", StringComparison.OrdinalIgnoreCase ) || lcn.Equals( "zipline", StringComparison.OrdinalIgnoreCase ) )
				{
					endEnt = linked;
				}
				else if ( lcn.Equals( "script_mover_train_node", StringComparison.OrdinalIgnoreCase ) )
				{
					// Season 15+ ziprail chains walk script_mover_train_node -> ... -> ending zipline!
					railPts.Add( origin );
					railTangentTypes.Add( -1 );
					var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { e.GetValueOrDefault( "link_guid" ) ?? "" };
					var cur = linked;
					for ( var step = 0; step < 256 && cur is not null; step++ )
					{
						var cg = cur.GetValueOrDefault( "link_guid" ) ?? "";
						if ( cg.Length > 0 && !seen.Add( cg ) ) break;
						railPts.Add( ParseVector( cur.GetValueOrDefault( "origin" ) ) );
						railTangentTypes.Add( int.TryParse( cur.GetValueOrDefault( "tangent_type" ), out var tt ) ? tt : 0 );
						var ccn = cur.GetValueOrDefault( "classname" ) ?? "";
						if ( ccn.Equals( "zipline", StringComparison.OrdinalIgnoreCase ) || ccn.Equals( "zipline_end", StringComparison.OrdinalIgnoreCase ) )
						{
							endEnt = cur;
							break;
						}
						if ( !ccn.Equals( "script_mover_train_node", StringComparison.OrdinalIgnoreCase ) )
							break;
						var nextG = cur.GetValueOrDefault( "link_to_guid_0" );
						cur = !string.IsNullOrEmpty( nextG ) && byLinkGuid.TryGetValue( nextG, out var nxt ) ? nxt : null;
					}
				}
			}

			var endPos = endEnt is not null ? ParseVector( endEnt.GetValueOrDefault( "origin" ) ) : Vector3.Zero;
			var pts = new List<Vector3>();
			if ( railPts.Count >= 2 )
			{
				pts.AddRange( railPts );
			}
			else
			{
				foreach ( var (idx, pt) in restMap )
				{
					if ( idx != pts.Count )
						break;
					pts.Add( pt );
					if ( idx > 0 && endEnt is not null && pt.Distance( endPos ) < 0.25f )
						break;
				}
				if ( pts.Count < 2 )
				{
					if ( endEnt is null || origin.Distance( endPos ) < 1f )
						continue;
					pts.Clear();
					pts.Add( origin );
					pts.Add( endPos );
				}
			}

			var matName = e.GetValueOrDefault( "Material" ) ?? "";
			var isRail = railPts.Count >= 2
				|| ParseFloat( e.GetValueOrDefault( "isZiprailStart" ), 0f ) != 0f
				|| matName.Contains( "ziprail", StringComparison.OrdinalIgnoreCase )
				|| matName.Contains( "rail", StringComparison.OrdinalIgnoreCase );
			var d = pts[^1] - pts[0];
			var isVert = ParseFloat( e.GetValueOrDefault( "ZiplineVertical" ),
				MathF.Abs( d.z ) > 0 && MathF.Sqrt( d.x * d.x + d.y * d.y ) < MathF.Abs( d.z ) * 0.05f ? 1f : 0f ) != 0f;
			var width = Math.Clamp( ParseFloat( e.GetValueOrDefault( "Width" ), isRail ? 4f : 2f ), 1.5f, 12f );

			// Give 2-point horizontal ziplines subtle catenary rest points so s&box LineRenderer ropes hang and deflect naturally.
			if ( !isRail && !isVert && pts.Count == 2 )
			{
				var a = pts[0];
				var b = pts[1];
				var span = a.Distance( b );
				if ( span > 120f )
				{
					var sag = Math.Clamp( span * 0.018f, 3f, 36f );
					pts.Clear();
					const int ropeNodes = 7;
					for ( var n = 0; n < ropeNodes; n++ )
					{
						var u = n / (float)(ropeNodes - 1);
						var p = Vector3.Lerp( a, b, u );
						p.z -= sag * 4f * u * (1f - u);
						pts.Add( p );
					}
				}
			}

			var tangentTypes = railPts.Count >= 2 ? railTangentTypes : null;
			var ridePoints = isRail && pts.Count >= 3
				? SampleZiprailSpline( pts, tangentTypes, targetSpacing: 80f )
				: pts.ToArray();

			var lineData = new R5.ApexZiplineNetwork.LineData
			{
				Points = ridePoints,
				IsZiprail = isRail,
				IsVertical = isVert,
				SpeedScale = ParseFloat( e.GetValueOrDefault( "ZiplineSpeedScale" ), 1f ),
				AutoDetachDistance = ParseFloat( e.GetValueOrDefault( "ZiplineAutoDetachDistance" ), 90f ),
				MountReverseDistance = ParseFloat( e.GetValueOrDefault( "ziprailMountReverseDistance" ), isRail ? 200f : 140f ),
				PushOffInDirectionX = ParseFloat( e.GetValueOrDefault( "ZiplinePushOffInDirectionX" ), 0f ) != 0f,
				Width = width,
			};
			lines.Add( lineData );

			if ( isRail )
			{
				// Real Apex Legends zip rail: thick (~5.1" diameter) gleaming gold cylindrical rail with cyan-white collar energy rings.
				AppendZiprailTube( pts, tangentTypes, MathF.Max( 2.55f, width * 0.65f ), railVerts, railIndices );
			}
		}

		if ( lines.Count == 0 )
			return;

		var network = world.AddComponent<R5.ApexZiplineNetwork>();
		network.Lines = lines;

		// 1. Render regular ziplines using s&box's native LineRenderer ropes (cylindrical lit ropes with dynamic sag & twang!).
		var ziplineMat = assets.LoadMaterial( "cable/zipline_w_shadows_fog", "respawn/r5/materials/cable/zipline_w_shadows_fog.vmat" )
			?? assets.LoadMaterial( "cable/zipline", "respawn/r5/materials/cable/zipline.vmat" );
		var ziplineTex = ziplineMat?.GetTexture( "g_tColor" );

		GameObject ropesRoot = null;
		var ropeIdx = 0;
		foreach ( var line in lines )
		{
			if ( line.IsZiprail || line.Points is not { Length: >= 2 } )
				continue;

			ropesRoot ??= new GameObject( true, "zipline_ropes" ) { Parent = world };
			var ropeGo = new GameObject( true, $"zipline_{ropeIdx++}" ) { Parent = ropesRoot };
			var lr = ropeGo.AddComponent<LineRenderer>();
			lr.UseVectorPoints = true;
			lr.VectorPoints = new List<Vector3>( line.Points );
			lr.Face = SceneLineObject.FaceMode.Cylinder;
			lr.CylinderSegments = 8;
			lr.SplineInterpolation = line.IsVertical ? 1 : 3;
			lr.Width = Math.Clamp( line.Width * 0.30f, 0.45f, 1.15f );
			lr.Opaque = true;
			lr.Lighting = false;
			lr.CastShadows = false;
			lr.Color = Color.White;
#pragma warning disable CS0618
			if ( ziplineTex.IsValid() )
			{
				lr.Texturing = lr.Texturing with
				{
					Texture = ziplineTex,
					WorldSpace = true,
					UnitsPerTexture = 9f,
				};
			}
#pragma warning restore CS0618
			line.RopeRenderer = lr;
		}

		// 2. Render zip rails as a single batched high-detail cylindrical mesh using the real Apex cable/ziprail_cord_01 material!
		if ( railVerts.Count > 0 && railIndices.Count >= 3 )
		{
			var railMat = assets.LoadMaterial( "cable/ziprail_cord_01", "respawn/r5/materials/cable/ziprail_cord_01.vmat" )
				?? assets.LoadMaterial( "cable/zipline_w_shadows_fog", "respawn/r5/materials/cable/zipline_w_shadows_fog.vmat" )
				?? assets.SolidMaterial( "respawn/r5/materials/cable/ziprail_fallback.vmat", 0.78f, 0.60f );
			var builder = Model.Builder.WithName( $"respawn/r5/maps/{mapName}/ziprails.vmdl" );
			var m = new Mesh( railMat );
			m.CreateVertexBuffer( railVerts.Count, railVerts );
			m.CreateIndexBuffer( railIndices.Count, railIndices );
			var bounds = new BBox( railVerts[0].Position, railVerts[0].Position );
			foreach ( var v in railVerts ) bounds = bounds.AddPoint( v.Position );
			m.Bounds = bounds;
			builder.AddMesh( m );
			var railModel = builder.Create();
			_models.Add( railModel );
			var go = new GameObject( true, "ziprails" ) { Parent = world, IsStatic = true };
			go.AddComponent<ModelRenderer>().Model = railModel;
		}
	}

	/// <summary>
	/// Evaluates Respawn's zip rail node tangent direction respecting <c>script_mover_train_node.tangent_type</c>:
	/// 0 = Catmull-Rom chord <c>(next - prev)</c>, 1 = incoming <c>(cur - prev)</c>, 2 = outgoing <c>(next - cur)</c>.
	/// </summary>
	private static Vector3 ComputeZiprailTangentDir( List<Vector3> points, List<int> tangentTypes, int i )
	{
		var last = points.Count - 1;
		if ( i <= 0 )
			return (points[1] - points[0]).Normal;
		if ( i >= last )
			return (points[last] - points[last - 1]).Normal;

		var tt = tangentTypes is not null && i < tangentTypes.Count ? tangentTypes[i] : 0;
		var raw = tt switch
		{
			1 => points[i] - points[i - 1],
			2 => points[i + 1] - points[i],
			_ => points[i + 1] - points[i - 1],
		};
		return raw.LengthSquared > 1e-6f ? raw.Normal : (points[i + 1] - points[i]).Normal;
	}

	private static Vector3[] SampleZiprailSpline( List<Vector3> points, List<int> tangentTypes, float targetSpacing )
	{
		var last = points.Count - 1;
		if ( last < 1 )
			return points.ToArray();

		var sampled = new List<Vector3>( last * 8 + 1 ) { points[0] };
		for ( var j = 0; j < last; j++ )
		{
			var a = points[j];
			var b = points[j + 1];
			var delta = b - a;
			var dCur = MathF.Max( delta.Length, 1e-4f );
			var dir0 = ComputeZiprailTangentDir( points, tangentTypes, j );
			var dir1 = ComputeZiprailTangentDir( points, tangentTypes, j + 1 );
			var m0 = dir0 * dCur;
			var m1 = dir1 * dCur;
			var quad = delta * 3f - m0 * 2f - m1;
			var cubic = m0 + m1 - delta * 2f;

			var bend = 1f - Math.Clamp( Vector3.Dot( dir0, dir1 ), -1f, 1f );
			var steps = Math.Clamp( (int)MathF.Ceiling( dCur / targetSpacing + bend * 10f ), 2, 24 );
			for ( var k = 1; k <= steps; k++ )
			{
				var t = k / (float)steps;
				sampled.Add( k == steps ? b : a + (m0 + (quad + cubic * t) * t) * t );
			}
		}
		return sampled.ToArray();
	}

	/// <summary>
	/// Builds a smooth 12-sided zip rail tube along Respawn's <c>tangent_type</c>-aware chord-length Hermite spline
	/// with true world arc-length UVs (V tiles every 140 units so cable/ziprail_cord_01's gold body,
	/// dark metallic collar joints, and HDR cyan-white energy rings match Apex Legends 1:1) and solid end caps.
	/// </summary>
	private static void AppendZiprailTube( List<Vector3> points, List<int> tangentTypes, float radius, List<Vertex> vertices, List<int> indices )
	{
		const int sides = 12;
		const float uvTileLength = 140f;
		var last = points.Count - 1;
		if ( last < 1 ) return;

		var axis = Vector3.Zero;
		var railTan = Vector3.Forward;

		Span<(float Cos, float Sin)> ring = stackalloc (float, float)[sides + 1];
		for ( var h = 0; h <= sides; h++ )
		{
			var ang = h * (MathF.Tau / sides);
			ring[h] = (MathF.Cos( ang ), MathF.Sin( ang ));
		}

		var ringIdx = 0;
		var arcDist = 0f;
		var prevPos = points[0];
		var startCapCenter = Vector3.Zero;
		var startCapNormal = Vector3.Backward;
		var startCapFirstVert = 0;
		var endCapCenter = Vector3.Zero;
		var endCapNormal = Vector3.Forward;
		var endCapFirstVert = 0;

		for ( var j = 0; j < last; j++ )
		{
			var a = points[j];
			var b = points[j + 1];
			var delta = b - a;
			var dCur = MathF.Max( delta.Length, 1e-4f );
			var dir0 = ComputeZiprailTangentDir( points, tangentTypes, j );
			var dir1 = ComputeZiprailTangentDir( points, tangentTypes, j + 1 );

			var m0 = dir0 * dCur;
			var m1 = dir1 * dCur;
			var quad = delta * 3f - m0 * 2f - m1;
			var cubic = m0 + m1 - delta * 2f;

			// Adaptive subdivision: smooth rings around tight curves and clean spacing along straight spans.
			var bend = 1f - Math.Clamp( Vector3.Dot( dir0, dir1 ), -1f, 1f );
			var stacks = Math.Clamp( (int)MathF.Ceiling( dCur / 44f + bend * 14f ), 3, 28 );

			for ( var k = j == 0 ? 0 : 1; k <= stacks; k++ )
			{
				var t = k / (float)stacks;
				var p = k == stacks ? b : a + (m0 + (quad + cubic * t) * t) * t;
				if ( ringIdx > 0 )
					arcDist += prevPos.Distance( p );
				prevPos = p;

				var deriv = m0 + (quad * 2f + cubic * (3f * t)) * t;
				if ( deriv.LengthSquared > 1e-6f )
					railTan = deriv.Normal;
				axis -= railTan * Vector3.Dot( railTan, axis );
				if ( axis.LengthSquared < 1e-4f )
					axis = Vector3.Cross( MathF.Abs( railTan.z ) > 0.9f ? Vector3.Left : Vector3.Up, railTan );
				axis = axis.Normal;
				var up = Vector3.Cross( railTan, axis );

				var first = vertices.Count;
				var vCoord = arcDist / uvTileLength;
				for ( var h = 0; h <= sides; h++ )
				{
					var c = ring[h].Cos;
					var s = ring[h].Sin;
					var n = axis * c + up * s;
					// Circumferential +U tangent matches cable/ziprail_cord_01 normal map orientation.
					var uTangent = -axis * s + up * c;
					vertices.Add( new Vertex( p + n * radius, n, uTangent, new Vector4( h / (float)sides, vCoord, 0, 0 ) ) );
					if ( ringIdx > 0 && h < sides )
					{
						var cur = first + h;
						var old = cur - (sides + 1);
						// Outward-facing CCW winding matching Source 2 Mesh normals and Respawn cables.h:79.
						indices.Add( old ); indices.Add( old + 1 ); indices.Add( cur );
						indices.Add( cur ); indices.Add( old + 1 ); indices.Add( cur + 1 );
					}
				}

				if ( ringIdx == 0 )
				{
					startCapCenter = p;
					startCapNormal = -railTan;
					startCapFirstVert = first;
				}
				endCapCenter = p;
				endCapNormal = railTan;
				endCapFirstVert = first;
				ringIdx++;
			}
		}

		// Close start & end of the rail with flat cap discs so endpoints are never hollow.
		if ( ringIdx >= 2 )
		{
			AddCap( startCapCenter, startCapNormal, startCapFirstVert, reverseWinding: true );
			AddCap( endCapCenter, endCapNormal, endCapFirstVert, reverseWinding: false );
		}

		void AddCap( Vector3 center, Vector3 normal, int ringStart, bool reverseWinding )
		{
			var capTan = Vector3.Cross( MathF.Abs( normal.z ) > 0.9f ? Vector3.Left : Vector3.Up, normal ).Normal;
			var centerIdx = vertices.Count;
			vertices.Add( new Vertex( center, normal, capTan, new Vector4( 0.5f, 0.1f, 0, 0 ) ) );
			var rimStart = vertices.Count;
			for ( var h = 0; h < sides; h++ )
			{
				var pos = vertices[ringStart + h].Position;
				vertices.Add( new Vertex( pos, normal, capTan, new Vector4( 0.5f, 0.1f, 0, 0 ) ) );
			}
			for ( var h = 0; h < sides; h++ )
			{
				var aIdx = rimStart + h;
				var bIdx = rimStart + ((h + 1) % sides);
				if ( reverseWinding )
				{
					indices.Add( centerIdx ); indices.Add( bIdx ); indices.Add( aIdx );
				}
				else
				{
					indices.Add( centerIdx ); indices.Add( aIdx ); indices.Add( bIdx );
				}
			}
		}
	}

	private static bool IsHiddenPropModel( string modelPath )
	{
		if ( string.IsNullOrEmpty( modelPath ) )
			return true;
		var p = modelPath.Replace( '\\', '/' );
		return p.StartsWith( "mdl/dev/", StringComparison.OrdinalIgnoreCase )
			|| p.StartsWith( "models/dev/", StringComparison.OrdinalIgnoreCase )
			|| p.StartsWith( "mdl/editor/", StringComparison.OrdinalIgnoreCase )
			|| p.StartsWith( "mdl/fx/", StringComparison.OrdinalIgnoreCase )
			|| p.StartsWith( "models/fx/", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "editor_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "mp_spawn", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "start_barrier", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "arena_barrier", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "wind_volume", StringComparison.OrdinalIgnoreCase );
	}

	private static bool IsMicroFoliageScatter( string modelPath )
	{
		if ( string.IsNullOrEmpty( modelPath ) )
			return false;
		var p = modelPath.Replace( '\\', '/' );
		var file = System.IO.Path.GetFileNameWithoutExtension( p );
		// Never classify structural/architectural geometry, walls, panels, planters, rocks, or trees as micro-foliage scatter!
		if ( p.StartsWith( "mdl/rocks/", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "rock_", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "panel", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "frame", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "wall", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "backside", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "building", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "planter", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "platform", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "flower_pot", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "pipe", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "crate", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "trashbin", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "mound", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "roof", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "floor", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "bridge", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "tower", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "tree", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "palm", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "pine", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "hedge", StringComparison.OrdinalIgnoreCase ) )
			return false;
		if ( p.StartsWith( "mdl/foliage/", StringComparison.OrdinalIgnoreCase ) )
			return true;
		return file.Contains( "grass", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "fern", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "shrub", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "weed", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "clover", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "vine", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "ivy", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "flower", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "moss", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "ground_plant", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "farms_plant_", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "leaves", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "twig", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "pebble", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "rubble", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "debris", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "trash", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "litter", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "paper_", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "rock_small", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "stone_small", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "_decal", StringComparison.OrdinalIgnoreCase );
	}

	private (Model Model, bool HasPhysics) LoadPropModel( ApexAssets assets, string modelPath, bool allowSkinning = false, bool disableFog = false, float worldUvScale = 1f )
	{
		var res = LoadPropModelFull( assets, modelPath, allowSkinning, disableFog, worldUvScale );
		return (res.Model, res.HasPhysics);
	}

	private (Model Model, bool HasPhysics, ApexModelBuilder.HlodSource Hlod) LoadPropModelFull( ApexAssets assets, string modelPath, bool allowSkinning = false, bool disableFog = false, float worldUvScale = 1f )
	{
		if ( IsHiddenPropModel( modelPath ) )
			return default;
		var norm = ApexAssets.NormalizeModelPath( modelPath );
		var hasUvScale = MathF.Abs( worldUvScale - 1f ) > 1e-4f;
		var cacheKey = (allowSkinning ? "skinned:" : "") + (disableFog ? "nofog:" : "") + (hasUvScale ? $"uv{worldUvScale:0.####}:" : "") + norm;
		return _propModels.GetOrAdd( cacheKey, _ =>
		{
			if ( !assets.TryGetModelGuid( norm, out var guid ) )
				return default;
			if ( assets.GetModelRecord( guid ) is not { } record )
				return default;
			var vmdlName = allowSkinning ? $"respawn/r5/skinned/{norm}.vmdl" : (disableFog ? $"respawn/r5/sky/{norm}.vmdl" : $"respawn/r5/{norm}.vmdl");
			var captureHlod = !allowSkinning && !disableFog && !hasUvScale;
			var model = ApexModelBuilder.Build( assets, record, vmdlName, out var hlodSource, host: allowSkinning ? Host : null, fastMapProp: !allowSkinning, disableFog: disableFog, worldUvScale: worldUvScale, captureHlod: captureHlod );
			if ( model is not { IsValid: true, IsError: false } )
				return default;
			if ( model.Materials.Any() && model.Materials.All( assets.IsEffectCard ) )
				return default;
			_models.Add( model );
			return (model, record.HasPhysics, hlodSource);
		} );
	}

	private static bool IsNonCollidingPropModel( string modelPath )
	{
		if ( string.IsNullOrEmpty( modelPath ) )
			return true;
		var p = modelPath.Replace( '\\', '/' );
		var isStructuralProp = p.Contains( "panel", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "frame", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "backside", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "building", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "planter", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "flower_pot", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "platform", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "roof", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "bridge", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "tower", StringComparison.OrdinalIgnoreCase );
		return p.StartsWith( "mdl/foliage/", StringComparison.OrdinalIgnoreCase )
			|| p.StartsWith( "mdl/lamps/", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "godray", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "light_beam", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "light_cone", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "light_rig", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "light_tent", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "light_temp", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "hologram", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "holo_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "fog_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "_tarp", StringComparison.OrdinalIgnoreCase )
			|| (!isStructuralProp && (p.Contains( "grass", StringComparison.OrdinalIgnoreCase )
				|| p.Contains( "flower", StringComparison.OrdinalIgnoreCase )
				|| p.Contains( "fern", StringComparison.OrdinalIgnoreCase )
				|| p.Contains( "bush", StringComparison.OrdinalIgnoreCase )
				|| p.Contains( "vine", StringComparison.OrdinalIgnoreCase )
				|| p.Contains( "leaves", StringComparison.OrdinalIgnoreCase )))
			|| p.Contains( "crowd", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "skull_lights", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "skull_metal", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "search_light", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "light_wall", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "vista_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "cables_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "wires_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "wire_rings", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "rope_tie", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "_decal", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "/decals/", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "decal_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "banner", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "flag_", StringComparison.OrdinalIgnoreCase )
			|| p.Contains( "fx_", StringComparison.OrdinalIgnoreCase );
	}

	private sealed class GrowTowerContext
	{
		public Dictionary<int, GameObject> StaticPropToTower { get; } = [];
		public Dictionary<string, GameObject> BrushGuidToPivot { get; } = new( StringComparer.OrdinalIgnoreCase );
		public List<(GameObject Tower, Vector3 Origin, float Radius, float MinZ, float MaxZ)> Towers { get; } = [];
		public List<(GameObject Pivot, Vector3 RotatorOrigin, Vector3 BrushOrigin)> BladeRotators { get; } = [];

		public bool TryGetTowerForStaticProp( int propIndex, Vector3 origin, byte solid, string modelName, out GameObject tower, out bool isBvhProp )
		{
			if ( StaticPropToTower.TryGetValue( propIndex, out tower ) )
			{
				isBvhProp = true;
				return true;
			}
			isBvhProp = false;

			// Attach rotating turbine/windmill blades placed directly at a script_rotator's pivot or brush origin
			// (e.g. Olympus Turbine's 3 stacked 4-blade tiers *21/*22/*23 at 35 / 7 / 12.5 deg/s).
			if ( BladeRotators.Count > 0 && (modelName.Contains( "turbine_blade", StringComparison.OrdinalIgnoreCase )
				|| modelName.Contains( "rotating_blade", StringComparison.OrdinalIgnoreCase )) )
			{
				foreach ( var (pivot, rOrig, bOrig) in BladeRotators )
				{
					if ( origin.DistanceSquared( rOrig ) <= 128f * 128f || origin.DistanceSquared( bOrig ) <= 128f * 128f )
					{
						tower = pivot;
						return true;
					}
				}
			}

			// Non-physics decal shells mounted on rotating domes/blades (e.g. E-District Humbert Labs
			// district_humber_labs_solar_sphere_decals.rmdl, Broken Moon Terraformer
			// divide_moon_terraformer_01_fanblade_01_decals.rmdl) are omitted from the sub-model's collision BVH;
			// attach them directly to their script_rotator pivot so they stay locked onto the spinning shell.
			if ( BladeRotators.Count > 0 )
			{
				var isSolarDecal = modelName.Contains( "solar_sphere_decal", StringComparison.OrdinalIgnoreCase );
				var isTerraBladeDecal = modelName.Contains( "terraformer_01_fanblade_01_decal", StringComparison.OrdinalIgnoreCase );
				if ( isSolarDecal || isTerraBladeDecal )
				{
					var maxR2 = isTerraBladeDecal ? 1800f * 1800f : 128f * 128f;
					var maxDz = isTerraBladeDecal ? 1200f : 384f;
					foreach ( var (pivot, rOrig, _) in BladeRotators )
					{
						var dx = origin.x - rOrig.x;
						var dy = origin.y - rOrig.y;
						var dz = origin.z - rOrig.z;
						if ( dx * dx + dy * dy <= maxR2 && MathF.Abs( dz ) <= maxDz )
						{
							tower = pivot;
							return true;
						}
					}
				}
			}

			// Grow Tower underside rotating blades (olympus_farms_building_rotating_blade_01) at the tower's exact XY center.
			if ( Towers.Count > 0 && modelName.Contains( "rotating_blade", StringComparison.OrdinalIgnoreCase ) )
			{
				foreach ( var (t, tOrig, _, tMinZ, tMaxZ) in Towers )
				{
					var dx = origin.x - tOrig.x;
					var dy = origin.y - tOrig.y;
					var dz = origin.z - tOrig.z;
					if ( dx * dx + dy * dy <= 64f * 64f && dz >= tMinZ - 128f && dz <= tMaxZ + 128f )
					{
						tower = t;
						return true;
					}
				}
			}

			// Non-solid outer-blade wall lamps aren't registered in the sub-model's collision BVH;
			// attach only the outer-ring (r > 708u) non-solid lamps to the rotating shell while keeping
			// every inner-tower static prop (plants, ivy, conduits, crates, inner lamps) completely static.
			if ( solid == 0 && modelName.Contains( "industrial_wall_light", StringComparison.OrdinalIgnoreCase ) )
			{
				foreach ( var (t, tOrig, tRad, tMinZ, tMaxZ) in Towers )
				{
					var dx = origin.x - tOrig.x;
					var dy = origin.y - tOrig.y;
					var dz = origin.z - tOrig.z;
					var r2 = dx * dx + dy * dy;
					if ( dz >= tMinZ && dz <= tMaxZ && r2 > 708f * 708f && r2 <= tRad * tRad )
					{
						tower = t;
						return true;
					}
				}
			}

			tower = null;
			return false;
		}
	}

	private GrowTowerContext BuildGrowTowerPivots(
		ApexBsp bsp, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var ctx = new GrowTowerContext();
		var modelsRaw = bsp.Lump( ApexBsp.Models );
		var claimedBrushGuids = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			var sn = e.GetValueOrDefault( "script_name" ) ?? "";
			if ( !sn.Contains( "grow_tower", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var cn = e.GetValueOrDefault( "classname" ) ?? "";
			if ( cn is not ("func_brush" or "func_brush_lightweight") )
				continue;
			var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
			if ( !keep( origin ) )
				continue;

			if ( e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } lg )
				claimedBrushGuids.Add( lg );

			var radius = 1075f;
			var minZ = -1320f;
			var maxZ = 1320f;
			var modelIndex = -1;
			var mdl = e.GetValueOrDefault( "model" ) ?? "";
			if ( mdl.StartsWith( '*' ) && int.TryParse( mdl.AsSpan( 1 ), out var mi ) && mi > 0 && (mi + 1) * 64 <= modelsRaw.Length )
			{
				modelIndex = mi;
				var sp = modelsRaw.AsSpan( mi * 64, 64 );
				var bMin = RespawnBsp.ReadVector3( sp );
				var bMax = RespawnBsp.ReadVector3( sp[12..] );
				var r = MathF.Max( MathF.Max( MathF.Abs( bMin.x ), MathF.Abs( bMax.x ) ), MathF.Max( MathF.Abs( bMin.y ), MathF.Abs( bMax.y ) ) );
				if ( r > 200f && r < 4000f ) radius = r;
				minZ = bMin.z - 40f;
				maxZ = bMax.z + 40f;
			}

			var towerGo = new GameObject( true, $"{sn}_{ctx.Towers.Count + 1}" )
			{
				Parent = world,
				IsStatic = false,
				WorldPosition = origin,
				WorldRotation = Rotation.Identity,
			};
			var rot = towerGo.AddComponent<R5.ApexRotatingPlatform>();
			rot.DegreesPerSecond = 6f;
			rot.CarryRadius = radius + 60f;
			rot.CarryMinZ = minZ;
			rot.CarryMaxZ = maxZ;

			// Extract exact rotating brush collision + exact Type 9 static prop IDs from this sub-model's BVH tree.
			if ( modelIndex > 0 )
			{
				var colModel = BuildSubModelBvhCollisionAndPropIds( bsp, modelIndex, out var propIds );
				if ( colModel is not null )
					towerGo.AddComponent<ModelCollider>().Model = colModel;
				foreach ( var pid in propIds )
					ctx.StaticPropToTower[pid] = towerGo;
			}

			ctx.Towers.Add( (towerGo, origin, radius, minZ, maxZ) );
		}

		// Also spawn continuous script_rotator pivots linked to func_brush sub-models (e.g. Olympus Turbine's
		// three stacked 4-blade rotors *21/*22/*23 spinning at 35 / 7 / 12.5 deg/s).
		var brushByGuid = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "classname" ) is "func_brush" or "func_brush_lightweight"
				&& e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } guid
				&& !claimedBrushGuids.Contains( guid ) )
			{
				brushByGuid.TryAdd( guid, e );
			}
		}

		foreach ( var e in entities )
		{
			if ( !string.Equals( e.GetValueOrDefault( "editorclass" ), "script_rotator", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var speed = ParseFloat( e.GetValueOrDefault( "rotate_forever_speed" ), 0f );
			if ( MathF.Abs( speed ) < 0.01f )
				continue;

			var targetGuid = e.GetValueOrDefault( "link_to_guid_0" );
			if ( string.IsNullOrEmpty( targetGuid ) || !brushByGuid.TryGetValue( targetGuid, out var brushEnt ) )
				continue;

			var rotatorOrigin = ParseVector( e.GetValueOrDefault( "origin" ) );
			var brushOrigin = ParseVector( brushEnt.GetValueOrDefault( "origin" ) );
			if ( !keep( rotatorOrigin ) )
				continue;

			var a = ParseVector( e.GetValueOrDefault( "angles" ) );
			var rotatorRot = new Angles( a.x, a.y, a.z ).ToRotation();
			var axisName = e.GetValueOrDefault( "rotation_axis" ) ?? "yaw";
			var worldAxis = axisName.ToLowerInvariant() switch
			{
				"roll" => rotatorRot.Forward,
				"pitch" => rotatorRot.Right,
				_ => rotatorRot.Up,
			};

			// Pivot around the script_rotator's own origin (the true center of rotation), not the linked
			// func_brush's bounding-box center (which can be offset hundreds of units on eccentric shells
			// like E-District Humbert Labs' rotating solar dome *190 or orbiting sky blimps).
			var brushOffset = brushOrigin - rotatorOrigin;
			var carryRadius = 1500f;
			var carryMinZ = -240f;
			var carryMaxZ = 320f;
			var mdl = brushEnt.GetValueOrDefault( "model" ) ?? "";
			var mi = -1;
			if ( mdl.StartsWith( '*' ) && int.TryParse( mdl.AsSpan( 1 ), out var parsedMi ) && parsedMi > 0 && (parsedMi + 1) * 64 <= modelsRaw.Length )
			{
				mi = parsedMi;
				var sp = modelsRaw.AsSpan( mi * 64, 64 );
				var bMin = RespawnBsp.ReadVector3( sp ) + brushOffset;
				var bMax = RespawnBsp.ReadVector3( sp[12..] ) + brushOffset;
				if ( bMax.x > bMin.x && bMax.x < 1e6f )
				{
					var r = MathF.Max( MathF.Max( MathF.Abs( bMin.x ), MathF.Abs( bMax.x ) ), MathF.Max( MathF.Abs( bMin.y ), MathF.Abs( bMax.y ) ) );
					if ( r > 200f && r < 4000f ) carryRadius = r + 120f;
					carryMinZ = MathF.Min( carryMinZ, bMin.z - 60f );
					carryMaxZ = MathF.Max( carryMaxZ, bMax.z + 1200f );
				}
			}

			var pivotGo = new GameObject( true, $"script_rotator_{ctx.BladeRotators.Count + 1}" )
			{
				Parent = world,
				IsStatic = false,
				WorldPosition = rotatorOrigin,
				WorldRotation = Rotation.Identity,
			};
			var rot = pivotGo.AddComponent<R5.ApexRotatingPlatform>();
			rot.DegreesPerSecond = speed;
			rot.RotationAxis = worldAxis;
			rot.CarryRadius = carryRadius;
			rot.CarryMinZ = carryMinZ;
			rot.CarryMaxZ = carryMaxZ;

			if ( mi > 0 )
			{
				var colModel = BuildSubModelBvhCollisionAndPropIds( bsp, mi, out var propIds );
				if ( colModel is not null )
				{
					// Sub-model BVH collision vertices are in brushOrigin-local space, so place the collider at brushOffset.
					var colTarget = brushOffset.LengthSquared > 1f
						? new GameObject( true, "rotator_collider" ) { Parent = pivotGo, IsStatic = false, LocalPosition = brushOffset, LocalRotation = Rotation.Identity }
						: pivotGo;
					colTarget.AddComponent<ModelCollider>().Model = colModel;
				}
				foreach ( var pid in propIds )
					ctx.StaticPropToTower[pid] = pivotGo;
			}

			ctx.BrushGuidToPivot[targetGuid] = pivotGo;
			ctx.BladeRotators.Add( (pivotGo, rotatorOrigin, brushOrigin) );
		}

		return ctx.Towers.Count > 0 || ctx.BladeRotators.Count > 0 ? ctx : null;
	}

	private sealed class MovingTrainContext
	{
		public R5.ApexTrainController Controller { get; init; }
		public List<(GameObject Car, Vector3 MoverOrigin, BBox YardBounds)> Cars { get; } = [];
		public Dictionary<int, GameObject> StaticPropToCar { get; } = [];
		public HashSet<string> ClaimedEntityGuids { get; } = new( StringComparer.OrdinalIgnoreCase );
		public Dictionary<string, GameObject> LinkedEntityGuidToParent { get; } = new( StringComparer.OrdinalIgnoreCase );
		public List<(GameObject Pivot, Vector3 Origin)> StationBinPivots { get; } = [];

		public bool TryGetCarForStaticProp( int propIndex, Vector3 origin, string modelName, out GameObject car, out bool isBvhCarProp )
		{
			if ( StaticPropToCar.TryGetValue( propIndex, out car ) )
			{
				isBvhCarProp = true;
				return true;
			}
			isBvhCarProp = false;
			if ( IsExcludedTrainYardStaticProp( modelName ) )
			{
				car = null;
				return false;
			}
			foreach ( var entry in Cars )
			{
				if ( entry.YardBounds.Contains( origin ) )
				{
					car = entry.Car;
					return true;
				}
			}
			car = null;
			return false;
		}

		public GameObject FindCarForEntityOrigin( Vector3 origin )
		{
			foreach ( var entry in Cars )
			{
				if ( entry.YardBounds.Grow( 24f ).Contains( origin ) )
					return entry.Car;
			}
			return null;
		}

		private static bool IsExcludedTrainYardStaticProp( string modelName )
		{
			if ( string.IsNullOrEmpty( modelName ) ) return true;
			return modelName.Contains( "train_track", StringComparison.OrdinalIgnoreCase )
				|| modelName.Contains( "station_interior_light", StringComparison.OrdinalIgnoreCase )
				|| modelName.Contains( "cafeteria_light", StringComparison.OrdinalIgnoreCase )
				|| modelName.Contains( "ceiling_vent", StringComparison.OrdinalIgnoreCase )
				|| modelName.Contains( "wire_ceiling_mounts", StringComparison.OrdinalIgnoreCase )
				|| modelName.Contains( "light_florescenet", StringComparison.OrdinalIgnoreCase );
		}
	}

	/// <summary>
	/// Detects and assembles the 6-car World's Edge moving train (<c>desertlands_train_mover_0..5</c>,
	/// closed <c>script_mover_train_node</c> loop with <c>perfect_circular_rotation</c>, car <c>train_brush</c>
	/// models/BVH collision/Type-9 props, Car 0 spotlight &amp; stop panel, and station elevator loot bins).
	/// </summary>
	private MovingTrainContext BuildMovingTrain( ApexBsp bsp, List<Dictionary<string, string>> entities, Model[] models,
		GameObject world, Func<Vector3, bool> keep )
	{
		var movers = entities
			.Where( e =>
			{
				var sn = e.GetValueOrDefault( "script_name" ) ?? "";
				return sn.StartsWith( "desertlands_train_mover_", StringComparison.OrdinalIgnoreCase )
					&& int.TryParse( sn.AsSpan( "desertlands_train_mover_".Length ), out _ );
			} )
			.OrderBy( e => int.Parse( e["script_name"].AsSpan( "desertlands_train_mover_".Length ), CultureInfo.InvariantCulture ) )
			.ToList();

		if ( movers.Count < 2 )
			return null;

		var trackNodes = entities
			.Where( e => string.Equals( e.GetValueOrDefault( "classname" ), "script_mover_train_node", StringComparison.OrdinalIgnoreCase )
				&& !string.Equals( e.GetValueOrDefault( "script_name" ), "loot_drone_path_node", StringComparison.OrdinalIgnoreCase ) )
			.ToList();
		if ( trackNodes.Count < 4 )
			return null;

		var byGuid = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } g )
				byGuid[g] = e;
		}

		// Start ordering the closed loop at Capitol City station (or first station node).
		var startNode = trackNodes.FirstOrDefault( n =>
				string.Equals( n.GetValueOrDefault( "script_name" ), "train_track_node_station", StringComparison.OrdinalIgnoreCase )
				&& string.Equals( n.GetValueOrDefault( "script_noteworthy" ), "capitol_city", StringComparison.OrdinalIgnoreCase ) )
			?? trackNodes.FirstOrDefault( n => string.Equals( n.GetValueOrDefault( "script_name" ), "train_track_node_station", StringComparison.OrdinalIgnoreCase ) )
			?? trackNodes[0];

		var orderedNodes = new List<Dictionary<string, string>>( trackNodes.Count );
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var cur = startNode;
		while ( cur is not null )
		{
			var g = cur.GetValueOrDefault( "link_guid" ) ?? "";
			if ( string.IsNullOrEmpty( g ) || !visited.Add( g ) )
				break;
			orderedNodes.Add( cur );
			var nextGuid = cur.GetValueOrDefault( "link_to_guid_0" );
			cur = !string.IsNullOrEmpty( nextGuid ) && byGuid.TryGetValue( nextGuid, out var nxt )
				&& string.Equals( nxt.GetValueOrDefault( "classname" ), "script_mover_train_node", StringComparison.OrdinalIgnoreCase )
				? nxt : null;
		}

		if ( orderedNodes.Count < 4 )
			return null;

		var trainRoot = new GameObject( true, "desertlands_train" ) { Parent = world, IsStatic = false };
		var controller = trainRoot.AddComponent<R5.ApexTrainController>();
		controller.CarSpacing = 832f;
		controller.MaxSpeed = 608f;
		controller.Acceleration = 16f;
		controller.StationWaitDuration = 22f;
		controller.LeaveWarningBuffer = 5f;
		controller.ManualStopDelay = 8f;
		controller.EmergencyStopDuration = 45f;

		foreach ( var node in orderedNodes )
		{
			controller.NodePositions.Add( ParseVector( node.GetValueOrDefault( "origin" ) ) );
			controller.NodeCircular.Add( node.GetValueOrDefault( "perfect_circular_rotation" ) == "1" );
			var isStation = string.Equals( node.GetValueOrDefault( "script_name" ), "train_track_node_station", StringComparison.OrdinalIgnoreCase );
			controller.NodeIsStation.Add( isStation );
			controller.NodeStationNames.Add( node.GetValueOrDefault( "script_noteworthy" ) ?? "" );
		}

		var ctx = new MovingTrainContext { Controller = controller };
		var modelsRaw = bsp.Lump( ApexBsp.Models );

		for ( var carIdx = 0; carIdx < movers.Count; carIdx++ )
		{
			var mover = movers[carIdx];
			var moverOrigin = ParseVector( mover.GetValueOrDefault( "origin" ) );
			var moverAng = ParseVector( mover.GetValueOrDefault( "angles" ) );
			if ( !keep( moverOrigin ) )
				continue;

			if ( mover.GetValueOrDefault( "link_guid" ) is { Length: > 0 } moverGuid )
				ctx.ClaimedEntityGuids.Add( moverGuid );

			var carGo = new GameObject( true, $"desertlands_train_car_{carIdx}" )
			{
				Parent = trainRoot,
				IsStatic = false,
				WorldPosition = moverOrigin,
				WorldRotation = new Angles( moverAng.x, moverAng.y, moverAng.z ).ToRotation(),
			};
			controller.Cars.Add( carGo );

			var carYardBounds = new BBox(
				moverOrigin + new Vector3( -420f, -152f, -65f ),
				moverOrigin + new Vector3( 420f, 160f, 260f ) );

			for ( var li = 0; li < 8; li++ )
			{
				var lg = mover.GetValueOrDefault( $"link_to_guid_{li}" );
				if ( string.IsNullOrEmpty( lg ) || !byGuid.TryGetValue( lg, out var linked ) )
					continue;

				var lClass = linked.GetValueOrDefault( "classname" ) ?? "";
				var lScript = linked.GetValueOrDefault( "script_name" ) ?? "";
				var lModel = linked.GetValueOrDefault( "model" ) ?? "";
				var lOrigin = ParseVector( linked.GetValueOrDefault( "origin" ) );

				if ( lClass is "func_brush" or "func_brush_lightweight" && lModel.StartsWith( '*' )
					&& int.TryParse( lModel.AsSpan( 1 ), out var subIdx ) && subIdx > 0 )
				{
					ctx.ClaimedEntityGuids.Add( lg );

					var brushGo = new GameObject( true, $"train_brush_{carIdx}" )
					{
						Parent = carGo,
						IsStatic = false,
						WorldPosition = lOrigin,
						WorldRotation = Rotation.Identity,
					};

					var visModel = subIdx < models.Length ? models[subIdx] : null;
					if ( visModel is not null )
					{
						var mr = brushGo.AddComponent<ModelRenderer>();
						mr.Model = visModel;
					}

					var colModel = BuildSubModelBvhCollisionAndPropIds( bsp, subIdx, out var carPropIds );
					foreach ( var pid in carPropIds )
						ctx.StaticPropToCar[pid] = carGo;

					if ( colModel is not null )
						brushGo.AddComponent<ModelCollider>().Model = colModel;
					else if ( visModel is not null )
						brushGo.AddComponent<ModelCollider>().Model = visModel;

					if ( (subIdx + 1) * 64 <= modelsRaw.Length )
					{
						var sp = modelsRaw.AsSpan( subIdx * 64, 64 );
						var bMin = RespawnBsp.ReadVector3( sp );
						var bMax = RespawnBsp.ReadVector3( sp[12..] );
						// Use exact car brush world bounds (clamped in Y to exclude adjacent staging-yard track beams at y=32485 / y=32864).
						var minWorld = lOrigin + bMin;
						var maxWorld = lOrigin + bMax;
						carYardBounds = new BBox(
							new Vector3( MathF.Min( carYardBounds.Mins.x, minWorld.x - 8f ), MathF.Max( moverOrigin.y - 154f, minWorld.y - 4f ), MathF.Min( carYardBounds.Mins.z, minWorld.z - 20f ) ),
							new Vector3( MathF.Max( carYardBounds.Maxs.x, maxWorld.x + 8f ), MathF.Min( moverOrigin.y + 166f, maxWorld.y + 4f ), MathF.Max( carYardBounds.Maxs.z, maxWorld.z + 24f ) ) );
					}
				}
				else if ( string.Equals( lScript, "train_stop_panel", StringComparison.OrdinalIgnoreCase ) )
				{
					ctx.LinkedEntityGuidToParent[lg] = carGo;
				}
				else if ( string.Equals( lScript, "train_particle_main_spotlight", StringComparison.OrdinalIgnoreCase ) )
				{
					var spotGo = new GameObject( true, "train_spotlight" )
					{
						Parent = carGo,
						IsStatic = false,
						WorldPosition = lOrigin,
						WorldRotation = Rotation.Identity,
					};
					var vfx = spotGo.AddComponent<R5.ApexVfxPlayer>();
					vfx.EffectName = "P_ar_loot_train_far";
					vfx.Loop = true;

					// Warm non-shadowed locomotive headlight pointing forward (+X) along the tracks.
					var headGo = new GameObject( true, "train_headlight" )
					{
						Parent = carGo,
						IsStatic = false,
						WorldPosition = moverOrigin + new Vector3( 390f, 0f, 88f ),
						WorldRotation = Rotation.FromPitch( 10f ),
					};
					var sl = headGo.AddComponent<SpotLight>();
					sl.LightColor = new Color( 1.0f, 0.90f, 0.72f ) * 4.5f;
					sl.Radius = 1800f;
					sl.ConeInner = 20f;
					sl.ConeOuter = 44f;
					sl.Shadows = false;
				}
			}

			ctx.Cars.Add( (carGo, moverOrigin, carYardBounds) );
		}

		// Wire train station elevator loot bins (train_track_helper_station -> train_station_bin_mover).
		foreach ( var helper in entities )
		{
			if ( !string.Equals( helper.GetValueOrDefault( "script_name" ), "train_track_helper_station", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var stationName = "";
			var binMovers = new List<Dictionary<string, string>>();
			for ( var li = 0; li < 8; li++ )
			{
				var lg = helper.GetValueOrDefault( $"link_to_guid_{li}" );
				if ( string.IsNullOrEmpty( lg ) || !byGuid.TryGetValue( lg, out var linked ) )
					continue;
				var lsn = linked.GetValueOrDefault( "script_name" ) ?? "";
				if ( string.Equals( lsn, "train_track_node_station", StringComparison.OrdinalIgnoreCase ) )
					stationName = linked.GetValueOrDefault( "script_noteworthy" ) ?? stationName;
				else if ( string.Equals( lsn, "train_station_bin_mover", StringComparison.OrdinalIgnoreCase ) )
					binMovers.Add( linked );
			}

			if ( string.IsNullOrEmpty( stationName ) || binMovers.Count == 0 )
				continue;

			foreach ( var bm in binMovers )
			{
				var bmOrigin = ParseVector( bm.GetValueOrDefault( "origin" ) );
				if ( !keep( bmOrigin ) ) continue;
				if ( bm.GetValueOrDefault( "link_guid" ) is { Length: > 0 } bmGuid )
					ctx.ClaimedEntityGuids.Add( bmGuid );

				var binPivot = new GameObject( true, $"station_bin_{stationName}_{ctx.StationBinPivots.Count}" )
				{
					Parent = world,
					IsStatic = false,
					WorldPosition = bmOrigin,
					WorldRotation = Rotation.Identity,
				};
				var binComp = binPivot.AddComponent<R5.ApexTrainStationBin>();
				binComp.StationName = stationName;
				binComp.StartOrigin = bmOrigin;
				binComp.RiseHeight = 82f;

				for ( var bi = 0; bi < 4; bi++ )
				{
					var blg = bm.GetValueOrDefault( $"link_to_guid_{bi}" );
					if ( string.IsNullOrEmpty( blg ) || !byGuid.TryGetValue( blg, out var bl ) )
						continue;
					if ( bl.GetValueOrDefault( "classname" ) is "func_brush" or "func_brush_lightweight" )
						ctx.LinkedEntityGuidToParent[blg] = binPivot;
				}
				ctx.StationBinPivots.Add( (binPivot, bmOrigin) );
			}
		}

		Log.Info( $"Apex Legends {mapName}: assembled moving train ({ctx.Cars.Count} cars, {orderedNodes.Count} track nodes, {ctx.StaticPropToCar.Count} BVH car props, {ctx.StationBinPivots.Count} station bins)" );
		return ctx;
	}

	private sealed class SupplyShipContext
	{
		public List<(GameObject Ship, Vector3 MoverOrigin, BBox StagingBounds)> Ships { get; } = [];
		public Dictionary<int, GameObject> StaticPropToShip { get; } = [];
		public HashSet<string> ClaimedEntityGuids { get; } = new( StringComparer.OrdinalIgnoreCase );
		public HashSet<string> ClaimedInstanceNames { get; } = new( StringComparer.OrdinalIgnoreCase );

		public bool TryGetShipForStaticProp( int propIndex, Vector3 origin, out GameObject ship, out bool isBvhShipProp )
		{
			if ( StaticPropToShip.TryGetValue( propIndex, out ship ) )
			{
				isBvhShipProp = true;
				return true;
			}
			isBvhShipProp = false;
			GameObject best = null;
			var bestDistSq = float.MaxValue;
			foreach ( var entry in Ships )
			{
				if ( !entry.StagingBounds.Contains( origin ) ) continue;
				var dsq = (origin - entry.MoverOrigin).LengthSquared;
				if ( dsq < bestDistSq )
				{
					bestDistSq = dsq;
					best = entry.Ship;
				}
			}
			ship = best;
			return best is not null;
		}
	}

	/// <summary>
	/// Assembles authentic Apex Legends flying Supply Ships (Hovertanks) on maps that author real
	/// <c>_hover_tank_mover</c> + <c>info_hover_tank_node</c> entities (e.g. Kings Canyon &amp; World's Edge Holiday),
	/// including linked interior/deck brushes, embedded interior static props, skinned thruster chassis,
	/// aerial/landing routes, and real boarding zipline ground anchors. Maps without <c>info_hover_tank_node</c>
	/// do not spawn supply ships.
	/// </summary>
	private SupplyShipContext BuildSupplyShips( ApexAssets assets, ApexBsp bsp, List<Dictionary<string, string>> entities,
		Model[] models, GameObject world, Func<Vector3, bool> keep, BBox? worldBounds )
	{
		_ = worldBounds;
		var ctx = new SupplyShipContext();
		var hasHoverTankNodes = entities.Any( e => string.Equals( e.GetValueOrDefault( "editorclass" ), "info_hover_tank_node", StringComparison.OrdinalIgnoreCase ) );
		if ( !hasHoverTankNodes )
			return ctx;

		var byGuid = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } g )
				byGuid[g] = e;
		}

		var movers = entities
			.Where( e => string.Equals( e.GetValueOrDefault( "script_name" ), "_hover_tank_mover", StringComparison.OrdinalIgnoreCase ) )
			.ToList();

		if ( movers.Count > 0 )
		{
			// Collect real info_hover_tank_node cruise -> landing pad -> ground zipline anchor sets (Kings Canyon)
			var landingSites = new List<(Vector3 CruisePos, float Yaw, float LandingZ, List<Vector3> ZipGrounds)>();
			foreach ( var e in entities )
			{
				if ( !string.Equals( e.GetValueOrDefault( "editorclass" ), "info_hover_tank_node", StringComparison.OrdinalIgnoreCase ) )
					continue;
				if ( !string.Equals( e.GetValueOrDefault( "script_name" ), "hovertank_end_node", StringComparison.OrdinalIgnoreCase ) )
					continue;
				var cruisePos = ParseVector( e.GetValueOrDefault( "origin" ) );
				if ( !keep( cruisePos ) ) continue;
				var yaw = ParseVector( e.GetValueOrDefault( "angles" ) ).y;
				var landingZ = float.NaN;
				var zipGrounds = new List<Vector3>();
				var lg0 = e.GetValueOrDefault( "link_to_guid_0" );
				if ( !string.IsNullOrEmpty( lg0 ) && byGuid.TryGetValue( lg0, out var lowNode ) )
				{
					var lowPos = ParseVector( lowNode.GetValueOrDefault( "origin" ) );
					if ( lowPos.z < cruisePos.z - 200f )
						landingZ = lowPos.z;
					for ( var zi = 0; zi < 6; zi++ )
					{
						var zlg = lowNode.GetValueOrDefault( $"link_to_guid_{zi}" );
						if ( string.IsNullOrEmpty( zlg ) || !byGuid.TryGetValue( zlg, out var zTarget ) )
							continue;
						var zp = ParseVector( zTarget.GetValueOrDefault( "origin" ) );
						if ( zp.LengthSquared > 1f )
							zipGrounds.Add( zp );
					}
				}
				landingSites.Add( (cruisePos, yaw, landingZ, zipGrounds) );
			}

			// Sort landing sites clockwise around their centroid so ships fly clean scenic loops
			if ( landingSites.Count >= 2 )
			{
				var center = Vector3.Zero;
				foreach ( var s in landingSites ) center += s.CruisePos;
				center /= landingSites.Count;
				landingSites.Sort( ( a, b ) =>
				{
					var aa = MathF.Atan2( a.CruisePos.y - center.y, a.CruisePos.x - center.x );
					var ba = MathF.Atan2( b.CruisePos.y - center.y, b.CruisePos.x - center.x );
					return aa.CompareTo( ba );
				} );
			}

			// Also collect grouped station patrol routes (World's Edge Holiday: blue_group / red_group hovertank_station nodes)
			var groupRoutes = new Dictionary<string, List<(Vector3 Pos, float Yaw, bool IsStation)>>( StringComparer.OrdinalIgnoreCase );
			if ( landingSites.Count < 2 )
			{
				foreach ( var e in entities )
				{
					if ( !string.Equals( e.GetValueOrDefault( "editorclass" ), "info_hover_tank_node", StringComparison.OrdinalIgnoreCase ) )
						continue;
					var grp = e.GetValueOrDefault( "script_group" );
					if ( string.IsNullOrEmpty( grp ) )
						grp = "default_group";
					var p = ParseVector( e.GetValueOrDefault( "origin" ) );
					if ( !keep( p ) ) continue;
					var yaw = ParseVector( e.GetValueOrDefault( "angles" ) ).y;
					var isStation = string.Equals( e.GetValueOrDefault( "script_name" ), "hovertank_station", StringComparison.OrdinalIgnoreCase );
					if ( !groupRoutes.TryGetValue( grp, out var list ) )
						groupRoutes[grp] = list = [];
					list.Add( (p, yaw, isStation) );
				}
				foreach ( var list in groupRoutes.Values )
				{
					if ( list.Count < 2 ) continue;
					var c = Vector3.Zero;
					foreach ( var item in list ) c += item.Pos;
					c /= list.Count;
					list.Sort( ( a, b ) => MathF.Atan2( a.Pos.y - c.y, a.Pos.x - c.x ).CompareTo( MathF.Atan2( b.Pos.y - c.y, b.Pos.x - c.x ) ) );
				}
			}
			var orderedGroupRoutes = groupRoutes.Values.Where( l => l.Count >= 3 ).ToList();

			var spawnedShips = 0;
			for ( var si = 0; si < movers.Count; si++ )
			{
				var mover = movers[si];
				var moverOrigin = ParseVector( mover.GetValueOrDefault( "origin" ) );
				var moverAng = ParseVector( mover.GetValueOrDefault( "angles" ) );
				var moverRot = new Angles( moverAng.x, moverAng.y, moverAng.z ).ToRotation();

				if ( mover.GetValueOrDefault( "link_guid" ) is { Length: > 0 } mg )
					ctx.ClaimedEntityGuids.Add( mg );

				var instanceName = mover.GetValueOrDefault( "instance_name" ) ?? "";
				if ( !string.IsNullOrEmpty( instanceName ) )
					ctx.ClaimedInstanceNames.Add( instanceName );

				var shipName = !string.IsNullOrEmpty( instanceName ) ? instanceName : $"supply_ship_{si + 1}";
				var shipRoot = new GameObject( true, shipName )
				{
					Parent = world,
					IsStatic = false,
					WorldPosition = moverOrigin,
					WorldRotation = moverRot,
				};

				// Load the animated thruster chassis with skinning enabled so ENGINE_LF/LB/RF/RB,
				// ZIPLINE_L/R/B attachments and thruster nacelle strafe poses work natively!
				var shipModelPath = mover.GetValueOrDefault( "model" ) ?? "mdl/vehicle/hovership/hovership_platform_mp.rmdl";
				var (shipModel, shipHasPhys) = LoadPropModel( assets, shipModelPath, allowSkinning: true );
				if ( shipModel is null && !shipModelPath.Equals( "mdl/vehicle/hovership/hovership_platform_mp.rmdl", StringComparison.OrdinalIgnoreCase ) )
					(shipModel, shipHasPhys) = LoadPropModel( assets, "mdl/vehicle/hovership/hovership_platform_mp.rmdl", allowSkinning: true );

				if ( shipModel is not null )
				{
					var smr = shipRoot.AddComponent<SkinnedModelRenderer>();
					smr.Model = shipModel;
					smr.UseAnimGraph = false;
					// Do NOT attach a dynamic convex ModelCollider to the skinned thruster chassis (hovership_platform_mp):
					// its 12 convex hulls seal the hollow interior cargo bay & decks! Walkable collision comes cleanly from
					// the exact concave _hover_tank_interior BSP BVH mesh (or ship_body_static concave mesh fallback).
					_ = shipHasPhys;
				}
				else
				{
					var mr = shipRoot.AddComponent<SkinnedModelRenderer>();
					mr.UseAnimGraph = false;
					var mm = shipRoot.AddComponent<MountedModel>();
					mm.MountName = Host.Ident;
					mm.ModelPath = "mdl/vehicle/hovership/hovership_platform_mp.rmdl";
					mm.Renderer = mr;
				}

				// Gather ALL linked entities (link_to_guid_*) PLUS any unlinked brush/prop sharing the same instance_name
				// (e.g. _hover_tank_turret_clip is linked by instance_name rather than link_to_guid).
				var shipLinked = new List<Dictionary<string, string>>();
				var seenShipEnts = new HashSet<Dictionary<string, string>>( ReferenceEqualityComparer.Instance );
				for ( var li = 0; li < 48; li++ )
				{
					var lg = mover.GetValueOrDefault( $"link_to_guid_{li}" );
					if ( string.IsNullOrEmpty( lg ) || !byGuid.TryGetValue( lg, out var linked ) )
						continue;
					ctx.ClaimedEntityGuids.Add( lg );
					if ( seenShipEnts.Add( linked ) )
						shipLinked.Add( linked );
				}
				if ( !string.IsNullOrEmpty( instanceName ) )
				{
					foreach ( var e in entities )
					{
						if ( e == mover || !string.Equals( e.GetValueOrDefault( "instance_name" ), instanceName, StringComparison.OrdinalIgnoreCase ) )
							continue;
						var ec = e.GetValueOrDefault( "classname" ) ?? "";
						if ( ec is "func_brush" or "func_brush_lightweight" or "prop_dynamic" or "prop_dynamic_lightweight" or "prop_loot_bin" )
						{
							if ( e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } elg )
								ctx.ClaimedEntityGuids.Add( elg );
							if ( seenShipEnts.Add( e ) )
								shipLinked.Add( e );
						}
					}
				}

				var hasInteriorBrushVisual = false;
				var stagingMin = moverOrigin - new Vector3( 920f, 920f, 380f );
				var stagingMax = moverOrigin + new Vector3( 920f, 920f, 280f );

				for ( var li = 0; li < shipLinked.Count; li++ )
				{
					var linked = shipLinked[li];
					var lClass = linked.GetValueOrDefault( "classname" ) ?? "";
					var lModel = linked.GetValueOrDefault( "model" ) ?? "";
					var lOrigin = ParseVector( linked.GetValueOrDefault( "origin" ) );
					var lAng = ParseVector( linked.GetValueOrDefault( "angles" ) );

					if ( lClass is "func_brush" or "func_brush_lightweight" && lModel.StartsWith( '*' )
						&& int.TryParse( lModel.AsSpan( 1 ), out var subIdx ) && subIdx > 0 )
					{
						var brushGo = new GameObject( true, linked.GetValueOrDefault( "script_name" ) ?? $"ship_brush_{li}" )
						{
							IsStatic = false,
							WorldPosition = lOrigin,
							WorldRotation = Rotation.Identity,
						};
						brushGo.SetParent( shipRoot, keepWorldPosition: true );

						var visModel = subIdx < models.Length ? models[subIdx] : null;
						if ( visModel is not null )
						{
							brushGo.AddComponent<ModelRenderer>().Model = visModel;
							if ( string.Equals( linked.GetValueOrDefault( "script_name" ), "_hover_tank_interior", StringComparison.OrdinalIgnoreCase ) )
								hasInteriorBrushVisual = true;
						}

						var colModel = BuildSubModelBvhCollisionAndPropIds( bsp, subIdx, out var shipPropIds );
						foreach ( var pid in shipPropIds )
							ctx.StaticPropToShip[pid] = shipRoot;

						var linkedScript = linked.GetValueOrDefault( "script_name" ) ?? "";
						var isClipBrush = linkedScript.Contains( "turret_clip", StringComparison.OrdinalIgnoreCase )
							|| linkedScript.EndsWith( "_clip", StringComparison.OrdinalIgnoreCase );
						if ( !isClipBrush )
						{
							if ( colModel is not null )
								brushGo.AddComponent<ModelCollider>().Model = colModel;
							else if ( visModel is not null )
								brushGo.AddComponent<ModelCollider>().Model = visModel;
						}
					}
					else if ( lClass is "prop_dynamic" or "prop_dynamic_lightweight" or "prop_loot_bin"
						&& !string.IsNullOrEmpty( lModel ) && !lModel.Contains( "editor_ref", StringComparison.OrdinalIgnoreCase )
						&& !lModel.StartsWith( '*' ) )
					{
						var (pm, pPhys) = LoadPropModel( assets, lModel );
						if ( pm is not null )
						{
							var propGo = new GameObject( true, linked.GetValueOrDefault( "script_name" ) ?? $"ship_prop_{li}" )
							{
								IsStatic = false,
								WorldPosition = lOrigin,
								WorldRotation = new Angles( lAng.x, lAng.y, lAng.z ).ToRotation(),
							};
							propGo.SetParent( shipRoot, keepWorldPosition: true );
							propGo.AddComponent<ModelRenderer>().Model = pm;
							if ( pPhys && linked.GetValueOrDefault( "solid" ) != "0" )
								propGo.AddComponent<ModelCollider>().Model = pm;
						}
					}
				}

				// Safety fallback: if this map's _hover_tank_interior brush produced no visual model, attach the complete static body hull
				if ( !hasInteriorBrushVisual )
					AttachStaticShipBody( assets, shipRoot );

				// Register ship's underground staging volume so all 40+ interior static props (consoles, screens, ladders,
				// crates, grates, generators) sitting around moverOrigin are parented onto the moving ship!
				ctx.Ships.Add( (shipRoot, moverOrigin, new BBox( stagingMin, stagingMax )) );

				if ( landingSites.Count >= 2 )
				{
					var ctrl = shipRoot.AddComponent<R5.ApexSupplyShipController>();
					ctrl.CruiseSpeed = 380f;
					ctrl.ApproachSpeed = 520f;
					ctrl.VerticalSpeed = 165f;
					ctrl.DockDuration = 28f;

					// Distribute sites evenly between HoverTank_1 and HoverTank_2 so both fly distinct scenic routes
					var offset = (si * landingSites.Count) / Math.Max( 1, movers.Count );
					var step = Math.Max( 1, landingSites.Count / 6 );
					for ( var k = 0; k < landingSites.Count; k += step )
					{
						var site = landingSites[(k + offset) % landingSites.Count];
						ctrl.Waypoints.Add( site.CruisePos );
						ctrl.WaypointYaws.Add( site.Yaw );
						ctrl.LandingHeights.Add( site.LandingZ );
						ctrl.WaypointZiplineAnchors.Add( site.ZipGrounds );
					}
					if ( ctrl.Waypoints.Count < 2 )
					{
						foreach ( var site in landingSites )
						{
							ctrl.Waypoints.Add( site.CruisePos );
							ctrl.WaypointYaws.Add( site.Yaw );
							ctrl.LandingHeights.Add( site.LandingZ );
							ctrl.WaypointZiplineAnchors.Add( site.ZipGrounds );
						}
					}
					spawnedShips++;
				}
				else if ( orderedGroupRoutes.Count > 0 )
				{
					var route = orderedGroupRoutes[si % orderedGroupRoutes.Count];
					var ctrl = shipRoot.AddComponent<R5.ApexSupplyShipController>();
					ctrl.CruiseSpeed = 380f;
					ctrl.ApproachSpeed = 520f;
					ctrl.VerticalSpeed = 165f;
					ctrl.DockDuration = 24f;
					ctrl.AutoClearTerrain = true;
					for ( var k = 0; k < route.Count; k++ )
					{
						var wp = route[k];
						var next = route[(k + 1) % route.Count];
						var dirYaw = MathF.Atan2( next.Pos.y - wp.Pos.y, next.Pos.x - wp.Pos.x ) * (180f / MathF.PI);
						ctrl.Waypoints.Add( wp.Pos );
						ctrl.WaypointYaws.Add( dirYaw );
						// Station nodes descend gently toward the POI for boarding; transit nodes fly through smoothly
						ctrl.LandingHeights.Add( wp.IsStation ? wp.Pos.z - 1450f : float.NaN );
						ctrl.WaypointZiplineAnchors.Add( [] );
					}
					spawnedShips++;
				}
			}

			if ( spawnedShips > 0 )
				Log.Info( $"Apex Legends {mapName}: assembled {spawnedShips} flying Supply Ships ({landingSites.Count} KC landing nodes, {orderedGroupRoutes.Count} group routes, {ctx.ClaimedEntityGuids.Count} linked ents, {ctx.StaticPropToShip.Count} unique BVH interior props)" );
		}

		return ctx;
	}

	/// <summary>
	/// Attaches the complete solid <c>hovership_platform_mp_body_static.rmdl</c> hull &amp; interior mesh + collider
	/// to a Supply Ship root when the map's BSP does not supply a <c>_hover_tank_interior</c> brush submodel.
	/// </summary>
	private void AttachStaticShipBody( ApexAssets assets, GameObject shipRoot )
	{
		const string BodyPath = "mdl/vehicle/hovership/hovership_platform_mp_body_static.rmdl";
		var (bodyModel, bodyHasPhys) = LoadPropModel( assets, BodyPath, allowSkinning: false );
		if ( bodyModel is null )
		{
			// Fallback solid walkable deck if body model failed to load
			var deckCol = shipRoot.AddComponent<BoxCollider>();
			deckCol.Center = new Vector3( 0f, 0f, 16f );
			deckCol.Scale = new Vector3( 1040f, 420f, 96f );
			return;
		}

		var bodyGo = new GameObject( true, "ship_body_static" )
		{
			Parent = shipRoot,
			IsStatic = false,
			LocalPosition = Vector3.Zero,
			LocalRotation = Rotation.Identity,
		};
		bodyGo.AddComponent<ModelRenderer>().Model = bodyModel;
		// Always add real mesh/physics collision so players can walk seamlessly through the lower cargo bay,
		// climb the stairs, and stand on the upper deck with zero invisible box blockers.
		bodyGo.AddComponent<ModelCollider>().Model = bodyModel;
		_ = bodyHasPhys;
	}

	/// <summary>
	/// Spawns interactive Apex Legends map gameplay systems from real <c>.ent</c> script/trigger entities:
	/// Tridents (<c>player_vehicle</c>/<c>hover_vehicle</c>), Phase Runner &amp; Singh Labs Warp Portals
	/// (<c>trigger_warp_gate</c> + <c>info_warp_gate_path_node</c>), Gravity Cannons (<c>script_gravity_cannon</c>),
	/// Skydive Launchers (<c>script_skydive_launcher</c>), Map Flyers (<c>script_survival_flyer_with_corpse</c>),
	/// and Prowler Dens (<c>prowler_spawn_ref</c> / <c>hopscotch_monster_spawn</c>).
	/// </summary>
	private static bool IsSaneVolumeBox( BBox b )
	{
		var s = b.Size;
		return float.IsFinite( b.Mins.x ) && float.IsFinite( b.Mins.y ) && float.IsFinite( b.Mins.z )
			&& float.IsFinite( b.Maxs.x ) && float.IsFinite( b.Maxs.y ) && float.IsFinite( b.Maxs.z )
			&& s.x > 1f && s.y > 1f && s.z > 1f
			&& s.x < 80000f && s.y < 80000f && s.z < 80000f;
	}

	/// <summary>
	/// Resolves exact local-space trigger/volume hulls for Apex v52/v54 brush entities: prefers <c>*coll0..N</c>
	/// convex hulls FIRST (since invisible trigger BSP <c>ModelEntry</c> bounds are often uninitialized <c>±FLT_MAX</c>),
	/// falling back to <c>*trigger_bounds_mins/maxs</c> and finite <c>Lump 0x0E</c> bounds.
	/// </summary>
	private static bool TryResolveVolumeHulls( Dictionary<string, string> ent, ApexBsp.ModelEntry[] bspModels, out BBox[] hulls, out BBox unionBounds )
	{
		if ( TryParseTriggerCollHulls( ent, out var collHulls ) && collHulls.Length > 0 )
		{
			var sane = new List<BBox>( collHulls.Length );
			for ( var i = 0; i < collHulls.Length; i++ )
				if ( IsSaneVolumeBox( collHulls[i] ) ) sane.Add( collHulls[i] );
			if ( sane.Count > 0 )
			{
				var u = sane[0];
				for ( var i = 1; i < sane.Count; i++ )
					u = new BBox( Vector3.Min( u.Mins, sane[i].Mins ), Vector3.Max( u.Maxs, sane[i].Maxs ) );
				hulls = sane.ToArray();
				unionBounds = u;
				return true;
			}
		}

		var minsStr = ent.GetValueOrDefault( "*trigger_bounds_mins" ) ?? ent.GetValueOrDefault( "mins" );
		var maxsStr = ent.GetValueOrDefault( "*trigger_bounds_maxs" ) ?? ent.GetValueOrDefault( "maxs" );
		if ( !string.IsNullOrEmpty( minsStr ) && !string.IsNullOrEmpty( maxsStr ) )
		{
			var b = new BBox( ParseVector( minsStr ), ParseVector( maxsStr ) );
			if ( IsSaneVolumeBox( b ) )
			{
				hulls = [b];
				unionBounds = b;
				return true;
			}
		}

		var mdl = ent.GetValueOrDefault( "model" ) ?? "";
		if ( mdl.StartsWith( '*' ) && int.TryParse( mdl.AsSpan( 1 ), out var mi ) && mi > 0 && mi < bspModels.Length )
		{
			var b = new BBox( bspModels[mi].Mins, bspModels[mi].Maxs );
			if ( IsSaneVolumeBox( b ) )
			{
				hulls = [b];
				unionBounds = b;
				return true;
			}
		}

		hulls = [];
		unionBounds = default;
		return false;
	}

	private void BuildMapGameplayEntities( ApexAssets assets, ApexBsp bsp, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var gameplayRoot = new GameObject( true, "apex_gameplay" ) { Parent = world };
		var bspModels = bsp.Lump<ApexBsp.ModelEntry>( ApexBsp.Models );
		var byGuid = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "link_guid" ) is { Length: > 0 } g )
				byGuid[g] = e;
		}

		var tridentCount = 0;
		var portalCount = 0;
		var gravCannonCount = 0;
		var launcherCount = 0;
		var flyerCount = 0;
		var prowlerDenCount = 0;
		var spaceElevCount = 0;
		var updraftCount = 0;
		var hazardCount = 0;
		var targetCount = 0;
		var isFiringRange = mapName.Contains( "canyonlands_staging", StringComparison.OrdinalIgnoreCase );
		Model reactiveTargetModel = null;
		List<Vector3> targetStandPositions = null;
		if ( isFiringRange )
		{
			reactiveTargetModel = LoadPropModel( assets, "mdl/canyonlands/firing_range_mu1_targets_01.rmdl" ).Model
				?? LoadPropModel( assets, "mdl/barriers/shooting_range_target_02.rmdl" ).Model;
			targetStandPositions = [];
			var (spNames, spList, _) = bsp.StaticProps();
			for ( var sp = 0; sp < spList.Length; sp++ )
			{
				var mi = spList[sp].Model;
				if ( mi < spNames.Length && spNames[mi].Contains( "firing_range_mu1_targets_01_stand", StringComparison.OrdinalIgnoreCase ) )
					targetStandPositions.Add( spList[sp].Origin );
			}
		}
		var flyerPositions = new List<Vector3>();
		var prowlerDenPositions = new List<Vector3>();

		foreach ( var e in entities )
		{
			var cls = e.GetValueOrDefault( "classname" ) ?? "";
			var ec = e.GetValueOrDefault( "editorclass" ) ?? "";
			var sn = e.GetValueOrDefault( "script_name" ) ?? "";
			var origin = ParseVector( e.GetValueOrDefault( "origin" ) );
			if ( !keep( origin ) )
				continue;

			// 1. Tridents (Olympus / Storm Point)
			if ( cls.Equals( "player_vehicle", StringComparison.OrdinalIgnoreCase )
				|| ec.Equals( "hover_vehicle", StringComparison.OrdinalIgnoreCase ) )
			{
				var a = ParseVector( e.GetValueOrDefault( "angles" ) );
				var go = new GameObject( true, $"apex_trident_{tridentCount}" )
				{
					Parent = gameplayRoot,
					IsStatic = false,
					WorldPosition = origin + Vector3.Up * 12f,
					WorldRotation = new Angles( a.x, a.y, a.z ).ToRotation(),
				};
				var skinned = go.AddComponent<SkinnedModelRenderer>();
				skinned.UseAnimGraph = false;
				var mounted = go.AddComponent<MountedModel>();
				mounted.MountName = Host.Ident;
				mounted.ModelPath = "mdl/vehicle/olympus_hovercraft/olympus_hovercraft_trident.rmdl";
				mounted.Renderer = skinned;

				var col = go.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 0f, 34f );
				col.Scale = new Vector3( 156f, 108f, 52f );
				go.AddComponent<R5.ApexTridentVehicle>();
				tridentCount++;
				continue;
			}

			// 2. Phase Runner (Olympus) & Singh Labs (Kings Canyon) Warp Portals
			if ( ec.Equals( "trigger_warp_gate", StringComparison.OrdinalIgnoreCase ) )
			{
				(List<Vector3> Nodes, List<bool> Flashes, Dictionary<string, string> Dest) TraceGateChain( Dictionary<string, string> gate )
				{
					var nodes = new List<Vector3>();
					var flashes = new List<bool>();
					Dictionary<string, string> dest = null;
					Dictionary<string, string> startNode = null;
					var selfG = gate.GetValueOrDefault( "link_guid" ) ?? "";

					for ( var li = 0; li < 6; li++ )
					{
						var lg = gate.GetValueOrDefault( $"link_to_guid_{li}" );
						if ( string.IsNullOrEmpty( lg ) || !byGuid.TryGetValue( lg, out var target ) )
							continue;
						var tec = target.GetValueOrDefault( "editorclass" ) ?? "";
						if ( tec.Equals( "trigger_warp_gate", StringComparison.OrdinalIgnoreCase ) )
						{
							dest ??= target;
						}
						else if ( tec.Equals( "info_warp_gate_path_node", StringComparison.OrdinalIgnoreCase ) )
						{
							var nextLg = target.GetValueOrDefault( "link_to_guid_0" );
							if ( !string.IsNullOrEmpty( nextLg ) && byGuid.ContainsKey( nextLg ) )
								startNode ??= target;
						}
					}

					var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
					if ( !string.IsNullOrEmpty( selfG ) ) visited.Add( selfG );

					var cur = startNode;
					while ( cur is not null )
					{
						var cg = cur.GetValueOrDefault( "link_guid" ) ?? "";
						if ( !string.IsNullOrEmpty( cg ) && !visited.Add( cg ) )
							break;
						var cec = cur.GetValueOrDefault( "editorclass" ) ?? "";
						if ( cec.Equals( "trigger_warp_gate", StringComparison.OrdinalIgnoreCase ) )
						{
							if ( !string.Equals( cg, selfG, StringComparison.OrdinalIgnoreCase ) )
								dest ??= cur;
							break;
						}
						nodes.Add( ParseVector( cur.GetValueOrDefault( "origin" ) ) );
						flashes.Add( cur.GetValueOrDefault( "screen_flash_on_node" ) == "1" );

						var nextGuid = cur.GetValueOrDefault( "link_to_guid_0" );
						cur = !string.IsNullOrEmpty( nextGuid ) && byGuid.TryGetValue( nextGuid, out var nxt ) ? nxt : null;
					}
					return (nodes, flashes, dest);
				}

				var (pathNodes, flashNodes, destGate) = TraceGateChain( e );

				// Skip exit-only duplicate gates stacked right on top of another active gate (e.g. Olympus trig_warpgate_outside_01
				// sits 28u from trig_warpgate_01 with 0 own path nodes and serves only as the exit anchor for trig_warpgate_outside_00!).
				if ( pathNodes.Count == 0 )
				{
					var hasSiblingGate = false;
					foreach ( var other in entities )
					{
						if ( ReferenceEquals( other, e ) ) continue;
						if ( !string.Equals( other.GetValueOrDefault( "editorclass" ), "trigger_warp_gate", StringComparison.OrdinalIgnoreCase ) ) continue;
						var otherOrig = ParseVector( other.GetValueOrDefault( "origin" ) );
						if ( Vector3.DistanceBetween( origin, otherOrig ) < 96f )
						{
							hasSiblingGate = true;
							break;
						}
					}
					if ( hasSiblingGate )
						continue;
				}

				// Olympus bidirectional Phase Runner tunnels store the underground Z=-27747 spline on ONE gate of the pair
				// (e.g. 03->02 and 01->00); the return gate (02->03, 00->01) has 0-1 nodes and rides destGate's tunnel in reverse!
				if ( destGate is not null )
				{
					var (destNodes, destFlashes, _) = TraceGateChain( destGate );
					if ( pathNodes.Count <= 1 && destNodes.Count >= 2 )
					{
						for ( var di = destNodes.Count - 1; di >= 0; di-- )
						{
							pathNodes.Add( destNodes[di] );
							flashNodes.Add( destFlashes[di] );
						}
					}
					else if ( pathNodes.Count >= 2 && destNodes.Count == 1 )
					{
						// Append destination's matching underground tunnel cap node (e.g. 03->02 cap at Z=-27747)
						if ( MathF.Abs( destNodes[0].z - pathNodes[^1].z ) < 2500f )
						{
							pathNodes.Add( destNodes[0] );
							flashNodes.Add( destFlashes[0] );
						}
					}
				}

				// Resolve exit node: prefer leaf info_warp_gate_path_node linked to destGate (exact exit position + outward yaw!)
				Vector3 exitPos = default;
				Angles exitAng = default;
				var hasExit = false;

				if ( destGate is not null )
				{
					for ( var li = 0; li < 6; li++ )
					{
						var dlg = destGate.GetValueOrDefault( $"link_to_guid_{li}" );
						if ( string.IsNullOrEmpty( dlg ) || !byGuid.TryGetValue( dlg, out var dTarget ) )
							continue;
						if ( !string.Equals( dTarget.GetValueOrDefault( "editorclass" ), "info_warp_gate_path_node", StringComparison.OrdinalIgnoreCase ) )
							continue;
						if ( string.IsNullOrEmpty( dTarget.GetValueOrDefault( "link_to_guid_0" ) ) )
						{
							exitPos = ParseVector( dTarget.GetValueOrDefault( "origin" ) );
							var ea = ParseVector( dTarget.GetValueOrDefault( "angles" ) );
							exitAng = new Angles( 0f, ea.y, 0f );
							hasExit = true;
							break;
						}
					}
					if ( !hasExit )
					{
						exitPos = ParseVector( destGate.GetValueOrDefault( "origin" ) );
						var ea = ParseVector( destGate.GetValueOrDefault( "angles" ) );
						exitAng = new Angles( 0f, ea.y, 0f );
						hasExit = true;
					}
				}
				else if ( pathNodes.Count > 0 )
				{
					exitPos = pathNodes[^1];
					hasExit = true;
				}

				if ( hasExit && (pathNodes.Count > 0 || (exitPos - origin).LengthSquared > 256f * 256f) )
				{
					var go = new GameObject( true, e.GetValueOrDefault( "targetname" ) ?? $"warp_portal_{portalCount}" )
					{
						Parent = gameplayRoot,
						IsStatic = false,
						WorldPosition = origin,
					};
					var portal = go.AddComponent<R5.ApexWarpPortal>();
					portal.GateName = e.GetValueOrDefault( "targetname" ) ?? $"portal_{portalCount}";
					portal.PathNodes = pathNodes;
					portal.FlashNodes = flashNodes;
					portal.ExitPosition = exitPos;
					portal.ExitAngles = exitAng;
					portal.TravelSpeed = MathF.Max( 1200f, ParseFloat( e.GetValueOrDefault( "warp_travel_speed" ), 3500f ) );
					portal.TeleportToFirstNode = e.GetValueOrDefault( "should_teleport_to_first_node" ) == "1"
						|| (pathNodes.Count > 0 && Vector3.DistanceBetween( origin, pathNodes[0] ) > 4000f);
					portal.TriggerRadius = 112f;
					portal.IsSkyExit = exitPos.z - origin.z > 4500f;
					portalCount++;
				}
				continue;
			}

			// 3. Storm Point Gravity Cannons
			if ( ec.Equals( "script_gravity_cannon", StringComparison.OrdinalIgnoreCase ) )
			{
				var landingStr = e.GetValueOrDefault( "landing_location" );
				if ( !string.IsNullOrEmpty( landingStr ) )
				{
					var landingLoc = ParseVector( landingStr );
					if ( (landingLoc - origin).LengthSquared > 200f * 200f )
					{
						var a = ParseVector( e.GetValueOrDefault( "angles" ) );
						var go = new GameObject( true, $"gravity_cannon_{gravCannonCount}" )
						{
							Parent = gameplayRoot,
							IsStatic = false,
							WorldPosition = origin,
							WorldRotation = new Angles( a.x, a.y, a.z ).ToRotation(),
						};
						var gc = go.AddComponent<R5.ApexGravityCannon>();
						gc.LandingLocation = landingLoc;
						gc.TriggerRadius = 96f;
						gc.ChargeDelay = 1.0f;
						gravCannonCount++;
					}
				}
				continue;
			}

			// 4. Skydive / Gravity Mini Launchers (Storm Point, E-District, World's Edge, Kings Canyon)
			if ( ec.Equals( "script_skydive_launcher", StringComparison.OrdinalIgnoreCase ) )
			{
				var a = ParseVector( e.GetValueOrDefault( "angles" ) );
				var rot = new Angles( a.x, a.y, a.z ).ToRotation();
				var rawDir = ParseVector( e.GetValueOrDefault( "launch_direction" ) );
				var targetPos = ParseVector( e.GetValueOrDefault( "target_position" ) );
				Vector3 launchDir;
				if ( targetPos.LengthSquared > 1f && (targetPos - origin).LengthSquared > 150f * 150f )
				{
					var delta = targetPos - origin;
					launchDir = (delta.WithZ( MathF.Max( delta.z, delta.WithZ( 0 ).Length * 0.42f ) )).Normal;
				}
				else if ( rawDir.LengthSquared > 0.01f )
				{
					launchDir = rawDir.WithZ( 0 ).LengthSquared > 0.01f ? (rot * rawDir).Normal : rawDir.Normal;
				}
				else
				{
					launchDir = Vector3.Up;
				}

				var go = new GameObject( true, string.IsNullOrEmpty( sn ) ? $"skydive_launcher_{launcherCount}" : $"{sn}_{launcherCount}" )
				{
					Parent = gameplayRoot,
					IsStatic = false,
					WorldPosition = origin,
					WorldRotation = rot,
				};
				var launcher = go.AddComponent<R5.ApexSkydiveLauncher>();
				launcher.LaunchDirection = launchDir;
				launcher.LaunchVelocity = Math.Clamp( ParseFloat( e.GetValueOrDefault( "launcher_launch_velocity" ), 1000f ), 450f, 2400f );
				launcher.TriggerRadius = Math.Clamp( ParseFloat( e.GetValueOrDefault( "launcher_trigger_radius" ), 48f ), 32f, 110f );
				launcher.GrantDoubleJump = e.GetValueOrDefault( "double_jump" ) == "1";
				if ( e.GetValueOrDefault( "sound_name_launch" ) is { Length: > 0 } snd )
					launcher.LaunchSound = snd;
				if ( e.GetValueOrDefault( "effect_name_launch" ) is { Length: > 0 } fx )
					launcher.LaunchEffect = fx;
				launcherCount++;
				continue;
			}

			// 5. Map Flyers (script_survival_flyer_with_corpse — KC & Storm Point)
			if ( ec.Equals( "script_survival_flyer_with_corpse", StringComparison.OrdinalIgnoreCase )
				&& flyerCount < 24 )
			{
				if ( flyerPositions.TrueForAll( p => (p - origin).LengthSquared > 2400f * 2400f ) )
				{
					var a = ParseVector( e.GetValueOrDefault( "angles" ) );
					var go = new GameObject( true, $"map_flyer_{flyerCount}" )
					{
						Parent = gameplayRoot,
						IsStatic = false,
						WorldPosition = origin,
						WorldRotation = new Angles( 0f, a.y, 0f ).ToRotation(),
					};
					var skinned = go.AddComponent<SkinnedModelRenderer>();
					skinned.UseAnimGraph = false;
					skinned.RenderType = ModelRenderer.ShadowRenderType.Off;
					var mounted = go.AddComponent<MountedModel>();
					mounted.MountName = Host.Ident;
					mounted.ModelPath = "mdl/creatures/flyer/flyer_kingscanyon_animated.rmdl";
					mounted.Renderer = skinned;

					var col = go.AddComponent<SphereCollider>();
					col.Radius = 48f;
					var flyer = go.AddComponent<R5.ApexLootFlyer>();
					var inFlight = e.GetValueOrDefault( "starts_in_flight" ) == "1";
					flyer.Mode = inFlight ? R5.ApexFlyerMode.Circling : R5.ApexFlyerMode.Perched;
					flyer.AutoDetectPerch = false;
					flyer.CarryDeathBox = true;
					flyer.CircleRadius = 920f + (flyerCount % 4) * 140f;
					flyer.CircleSpeed = 0.34f + (flyerCount % 3) * 0.05f;
					flyerPositions.Add( origin );
					flyerCount++;
				}
				continue;
			}

			// 6. Prowler Dens (World's Edge Bloodhound Trials & Storm Point Wildlife Zones)
			if ( (sn.Equals( "prowler_spawn_ref", StringComparison.OrdinalIgnoreCase )
				|| sn.Equals( "hopscotch_monster_spawn", StringComparison.OrdinalIgnoreCase ))
				&& prowlerDenCount < 10 )
			{
				if ( prowlerDenPositions.TrueForAll( p => (p - origin).LengthSquared > 1400f * 1400f ) )
				{
					var a = ParseVector( e.GetValueOrDefault( "angles" ) );
					var go = new GameObject( true, $"prowler_den_{prowlerDenCount}" )
					{
						Parent = gameplayRoot,
						IsStatic = false,
						WorldPosition = origin,
						WorldRotation = new Angles( 0f, a.y, 0f ).ToRotation(),
					};
					var den = go.AddComponent<R5.ApexProwlerDen>();
					den.TriggerRadius = 680f;
					den.PackSize = 2;
					prowlerDenPositions.Add( origin );
					prowlerDenCount++;
				}
				continue;
			}

			// 7. Map Gravity Lifts / Space Elevators (script_space_elevator — Olympus)
			if ( ec.Equals( "script_space_elevator", StringComparison.OrdinalIgnoreCase ) )
			{
				var a = ParseVector( e.GetValueOrDefault( "angles" ) );
				var rot = new Angles( a.x, a.y, a.z ).ToRotation();
				var go = new GameObject( true, $"space_elevator_{spaceElevCount}" )
				{
					Parent = gameplayRoot,
					IsStatic = false,
					WorldPosition = origin,
					WorldRotation = rot,
				};
				var lift = go.AddComponent<R5.ApexGravityLift>();
				lift.Persistent = true;
				lift.LiftHeight = Math.Clamp( ParseFloat( e.GetValueOrDefault( "se_height" ), 960f ), 240f, 2400f );
				lift.LiftRadius = Math.Clamp( ParseFloat( e.GetValueOrDefault( "se_radius" ), 56f ), 44f, 160f );
				lift.LiftSpeed = Math.Clamp( ParseFloat( e.GetValueOrDefault( "se_speed" ), 400f ), 260f, 750f );
				lift.EjectUpSpeed = Math.Clamp( ParseFloat( e.GetValueOrDefault( "se_eject_up_speed" ), 420f ), 200f, 700f );
				lift.EjectHorSpeed = Math.Clamp( ParseFloat( e.GetValueOrDefault( "se_eject_hor_speed" ), 380f ), 200f, 650f );
				spaceElevCount++;
				continue;
			}

			// 8. Updraft & Skydive Triggers (trigger_updraft on Olympus/Broken Moon, trigger_skydive on WE/Olympus/BM/E-District)
			if ( (cls.Equals( "trigger_updraft", StringComparison.OrdinalIgnoreCase )
				|| ec.Equals( "trigger_skydive", StringComparison.OrdinalIgnoreCase ))
				&& e.GetValueOrDefault( "StartDisabled" ) != "1" )
			{
				if ( TryResolveVolumeHulls( e, bspModels, out var hulls, out var lb ) )
				{
					var isSky = ec.Equals( "trigger_skydive", StringComparison.OrdinalIgnoreCase );
					var a = ParseVector( e.GetValueOrDefault( "angles" ) );
					var go = new GameObject( true, isSky ? $"skydive_trigger_{updraftCount}" : $"updraft_{updraftCount}" )
					{
						Parent = gameplayRoot,
						IsStatic = true,
						WorldPosition = origin,
						WorldRotation = new Angles( a.x, a.y, a.z ).ToRotation(),
					};
					var upd = go.AddComponent<R5.ApexUpdraftVolume>();
					upd.BoxMins = lb.Mins;
					upd.BoxMaxs = lb.Maxs;
					upd.LocalHulls = [.. hulls];
					upd.EnterSkydive = isSky;
					var initVert = ParseFloat( e.GetValueOrDefault( "initial_vert_velocity" ), 0f );
					var initFwd = ParseFloat( e.GetValueOrDefault( "initial_fwd_velocity" ), 0f );
					upd.UpSpeed = isSky
						? Math.Clamp( initVert > 100f ? initVert : 860f, 550f, 1400f )
						: 620f;
					upd.ForwardSpeed = Math.Clamp( initFwd > 50f ? initFwd : 340f, 180f, 750f );
					updraftCount++;
				}
				continue;
			}

			// 9. Sandbox-friendly Hazard / Void Rescue Triggers (trigger_hurt)
			if ( cls.Equals( "trigger_hurt", StringComparison.OrdinalIgnoreCase )
				&& e.GetValueOrDefault( "StartDisabled" ) != "1" )
			{
				if ( TryResolveVolumeHulls( e, bspModels, out var hulls, out var lb ) )
				{
					var dmgSrc = e.GetValueOrDefault( "damageSourceName" ) ?? "";
					var dmgVal = ParseFloat( e.GetValueOrDefault( "damage" ), 15f );
					var isBurn = dmgSrc.Contains( "burn", StringComparison.OrdinalIgnoreCase )
						|| dmgSrc.Contains( "lava", StringComparison.OrdinalIgnoreCase )
						|| dmgSrc.Contains( "fire", StringComparison.OrdinalIgnoreCase );
					var worldMaxZ = origin.z + lb.Maxs.z;
					var isVoid = !isBurn && (dmgVal >= 500f || worldMaxZ < -3200f);
					if ( isBurn || isVoid )
					{
						var a = ParseVector( e.GetValueOrDefault( "angles" ) );
						var go = new GameObject( true, isVoid ? $"void_rescue_{hazardCount}" : $"lava_hazard_{hazardCount}" )
						{
							Parent = gameplayRoot,
							IsStatic = true,
							WorldPosition = origin,
							WorldRotation = new Angles( a.x, a.y, a.z ).ToRotation(),
						};
						var hz = go.AddComponent<R5.ApexHazardVolume>();
						hz.BoxMins = lb.Mins;
						hz.BoxMaxs = lb.Maxs;
						hz.LocalHulls = [.. hulls];
						hz.IsBurn = isBurn;
						hz.IsVoidRescue = isVoid;
						hz.DamagePerTick = isVoid ? 0f : Math.Clamp( dmgVal, 5f, 25f );
						hazardCount++;
					}
				}
				continue;
			}

			// 10. Firing Range Reactive Flip-Down Targets (shooting_range_rotating_target)
			if ( isFiringRange && reactiveTargetModel is not null
				&& sn.Equals( "shooting_range_rotating_target", StringComparison.OrdinalIgnoreCase ) )
			{
				var a = ParseVector( e.GetValueOrDefault( "angles" ) );
				var rot = new Angles( a.x, a.y, a.z ).ToRotation();
				var tb = reactiveTargetModel.Bounds;
				var halfH = MathF.Max( -tb.Mins.z, 45.9f );
				// Standing targets share their entity origin with firing_range_mu1_targets_01_stand (height 89u, crossbar hinge at Z=+84u).
				// Mount the pivot at the stand's crossbar hinge (Z=+84u) and place the target panel upright above the hinge (+halfH)
				// so it never sinks into the ground and flips cleanly backwards around the real crossbar axle when shot!
				var onStand = targetStandPositions is not null && targetStandPositions.Exists( sp => (sp - origin).LengthSquared <= 64f * 64f );
				var pivotPos = onStand ? origin + rot.Up * 84f : origin - rot.Up * halfH;
				var go = new GameObject( true, $"range_target_{targetCount}" )
				{
					Parent = gameplayRoot,
					IsStatic = false,
					WorldPosition = pivotPos,
					WorldRotation = rot,
				};
				var plateGo = new GameObject( true, "target_plate" )
				{
					Parent = go,
					IsStatic = false,
					LocalPosition = Vector3.Up * halfH,
				};
				var mr = plateGo.AddComponent<ModelRenderer>();
				mr.Model = reactiveTargetModel;
				var col = go.AddComponent<BoxCollider>();
				col.Center = tb.Center + Vector3.Up * halfH;
				col.Scale = new Vector3(
					MathF.Max( tb.Size.x, 12f ),
					MathF.Max( tb.Size.y, 48f ),
					MathF.Max( tb.Size.z, 48f ) );
				go.AddComponent<R5.ApexReactiveTarget>();
				targetCount++;
				continue;
			}
		}

		if ( tridentCount + portalCount + gravCannonCount + launcherCount + flyerCount + prowlerDenCount + spaceElevCount + updraftCount + hazardCount + targetCount > 0 )
		{
			Log.Info( $"Apex Legends {mapName}: spawned gameplay entities (tridents={tridentCount}, portals={portalCount}, gravCannons={gravCannonCount}, launchers={launcherCount}, lifts={spaceElevCount}, updrafts={updraftCount}, hazards={hazardCount}, targets={targetCount}, flyers={flyerCount}, prowlerDens={prowlerDenCount})" );
		}
	}

	/// <summary>
	/// Extracts local-space Rubikon collision triangles AND linked Type 9 static prop IDs from an rBSP sub-model's
	/// BVH tree (<c>Lump 0x0E</c> entry <paramref name="modelIndex"/>) — used by moving brush movers such as the
	/// World's Edge train cars (<c>*23..*28</c>).
	/// </summary>
	private Model BuildSubModelBvhCollisionAndPropIds( ApexBsp bsp, int modelIndex, out HashSet<int> propIds )
	{
		propIds = [];
		var modelsRaw = bsp.Lump( ApexBsp.Models );
		var nodes = bsp.Lump( ApexBsp.BvhNodes );
		var leaves = bsp.Lump( ApexBsp.BvhLeaves );
		if ( modelIndex <= 0 || (modelIndex + 1) * 64 > modelsRaw.Length || nodes.Length < 64 || leaves.Length < 8 )
			return null;

		var entry = modelsRaw.AsSpan( modelIndex * 64, 64 );
		var root = BinaryPrimitives.ReadUInt32LittleEndian( entry[32..] );
		var startLeaf = BinaryPrimitives.ReadUInt32LittleEndian( entry[36..] );
		var baseVert = BinaryPrimitives.ReadUInt32LittleEndian( entry[40..] );
		var modelPacked = (BinaryPrimitives.ReadUInt32LittleEndian( entry[44..] ) & 1u) != 0;
		var modelOrigin = RespawnBsp.ReadVector3( entry[48..] );
		var modelStep = BinaryPrimitives.ReadSingleLittleEndian( entry[60..] ) * 65536f;
		var nodeCount = (uint)(nodes.Length / 64);
		if ( root == uint.MaxValue || root >= nodeCount || !float.IsFinite( modelStep ) || modelStep <= 0f )
			return null;

		var masks = bsp.Lump( ApexBsp.CollisionMasks );
		var unpackedVerts = bsp.Lump( ApexBsp.Vertices );
		var packedVerts = bsp.Lump( ApexBsp.PackedVertices );
		var vertStride = modelPacked ? 6 : 12;
		var baseVertByte = (long)baseVert * vertStride;

		var positions = new List<Vector3>();
		var indices = new List<int>();
		var localProps = propIds;

		bool TryReadVert( byte[] buf, long baseOfs, uint index, bool packed, Vector3 origin, float step, out Vector3 pos )
		{
			if ( packed )
			{
				var ofs = baseOfs + (long)index * 6;
				if ( ofs < 0 || ofs + 6 > buf.Length ) { pos = default; return false; }
				var s = buf.AsSpan( (int)ofs, 6 );
				pos = origin + new Vector3(
					BinaryPrimitives.ReadInt16LittleEndian( s ),
					BinaryPrimitives.ReadInt16LittleEndian( s[2..] ),
					BinaryPrimitives.ReadInt16LittleEndian( s[4..] ) ) * step;
				return true;
			}
			else
			{
				var ofs = baseOfs + (long)index * 12;
				if ( ofs < 0 || ofs + 12 > buf.Length ) { pos = default; return false; }
				pos = RespawnBsp.ReadVector3( buf.AsSpan( (int)ofs, 12 ) );
				return true;
			}
		}

		void AddTri( Vector3 a, Vector3 b, Vector3 c )
		{
			if ( !float.IsFinite( a.x ) || !float.IsFinite( b.x ) || !float.IsFinite( c.x ) ) return;
			var i0 = positions.Count;
			positions.Add( a );
			positions.Add( b );
			positions.Add( c );
			indices.Add( i0 );
			indices.Add( i0 + 1 );
			indices.Add( i0 + 2 );
		}

		int EmitPolygons( int dataOfs, byte[] vertBuf, long vertBaseOfs, Vector3 origin, float step, bool packed, bool quad )
		{
			if ( dataOfs < 0 || dataOfs + 4 > leaves.Length ) return 4;
			var header = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( dataOfs ) );
			var run = (header >> 16) << 10;
			var count = ((header >> 12) & 15u) + 1u;
			var bits = quad ? 10 : 11;
			var runMask = (1u << bits) - 1u;
			if ( dataOfs + 4 * (count + 1) > leaves.Length ) return (int)(4 * (count + 1));

			for ( var i = 1u; i <= count; i++ )
			{
				var code = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( dataOfs + (int)(4 * i) ) );
				run += code & runMask;
				if ( !TryReadVert( vertBuf, vertBaseOfs, run, packed, origin, step, out var a )
					|| !TryReadVert( vertBuf, vertBaseOfs, run + 1u + ((code >> bits) & 511u), packed, origin, step, out var b )
					|| !TryReadVert( vertBuf, vertBaseOfs, run + 1u + ((code >> (bits + 9)) & 511u), packed, origin, step, out var c ) )
					continue;
				AddTri( a, b, c );
				if ( quad )
					AddTri( b, b + c - a, c );
			}
			return (int)(4 * (count + 1));
		}

		void EmitLeaf( int leafOfs, int type, int maskIdx )
		{
			if ( type == 9 )
			{
				if ( leafOfs >= 0 && leafOfs + 4 <= leaves.Length )
					localProps.Add( (int)(BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( leafOfs ) ) & 0xFFFFFFu) );
				return;
			}
			if ( type == 10 || leafOfs < 0 || leafOfs >= leaves.Length )
				return;

			if ( masks.Length >= (maskIdx + 1) * 4 )
			{
				var mask = BinaryPrimitives.ReadUInt32LittleEndian( masks.AsSpan( maskIdx * 4 ) );
				var hasSolid = (mask & 0x01u) != 0
					|| ((mask & 0x00400000u) != 0 && (mask & (0x00000200u | 0x00001000u)) != 0);
				if ( !hasSolid ) return;
			}

			if ( type is >= 4 and <= 7 )
			{
				var isPacked = (type & 1) != 0;
				var vBuf = isPacked ? packedVerts : unpackedVerts;
				var vBase = isPacked == modelPacked ? baseVertByte : (long)baseVert * (isPacked ? 6 : 12);
				EmitPolygons( leafOfs, vBuf, vBase, modelOrigin, modelStep, isPacked, type >= 6 );
			}
			else if ( type == 8 && leafOfs + 20 <= leaves.Length )
			{
				int n = leaves[leafOfs];
				int planes = leaves[leafOfs + 1];
				int tris = leaves[leafOfs + 2];
				int quads = leaves[leafOfs + 3];
				var basePos = RespawnBsp.ReadVector3( leaves.AsSpan( leafOfs + 4 ) );
				var scale = BinaryPrimitives.ReadSingleLittleEndian( leaves.AsSpan( leafOfs + 16 ) ) * 65536f;
				if ( !float.IsFinite( scale ) || scale <= 0f ) return;
				var vertsOfs = leafOfs + 20;
				var polyOfs = leafOfs + ((20 + 6 * n + 3 * planes + 3) & ~3);
				for ( var i = 0; i < tris + quads && polyOfs < leaves.Length; i++ )
					polyOfs += EmitPolygons( polyOfs, leaves, vertsOfs, basePos, scale, true, i >= tris );
			}
		}

		var todo = new Stack<uint>();
		var visited = new HashSet<uint>();
		todo.Push( root );
		while ( todo.Count > 0 )
		{
			var idx = todo.Pop();
			if ( idx >= nodeCount || !visited.Add( idx ) ) continue;
			var meta = (int)idx * 64 + 48;
			for ( var j = 0; j < 4; j++ )
			{
				var type = (nodes[meta + 8 + 4 * (j / 2)] >> (4 * (j % 2))) & 15;
				if ( type == 1 ) continue;
				var ptr = BinaryPrimitives.ReadUInt32LittleEndian( nodes.AsSpan( meta + 4 * j ) ) >> 8;
				if ( type == 0 )
				{
					var child = root + ptr;
					if ( child < nodeCount ) todo.Push( child );
					continue;
				}
				var lo = (int)((startLeaf + ptr) * 4);
				if ( lo < 0 || lo >= leaves.Length ) continue;
				if ( type != 3 )
				{
					EmitLeaf( lo, type, nodes[meta] );
				}
				else if ( lo + 4 <= leaves.Length )
				{
					var count = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( lo ) );
					if ( count == 0 || count > 65536 || lo + 4 + count * 4 > leaves.Length ) continue;
					var at = lo + 4 + (int)count * 4;
					for ( uint k = 0; k < count && at < leaves.Length; k++ )
					{
						var desc = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( lo + 4 + (int)k * 4 ) );
						var size = (int)(desc >> 16) * 4;
						EmitLeaf( at, (int)((desc >> 8) & 255), (int)(desc & 255) );
						at += size;
					}
				}
			}
		}

		if ( indices.Count < 3 )
			return null;

		var colModel = Model.Builder
			.WithName( $"respawn/r5/maps/{mapName}/submodel_bvh_{modelIndex}.vmdl" )
			.AddCollisionMesh( positions, indices )
			.Create();
		_models.Add( colModel );
		return colModel;
	}

	private void BuildStaticProps( ApexAssets assets, ApexBsp bsp, GameObject world, Func<Vector3, bool> keep,
		GrowTowerContext growTowers,
		HashSet<int> bvhPropIds, MovingTrainContext movingTrain = null, SupplyShipContext supplyShips = null )
	{
		var (names, props, propFlags) = bsp.StaticProps();
		if ( props.Length == 0 )
			return;

		// Keep 100% of grass, flowers, foliage, and small detail props on ALL maps!
		// Giant BR maps stream grass in a fine 1024u grid (Tier 3) and medium/small props in a 2048u grid
		// via ApexStaticPropLoader's zero-hitch background-planned micro-budgeted streamer.
		var massiveBrMap = !skybox && props.Length > 60000;
		var useDirectSpawner = !skybox;
		var directEntries = useDirectSpawner ? new List<R5.ApexStaticPropEntry>( props.Length ) : null;
		var bannerPlacements = !skybox ? new List<R5.ApexWorldBannerPlacement>() : null;
		var parent = !useDirectSpawner ? new GameObject( true, "static_props" ) { Parent = world, IsStatic = true } : null;
		var hasBvhPropSet = bvhPropIds is { Count: > 0 };
		var loaded = new Dictionary<int, (Model Model, bool HasPhysics, ApexModelBuilder.HlodSource Hlod)>();
		var skipModel = new bool[names.Length];
		var isGrassScatter = new bool[names.Length];
		var isDummyCol = new bool[names.Length];
		var nonColliding = new bool[names.Length];
		var noShadowModel = new bool[names.Length];
		for ( var i = 0; i < names.Length; i++ )
		{
			var mn = names[i];
			skipModel[i] = IsHiddenPropModel( mn );
			isDummyCol[i] = mn.Contains( "_dummy_col", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "_col_only", StringComparison.OrdinalIgnoreCase );
			nonColliding[i] = IsNonCollidingPropModel( mn );
			isGrassScatter[i] = !skybox && IsMicroFoliageScatter( mn );
			// Never cast directional sun shadows from enclosing sky domes, Firing Range/Thunderdome hex-wall shells,
			// water sheets, vista clouds, decals, or floating lobby backdrops (fixes giant shadows sweeping across maps when backing away!).
			noShadowModel[i] = mn.Contains( "fake_sky", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "skybox", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "skydome", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "sky_dome", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "fs_modular_", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "_water", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "water_", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "ocean", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "cloud", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "vista", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "bounce_card", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "mp_setting_menu", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "decals_", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "_decal", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "/decals/", StringComparison.OrdinalIgnoreCase )
				|| mn.Contains( "decal_", StringComparison.OrdinalIgnoreCase );
		}

		for ( var p = 0; p < props.Length; p++ )
		{
			var prop = props[p];
			if ( (uint)prop.Model >= names.Length || !keep( prop.Origin ) )
				continue;
			if ( skipModel[prop.Model] )
				continue;

			if ( !loaded.TryGetValue( prop.Model, out var loadedProp ) )
				loaded[prop.Model] = loadedProp = LoadPropModelFull( assets, names[prop.Model] );
			var (model, _, hlodSource) = loadedProp;
			if ( model is null )
				continue;

			var scale = prop.Scale > 0 ? prop.Scale : 1f;
			var worldDiag = model.Bounds.Size.Length * scale;
			// Keep 100% of grass, flowers, clovers, ferns & foliage! Only skip microscopic non-solid trash/cans/pebbles (< 28u) on giant BR maps.
			if ( massiveBrMap && prop.Solid == 0 && !isGrassScatter[prop.Model] && worldDiag < 28f )
				continue;

			GameObject movingParent = null;
			var isTrainBvhProp = false;
			if ( !skybox && movingTrain is not null && movingTrain.TryGetCarForStaticProp( p, prop.Origin, names[prop.Model], out var trainCar, out isTrainBvhProp ) )
			{
				movingParent = trainCar;
			}
			else if ( !skybox && supplyShips is not null && supplyShips.TryGetShipForStaticProp( p, prop.Origin, out var shipParent, out var isShipBvhProp ) )
			{
				movingParent = shipParent;
				isTrainBvhProp = isShipBvhProp;
			}
			else if ( !skybox && growTowers is not null && growTowers.TryGetTowerForStaticProp( p, prop.Origin, prop.Solid, names[prop.Model], out var towerParent, out var isTowerBvhProp ) )
			{
				movingParent = towerParent;
				isTrainBvhProp = isTowerBvhProp;
			}

			var pnLower = names[prop.Model];
			var isStructural = prop.Solid != 0 && !nonColliding[prop.Model] && (worldDiag >= 120f
				|| pnLower.Contains( "building", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "wall", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "roof", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "ceiling", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "floor", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "pillar", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "door", StringComparison.OrdinalIgnoreCase ));
			var flags = p < propFlags.Length ? propFlags[p] : (byte)0;
			var noShadowFlag = (flags & 0x10) != 0;
			// Keep all Olympus Rift energy dome shells visible map-wide (never culled by streaming) without casting solid opaque shadows.
			var isRiftDome = !skybox && pnLower.Contains( "olympus_energy_dome_03", StringComparison.OrdinalIgnoreCase );
			var isSkyHighOrShell = isRiftDome || worldDiag > 16000f || (prop.Solid == 0 && (worldDiag > 1500f || prop.Origin.z > 6000f)) || prop.Origin.z > 9500f;
			// Keep grass clumps (even large 260..520u clumps like grass_clump_medium_01_wind) in the Grass tier so they
			// never bloat Medium streaming or per-cell HLOD geometry.
			var isGrass = isGrassScatter[prop.Model] && worldDiag < 560f && (nonColliding[prop.Model] || prop.Solid == 0);
			var isTrainTrack = (pnLower.Contains( "train_track", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "railway", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "monorail", StringComparison.OrdinalIgnoreCase )) && worldDiag >= 160f;
			// Keep only true giant skyline megastructures (>= 3000u), train tracks, and the Rift energy dome shells as always-on
			// individual SceneModels; 220u..3000u modular building walls/roofs/platforms belong in per-cell HLOD so they
			// stay visible map-wide at 1 draw call per cell instead of spawning 7,700+ individual shadow-casting SceneModels!
			var isAlwaysVisibleStructure = isRiftDome || (!isGrass && !isDummyCol[prop.Model] && !noShadowModel[prop.Model]
				&& (isTrainTrack
					|| (prop.Solid != 0 && !nonColliding[prop.Model] && worldDiag >= 3000f)));
			var castShadows = !isRiftDome && !(skybox || isGrass || noShadowFlag || noShadowModel[prop.Model] || isSkyHighOrShell
				|| nonColliding[prop.Model] || (!isStructural && worldDiag < (massiveBrMap ? 320f : 160f)));
			var isThinShell = pnLower.Contains( "roof", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "wall", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "ceiling", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "dome", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "canopy", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "awning", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "tarp", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "shell", StringComparison.OrdinalIgnoreCase )
				|| pnLower.Contains( "bridge", StringComparison.OrdinalIgnoreCase );
			var twoSidedShadows = !isRiftDome && castShadows && isThinShell && worldDiag >= 360f && worldDiag <= 8000f;
			// Only collide static props that are solid in the BSP, not non-colliding FX/godrays/foliage, and (for non-moving props)
			// actually registered as a Type 9 static prop leaf in the rBSP's collision BVH.
			var wantsCollision = !isGrass && !nonColliding[prop.Model] && prop.Solid != 0 && !skybox && (isTrainBvhProp || worldDiag >= 20f)
				&& (movingParent is not null || !hasBvhPropSet || bvhPropIds.Contains( p ));

			if ( bannerPlacements is not null && R5.ApexWorldBannerSystem.IsBannerModel( names[prop.Model] )
				&& model.GetData<ApexRuiMeshSet>() is { Meshes.Length: > 0 } bannerRui )
			{
				bannerPlacements.Add( new R5.ApexWorldBannerPlacement(
					names[prop.Model],
					new Transform( prop.Origin, prop.Angles.ToRotation(), scale ),
					bannerRui.Meshes[0] ) );
			}

			if ( useDirectSpawner && movingParent is null )
			{
				var allowHlod = !isGrass && !isAlwaysVisibleStructure && !noShadowModel[prop.Model] && !isSkyHighOrShell && hlodSource is not null
					&& !R5.ApexWorldBannerSystem.IsBannerModel( names[prop.Model] );
				directEntries.Add( new R5.ApexStaticPropEntry(
					model,
					new Transform( prop.Origin, prop.Angles.ToRotation(), scale ),
					prop.Skin,
					castShadows,
					twoSidedShadows,
					!isDummyCol[prop.Model],
					wantsCollision,
					worldDiag,
					isGrass,
					allowHlod ? hlodSource : null,
					isAlwaysVisibleStructure ) );
				continue;
			}

			var go = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( names[prop.Model] ) )
			{
				Parent = movingParent ?? parent,
				IsStatic = movingParent is null,
				WorldPosition = prop.Origin,
				WorldRotation = prop.Angles.ToRotation(),
				WorldScale = scale,
			};
			if ( !isDummyCol[prop.Model] )
			{
				var renderer = go.AddComponent<ModelRenderer>();
				renderer.Model = model;
				if ( prop.Skin > 0 )
					renderer.MaterialGroup = $"Skin {prop.Skin}";
				if ( !castShadows )
					renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				else if ( twoSidedShadows )
					renderer.RenderType = ModelRenderer.ShadowRenderType.TwoSided;
			}
			if ( wantsCollision )
				go.AddComponent<ModelCollider>().Model = model;
		}

		if ( useDirectSpawner && directEntries.Count > 0 )
		{
			R5.ApexStaticPropRegistry.Set( mapName, directEntries );
			world.AddComponent<R5.ApexStaticPropLoader>().MapName = mapName;
		}
		if ( bannerPlacements is { Count: > 0 } )
		{
			R5.ApexWorldBannerRegistry.Set( mapName, bannerPlacements );
			world.AddComponent<R5.ApexWorldBannerSystem>().MapName = mapName;
		}
	}

	private static readonly HashSet<string> VisibleEntityClasses = new( StringComparer.OrdinalIgnoreCase )
	{
		"prop_dynamic",
		"prop_dynamic_lightweight",
		"prop_script",
		"prop_uvanim",
		"prop_door",
		"prop_loot_bin",
		"prop_survival",
		"prop_physics",
		"prop_physics_multiplayer",
		"func_brush",
		"func_brush_lightweight",
		"func_detail",
		"func_wall",
		"func_movelinear",
		"func_door",
		"func_door_rotating",
		"func_rotating",
		"breachable_glass",
		"script_mover",
		"script_mover_lightweight",
	};

	private static bool IsHiddenEntity( Dictionary<string, string> entity )
	{
		if ( entity.GetValueOrDefault( "StartDisabled" ) == "1"
			|| entity.GetValueOrDefault( "start_disabled" ) == "1"
			|| entity.GetValueOrDefault( "rendermode" ) == "10"
			|| entity.GetValueOrDefault( "renderamt" ) == "0"
			|| entity.GetValueOrDefault( "spawner" ) == "1"
			|| entity.GetValueOrDefault( "only_spawn_in_freelance" ) == "1" )
			return true;

		var targetName = entity.GetValueOrDefault( "targetname" ) ?? "";
		var scriptName = entity.GetValueOrDefault( "script_name" ) ?? "";
		var editorClass = entity.GetValueOrDefault( "editorclass" ) ?? "";
		foreach ( var tag in new[] { targetName, scriptName, editorClass } )
		{
			if ( string.IsNullOrEmpty( tag ) )
				continue;
			if ( tag.Contains( "start_barrier", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "arena_barrier", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "prematch", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "podium", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "celebration", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "ring_wall", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "ring_shield", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "freedm_wall", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "fdm_", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "tdm_border", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "gunrun_border", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "control_wall", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "control_border", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "func_control_geo", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "lockdown_border", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "lockdown_objective", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "control_objective", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "vehicle_fence", StringComparison.OrdinalIgnoreCase )
				|| tag.Contains( "jumbo_screen_ko", StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}

	private void BuildEntities( ApexAssets assets, ApexBsp bsp, List<Dictionary<string, string>> entities, Model[] models,
		RespawnBsp.WorldLight[] worldLights, Vector3 skyColor, GameObject world, Func<Vector3, bool> keep, bool hasProbes,
		MovingTrainContext movingTrain = null, SupplyShipContext supplyShips = null, GrowTowerContext growTowers = null )
	{
		// Resolve the global master light_environment (lightEnvironmentIndex == "*0"),
		// avoiding local staging/podium light_environment_volume overrides.
		var volumeSunKeys = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "classname" ) == "light_environment_volume"
				&& e.GetValueOrDefault( "lightEnvironmentIndex" ) is { Length: > 0 } lvIdx )
				volumeSunKeys.Add( lvIdx );
		}
		var sunEntities = entities.Where( e => e.GetValueOrDefault( "classname" ) == "light_environment" ).ToList();
		var sunEntity = sunEntities.FirstOrDefault( e => e.GetValueOrDefault( "lightEnvironmentIndex" ) == "*0" )
			?? sunEntities.FirstOrDefault( e => !volumeSunKeys.Contains( e.GetValueOrDefault( "lightEnvironmentIndex" ) ?? "" ) )
			?? sunEntities.MaxBy( e => ParseColor( e.GetValueOrDefault( "_light" ), 1f ) is var c ? c.r + c.g + c.b : 0f );

		// Resolve the global master env_exposure (spawnflags & 1, non-directional, not character_select/victorypodium).
		var exposureEntity = entities.FirstOrDefault( e =>
				e.GetValueOrDefault( "classname" ) == "env_exposure"
				&& e.GetValueOrDefault( "StartDisabled" ) != "1"
				&& e.GetValueOrDefault( "directional" ) != "1"
				&& ((int)ParseFloat( e.GetValueOrDefault( "spawnflags" ), 0f ) & 1) != 0 )
			?? entities.FirstOrDefault( e =>
				e.GetValueOrDefault( "classname" ) == "env_exposure"
				&& e.GetValueOrDefault( "StartDisabled" ) != "1"
				&& e.GetValueOrDefault( "directional" ) != "1"
				&& !(e.GetValueOrDefault( "targetname" ) ?? "").Contains( "podium", StringComparison.OrdinalIgnoreCase )
				&& !(e.GetValueOrDefault( "targetname" ) ?? "").Contains( "character_select", StringComparison.OrdinalIgnoreCase ) );

		// Prefer the exact compiled master environment Sun (Type == 3) and Sky Ambient (Type == 5) from rBSP Lump 0x36.
		var (_, compiledSun, hasCompiledSun) = ResolveMasterEnvironmentLights( worldLights );

		var sun = new GameObject( true, "light_environment" ) { Parent = world };
		var sunDir = Vector3.Down;
		if ( hasCompiledSun && compiledSun.Normal.LengthSquared > 1e-4f )
		{
			sunDir = compiledSun.Normal.Normal;
			sun.WorldRotation = Rotation.LookAt( sunDir, MathF.Abs( sunDir.z ) > 0.9f ? Vector3.Forward : Vector3.Up );
		}
		else
		{
			var angles = ParseVector( sunEntity?.GetValueOrDefault( "angles" ) );
			var sunPitch = sunEntity is not null && float.TryParse( sunEntity.GetValueOrDefault( "pitch" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var sp )
				? -sp
				: (sunEntity is null ? 50f : angles.x);
			var rot = sunEntity is null ? Rotation.From( 50, 135, 0 ) : new Angles( sunPitch, angles.y, 0 ).ToRotation();
			sun.WorldRotation = rot;
			sunDir = rot.Forward;
		}

		var light = sun.AddComponent<DirectionalLight>();
		var rawSun = hasCompiledSun
			? new Color( compiledSun.Intensity.x, compiledSun.Intensity.y, compiledSun.Intensity.z, 1f )
			: (sunEntity is null ? Color.White * 2.8f : ParseColor( sunEntity.GetValueOrDefault( "_light" ), 1f ));
		var rawMaxSun = MathF.Max( rawSun.r, MathF.Max( rawSun.g, rawSun.b ) );

		// Read authored .ent _ambient, SunSpreadAngle, and master env_exposure bounds directly so every map
		// keeps its authentic linear sun-to-sky-to-bounce ratio while auto-exposure adapts cleanly per map.
		var hasEntAmbient = sunEntity?.GetValueOrDefault( "_ambient" ) is { Length: > 0 };
		var entAmbientLinear = hasEntAmbient ? ParseColor( sunEntity.GetValueOrDefault( "_ambient" ), 1f ) : Color.Black;
		var hasCompiledSky = (skyColor.x + skyColor.y + skyColor.z) > 0.001f;
		var skySource = hasCompiledSky
			? new Color( skyColor.x, skyColor.y, skyColor.z )
			: (hasEntAmbient ? entAmbientLinear : Color.Black);
		var hasSkySource = (skySource.r + skySource.g + skySource.b) > 0.001f;

		var expAutoMin = exposureEntity is not null ? ParseFloat( exposureEntity.GetValueOrDefault( "auto_min" ), 0.65f ) : 0.65f;
		var expAutoMax = exposureEntity is not null ? ParseFloat( exposureEntity.GetValueOrDefault( "auto_max" ), 3.5f ) : 3.5f;
		var expComp = exposureEntity is not null ? ParseFloat( exposureEntity.GetValueOrDefault( "auto_compensation" ), -0.45f ) : -0.45f;
		var expSpeed = exposureEntity is not null ? ParseFloat( exposureEntity.GetValueOrDefault( "auto_speed" ), 0.12f ) : 0.12f;
		var sunSpread = sunEntity is not null ? Math.Clamp( ParseFloat( sunEntity.GetValueOrDefault( "SunSpreadAngle" ), 0f ), 0f, 30f ) : 0f;

		var isNightMap = mapName.Contains( "night", StringComparison.OrdinalIgnoreCase )
			|| (rawMaxSun < 1.10f && ((exposureEntity is not null && expAutoMax <= 2.2f) || (hasSkySource && skySource.r < 0.28f && skySource.b > skySource.r * 5f)));
		var isOvercastDay = !isNightMap && rawMaxSun < 1.25f;

		// Preserve the exact authored linear sun radiance scaled uniformly by LightScale (matching lightmaps and probes 1:1).
		light.LightColor = (rawSun * LightScale).WithAlpha( 1f );
		light.Shadows = !skybox;
		light.ShadowCascadeCount = 4;
		light.ShadowCascadeSplitRatio = 0.85f;
		light.ContactShadows = !skybox;
		light.ShadowHardness = isNightMap ? 0.55f : Math.Clamp( (isOvercastDay ? 0.62f : 0.80f) - sunSpread * 0.018f, 0.45f, 0.84f );
		light.ShadowBias = 0.0005f;
		light.BakeLightIndex = 0;
		light.MixedShadows = hasProbes;
		light.IncludeStaticShadowCasters = true;

		// Only apply DirectionalLight.SkyColor and AmbientLight when the map lacks baked LightProbeVolumes,
		// so occluded interiors and probe-lit props never receive unoccluded ambient fill on top of baked probes.
		var fallbackSky = hasSkySource
			? skySource * (LightScale * 0.25f)
			: (isNightMap ? new Color( 0.04f, 0.07f, 0.14f ) : new Color( 0.22f, 0.34f, 0.52f ));
		light.SkyColor = hasProbes ? Color.Black : fallbackSky.WithAlpha( 1f );

		var rawAmbient = hasSkySource
			? skySource * (LightScale * 0.08f)
			: (isNightMap ? new Color( 0.02f, 0.035f, 0.07f ) : new Color( 0.05f, 0.07f, 0.10f ));
		var maxAmb = MathF.Max( rawAmbient.r, MathF.Max( rawAmbient.g, rawAmbient.b ) );
		if ( maxAmb > 0.15f )
			rawAmbient *= 0.15f / maxAmb;
		if ( !hasProbes )
		{
			var ambient = sun.AddComponent<AmbientLight>();
			ambient.Color = rawAmbient.WithAlpha( 1f );
		}

		if ( !skybox )
		{
			// Drive Source 2 ACES tonemapping & auto-exposure from the map's master env_exposure entity.
			// Apply EV compensation to the min/max floor/ceiling as well so bright daytime suns (e.g. Kings Canyon)
			// can expose down to auto_min * 2^comp instead of clipping against an uncompensated floor, and night maps
			// stay authentically nocturnal under their authored auto_max cap.
			var ppGo = new GameObject( true, "source2_post_processing" ) { Parent = world };
			var ppVol = ppGo.AddComponent<PostProcessVolume>();
			ppVol.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
			ppVol.Priority = 1;
			ppVol.BlendDistance = 0f;
			var tm = ppGo.AddComponent<Tonemapping>();
			tm.Mode = Tonemapping.TonemappingMode.ACES;
			tm.AutoExposureEnabled = true;
			var compFactor = MathF.Pow( 2f, Math.Clamp( expComp, -2.5f, 2.0f ) );
			var minExp = Math.Clamp( expAutoMin * compFactor, 0.25f, 1.5f );
			var maxExp = Math.Clamp( expAutoMax * compFactor, minExp, isNightMap ? 1.35f : 3.5f );
			tm.MinimumExposure = minExp;
			tm.MaximumExposure = maxExp;
			tm.ExposureCompensation = Math.Clamp( expComp, -2.5f, 2.0f );
			tm.Rate = Math.Clamp( expSpeed > 0f ? expSpeed * 12f : 1.5f, 0.5f, 4.0f );

			var bloom = ppGo.AddComponent<Bloom>();
			bloom.Mode = SceneCamera.BloomAccessor.BloomMode.Screen;
			bloom.Strength = isNightMap ? 0.30f : 0.12f;
			bloom.Threshold = isNightMap ? 1.05f : 1.55f;
			bloom.SoftKnee = 0.55f;
			bloom.Scatter = 0.65f;

			var ao = ppGo.AddComponent<AmbientOcclusion>();
			ao.Intensity = 0.45f;
			ao.Radius = 48;
			ao.FalloffRange = 0.75f;
			ao.ThinCompensation = 0.25f;

			BuildColorCorrection( assets, entities, world, ppGo, keep );
			BuildExposureVolumes( bsp, entities, world, keep, isNightMap );
			BuildCloudMaskAndWind( assets, bsp, sunEntity, sunDir, entities, sun );

			var skyGo = new GameObject( true, "sky" ) { Parent = world };
			var sky2d = skyGo.AddComponent<SkyBox2D>();
			if ( isNightMap )
				sky2d.Tint = new Color( Math.Clamp( rawAmbient.r * 0.6f, 0.01f, 0.05f ), Math.Clamp( rawAmbient.g * 0.75f, 0.015f, 0.07f ), Math.Clamp( rawAmbient.b * 0.95f, 0.025f, 0.12f ), 1f );
			else
				sky2d.Tint = rawAmbient.r + rawAmbient.g + rawAmbient.b > 0.05f
					? Color.Lerp( Color.White, rawAmbient * 4.5f, 0.45f ).WithAlpha( 1f )
					: Color.White;

			// Pick the global master env_fog_controller (spawnflags & 1) rather than victory podium / dropship fog,
			// map its half-distance exponential extinction, dual directional colors, and subtle lowland height fog
			// onto native Sandbox.Fog, and attach local fog_volume brush transitions.
			R5.ApexFogZoneData BuildFogPreset( Dictionary<string, string> fe, string name, Vector3 orig, BBox lb, int prio )
			{
				var hTop = ParseFloat( fe.GetValueOrDefault( "foghalfdisttop" ), 0f );
				var hBot = ParseFloat( fe.GetValueOrDefault( "foghalfdistbottom" ), 0f );
				var fStart = MathF.Max( 0f, ParseFloat( fe.GetValueOrDefault( "fogdistoffset" ), 0f ) );
				var fDens = Math.Clamp( ParseFloat( fe.GetValueOrDefault( "fogdensity" ), 1f ), 0f, 1f );
				if ( fDens <= 0.01f || hTop <= 1f )
					return null;
				var effHalf = hBot > 1f && hBot < hTop ? MathF.Sqrt( hTop * hBot ) : hTop;

				var fc = ParseVector( fe.GetValueOrDefault( "fogcolor" ) ).Clamp( 0, 255 );
				var fStr = ParseFloat( fe.GetValueOrDefault( "fogcolorstrength" ), 1f );
				var distCol = (Srgb255ToLinear( fc ) * (fStr * LightScale)).WithAlpha( 1f );

				var hasDir = fe.GetValueOrDefault( "fogdircolor" ) is { Length: > 0 };
				var dirCol = distCol;
				var fogDir = -sunDir;
				if ( hasDir )
				{
					var dc = ParseVector( fe.GetValueOrDefault( "fogdircolor" ) ).Clamp( 0, 255 );
					var dStr = ParseFloat( fe.GetValueOrDefault( "fogdircolorstrength" ), 1f );
					dirCol = (Srgb255ToLinear( dc ) * (dStr * LightScale)).WithAlpha( 1f );
					var fogAnglesStr = fe.GetValueOrDefault( "fogangles" )
						?? fe.GetValueOrDefault( "fogdirangles" )
						?? fe.GetValueOrDefault( "angles" );
					if ( !string.IsNullOrWhiteSpace( fogAnglesStr ) )
					{
						var fa = ParseVector( fogAnglesStr );
						var fd = -(new Angles( fa.x, fa.y, fa.z ).ToRotation().Forward);
						if ( fd.LengthSquared > 1e-4f ) fogDir = fd.Normal;
					}
				}

				// Apex's fogzbottom/fogztop/foghalfdistbottom modulate distance-fog extinction with altitude; they are
				// NOT a solid horizontal fog sheet. Mapping them onto Sandbox.Fog.HeightEnabled floods low-lying maps
				// like Storm Point (fogzbottom=2000) under a flat opaque fog wall, so keep HeightEnabled off.
				return new R5.ApexFogZoneData
				{
					Name = name,
					Origin = orig,
					LocalBounds = lb,
					Priority = prio,
					FadeTime = Math.Clamp( ParseFloat( fe.GetValueOrDefault( "minfadetime" ), 1.5f ), 0.35f, 5f ),
					StartDistance = fStart,
					AttenuationDistance = effHalf / MathF.Log( 2f ),
					MaximumOpacity = fDens,
					DirectionalColorEnabled = hasDir,
					Color = hasDir ? dirCol : distCol,
					SecondaryColor = distCol,
					ColorDirection = fogDir.LengthSquared > 1e-4f ? fogDir.Normal : -sunDir,
					HeightEnabled = false,
					HeightOffset = 0f,
					HeightGradientLength = 0f,
					HeightColor = distCol,
				};
			}

			var activeFogs = entities.Where( e => e.GetValueOrDefault( "classname" ) == "env_fog_controller"
				&& ParseFloat( e.GetValueOrDefault( "fogenable" ), 1f ) != 0 ).ToList();
			var fogEnt = activeFogs.FirstOrDefault( e => ((int)ParseFloat( e.GetValueOrDefault( "spawnflags" ), 0f ) & 1) != 0 )
				?? activeFogs.Where( e => !(e.GetValueOrDefault( "targetname" ) ?? "").Contains( "podium", StringComparison.OrdinalIgnoreCase ) )
					.MaxBy( e => ParseFloat( e.GetValueOrDefault( "foghalfdisttop" ), 0f ) );
			if ( fogEnt is not null && BuildFogPreset( fogEnt, fogEnt.GetValueOrDefault( "targetname" ) ?? "fog", Vector3.Zero, default, 0 ) is { } masterPreset )
			{
				var fogGo = new GameObject( false, masterPreset.Name ) { Parent = world };
				var fog = fogGo.AddComponent<Fog>();
				fog.FogEnabled = true;
				fog.DistanceEnabled = true;
				fog.Mode = Sandbox.Rendering.FogMode.Exponential;
				fog.ColorSource = FogColorSource.Constant;
				fog.HeightColorSource = FogColorSource.Constant;
				fog.StartDistance = masterPreset.StartDistance;
				fog.AttenuationDistance = masterPreset.AttenuationDistance;
				fog.MaximumOpacity = masterPreset.MaximumOpacity;
				fog.SkyAffect = 0f;
				fog.SunLightingEnabled = false;
				fog.DirectionalColorEnabled = masterPreset.DirectionalColorEnabled;
				fog.Color = masterPreset.Color;
				fog.SecondaryColor = masterPreset.SecondaryColor;
				if ( masterPreset.DirectionalColorEnabled )
					fog.ColorDirection = masterPreset.ColorDirection;
				fog.HeightEnabled = masterPreset.HeightEnabled;
				if ( masterPreset.HeightEnabled )
				{
					fog.HeightOffset = masterPreset.HeightOffset;
					fog.HeightGradientLength = masterPreset.HeightGradientLength;
					fog.HeightColor = masterPreset.HeightColor;
					fog.HeightExponent = 2.0f;
				}

				// Attach local fog_volume brush zones (caves, forests, interiors, tunnels).
				var fogByName = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
				foreach ( var fe in activeFogs )
				{
					var tn = fe.GetValueOrDefault( "targetname" );
					if ( !string.IsNullOrWhiteSpace( tn )
						&& !tn.Contains( "podium", StringComparison.OrdinalIgnoreCase )
						&& !tn.Contains( "skydive_drop", StringComparison.OrdinalIgnoreCase )
						&& !tn.Contains( "_drop", StringComparison.OrdinalIgnoreCase ) )
						fogByName.TryAdd( tn, fe );
				}
				var fogBspModels = bsp.Lump<ApexBsp.ModelEntry>( ApexBsp.Models );
				var fogZones = new List<R5.ApexFogZoneData>();
				foreach ( var fv in entities )
				{
					if ( fv.GetValueOrDefault( "classname" ) != "fog_volume" ) continue;
					var target = fv.GetValueOrDefault( "target" );
					if ( string.IsNullOrWhiteSpace( target ) || !fogByName.TryGetValue( target, out var targetEnt ) ) continue;
					if ( ReferenceEquals( targetEnt, fogEnt ) ) continue;
					var orig = ParseVector( fv.GetValueOrDefault( "origin" ) );
					if ( !keep( orig ) ) continue;
					if ( !TryResolveVolumeHulls( fv, fogBspModels, out _, out var lb ) ) continue;
					var prio = (int)ParseFloat( fv.GetValueOrDefault( "priority" ), 5f );
					if ( BuildFogPreset( targetEnt, target, orig, lb, prio ) is { } zp )
						fogZones.Add( zp );
				}
				if ( fogZones.Count > 0 )
				{
					var ctrl = fogGo.AddComponent<R5.ApexFogVolumeController>();
					ctrl.DefaultFog = masterPreset;
					ctrl.Zones = fogZones;
				}
				fogGo.Enabled = true;
			}
		}

		var dynamic = new GameObject( true, "entities" ) { Parent = world };
		var spawnedEntities = new List<(GameObject Go, string Classname, Vector3 Origin, string ScriptName, string LinkGuid)>();
		var spawnedByGuid = new Dictionary<string, GameObject>( StringComparer.OrdinalIgnoreCase );
		var entByGuid = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var ent in entities )
		{
			if ( ent.GetValueOrDefault( "link_guid" ) is { Length: > 0 } lg )
				entByGuid[lg] = ent;
		}
		var pendingInteractables = new List<(R5.ApexMapInteractable Comp, string TargetGuid)>();
		var flyerIndex = 0;
		foreach ( var entity in entities )
		{
			var classname = entity.GetValueOrDefault( "classname" ) ?? "";
			var model = entity.GetValueOrDefault( "model" );
			var linkGuid = entity.GetValueOrDefault( "link_guid" ) ?? "";
			if ( !skybox && movingTrain is not null && !string.IsNullOrEmpty( linkGuid ) && movingTrain.ClaimedEntityGuids.Contains( linkGuid ) )
				continue;
			if ( !skybox && supplyShips is not null )
			{
				if ( !string.IsNullOrEmpty( linkGuid ) && supplyShips.ClaimedEntityGuids.Contains( linkGuid ) )
					continue;
				var instName = entity.GetValueOrDefault( "instance_name" );
				if ( !string.IsNullOrEmpty( instName ) && supplyShips.ClaimedInstanceNames.Contains( instName )
					&& classname is "func_brush" or "func_brush_lightweight" or "script_mover" or "prop_dynamic" or "prop_dynamic_lightweight" or "prop_loot_bin" )
					continue;
			}
			if ( string.IsNullOrEmpty( model ) || !VisibleEntityClasses.Contains( classname ) || IsHiddenEntity( entity )
				|| !keep( ParseVector( entity.GetValueOrDefault( "origin" ) ) ) )
				continue;

			var ml = model.ToLowerInvariant();
			if ( ml.StartsWith( "mdl/dev/editor_" ) || ml.Contains( "/editor_ref" ) )
				continue;
			var scriptName = entity.GetValueOrDefault( "script_name" ) ?? "";
			var editorClass = entity.GetValueOrDefault( "editorclass" ) ?? "";
			var isFlyer = !skybox && ml.Contains( "flyer" ) && !ml.Contains( "cage" );
			var isLeviathan = !skybox && ml.Contains( "leviathan" );
			var isMrvn = !skybox && (ml.Contains( "marvin" ) || ml.Contains( "mrvn" ));
			var isLootTick = !skybox && (ml.Contains( "drone_ticky" ) || ml.Contains( "loot_tick" ));
			var isSurveyBeacon = !skybox && (editorClass.Equals( "script_survival_survey_beacon", StringComparison.OrdinalIgnoreCase )
				|| editorClass.Equals( "script_survival_next_zone_survey_beacon", StringComparison.OrdinalIgnoreCase )
				|| ml.Contains( "pathfinder_beacon_radar" ));
			var isInteractableAnim = !skybox && editorClass.Equals( "script_generic_map_interactable_animation", StringComparison.OrdinalIgnoreCase );
			var isMapInteractable = !skybox && editorClass.Equals( "script_generic_map_interactable", StringComparison.OrdinalIgnoreCase );
			var defaultAnim = entity.GetValueOrDefault( "DefaultAnim" );
			var hasDefaultAnim = !skybox && !string.IsNullOrWhiteSpace( defaultAnim )
				&& classname.StartsWith( "prop_dynamic", StringComparison.OrdinalIgnoreCase )
				&& (model.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) || model.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ));
			var isAnimatedCreature = isFlyer || isLeviathan || isMrvn || isLootTick;
			var isSplitBlastDoor = !skybox && !isAnimatedCreature && (
				ml.Contains( "door_256x256x8_elevatorstyle02_animated" )
				|| ml.Contains( "door_256x256" ) );
			var isAnimatedDefaultProp = hasDefaultAnim && !isAnimatedCreature && !isSplitBlastDoor && !isSurveyBeacon && !isInteractableAnim;
			var isVerticalBlastDoor = !skybox && !isAnimatedCreature && !isSplitBlastDoor && (
				ml.Contains( "door_canyonlands_large_01_animated" )
				|| scriptName.Equals( "survival_door_plain", StringComparison.OrdinalIgnoreCase )
				|| scriptName.Equals( "ShipVaultDoor", StringComparison.OrdinalIgnoreCase ) );
			var isPairedSlidingDoor = !skybox && !isAnimatedCreature && (
				scriptName.Contains( "explosive_hold_door", StringComparison.OrdinalIgnoreCase )
				|| scriptName.Contains( "silo_door_", StringComparison.OrdinalIgnoreCase )
				|| scriptName.Contains( "survival_door_sliding", StringComparison.OrdinalIgnoreCase ) );
			var isDoorFrameOrDecor = ml.Contains( "frame" ) || ml.Contains( "jamb" ) || ml.Contains( "trim" )
				|| ml.Contains( "glow" ) || ml.Contains( "gib" ) || ml.Contains( "vfx" ) || ml.Contains( "lock" );

			Model resource = null;
			var hasPhysics = true;
			if ( isAnimatedCreature || isAnimatedDefaultProp )
			{
				// Never call Model.Load("mount://...") synchronously inside SceneLoader.BuildScene() (re-enters the resource loader lock!).
				// Instead, attach MountedModel so the mount registers Skeleton & Clip loaders for AnimationPlayer!
				hasPhysics = false;
			}
			else if ( model.StartsWith( '*' ) )
				resource = int.TryParse( model.AsSpan( 1 ), out var idx ) && idx > 0 && idx < models.Length ? models[idx] : null;
			else if ( model.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) || model.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) )
				(resource, hasPhysics) = LoadPropModel( assets, model, allowSkinning: isSplitBlastDoor || isSurveyBeacon || isInteractableAnim || hasDefaultAnim );
			else
				continue;

			if ( !isAnimatedCreature && !isAnimatedDefaultProp && resource is null )
				continue;

			// Reject unnamed massive LTM/Control/TDM arena barrier func_brush shells (e.g. Olympus *95: 26544x16825x28672)
			// that lack script_name/targetname and would otherwise create giant invisible one-sided collision traps.
			if ( !skybox && model.StartsWith( '*' ) && classname is "func_brush" or "func_brush_lightweight"
				&& string.IsNullOrEmpty( scriptName ) && string.IsNullOrEmpty( entity.GetValueOrDefault( "targetname" ) )
				&& resource is not null && resource.Bounds.Size is var bsz && (bsz.x > 4000f || bsz.y > 4000f || bsz.z > 4000f) )
				continue;

			var a = ParseVector( entity.GetValueOrDefault( "angles" ) );
			// BSP brush sub-models (*1, *2, ...) for breachable_glass, func_wall, func_detail, and func_brush
			// already have their geometry baked at their final world orientation in Lump 0x0E — applying `angles`
			// again double-rotates energy windows 90° out of their frames!
			var isBakedBrush = model.StartsWith( '*' )
				&& classname is "breachable_glass" or "func_wall" or "func_detail" or "func_brush" or "func_brush_lightweight";
			var origin = ParseVector( entity.GetValueOrDefault( "origin" ) );
			var isGrowTower = !skybox && scriptName.Contains( "grow_tower", StringComparison.OrdinalIgnoreCase );
			var rotatorPivot = !skybox && growTowers is not null && !string.IsNullOrEmpty( linkGuid )
				&& growTowers.BrushGuidToPivot.TryGetValue( linkGuid, out var rp ) ? rp : null;
			var isRotating = !skybox && (isGrowTower || classname == "func_rotating" || rotatorPivot is not null);
			var go = new GameObject( true, entity.GetValueOrDefault( "targetname" ) ?? (isGrowTower ? scriptName : classname) )
			{
				Parent = rotatorPivot ?? dynamic,
				IsStatic = !isRotating && !isAnimatedCreature && !isAnimatedDefaultProp && !isSplitBlastDoor && !isVerticalBlastDoor && !isPairedSlidingDoor && classname is "func_brush" or "func_brush_lightweight" or "func_wall" or "func_detail",
				WorldPosition = origin,
				WorldRotation = isBakedBrush ? Rotation.Identity : new Angles( a.x, a.y, a.z ).ToRotation(),
			};
			if ( float.TryParse( entity.GetValueOrDefault( "modelscale" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale ) && scale > 0 )
				go.WorldScale = scale;

			if ( isAnimatedDefaultProp )
			{
				var skinned = go.AddComponent<SkinnedModelRenderer>();
				skinned.UseAnimGraph = false;
				var mounted = go.AddComponent<MountedModel>();
				mounted.MountName = Host.Ident;
				mounted.ModelPath = ApexAssets.NormalizeModelPath( model );
				mounted.Renderer = skinned;
				var skin = int.TryParse( entity.GetValueOrDefault( "skin" ), out var sk ) ? sk : 0;
				if ( skin > 0 )
					skinned.MaterialGroup = $"Skin {skin}";
				var ap = go.AddComponent<R5.ApexAnimatedProp>();
				ap.DefaultAnim = defaultAnim;
				ap.StartCycle = ParseFloat( entity.GetValueOrDefault( "DefaultCycle" ), 0f );
				ap.HoldAnimation = entity.GetValueOrDefault( "HoldAnimation" ) == "1";
				if ( !string.IsNullOrEmpty( linkGuid ) )
					spawnedByGuid[linkGuid] = go;
				continue;
			}

			if ( isAnimatedCreature )
			{
				var skinned = go.AddComponent<SkinnedModelRenderer>();
				skinned.UseAnimGraph = false;
				if ( isFlyer || isLeviathan )
					skinned.RenderType = ModelRenderer.ShadowRenderType.Off;

				var animPath = ApexAssets.NormalizeModelPath( model );
				if ( animPath.Contains( "flyer_kingscanyon_animated", StringComparison.OrdinalIgnoreCase ) )
					animPath = "mdl/creatures/flyer/flyer_kingscanyon_animated.rmdl";

				if ( isLeviathan )
				{
					// Leviathan _avt models live in Kings Canyon's map pak; load directly via LoadPropModel with skinning enabled.
					skinned.Model = LoadPropModel( assets, model, allowSkinning: true ).Model;
					go.AddComponent<R5.ApexLeviathan>();
				}
				else
				{
					var mounted = go.AddComponent<MountedModel>();
					mounted.MountName = Host.Ident;
					mounted.ModelPath = animPath;
					mounted.Renderer = skinned;

					if ( isFlyer )
					{
						var col = go.AddComponent<SphereCollider>();
						col.Radius = 48f;
						var flyer = go.AddComponent<R5.ApexLootFlyer>();
						var isCaged = scriptName.Contains( "caged", StringComparison.OrdinalIgnoreCase );
						flyer.Mode = isCaged ? R5.ApexFlyerMode.Caged : R5.ApexFlyerMode.Circling;
						flyer.AutoDetectPerch = !isCaged;
						flyer.CarryDeathBox = !isCaged && (flyerIndex++ % 2 == 0);
						flyer.CircleRadius = 380f + (flyerIndex % 5) * 95f;
						flyer.CircleSpeed = 0.36f + (flyerIndex % 4) * 0.06f;
					}
					else if ( isMrvn )
					{
						var col = go.AddComponent<BoxCollider>();
						col.Center = new Vector3( 0, 0, 36 );
						col.Scale = new Vector3( 32, 32, 72 );
						go.AddComponent<R5.ApexLootMrvn>();
					}
					else if ( isLootTick )
					{
						var col = go.AddComponent<SphereCollider>();
						col.Center = new Vector3( 0, 0, 14 );
						col.Radius = 18f;
						go.AddComponent<R5.ApexLootTick>();
					}
				}
				continue;
			}

			var isSkyScreen = classname.Equals( "prop_uvanim", StringComparison.OrdinalIgnoreCase )
				|| scriptName.Contains( "virtual_stadium", StringComparison.OrdinalIgnoreCase );
			var wantsSkinned = isSplitBlastDoor || isSurveyBeacon || isInteractableAnim || (hasDefaultAnim && resource.BoneCount > 0);
			ModelRenderer renderer;
			if ( wantsSkinned )
			{
				var smr = go.AddComponent<SkinnedModelRenderer>();
				smr.UseAnimGraph = false;
				smr.CreateBoneObjects = isSplitBlastDoor;
				smr.Model = resource;
				renderer = smr;
				if ( hasDefaultAnim && !isSplitBlastDoor && !isSurveyBeacon && !isInteractableAnim )
				{
					var ap = go.AddComponent<R5.ApexAnimatedProp>();
					ap.DefaultAnim = defaultAnim;
					ap.StartCycle = ParseFloat( entity.GetValueOrDefault( "DefaultCycle" ), 0f );
					ap.HoldAnimation = entity.GetValueOrDefault( "HoldAnimation" ) == "1";
				}
			}
			else
			{
				renderer = go.AddComponent<ModelRenderer>();
				renderer.Model = resource;
			}
			if ( !string.IsNullOrEmpty( linkGuid ) )
				spawnedByGuid[linkGuid] = go;
			if ( isSkyScreen || entity.GetValueOrDefault( "disableshadows" ) == "1" )
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			if ( !skybox && !isSkyScreen && hasPhysics && entity.GetValueOrDefault( "solid" ) != "0" )
				go.AddComponent<ModelCollider>().Model = resource;

			if ( !skybox )
			{
				if ( isRotating )
				{
					var rot = go.AddComponent<R5.ApexRotatingPlatform>();
					rot.DegreesPerSecond = isGrowTower ? 6f : ParseFloat( entity.GetValueOrDefault( "maxspeed" ), 12f );
					rot.CarryRadius = isGrowTower ? 1150f : 384f;
				}
				else
				{
					spawnedEntities.Add( (go, classname, origin, scriptName, linkGuid) );
				}

				var isDoor = isSplitBlastDoor || isVerticalBlastDoor || isPairedSlidingDoor
					|| classname is "prop_door" or "func_door" or "func_door_rotating"
					|| scriptName.Equals( "CausticLabDoor", StringComparison.OrdinalIgnoreCase )
					|| (!isDoorFrameOrDecor && (ml.Contains( "door_single" ) || ml.Contains( "door_double" ) || ml.Contains( "sliding_door" )
						|| ml.Contains( "door_sliding" ) || ml.Contains( "door_large" ) || ml.Contains( "canyonlands_door" )
						|| ml.Contains( "vault_door" ) || ml.Contains( "bunker_door" )));
				var isBin = classname is "prop_loot_bin" || ml.Contains( "loot_bin" ) || ml.Contains( "supply_bin" );
				var isTrident = ml.Contains( "olympus_hovercraft_trident" ) || ml.Contains( "hovercraft_trident" );
				var isJumpPad = editorClass.Equals( "script_survival_jumppad", StringComparison.OrdinalIgnoreCase ) || ml.Contains( "octane_jump_pad" );

				if ( isDoor )
				{
					// Guarantee every interactive door has a real solid collider (so players cannot walk through it and E always hits it).
					var hasValidModelPhys = resource.Physics is not null && resource.Physics.Parts.Count > 0;
					var existingCol = go.GetComponent<ModelCollider>();
					if ( !hasValidModelPhys || existingCol is null )
					{
						if ( existingCol is not null ) existingCol.Destroy();
						var b = resource.Bounds;
						var sz = new Vector3(
							MathF.Max( b.Size.x, 10f ),
							MathF.Max( b.Size.y, 10f ),
							MathF.Max( b.Size.z, 10f ) );
						var box = go.AddComponent<BoxCollider>();
						box.Center = b.Center;
						box.Scale = sz;
					}

					var door = go.AddComponent<R5.ApexDoor>();
					if ( isSplitBlastDoor )
					{
						door.Style = R5.ApexDoorStyle.SplitHorizontal;
						door.IsSliding = true;
						door.IsHeavyDoor = true;
						door.SlideDistance = MathF.Max( resource.Bounds.Size.y * 0.46f, 114f );
					}
					else if ( isVerticalBlastDoor )
					{
						door.Style = R5.ApexDoorStyle.SlideVertical;
						door.IsSliding = true;
						door.IsHeavyDoor = true;
						var height = resource.Bounds.Size.z;
						door.SlideDistance = height > 40f ? height * 0.86f : (ml.Contains( "256x256" ) ? 220f : 168f);
					}
					else if ( isPairedSlidingDoor )
					{
						door.Style = R5.ApexDoorStyle.SlideHorizontal;
						door.IsSliding = true;
						door.IsHeavyDoor = true;
						var width = MathF.Max( resource.Bounds.Size.x, resource.Bounds.Size.y );
						door.SlideDistance = width > 20f ? width * 0.95f : (scriptName.Contains( "silo_door", StringComparison.OrdinalIgnoreCase ) ? 110f : 76f);
						door.SlideSign = scriptName.Contains( "_left", StringComparison.OrdinalIgnoreCase ) ? -1f : 1f;
					}
					else if ( classname == "func_door" || ml.Contains( "sliding" ) || ml.Contains( "garage" ) || ml.Contains( "blast" ) || ml.Contains( "door_large" ) )
					{
						door.Style = ml.Contains( "garage" ) || ml.Contains( "blast" ) || ml.Contains( "elevator" ) || ml.Contains( "door_large" )
							? R5.ApexDoorStyle.SlideVertical
							: R5.ApexDoorStyle.SlideHorizontal;
						door.IsSliding = true;
						door.IsHeavyDoor = ml.Contains( "vault" ) || ml.Contains( "blast" ) || ml.Contains( "bunker" ) || ml.Contains( "door_large" );
						door.SlideDistance = door.Style == R5.ApexDoorStyle.SlideVertical
							? MathF.Max( resource.Bounds.Size.z * 0.86f, 110f )
							: MathF.Max( MathF.Max( resource.Bounds.Size.x, resource.Bounds.Size.y ) * 0.95f, 76f );
					}
					else
					{
						door.Style = R5.ApexDoorStyle.Hinged;
						door.IsHeavyDoor = ml.Contains( "vault" ) || ml.Contains( "blast" ) || ml.Contains( "bunker" );
					}
				}
				else if ( isBin )
				{
					var bin = go.AddComponent<R5.ApexLootContainer>();
					bin.IsCarePackage = ml.Contains( "droppod" );
					bin.IsExtendedBin = ml.Contains( "extended" ) || ml.Contains( "blue" ) || entity.GetValueOrDefault( "skin" ) == "1";
				}
				else if ( classname == "breachable_glass" || ml.Contains( "breachglass" ) )
				{
					go.AddComponent<R5.ApexBreachableGlass>();
				}
				else if ( isTrident )
				{
					var col = go.AddComponent<BoxCollider>();
					col.Center = new Vector3( 0f, 0f, 34f );
					col.Scale = new Vector3( 156f, 108f, 52f );
					go.AddComponent<R5.ApexTridentVehicle>();
				}
				else if ( isJumpPad )
				{
					go.AddComponent<R5.ApexJumpPad>();
				}
				else if ( isSurveyBeacon )
				{
					if ( go.GetComponent<Collider>() is null )
					{
						var col = go.AddComponent<BoxCollider>();
						col.Center = new Vector3( 0f, 0f, 52f );
						col.Scale = new Vector3( 42f, 42f, 104f );
					}
					go.AddComponent<R5.ApexSurveyBeacon>();
				}
				else if ( isMapInteractable )
				{
					if ( go.GetComponent<Collider>() is null )
					{
						var b = resource.Bounds;
						var col = go.AddComponent<BoxCollider>();
						col.Center = b.Center;
						col.Scale = new Vector3( MathF.Max( b.Size.x, 24f ), MathF.Max( b.Size.y, 24f ), MathF.Max( b.Size.z, 36f ) );
					}
					var inter = go.AddComponent<R5.ApexMapInteractable>();
					inter.DefaultSkin = (int)ParseFloat( entity.GetValueOrDefault( "defaultSkin" ), 0f );
					inter.PressedSkin = (int)ParseFloat( entity.GetValueOrDefault( "pressedSkin" ), 1f );
					inter.MultiUseDelay = Math.Clamp( ParseFloat( entity.GetValueOrDefault( "multiUseDelay" ), 15f ), 2f, 60f );
					inter.PromptTitle = scriptName.Contains( "hologram", StringComparison.OrdinalIgnoreCase )
						? "Activate Hologram"
						: "Activate Console";
					foreach ( var (lk, lv) in entity )
					{
						if ( !lk.StartsWith( "link_to_guid_", StringComparison.OrdinalIgnoreCase ) || string.IsNullOrWhiteSpace( lv ) )
							continue;
						if ( !entByGuid.TryGetValue( lv, out var targetEnt ) )
							continue;
						var tec = targetEnt.GetValueOrDefault( "editorclass" ) ?? "";
						if ( tec.Equals( "script_generic_map_interactable_audio", StringComparison.OrdinalIgnoreCase ) )
						{
							inter.AudioKey = targetEnt.GetValueOrDefault( "audioKey" );
							inter.AudioPos = ParseVector( targetEnt.GetValueOrDefault( "origin" ) );
						}
						else if ( tec.Equals( "script_generic_map_interactable_animation", StringComparison.OrdinalIgnoreCase ) )
						{
							inter.DefaultAnimation = targetEnt.GetValueOrDefault( "defaultAnimation" );
							inter.ActiveAnimation = targetEnt.GetValueOrDefault( "activeAnimation" );
							pendingInteractables.Add( (inter, lv) );
						}
					}
				}
			}
		}

		// Complete deferred links for script_generic_map_interactable -> animated target GameObjects.
		if ( !skybox && pendingInteractables.Count > 0 )
		{
			foreach ( var (comp, targetGuid) in pendingInteractables )
			{
				if ( spawnedByGuid.TryGetValue( targetGuid, out var targetGo ) )
					comp.LinkedAnimObject = targetGo;
			}
		}

		// Wire continuous script_mover_path movers (e.g. World's Edge conveyors/gondolas, E-District moving platforms).
		if ( !skybox )
		{
			var pathMoverCount = 0;
			var claimedMoverTargets = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var moverEnt in entities )
			{
				var mc = moverEnt.GetValueOrDefault( "classname" ) ?? "";
				if ( mc is not ("script_mover" or "script_mover_lightweight") )
					continue;
				var mec = moverEnt.GetValueOrDefault( "editorclass" ) ?? "";
				if ( mec.Equals( "script_rotator", StringComparison.OrdinalIgnoreCase ) )
					continue;
				var msn = moverEnt.GetValueOrDefault( "script_name" ) ?? "";
				if ( msn.Contains( "door", StringComparison.OrdinalIgnoreCase ) || msn.Contains( "wall", StringComparison.OrdinalIgnoreCase ) )
					continue;
				var mOrig = ParseVector( moverEnt.GetValueOrDefault( "origin" ) );
				if ( !keep( mOrig ) )
					continue;

				// Find linked script_mover_path start node and linked visible brush/prop entities.
				Dictionary<string, string> firstPathNode = null;
				var linkedChildren = new List<GameObject>();
				foreach ( var (lk, lv) in moverEnt )
				{
					if ( !lk.StartsWith( "link_to_guid_", StringComparison.OrdinalIgnoreCase ) || string.IsNullOrWhiteSpace( lv ) )
						continue;
					if ( entByGuid.TryGetValue( lv, out var targetEnt )
						&& string.Equals( targetEnt.GetValueOrDefault( "editorclass" ), "script_mover_path", StringComparison.OrdinalIgnoreCase ) )
					{
						firstPathNode ??= targetEnt;
					}
					else if ( !claimedMoverTargets.Contains( lv ) && spawnedByGuid.TryGetValue( lv, out var childGo ) && childGo.IsValid() )
					{
						linkedChildren.Add( childGo );
					}
				}
				if ( firstPathNode is null || linkedChildren.Count == 0 )
					continue;
				// Skip flag-gated one-shot sequence paths (like bunker doors waiting for a trigger flag).
				if ( !string.IsNullOrWhiteSpace( firstPathNode.GetValueOrDefault( "scr_flag_wait" ) ) )
					continue;

				var waypoints = new List<Vector3>();
				var wpAngles = new List<Angles>();
				var waits = new List<float>();
				var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
				var curNode = firstPathNode;
				var isLoop = false;
				while ( curNode is not null && waypoints.Count < 128 )
				{
					var ng = curNode.GetValueOrDefault( "link_guid" ) ?? "";
					if ( !string.IsNullOrEmpty( ng ) && !visited.Add( ng ) )
					{
						isLoop = true;
						break;
					}
					if ( !string.IsNullOrWhiteSpace( curNode.GetValueOrDefault( "scr_flag_wait" ) ) )
					{
						waypoints.Clear();
						break;
					}
					var p = ParseVector( curNode.GetValueOrDefault( "origin" ) );
					var av = ParseVector( curNode.GetValueOrDefault( "angles" ) );
					waypoints.Add( p );
					wpAngles.Add( new Angles( av.x, av.y, av.z ) );
					waits.Add( Math.Clamp( ParseFloat( curNode.GetValueOrDefault( "path_wait" ), 0f ), 0f, 15f ) );

					Dictionary<string, string> nextNode = null;
					foreach ( var (nk, nv) in curNode )
					{
						if ( nk.StartsWith( "link_to_guid_", StringComparison.OrdinalIgnoreCase )
							&& !string.IsNullOrWhiteSpace( nv )
							&& entByGuid.TryGetValue( nv, out var cand )
							&& string.Equals( cand.GetValueOrDefault( "editorclass" ), "script_mover_path", StringComparison.OrdinalIgnoreCase ) )
						{
							nextNode = cand;
							break;
						}
					}
					curNode = nextNode;
				}
				if ( waypoints.Count < 2 )
					continue;

				var totalSpan = 0f;
				for ( var wi = 1; wi < waypoints.Count; wi++ )
					totalSpan += waypoints[wi - 1].Distance( waypoints[wi] );
				if ( totalSpan < 32f )
					continue;

				var pivotGo = new GameObject( true, string.IsNullOrEmpty( msn ) ? $"path_mover_{pathMoverCount}" : $"{msn}_{pathMoverCount}" )
				{
					Parent = dynamic,
					IsStatic = false,
					WorldPosition = waypoints[0],
					WorldRotation = wpAngles[0].ToRotation(),
				};
				var pm = pivotGo.AddComponent<R5.ApexPathMover>();
				pm.Waypoints = waypoints.ToArray();
				pm.WaypointAngles = wpAngles.ToArray();
				pm.Waits = waits.ToArray();
				pm.Loop = isLoop;
				pm.Speed = Math.Clamp( ParseFloat( moverEnt.GetValueOrDefault( "path_speed" ), 100f ), 20f, 800f );
				pm.StartDelay = Math.Clamp( ParseFloat( moverEnt.GetValueOrDefault( "start_delay" ), 0f ), 0f, 10f );

				foreach ( var child in linkedChildren )
				{
					child.IsStatic = false;
					child.SetParent( pivotGo, keepWorldPosition: true );
					if ( child.GetComponent<Collider>() is null && child.GetComponent<ModelRenderer>() is { Model: { } cm } )
						child.AddComponent<ModelCollider>().Model = cm;
				}
				foreach ( var (lk, lv) in moverEnt )
					if ( lk.StartsWith( "link_to_guid_", StringComparison.OrdinalIgnoreCase ) && !string.IsNullOrWhiteSpace( lv ) )
						claimedMoverTargets.Add( lv );
				pathMoverCount++;
			}
			if ( pathMoverCount > 0 )
				Log.Info( $"Apex Legends {mapName}: animated {pathMoverCount} continuous script_mover_path movers" );
		}

		// Parent train stop panel, train flatbed supply bins, and station elevator loot bins to their moving pivots.
		if ( !skybox && movingTrain is not null )
		{
			foreach ( var (childGo, cls, pos, sn, lg) in spawnedEntities )
			{
				if ( !string.IsNullOrEmpty( lg ) && movingTrain.LinkedEntityGuidToParent.TryGetValue( lg, out var linkedParent ) )
				{
					childGo.IsStatic = false;
					childGo.SetParent( linkedParent, keepWorldPosition: true );
					if ( string.Equals( sn, "train_stop_panel", StringComparison.OrdinalIgnoreCase ) )
					{
						var panel = childGo.AddComponent<R5.ApexTrainStopPanel>();
						panel.Train = movingTrain.Controller;
						movingTrain.Controller.StopPanel = childGo;
					}
					continue;
				}

				if ( cls is "prop_dynamic" or "prop_dynamic_lightweight" or "prop_loot_bin" or "prop_survival" )
				{
					if ( movingTrain.FindCarForEntityOrigin( pos ) is { } trainCar )
					{
						childGo.IsStatic = false;
						childGo.SetParent( trainCar, keepWorldPosition: true );
						continue;
					}

					if ( movingTrain.StationBinPivots.Count > 0 && string.Equals( sn, "survival_lootbin", StringComparison.OrdinalIgnoreCase ) )
					{
						foreach ( var (pivot, pOrig) in movingTrain.StationBinPivots )
						{
							var dx = pos.x - pOrig.x;
							var dy = pos.y - pOrig.y;
							var dz = pos.z - pOrig.z;
							if ( dx * dx + dy * dy <= 72f * 72f && dz >= -64f && dz <= 160f )
							{
								childGo.IsStatic = false;
								childGo.SetParent( pivot, keepWorldPosition: true );
								break;
							}
						}
					}
				}
			}
		}

		if ( !skybox )
		{
			if ( mapName.Contains( "canyonlands_staging", StringComparison.OrdinalIgnoreCase ) )
			{
				foreach ( var row in R5.Weapons.RangeGuns( assets ).GroupBy( entry => entry.Row ) )
				{
					var prefix = $"guns_{row.Key}_";
					var start = entities.FirstOrDefault( e => e.GetValueOrDefault( "script_name" ) == prefix + "start" );
					var end = entities.FirstOrDefault( e => e.GetValueOrDefault( "script_name" ) == prefix + "end" );
					if ( start == null || end == null ) continue;
					var from = ParseVector( start.GetValueOrDefault( "origin" ) );
					var to = ParseVector( end.GetValueOrDefault( "origin" ) );
					var angles = ParseVector( start.GetValueOrDefault( "angles" ) );
					var guns = row.ToArray();
					for ( int i = 0; i < guns.Length; i++ )
					{
						var fraction = guns.Length == 1 ? 0.5f : i / (float)(guns.Length - 1);
						var point = new GameObject( true, $"spawn_{guns[i].Name}" )
						{
							Parent = world,
							WorldPosition = from + (to - from) * fraction,
							WorldRotation = new Angles( angles.x, angles.y, angles.z ).ToRotation()
						};
						var rack = point.AddComponent<R5.ApexWeaponSpawn>();
						rack.WeaponName = guns[i].Name;
						rack.Refill = true;
					}
				}

				// Spawn live shielded Apex Firing Range Combat Dummies cleanly at runtime (never call GetPrefab inside BuildScene!).
				var dummyPrefabs = new[] { "dummie_training", "dummie_combat", "dummie_v20" };
				var dummyIdx = 0;
				foreach ( var e in entities )
				{
					if ( e.GetValueOrDefault( "script_name" ) != "spawnpoint_frdummy" )
						continue;
					var dOrig = ParseVector( e.GetValueOrDefault( "origin" ) );
					if ( !keep( dOrig ) ) continue;
					var dAng = ParseVector( e.GetValueOrDefault( "angles" ) );
					var spawner = new GameObject( true, $"frdummy_spawn_{dummyIdx}" )
					{
						Parent = world,
						WorldPosition = dOrig,
						WorldRotation = new Angles( 0, dAng.y, 0 ).ToRotation(),
					};
					spawner.AddComponent<R5.ApexNpcSpawner>().PrefabName = dummyPrefabs[dummyIdx++ % dummyPrefabs.Length];
				}
			}
			var spawn = entities.FirstOrDefault( e => e.GetValueOrDefault( "classname" ) is
				"info_player_start" or "info_spawnpoint_human_start" or "info_spawnpoint_human"
				or "info_player_spawnpoint" or "info_survival_drop_zone" );
			if ( spawn is not null )
			{
				var a = ParseVector( spawn.GetValueOrDefault( "angles" ) );
				new GameObject( true, "spawn" )
				{
					Parent = world,
					WorldPosition = ParseVector( spawn.GetValueOrDefault( "origin" ) ) + Vector3.Up * 16f,
					WorldRotation = new Angles( 0, a.y, 0 ).ToRotation(),
				}.AddComponent<SpawnPoint>();
			}
			else if ( models.Length > 0 && models[0] is { } worldModel )
			{
				new GameObject( true, "spawn" )
				{
					Parent = world,
					WorldPosition = worldModel.Bounds.Center + Vector3.Up * 64f,
				}.AddComponent<SpawnPoint>();
			}
		}
	}

	/// <summary>
	/// Decodes Apex Legends rBSP <c>model[0]</c> authored BVH world collision (Lumps 0x10/0x12/0x13/0x14/0x03),
	/// filtering out clip-only invisible barriers, static-prop refs (type 9),
	/// and heightfield terrain (type 10) into fast-cooking spatial Rubikon collision chunks.
	/// </summary>
	private bool BuildWorldBvhCollision( ApexBsp bsp, GameObject world, Func<Vector3, bool> keep, out HashSet<int> bvhPropIds )
	{
		bvhPropIds = [];
		var modelsRaw = bsp.Lump( ApexBsp.Models );
		var nodes = bsp.Lump( ApexBsp.BvhNodes );
		var leaves = bsp.Lump( ApexBsp.BvhLeaves );
		if ( modelsRaw.Length < 64 || nodes.Length < 64 || leaves.Length < 8 )
			return false;

		var root = BinaryPrimitives.ReadUInt32LittleEndian( modelsRaw.AsSpan( 32 ) );
		var startLeaf = BinaryPrimitives.ReadUInt32LittleEndian( modelsRaw.AsSpan( 36 ) );
		var baseVert = BinaryPrimitives.ReadUInt32LittleEndian( modelsRaw.AsSpan( 40 ) );
		var modelPacked = (BinaryPrimitives.ReadUInt32LittleEndian( modelsRaw.AsSpan( 44 ) ) & 1u) != 0;
		var modelOrigin = RespawnBsp.ReadVector3( modelsRaw.AsSpan( 48 ) );
		var modelStep = BinaryPrimitives.ReadSingleLittleEndian( modelsRaw.AsSpan( 60 ) ) * 65536f;
		var nodeCount = (uint)(nodes.Length / 64);
		if ( root == uint.MaxValue || root >= nodeCount || !float.IsFinite( modelStep ) || modelStep <= 0f )
			return false;

		var masks = bsp.Lump( ApexBsp.CollisionMasks );
		var unpackedVerts = bsp.Lump( ApexBsp.Vertices );
		var packedVerts = bsp.Lump( ApexBsp.PackedVertices );
		var vertStride = modelPacked ? 6 : 12;
		var baseVertByte = (long)baseVert * vertStride;

		var colChunks = new Dictionary<(int Cx, int Cy), (List<Vector3> Positions, List<int> Indices)>();
		const float ColChunkSize = 8192f;
		var totalTris = 0;

		void AddTri( Vector3 a, Vector3 b, Vector3 c )
		{
			if ( !float.IsFinite( a.x ) || !float.IsFinite( b.x ) || !float.IsFinite( c.x ) )
				return;
			const float MaxEdgeSq = 16384f * 16384f;
			if ( (a - b).LengthSquared > MaxEdgeSq || (b - c).LengthSquared > MaxEdgeSq || (c - a).LengthSquared > MaxEdgeSq )
				return;
			var center = (a + b + c) * (1f / 3f);
			if ( !keep( center ) )
				return;
			var key = ((int)MathF.Floor( center.x / ColChunkSize ), (int)MathF.Floor( center.y / ColChunkSize ));
			if ( !colChunks.TryGetValue( key, out var chunk ) )
				colChunks[key] = chunk = ([], []);
			var i0 = chunk.Positions.Count;
			// Raw rBSP BVH triangles already carry upward-facing CCW normals (nzPos >> nzNeg); preserve (a, b, c) winding!
			chunk.Positions.Add( a );
			chunk.Positions.Add( b );
			chunk.Positions.Add( c );
			chunk.Indices.Add( i0 );
			chunk.Indices.Add( i0 + 1 );
			chunk.Indices.Add( i0 + 2 );
			totalTris++;
		}

		bool TryReadVert( byte[] buf, long baseOfs, uint index, bool packed, Vector3 origin, float step, out Vector3 pos )
		{
			if ( packed )
			{
				var ofs = baseOfs + (long)index * 6;
				if ( ofs < 0 || ofs + 6 > buf.Length )
				{
					pos = default;
					return false;
				}
				var s = buf.AsSpan( (int)ofs, 6 );
				pos = origin + new Vector3(
					BinaryPrimitives.ReadInt16LittleEndian( s ),
					BinaryPrimitives.ReadInt16LittleEndian( s[2..] ),
					BinaryPrimitives.ReadInt16LittleEndian( s[4..] ) ) * step;
				return true;
			}
			else
			{
				var ofs = baseOfs + (long)index * 12;
				if ( ofs < 0 || ofs + 12 > buf.Length )
				{
					pos = default;
					return false;
				}
				pos = RespawnBsp.ReadVector3( buf.AsSpan( (int)ofs, 12 ) );
				return true;
			}
		}

		int EmitPolygons( int dataOfs, byte[] vertBuf, long vertBaseOfs, Vector3 origin, float step, bool packed, bool quad )
		{
			if ( dataOfs < 0 || dataOfs + 4 > leaves.Length )
				return 4;
			var header = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( dataOfs ) );
			var run = (header >> 16) << 10;
			var count = ((header >> 12) & 15u) + 1u;
			var bits = quad ? 10 : 11;
			var runMask = (1u << bits) - 1u;
			if ( dataOfs + 4 * (count + 1) > leaves.Length )
				return (int)(4 * (count + 1));

			for ( var i = 1u; i <= count; i++ )
			{
				var code = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( dataOfs + (int)(4 * i) ) );
				run += code & runMask;
				if ( !TryReadVert( vertBuf, vertBaseOfs, run, packed, origin, step, out var a )
					|| !TryReadVert( vertBuf, vertBaseOfs, run + 1u + ((code >> bits) & 511u), packed, origin, step, out var b )
					|| !TryReadVert( vertBuf, vertBaseOfs, run + 1u + ((code >> (bits + 9)) & 511u), packed, origin, step, out var c ) )
					continue;
				AddTri( a, b, c );
				if ( quad )
					AddTri( b, b + c - a, c );
			}
			return (int)(4 * (count + 1));
		}

		var bvhPropsLocal = bvhPropIds;
		void EmitLeaf( int leafOfs, int type, int maskIdx )
		{
			if ( type == 9 )
			{
				if ( leafOfs >= 0 && leafOfs + 4 <= leaves.Length )
					bvhPropsLocal.Add( (int)(BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( leafOfs ) ) & 0xFFFFFFu) );
				return;
			}
			if ( type == 10 || leafOfs < 0 || leafOfs >= leaves.Length )
				return;

			// Keep only genuine bullet+player-solid world/floor/grate/glass surfaces:
			// 0x01 (CONTENTS_SOLID) or 0x400000 (bullet-solid) combined with 0x200 or 0x1000 — this keeps all normal world
			// geometry (0xEB1280) AND Hammond Labs floors (0xEB0280) & solid grates (0xE30240), while rejecting invisible
			// playerclip/grate-clip barriers (0xA30248, 0xC00080, 0xA30080, 0xA30000, 0x230000, 0xB10000) and water (0x20, 0xA0).
			if ( masks.Length >= (maskIdx + 1) * 4 )
			{
				var mask = BinaryPrimitives.ReadUInt32LittleEndian( masks.AsSpan( maskIdx * 4 ) );
				var hasSolidSurface = (mask & 0x01u) != 0
					|| ((mask & 0x00400000u) != 0 && (mask & (0x00000200u | 0x00001000u)) != 0);
				var isWaterOnly = (mask & 0x20u) != 0 && (mask & (0x01u | 0x1000u)) == 0;
				if ( !hasSolidSurface || isWaterOnly )
					return;
			}

			if ( type is >= 4 and <= 7 )
			{
				var isPacked = (type & 1) != 0;
				var vBuf = isPacked ? packedVerts : unpackedVerts;
				var vBase = isPacked == modelPacked ? baseVertByte : (long)baseVert * (isPacked ? 6 : 12);
				EmitPolygons( leafOfs, vBuf, vBase, modelOrigin, modelStep, isPacked, type >= 6 );
			}
			else if ( type == 8 && leafOfs + 20 <= leaves.Length )
			{
				int n = leaves[leafOfs];
				int planes = leaves[leafOfs + 1];
				int tris = leaves[leafOfs + 2];
				int quads = leaves[leafOfs + 3];
				var basePos = RespawnBsp.ReadVector3( leaves.AsSpan( leafOfs + 4 ) );
				var scale = BinaryPrimitives.ReadSingleLittleEndian( leaves.AsSpan( leafOfs + 16 ) ) * 65536f;
				if ( !float.IsFinite( scale ) || scale <= 0f )
					return;
				var vertsOfs = leafOfs + 20;
				var polyOfs = leafOfs + ((20 + 6 * n + 3 * planes + 3) & ~3);
				for ( var i = 0; i < tris + quads && polyOfs < leaves.Length; i++ )
					polyOfs += EmitPolygons( polyOfs, leaves, vertsOfs, basePos, scale, true, i >= tris );
			}
		}

		var todo = new Stack<uint>();
		todo.Push( root );
		var visited = new bool[nodeCount];
		while ( todo.Count > 0 )
		{
			var idx = todo.Pop();
			if ( idx >= nodeCount || visited[idx] )
				continue;
			visited[idx] = true;
			var meta = (int)idx * 64 + 48;
			for ( var j = 0; j < 4; j++ )
			{
				var type = (nodes[meta + 8 + 4 * (j / 2)] >> (4 * (j % 2))) & 15;
				if ( type == 1 )
					continue;
				var ptr = BinaryPrimitives.ReadUInt32LittleEndian( nodes.AsSpan( meta + 4 * j ) ) >> 8;
				if ( type == 0 )
				{
					var child = root + ptr;
					if ( child < nodeCount )
						todo.Push( child );
					continue;
				}
				var lo = (int)((startLeaf + ptr) * 4);
				if ( lo < 0 || lo >= leaves.Length )
					continue;
				if ( type != 3 )
				{
					EmitLeaf( lo, type, nodes[meta] );
				}
				else if ( lo + 4 <= leaves.Length )
				{
					var count = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( lo ) );
					if ( count == 0 || count > 65536 || lo + 4 + count * 4 > leaves.Length )
						continue;
					var at = lo + 4 + (int)count * 4;
					for ( uint k = 0; k < count && at < leaves.Length; k++ )
					{
						var desc = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( lo + 4 + (int)k * 4 ) );
						var size = (int)(desc >> 16) * 4;
						EmitLeaf( at, (int)((desc >> 8) & 255), (int)(desc & 255) );
						at += size;
					}
				}
			}
		}

		if ( totalTris == 0 )
			return false;

		var colRoot = new GameObject( true, "world_bvh_collision" ) { Parent = world, IsStatic = true };
		colRoot.Tags.Add( "world" );
		var chunkIdx = 0;
		foreach ( var (_, col) in colChunks )
		{
			if ( col.Positions.Count == 0 || col.Indices.Count < 3 )
				continue;
			var colModel = Model.Builder
				.WithName( $"respawn/r5/maps/{mapName}/world_bvh_col_{chunkIdx++}.vmdl" )
				.AddCollisionMesh( col.Positions, col.Indices )
				.Create();
			_models.Add( colModel );
			var cgo = new GameObject( true, $"world_bvh_col_{chunkIdx}" ) { Parent = colRoot, IsStatic = true };
			cgo.Tags.Add( "world" );
			cgo.AddComponent<ModelCollider>().Model = colModel;
		}

		Log.Info( $"Apex Legends {mapName}: built world BVH collision ({totalTris} tris, {chunkIdx} chunks)" );
		return true;
	}

	private sealed class RmapLandscapeResolver
	{
		public readonly ApexAssets.RmapLandscapeData Rmap;
		public readonly List<ApexAssets.LandscapeLayerPbr> Biomes = [];
		public readonly byte[] LayerToBiome;
		public readonly byte DefaultBiome;
		private readonly Dictionary<ushort, Material> _pairMaterials = [];
		private readonly ApexAssets _assets;
		private readonly string _mapName;

		private RmapLandscapeResolver( ApexAssets assets, string mapName, ApexAssets.RmapLandscapeData rmap, List<ApexAssets.LandscapeLayerPbr> biomes, byte[] layerToBiome, byte defaultBiome )
		{
			_assets = assets;
			_mapName = mapName;
			Rmap = rmap;
			Biomes = biomes;
			LayerToBiome = layerToBiome;
			DefaultBiome = defaultBiome;
		}

		public static RmapLandscapeResolver TryCreate( ApexAssets assets, string mapName )
		{
			if ( !assets.TryReadActiveMapLandscape( out var rmap ) )
				return null;

			var activeMatNames = assets.GetActiveMapMaterialNames().ToList();
			activeMatNames.Sort( StringComparer.OrdinalIgnoreCase );
			var biomes = new List<ApexAssets.LandscapeLayerPbr>();
			var dedup = new Dictionary<(Texture, Texture), byte>();
			var biomeByCat = new Dictionary<string, byte>( StringComparer.OrdinalIgnoreCase );
			var biomeCatIsClean = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			var layerToBiome = new byte[rmap.Layers.Length];
			Array.Fill( layerToBiome, (byte)255 );

			static string StripLayerStem( string path )
			{
				var file = System.IO.Path.GetFileNameWithoutExtension( path.Replace( '\\', '/' ) ).ToLowerInvariant();
				foreach ( var suf in new[] { "_nosub", "_dn", "_wld", "_decal_01", "_decal_02", "_landscape_01", "_landscape_02", "_landscape" } )
				{
					if ( file.EndsWith( suf, StringComparison.Ordinal ) && file.Length > suf.Length + 3 )
						file = file[..^suf.Length];
				}
				return file;
			}

			static string ClassifyBiome( string path )
			{
				var l = path.ToLowerInvariant().Replace( "desertlands", "" );
				if ( l.Contains( "sulfur" ) ) return "sulfur";
				if ( l.Contains( "snow" ) && !l.Contains( "moss" ) ) return "snow";
				if ( l.Contains( "ice" ) ) return "ice";
				if ( l.Contains( "moss" ) ) return "moss";
				if ( l.Contains( "grass" ) || l.Contains( "meadow" ) || l.Contains( "flora" ) || l.Contains( "flower" ) ) return "grass";
				if ( l.Contains( "volcanic" ) || l.Contains( "lava" ) || l.Contains( "obsidian" ) ) return "volcanic";
				if ( l.Contains( "sand" ) || l.Contains( "beach" ) || l.Contains( "desert" ) ) return "sand";
				if ( l.Contains( "rubble" ) || l.Contains( "stone" ) || l.Contains( "rock" ) || l.Contains( "gravel" ) || l.Contains( "landslide" ) || l.Contains( "river_floor" ) || l.Contains( "riverbed" ) ) return "rock";
				if ( l.Contains( "mud" ) || (l.Contains( "puddle" ) && (l.Contains( "dirt" ) || l.Contains( "ground" ))) ) return "mud";
				if ( l.Contains( "asphalt" ) || l.Contains( "concrete" ) || l.Contains( "paved_road" ) || l.Contains( "roadway" ) ) return "asphalt";
				if ( l.Contains( "/water/" ) || (l.Contains( "water" ) && !l.Contains( "dirt" ) && !l.Contains( "underwater" )) || l.Contains( "river" ) ) return "water";
				return "dirt";
			}

			static bool IsNonTerrainCandidate( string cl ) =>
				!cl.StartsWith( "world/", StringComparison.Ordinal )
				|| cl.Contains( "/dev/" ) || cl.Contains( "/test/" ) || cl.Contains( "decal" )
				|| cl.Contains( "lava_river" ) || cl.Contains( "_ilum" ) || cl.Contains( "skybox" )
				|| cl.Contains( "rocks_eroded" ) || cl.Contains( "rock_cluster" ) || cl.Contains( "cliffwall" ) || cl.Contains( "cliffbroken" )
				|| cl.Contains( "waterwheel" ) || cl.Contains( "tarp" ) || cl.Contains( "timeshift" )
				|| cl.Contains( "sidewalk_curb" ) || cl.Contains( "s2s_" ) || cl.Contains( "thunderdome_metal" )
				|| cl.Contains( "asphalt_desert_edge" ) || cl.Contains( "erosion_02_bm_b2t" )
				|| cl.Contains( "imc_int_" ) || cl.Contains( "imc_concrete" ) || cl.Contains( "homestead_" )
				|| cl.Contains( "/homestead/" ) || cl.Contains( "/cloth/" ) || cl.Contains( "/firstgen/" )
				|| cl.Contains( "/mendoko/" ) || cl.Contains( "/railing/" ) || cl.Contains( "/windows/" ) || cl.Contains( "/wood/" );

			static bool IsSquareTerrainTexture( Texture tex )
			{
				if ( tex is null || !tex.IsValid || tex.Width <= 0 || tex.Height <= 0 )
					return false;
				return Math.Max( tex.Width, tex.Height ) < Math.Min( tex.Width, tex.Height ) * 2;
			}

			static ApexAssets.LandscapeLayerPbr ExtractPbr( Material m, bool layer2 )
			{
				if ( layer2 && m.GetTexture( "g_tColor2" ) is { } c2 )
				{
					return new ApexAssets.LandscapeLayerPbr(
						c2,
						m.GetTexture( "g_tNormal2" ) ?? m.GetTexture( "g_tNormal" ),
						m.GetTexture( "g_tGloss2" ) ?? m.GetTexture( "g_tGloss" ),
						m.GetTexture( "g_tSpecular2" ) ?? m.GetTexture( "g_tSpecular" ),
						m.GetTexture( "g_tR5Occlusion2" ) ?? m.GetTexture( "g_tOcclusion" ),
						m.GetTexture( "g_tR5Cavity2" ) ?? m.GetTexture( "g_tCavity" ) );
				}
				return new ApexAssets.LandscapeLayerPbr(
					m.GetTexture( "g_tColor" ),
					m.GetTexture( "g_tNormal" ),
					m.GetTexture( "g_tGloss" ),
					m.GetTexture( "g_tSpecular" ),
					m.GetTexture( "g_tOcclusion" ),
					m.GetTexture( "g_tCavity" ) );
			}

			byte RegisterBiome( ApexAssets.LandscapeLayerPbr pbr )
			{
				var key = (pbr.Color, pbr.Normal);
				if ( dedup.TryGetValue( key, out var existing ) )
					return existing;
				var id = (byte)Math.Min( biomes.Count, 250 );
				if ( biomes.Count < 251 )
				{
					biomes.Add( pbr );
					dedup[key] = id;
				}
				return id;
			}

			var exactCount = 0;
			for ( var i = 0; i < rmap.Layers.Length; i++ )
			{
				var path = rmap.Layers[i].MaterialPath;
				var pathLow = path.ToLowerInvariant();
				var allowWater = pathLow.Contains( "water" );
				var wantsSnowOrIce = pathLow.Contains( "snow" ) || pathLow.Contains( "ice" );
				var mat = assets.LoadMaterial( path, $"respawn/r5/materials/{ApexAssets.NormalizeMaterialName( path )}.vmat" );
				ApexAssets.LandscapeLayerPbr? pbr = null;
				var fromCleanSingle = false;

				if ( mat is not null && !assets.IsEffectCard( mat ) && (allowWater || !assets.IsWaterSurface( mat )) && IsSquareTerrainTexture( mat.GetTexture( "g_tColor" ) ) )
				{
					pbr = ExtractPbr( mat, layer2: false );
					fromCleanSingle = true;
				}
				else
				{
					var baseName = System.IO.Path.GetFileNameWithoutExtension( path ).ToLowerInvariant();
					var stem = StripLayerStem( path );
					var baseAlt = baseName.Replace( "tropical_", "tropic_" );
					var stemAlt = stem.Replace( "tropical_", "tropic_" );
					// Also derive a number-stripped root stem (e.g. "volcanic_ground_03" -> "volcanic_ground") and
					// underscore-stripped stem (e.g. "dirt_gravel_roadway" -> "dirtgravelroadway") so sibling single-layer
					// materials like dirt_gravelroadway_01_alt_wld_b2t and volcanic_ground_02 match cleanly.
					var rootStem = stemAlt;
					if ( rootStem.Length > 4 && rootStem[^3] == '_' && char.IsDigit( rootStem[^2] ) && char.IsDigit( rootStem[^1] ) )
						rootStem = rootStem[..^3];
					var compactStem = rootStem.Replace( "_", "" );

					string bestMatName = null;
					var useLayer2 = false;
					var bestScore = int.MinValue;
					var bestClean = false;
					foreach ( var cand in activeMatNames )
					{
						var cl = cand.ToLowerInvariant();
						if ( IsNonTerrainCandidate( cl ) )
							continue;
						if ( !allowWater && cl.Contains( "/water/" ) )
							continue;
						// Never match a non-snow/non-ice layer (e.g. volcanic_ground_03) against a _zup snow/ice blend cap!
						if ( !wantsSnowOrIce && (cl.Contains( "_zup" ) || cl.Contains( "ice_" ) || cl.Contains( "_ice" ) || cl.Contains( "snow_" ) || cl.Contains( "_snow" )) )
							continue;

						var isBlend = cl.Contains( "_bm" ) || cl.Contains( "_to_" );
						var matchIdx = cl.IndexOf( baseName, StringComparison.Ordinal );
						if ( matchIdx < 0 && baseAlt != baseName )
							matchIdx = cl.IndexOf( baseAlt, StringComparison.Ordinal );
						var score = 0;
						if ( matchIdx >= 0 ) score += 100;
						else
						{
							matchIdx = cl.IndexOf( stem, StringComparison.Ordinal );
							if ( matchIdx < 0 && stemAlt != stem )
								matchIdx = cl.IndexOf( stemAlt, StringComparison.Ordinal );
							if ( matchIdx >= 0 ) score += 75;
							else if ( rootStem.Length >= 8 && (matchIdx = cl.IndexOf( rootStem, StringComparison.Ordinal )) >= 0 )
								score += isBlend ? 50 : 65;
							else if ( !isBlend && compactStem.Length >= 10 && cl.Replace( "_", "" ).Contains( compactStem, StringComparison.Ordinal ) )
							{
								score += 60;
								matchIdx = cl.LastIndexOf( '/' ) + 1;
							}
							else continue;
						}
						if ( !isBlend ) score += 60;
						if ( cl.Contains( "_zup" ) ) score -= 50;
						if ( !pathLow.Contains( "dirt" ) && cl.Contains( "dirt" ) ) score -= 80;
						var slashIdx = cl.LastIndexOf( '/' );
						var relIdx = matchIdx - (slashIdx + 1);
						var leafLen = Math.Max( 1, cl.Length - (slashIdx + 1) );
						var toIdx = cl.IndexOf( "_to_", slashIdx + 1, StringComparison.Ordinal );
						var hasPrefixDigitSep = false;
						if ( toIdx < 0 && relIdx >= 4 )
						{
							var prefix = cl.AsSpan( slashIdx + 1, relIdx );
							for ( var pi = 0; pi + 2 < prefix.Length; pi++ )
							{
								if ( prefix[pi] == '_' && char.IsDigit( prefix[pi + 1] )
									&& (prefix[pi + 2] == '_' || (pi + 3 < prefix.Length && char.IsDigit( prefix[pi + 2] ) && prefix[pi + 3] == '_')) )
								{
									hasPrefixDigitSep = true;
									break;
								}
							}
						}
						var secondHalf = isBlend && (toIdx >= 0 ? matchIdx > toIdx : (hasPrefixDigitSep || relIdx > leafLen / 3));
						if ( score > bestScore )
						{
							bestScore = score;
							bestMatName = cand;
							useLayer2 = secondHalf;
							bestClean = !isBlend;
						}
					}
					if ( bestMatName is not null )
					{
						var m = assets.LoadMaterial( bestMatName, $"respawn/r5/materials/{ApexAssets.NormalizeMaterialName( bestMatName )}.vmat" );
						if ( m is not null && !assets.IsEffectCard( m ) && (allowWater || !assets.IsWaterSurface( m )) && m.GetTexture( "g_tColor" ) is not null )
						{
							var extracted = ExtractPbr( m, useLayer2 );
							if ( IsSquareTerrainTexture( extracted.Color ) )
							{
								pbr = extracted;
								fromCleanSingle = bestClean;
							}
						}
					}
				}

				if ( pbr is { } resolved && resolved.Color is not null )
				{
					var bid = RegisterBiome( resolved );
					layerToBiome[i] = bid;
					exactCount++;
					// Never let specialty track/decal/crater/tarp/erosion overlays overwrite a base terrain category!
					var isSpecialty = pathLow.Contains( "track" ) || pathLow.Contains( "decal" ) || pathLow.Contains( "crater" )
						|| pathLow.Contains( "tarp" ) || pathLow.Contains( "striation" ) || pathLow.Contains( "erosion" )
						|| pathLow.Contains( "/test/" );
					if ( !isSpecialty )
					{
						var cat = ClassifyBiome( path );
						if ( !biomeByCat.ContainsKey( cat ) || (fromCleanSingle && !biomeCatIsClean.Contains( cat )) )
						{
							biomeByCat[cat] = bid;
							if ( fromCleanSingle ) biomeCatIsClean.Add( cat );
						}
					}
				}
			}

			// Discover any missing biome category from clean single-layer natural terrain materials in the active map RPak.
			foreach ( var cand in activeMatNames )
			{
				var cl = cand.ToLowerInvariant();
				if ( IsNonTerrainCandidate( cl ) || cl.Contains( "/water/" )
					|| cl.Contains( "bone_skull" ) || cl.Contains( "bone_rib" )
					|| cl.Contains( "/signs/" ) || cl.Contains( "/metal/" ) || cl.Contains( "metal_" ) || cl.Contains( "_metal" )
					|| cl.Contains( "/wall" ) || cl.Contains( "_wall" ) || cl.Contains( "grate" ) || cl.Contains( "grating" )
					|| cl.Contains( "/roof" ) || cl.Contains( "/floors/" ) || cl.Contains( "/ceiling" ) || cl.Contains( "/trim" )
					|| cl.Contains( "/plastic/" ) || cl.Contains( "billboard" ) || cl.Contains( "ferrofluid" )
					|| cl.Contains( "glass" ) || cl.Contains( "panel" ) || cl.Contains( "industrial" ) || cl.Contains( "tech_" )
					|| cl.Contains( "_b2t" ) || cl.Contains( "blend2trans" ) || cl.Contains( "_bt" ) )
					continue;
				if ( cl.Contains( "_bm" ) || cl.Contains( "_to_" ) || cl.Contains( "_zup" ) )
					continue;
				var cat = ClassifyBiome( cl );
				if ( biomeByCat.ContainsKey( cat ) )
					continue;
				var m = assets.LoadMaterial( cand, $"respawn/r5/materials/{ApexAssets.NormalizeMaterialName( cand )}.vmat" );
				if ( m is null || assets.IsEffectCard( m ) || assets.IsWaterSurface( m ) || m.GetTexture( "g_tColor2" ) is not null || !IsSquareTerrainTexture( m.GetTexture( "g_tColor" ) ) )
					continue;
				biomeByCat[cat] = RegisterBiome( ExtractPbr( m, layer2: false ) );
			}

			if ( biomes.Count == 0 )
				return null;

			byte defaultBiome = biomeByCat.TryGetValue( "dirt", out var db ) ? db
				: (biomeByCat.TryGetValue( "rock", out var rb ) ? rb : (byte)0);
			for ( var i = 0; i < layerToBiome.Length; i++ )
			{
				if ( layerToBiome[i] != 255 )
					continue;
				var cat = ClassifyBiome( rmap.Layers[i].MaterialPath );
				layerToBiome[i] = biomeByCat.TryGetValue( cat, out var cb ) ? cb : defaultBiome;
			}

			Log.Info( $"Apex Legends {mapName}: resolved RMAP PBR landscape ({exactCount}/{rmap.Layers.Length} direct layers -> {biomes.Count} unique full-res PBR biomes)" );
			return new RmapLandscapeResolver( assets, mapName, rmap, biomes, layerToBiome, defaultBiome );
		}

		public Material CreateTerrainMaterial()
			=> _assets.CreateRmapTerrainMaterial(
				$"respawn/r5/maps/{_mapName}/rmap_terrain.vmat",
				Biomes,
				Rmap,
				LayerToBiome,
				DefaultBiome,
				tileUnits: 256f );

		public Material GetPairMaterial( byte bA, byte bB )
		{
			if ( bA > bB ) (bA, bB) = (bB, bA);
			var key = (ushort)((bA << 8) | bB);
			if ( _pairMaterials.TryGetValue( key, out var cached ) )
				return cached;
			var isBlend = bA != bB;
			var mat = _assets.CreateRmapBlendMaterial(
				$"respawn/r5/maps/{_mapName}/rmap_land_{bA}_{bB}.vmat",
				Biomes[bA],
				Biomes[bB],
				isBlend,
				tileUnits: 256f );
			_pairMaterials[key] = mat;
			return mat;
		}

		public int PairMaterialCount => _pairMaterials.Count;

		/// <summary>
		/// Evaluates smooth organic RMAP biome weights at world position (wx, wy) using a 9-tap ~66u Gaussian-weighted
		/// kernel over the 4096×4096 RMAP sub-cell splat map, returning the top 2 biomes and their integer weights.
		/// </summary>
		public void SampleVertexBiomes( float wx, float wy, out byte b0, out int w0, out byte b1, out int w1 )
		{
			var map = Rmap.LayerMap1024;
			var cx0 = (int)MathF.Floor( (wx - Rmap.Origin.x) / Rmap.Size.x * 4096f );
			var cy0 = (int)MathF.Floor( (wy - Rmap.Origin.y) / Rmap.Size.y * 4096f );
			var layerCount = LayerToBiome.Length;

			// Inline stack-allocated top-4 accumulator (zero GC allocations across millions of vertices).
			Span<byte> ids = stackalloc byte[4];
			Span<int> wts = stackalloc int[4];
			var count = 0;

			static void Accum( Span<byte> ids, Span<int> wts, ref int count, byte biome, int wt )
			{
				for ( var i = 0; i < count; i++ )
				{
					if ( ids[i] == biome ) { wts[i] += wt; return; }
				}
				if ( count < ids.Length )
				{
					ids[count] = biome;
					wts[count] = wt;
					count++;
				}
			}

			ReadOnlySpan<int> dx = [0, -2, 2, 0, 0, -4, 4, 0, 0, -3, 3, -3, 3];
			ReadOnlySpan<int> dy = [0, 0, 0, -2, 2, 0, 0, -4, 4, -3, -3, 3, 3];
			ReadOnlySpan<int> kw = [6, 4, 4, 4, 4, 2, 2, 2, 2, 2, 2, 2, 2];
			ReadOnlySpan<int> slotOfs = [12, 13, 14, 15, 11];
			Span<byte> cellBiomes = stackalloc byte[5];

			for ( var tap = 0; tap < dx.Length; tap++ )
			{
				var cx = Math.Clamp( cx0 + dx[tap], 0, 4095 );
				var cy = Math.Clamp( cy0 + dy[tap], 0, 4095 );
				var tOfs = (((cy >> 2) * 1024) + (cx >> 2)) * 16;
				var k = ((cy & 3) << 2) | (cx & 3);
				uint mask;
				if ( k < 6 )
					mask = (BinaryPrimitives.ReadUInt32LittleEndian( map.AsSpan( tOfs ) ) >> (k * 5)) & 31u;
				else if ( k < 12 )
					mask = (BinaryPrimitives.ReadUInt32LittleEndian( map.AsSpan( tOfs + 4 ) ) >> ((k - 6) * 5)) & 31u;
				else
					mask = (BinaryPrimitives.ReadUInt32LittleEndian( map.AsSpan( tOfs + 8 ) ) >> ((k - 12) * 5)) & 31u;

				var wTap = kw[tap] * 6; // scale by 6 so 1..3 active layers divide cleanly
				var hits = 0;
				for ( var b = 0; b < 5; b++ )
				{
					if ( (mask & (1u << b)) == 0 ) continue;
					var lid = map[tOfs + slotOfs[b]];
					if ( lid < layerCount )
						cellBiomes[hits++] = LayerToBiome[lid];
				}
				if ( hits == 0 )
				{
					var lid = map[tOfs + 12];
					if ( lid >= layerCount ) lid = map[tOfs + 10];
					Accum( ids, wts, ref count, lid < layerCount ? LayerToBiome[lid] : DefaultBiome, wTap );
				}
				else
				{
					var share = wTap / hits;
					for ( var h = 0; h < hits; h++ )
						Accum( ids, wts, ref count, cellBiomes[h], share );
				}
			}

			if ( count == 0 )
			{
				b0 = DefaultBiome; w0 = 1; b1 = DefaultBiome; w1 = 0;
				return;
			}
			// Pick top 2 biomes by weight.
			var i0 = 0;
			for ( var i = 1; i < count; i++ )
				if ( wts[i] > wts[i0] ) i0 = i;
			b0 = ids[i0]; w0 = wts[i0];

			var i1 = -1;
			for ( var i = 0; i < count; i++ )
				if ( i != i0 && (i1 < 0 || wts[i] > wts[i1]) ) i1 = i;
			if ( i1 >= 0 && wts[i1] > 0 )
			{
				b1 = ids[i1]; w1 = wts[i1];
			}
			else
			{
				b1 = b0; w1 = 0;
			}
		}
	}

	/// <summary>
	/// Builds Season 24 Landscape heightfield terrain collision and full-resolution native PBR visual chunks from
	/// Lump 0x15/0x16/0x13 and the map's <c>rmap</c>/<c>llyr</c> biome splat table (with smooth per-vertex
	/// <c>F_R5BLEND</c> triplanar blending — zero blocky tile borders and 100% sharp ground-level detail!),
	/// seating visual vertices 1.0u below exact collision Z so overlapping Model[0] road/snow skirts never Z-fight.
	/// </summary>
	private void BuildHeightfieldTerrain( ApexAssets assets, ApexBsp bsp, GameObject world )
	{
		var grid = bsp.Lump( ApexBsp.TerrainGrid );
		var heights = bsp.Lump( ApexBsp.TerrainHeights );
		var modelsRaw = bsp.Lump( ApexBsp.Models );
		var nodes = bsp.Lump( ApexBsp.BvhNodes );
		var leaves = bsp.Lump( ApexBsp.BvhLeaves );
		if ( grid.Length < 40 || heights.Length == 0 || modelsRaw.Length < 64 || nodes.Length < 64 || leaves.Length < 36 )
			return;

		var root = BinaryPrimitives.ReadUInt32LittleEndian( modelsRaw.AsSpan( 32 ) );
		var firstLeaf = BinaryPrimitives.ReadUInt32LittleEndian( modelsRaw.AsSpan( 36 ) );
		var nodeCount = (uint)(nodes.Length / 64);
		if ( root == uint.MaxValue || root >= nodeCount )
			return;

		var origin = RespawnBsp.ReadVector3( grid );
		var step = RespawnBsp.ReadVector3( grid.AsSpan( 12 ) );
		int gridW = BinaryPrimitives.ReadUInt16LittleEndian( grid.AsSpan( 24 ) );
		int gridH = BinaryPrimitives.ReadUInt16LittleEndian( grid.AsSpan( 26 ) );
		if ( step.x <= 0f || step.y <= 0f || gridW <= 0 || gridH <= 0 )
			return;

		// Prefer true Season 24+ RMAP full-res PBR triplanar vertex-blended landscape!
		var rmapResolver = RmapLandscapeResolver.TryCreate( assets, mapName );
		var useRmap = rmapResolver is not null;

		// Parse Lump 0x11 (CollisionSurface: 8B each -> flags + texStrOfs) as fallback for any map lacking RMAP.
		var surfLump = useRmap ? [] : bsp.Lump( 0x11 );
		var texStrLump = useRmap ? [] : bsp.Lump( ApexBsp.TexDataStrings );
		var spCandidates = new Dictionary<byte, List<string>>();
		for ( var i = 0; (i + 1) * 8 <= surfLump.Length; i++ )
		{
			var flags = BinaryPrimitives.ReadUInt32LittleEndian( surfLump.AsSpan( i * 8 ) );
			var strOfs = BinaryPrimitives.ReadInt32LittleEndian( surfLump.AsSpan( i * 8 + 4 ) );
			var spId = (byte)((flags >> 16) & 0xFFu);
			if ( strOfs < 0 || strOfs >= texStrLump.Length )
				continue;
			var end = strOfs;
			while ( end < texStrLump.Length && texStrLump[end] != 0 )
				end++;
			if ( end <= strOfs )
				continue;
			var rawName = Encoding.ASCII.GetString( texStrLump, strOfs, end - strOfs ).Replace( '\\', '/' );
			if ( !rawName.StartsWith( "world/", StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( !spCandidates.TryGetValue( spId, out var list ) )
				spCandidates[spId] = list = [];
			if ( !list.Contains( rawName, StringComparer.OrdinalIgnoreCase ) )
				list.Add( rawName );
		}

		byte TileSurfaceProp( ushort tileU32 )
		{
			var idx = tileU32 & 4095;
			if ( (idx + 1) * 8 > surfLump.Length )
				return 0;
			return (byte)((BinaryPrimitives.ReadUInt32LittleEndian( surfLump.AsSpan( idx * 8 ) ) >> 16) & 0xFFu);
		}

		static bool IsRejectedTerrainMat( string n, byte spId )
		{
			var l = n.ToLowerInvariant();
			if ( l.Contains( "tools/" ) || l.Contains( "/dev/" ) || l.Contains( "decal" )
				|| l.Contains( "/roof" ) || l.Contains( "roof_" ) || l.Contains( "/wall" ) || l.Contains( "_wall" )
				|| l.Contains( "/floors/" ) || l.Contains( "_floor" ) || l.Contains( "/ceiling" ) || l.Contains( "ceiling_" ) || l.Contains( "marble" ) || l.Contains( "timeshift" )
				|| l.Contains( "trim" ) || l.Contains( "glass" ) || l.Contains( "metal" )
				|| l.Contains( "concrete_panels" ) || l.Contains( "floating" )
				|| l.Contains( "splash" ) || l.Contains( "waterfall" ) || l.Contains( "fog" ) || l.Contains( "sky" )
				|| l.Contains( "aluminum" ) || l.Contains( "cafeteria" ) || l.Contains( "quarry" )
				|| l.Contains( "base_shaders" ) || l.Contains( "oceanwater" ) || l.Contains( "depth_blend" )
				|| l.Contains( "vertcol_depthblend" ) || l.Contains( "imc_concrete" ) )
				return true;
			if ( spId != 0x0E && l.Contains( "/water/" ) )
				return true;
			if ( spId != 0x36 && l.Contains( "/asphalt/" ) )
				return true;
			return false;
		}

		static int ScoreTerrainMat( string n, byte spId )
		{
			var l = n.ToLowerInvariant();
			var score = 0;
			var isBlend = l.Contains( "_bm" ) || l.Contains( "_to_" );
			if ( !isBlend ) score += 100;
			if ( l.Contains( "_wld" ) ) score += 20;
			if ( l.Contains( "_vtx" ) ) score -= 25;
			if ( spId != 0x15 && (l.Contains( "puddle" ) || l.Contains( "_wet" )) ) score -= 35;

			if ( spId == 0x3D && l.Contains( "snow" ) && !l.Contains( "ice" ) ) score += 140;
			else if ( spId == 0x3E && l.Contains( "ice" ) ) score += 140;
			else if ( spId == 0x17 && (l.Contains( "/moss/" ) || l.Contains( "/grass/" )) ) score += 140;
			else if ( spId == 0x09 )
			{
				if ( l.Contains( "/dirt/" ) || l.Contains( "/ground/" ) ) score += 140;
				else if ( l.Contains( "/grass/" ) ) score -= 80;
			}
			else if ( spId == 0x74 && (l.Contains( "volcanic" ) || l.Contains( "lava_land" )) ) score += 140;
			else if ( spId == 0x15 && (l.Contains( "mud" ) || l.Contains( "puddle" ) || l.Contains( "leaves" )) ) score += 120;
			else if ( (spId == 0x33 || spId == 0x19) && (l.Contains( "rubble" ) || l.Contains( "stone" ) || l.Contains( "rock" ) || l.Contains( "gravel" )) ) score += 120;
			else if ( (spId == 0x14 || spId == 0x7D || spId == 0x7C) && (l.Contains( "sand" ) || l.Contains( "desert" )) ) score += 140;
			else if ( spId == 0x36 && l.Contains( "asphalt" ) ) score += 140;
			else if ( spId == 0x0E && l.Contains( "water" ) ) score += 140;
			return score;
		}

		static IEnumerable<string> ExpandTerrainCandidates( string name, byte spId )
		{
			var lower = name.ToLowerInvariant();
			if ( spId == 0x17 && lower.Contains( "icelandic_moss_01_wld" ) )
				yield return "world/moss/icelandic_moss_01_wld";
			if ( spId == 0x09 && lower.Contains( "icelandic_dirt_01_wld" ) )
				yield return "world/dirt/icelandic_dirt_01_wld";
			if ( spId == 0x36 && lower.Contains( "asphalt_light_dirty_cracked_01" ) )
				yield return "world/concrete/asphalt_light_dirty_cracked_01_wld";
			var toIdx = lower.IndexOf( "_to_", StringComparison.Ordinal );
			if ( toIdx > 8 )
			{
				var prefix = name[..toIdx];
				yield return prefix;
				if ( !prefix.EndsWith( "_wld", StringComparison.OrdinalIgnoreCase ) )
					yield return prefix + "_wld";
			}
			yield return name;
		}

		var resolvedTerrainMats = new Dictionary<byte, (string Name, Material Mat)>();
		Material ResolveFallbackTerrainMaterial( byte spId )
		{
			if ( resolvedTerrainMats.TryGetValue( spId, out var cached ) )
				return cached.Mat;
			if ( !spCandidates.TryGetValue( spId, out var rawList ) || rawList.Count == 0 )
			{
				resolvedTerrainMats[spId] = (null, null);
				return null;
			}
			var expanded = new List<string>();
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var raw in rawList )
			{
				if ( IsRejectedTerrainMat( raw, spId ) )
					continue;
				foreach ( var cand in ExpandTerrainCandidates( raw, spId ) )
				{
					if ( !IsRejectedTerrainMat( cand, spId ) && seen.Add( cand ) )
						expanded.Add( cand );
				}
			}
			expanded.Sort( ( a, b ) => ScoreTerrainMat( b, spId ).CompareTo( ScoreTerrainMat( a, spId ) ) );
			Material fallbackBlend = null;
			string fallbackBlendName = null;
			foreach ( var cand in expanded )
			{
				var loaded = assets.LoadMaterial( cand, $"respawn/r5/materials/{ApexAssets.NormalizeMaterialName( cand )}.vmat" );
				if ( loaded is null || assets.IsEffectCard( loaded ) )
					continue;
				if ( spId != 0x0E && assets.IsWaterSurface( loaded ) )
					continue;
				if ( loaded.GetTexture( "g_tColor2" ) is not null && fallbackBlend is null )
				{
					fallbackBlend = loaded;
					fallbackBlendName = cand;
					continue;
				}
				var matCopy = loaded.CreateCopy();
				matCopy.SetFeature( "F_LIGHTMAP", 0 );
				matCopy.SetFeature( "F_TRANSLUCENT", 0 );
				matCopy.SetFeature( "F_ADDITIVE", 0 );
				matCopy.SetFeature( "F_ALPHA_TEST", 0 );
				resolvedTerrainMats[spId] = (cand, matCopy);
				return matCopy;
			}
			if ( fallbackBlend is not null )
			{
				var matCopy = fallbackBlend.CreateCopy();
				matCopy.SetFeature( "F_LIGHTMAP", 0 );
				matCopy.SetFeature( "F_TRANSLUCENT", 0 );
				matCopy.SetFeature( "F_ADDITIVE", 0 );
				matCopy.SetFeature( "F_ALPHA_TEST", 0 );
				resolvedTerrainMats[spId] = (fallbackBlendName, matCopy);
				return matCopy;
			}
			resolvedTerrainMats[spId] = (null, null);
			return null;
		}

		// Full 1:1 heightfield collision resolution (4096u Rubikon chunks) + full-res PBR visual chunks (8192u).
		var colChunks = new Dictionary<(int Cx, int Cy), (List<Vector3> Positions, List<int> Indices)>();
		var visChunks = new Dictionary<(int Cx, int Cy), Dictionary<ushort, (List<ApexWorldVertex> Vertices, List<int> Indices)>>();
		var spTileCounts = new Dictionary<byte, int>();
		const float ColChunkSize = 4096f;
		const float VisChunkSize = 8192f;
		const float VisZBias = -1.0f;
		const float TerrainUvScale = 1f / 256f;

		static Vector4 OrthoTerrainTangent( Vector3 n )
		{
			var t = new Vector3( 1f, 0f, 0f ) - n * n.x;
			if ( t.LengthSquared < 1e-6f )
				t = new Vector3( 0f, 1f, 0f ) - n * n.y;
			return new Vector4( t.Normal, -1f );
		}

		// Two-pass unified heightfield grid: weld shared border vertices across adjacent patches (eliminating
		// Z-quantization cracks / dotted grid lines) and compute smooth global central-difference normals!
		var useFlatGrid = (long)gridW * gridH <= 4_194_304;
		var flatSumZ = useFlatGrid ? new float[gridW * gridH] : null;
		var flatCnt = useFlatGrid ? new ushort[gridW * gridH] : null;
		var sparseGrid = useFlatGrid ? null : new Dictionary<(int Gx, int Gy), (float SumZ, int Count)>();
		var patchOffsets = new List<int>( 4096 );

		void RecordPatch( int leafOfs )
		{
			if ( leafOfs < 0 || leafOfs + 36 > leaves.Length )
				return;
			var tile = leaves.AsSpan( leafOfs, 36 );
			int x = BinaryPrimitives.ReadUInt16LittleEndian( tile );
			int y = BinaryPrimitives.ReadUInt16LittleEndian( tile[2..] );
			int sx = tile[4];
			int sy = tile[5];
			int stride = tile[7];
			if ( sx < 2 || sy < 2 || stride <= 0 )
				return;
			if ( (sx - 1) % stride != 0 || (sy - 1) % stride != 0 )
				return;
			if ( x + sx > gridW || y + sy > gridH )
				return;
			var w = 1 + (sx - 1) / stride;
			var h = 1 + (sy - 1) / stride;
			if ( w < 2 || h < 2 || w > 16 || h > 16 )
				return;
			var zOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian( tile[12..] );
			if ( zOfs < 0 || zOfs + w * h > heights.Length )
				return;
			var low = BinaryPrimitives.ReadSingleLittleEndian( tile[16..] );
			var scale = BinaryPrimitives.ReadSingleLittleEndian( tile[20..] );
			if ( !float.IsFinite( low ) || !float.IsFinite( scale ) || scale < 0f )
				return;

			patchOffsets.Add( leafOfs );
			for ( var j = 0; j < h; j++ )
			{
				var gy = y + j * stride;
				for ( var i = 0; i < w; i++ )
				{
					var raw = heights[zOfs + j * w + i];
					if ( raw == 0 ) continue;
					var gx = x + i * stride;
					var wz = low + (raw - 1) * scale;
					if ( useFlatGrid )
					{
						var gi = gy * gridW + gx;
						flatSumZ[gi] += wz;
						if ( flatCnt[gi] < ushort.MaxValue ) flatCnt[gi]++;
					}
					else
					{
						var k = (gx, gy);
						if ( sparseGrid.TryGetValue( k, out var cur ) )
							sparseGrid[k] = (cur.SumZ + wz, cur.Count + 1);
						else
							sparseGrid[k] = (wz, 1);
					}
				}
			}
		}

		bool TryGetWeldedZ( int gx, int gy, out float wz )
		{
			if ( (uint)gx >= (uint)gridW || (uint)gy >= (uint)gridH ) { wz = 0f; return false; }
			if ( useFlatGrid )
			{
				var gi = gy * gridW + gx;
				var c = flatCnt[gi];
				if ( c == 0 ) { wz = 0f; return false; }
				wz = flatSumZ[gi] / c;
				return true;
			}
			if ( sparseGrid.TryGetValue( (gx, gy), out var cur ) && cur.Count > 0 )
			{
				wz = cur.SumZ / cur.Count;
				return true;
			}
			wz = 0f;
			return false;
		}

		static byte ComputeVertexBlendAlpha( byte bA, byte bB, byte vB0, int vW0, byte vB1, int vW1, out bool hasWeight )
		{
			if ( bA == bB ) { hasWeight = true; return 0; }
			var wA = (vB0 == bA ? vW0 : 0) + (vB1 == bA ? vW1 : 0);
			var wB = (vB0 == bB ? vW0 : 0) + (vB1 == bB ? vW1 : 0);
			var tot = wA + wB;
			if ( tot <= 0 ) { hasWeight = false; return 128; }
			hasWeight = true;
			return (byte)Math.Clamp( (int)MathF.Round( 255f * wB / tot ), 0, 255 );
		}

		void EmitPatch( int leafOfs )
		{
			var tile = leaves.AsSpan( leafOfs, 36 );
			int x = BinaryPrimitives.ReadUInt16LittleEndian( tile );
			int y = BinaryPrimitives.ReadUInt16LittleEndian( tile[2..] );
			int sx = tile[4];
			int sy = tile[5];
			int stride = tile[7];
			var w = 1 + (sx - 1) / stride;
			var h = 1 + (sy - 1) / stride;
			var zOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian( tile[12..] );
			var low = BinaryPrimitives.ReadSingleLittleEndian( tile[16..] );
			var scale = BinaryPrimitives.ReadSingleLittleEndian( tile[20..] );

			var patchOriginX = origin.x + step.x * x;
			var patchOriginY = origin.y + step.y * y;
			var colKey = ((int)MathF.Floor( patchOriginX / ColChunkSize ), (int)MathF.Floor( patchOriginY / ColChunkSize ));
			if ( !colChunks.TryGetValue( colKey, out var col ) )
				colChunks[colKey] = col = ([], []);
			var baseCol = col.Positions.Count;

			var visKey = ((int)MathF.Floor( patchOriginX / VisChunkSize ), (int)MathF.Floor( patchOriginY / VisChunkSize ));
			if ( !visChunks.TryGetValue( visKey, out var visByMat ) )
				visChunks[visKey] = visByMat = [];

			var nVerts = w * h;
			Span<byte> cellH = stackalloc byte[nVerts];
			Span<Vector3> pts = stackalloc Vector3[nVerts];
			Span<Vector3> nmls = stackalloc Vector3[nVerts];
			for ( var j = 0; j < h; j++ )
			{
				var gy = y + j * stride;
				var wy = origin.y + step.y * gy;
				for ( var i = 0; i < w; i++ )
				{
					var gx = x + i * stride;
					var wx = origin.x + step.x * gx;
					var raw = heights[zOfs + j * w + i];
					cellH[j * w + i] = raw;
					var wz = (raw != 0 && TryGetWeldedZ( gx, gy, out var welded ))
						? welded
						: low + (Math.Max( 1, (int)raw ) - 1) * scale;
					var p = new Vector3( wx, wy, wz );
					pts[j * w + i] = p;
					col.Positions.Add( p );
				}
			}

			// Compute smooth global central-difference normals across the welded height grid (zero patch-edge seams!).
			var dxStep = step.x * stride;
			var dyStep = step.y * stride;
			for ( var j = 0; j < h; j++ )
			{
				var gy = y + j * stride;
				for ( var i = 0; i < w; i++ )
				{
					var gx = x + i * stride;
					var idx = j * w + i;
					var cz = pts[idx].z;
					var hasL = TryGetWeldedZ( gx - stride, gy, out var zL );
					var hasR = TryGetWeldedZ( gx + stride, gy, out var zR );
					var hasD = TryGetWeldedZ( gx, gy - stride, out var zD );
					var hasU = TryGetWeldedZ( gx, gy + stride, out var zU );

					float dzdx = (hasL && hasR) ? (zR - zL) / (2f * dxStep)
						: (hasR ? (zR - cz) / dxStep : (hasL ? (cz - zL) / dxStep : 0f));
					float dzdy = (hasD && hasU) ? (zU - zD) / (2f * dyStep)
						: (hasU ? (zU - cz) / dyStep : (hasD ? (cz - zD) / dyStep : 0f));

					var n = new Vector3( -dzdx, -dzdy, 1f );
					nmls[idx] = n.LengthSquared > 1e-6f ? n.Normal : Vector3.Up;
				}
			}

			// Emit collision triangles once (always identical regardless of visual path).
			for ( var j = 0; j + 1 < h; j++ )
			{
				for ( var i = 0; i + 1 < w; i++ )
				{
					var a = j * w + i;
					var b = a + 1;
					var c = a + w;
					var d = c + 1;
					if ( cellH[a] != 0 && cellH[c] != 0 && cellH[b] != 0 )
					{
						col.Indices.Add( baseCol + a ); col.Indices.Add( baseCol + b ); col.Indices.Add( baseCol + c );
					}
					if ( cellH[b] != 0 && cellH[c] != 0 && cellH[d] != 0 )
					{
						col.Indices.Add( baseCol + b ); col.Indices.Add( baseCol + d ); col.Indices.Add( baseCol + c );
					}
				}
			}

			if ( useRmap )
			{
				// Single-pass per-pixel RMAP terrain shader (r5_terrain.shader) blends all map biomes smoothly
				// on the GPU with zero patch/quad biome truncation and 1 draw call per spatial chunk.
				if ( !visByMat.TryGetValue( 0, out var vis ) )
					visByMat[0] = vis = ([], []);
				var baseVis = vis.Vertices.Count;
				for ( var idx = 0; idx < nVerts; idx++ )
				{
					var p = pts[idx];
					vis.Vertices.Add( new ApexWorldVertex
					{
						Position = new Vector3( p.x, p.y, p.z + VisZBias ),
						Normal = nmls[idx],
						Tangent = OrthoTerrainTangent( nmls[idx] ),
						TexCoord0 = new Vector2( p.x * TerrainUvScale, -p.y * TerrainUvScale ),
						TexCoord1 = Vector2.Zero,
						Color = new Color32( 255, 255, 255, 255 ),
					} );
				}
				for ( var j = 0; j + 1 < h; j++ )
				{
					for ( var i = 0; i + 1 < w; i++ )
					{
						var a = j * w + i;
						var b = a + 1;
						var c = a + w;
						var d = c + 1;
						if ( cellH[a] != 0 && cellH[c] != 0 && cellH[b] != 0 )
						{
							vis.Indices.Add( baseVis + a ); vis.Indices.Add( baseVis + b ); vis.Indices.Add( baseVis + c );
						}
						if ( cellH[b] != 0 && cellH[c] != 0 && cellH[d] != 0 )
						{
							vis.Indices.Add( baseVis + b ); vis.Indices.Add( baseVis + d ); vis.Indices.Add( baseVis + c );
						}
					}
				}
			}
			else
			{
				var spId = TileSurfaceProp( BinaryPrimitives.ReadUInt16LittleEndian( tile[32..] ) );
				spTileCounts[spId] = spTileCounts.GetValueOrDefault( spId ) + 1;
				if ( !visByMat.TryGetValue( spId, out var vis ) )
					visByMat[spId] = vis = ([], []);
				var baseVis = vis.Vertices.Count;
				for ( var idx = 0; idx < nVerts; idx++ )
				{
					var p = pts[idx];
					vis.Vertices.Add( new ApexWorldVertex
					{
						Position = new Vector3( p.x, p.y, p.z + VisZBias ),
						Normal = nmls[idx],
						Tangent = OrthoTerrainTangent( nmls[idx] ),
						TexCoord0 = new Vector2( p.x * TerrainUvScale, -p.y * TerrainUvScale ),
						TexCoord1 = Vector2.Zero,
						Color = new Color32( 255, 255, 255, 0 ),
					} );
				}
				for ( var j = 0; j + 1 < h; j++ )
				{
					for ( var i = 0; i + 1 < w; i++ )
					{
						var a = j * w + i;
						var b = a + 1;
						var c = a + w;
						var d = c + 1;
						if ( cellH[a] != 0 && cellH[c] != 0 && cellH[b] != 0 )
						{
							vis.Indices.Add( baseVis + a ); vis.Indices.Add( baseVis + b ); vis.Indices.Add( baseVis + c );
						}
						if ( cellH[b] != 0 && cellH[c] != 0 && cellH[d] != 0 )
						{
							vis.Indices.Add( baseVis + b ); vis.Indices.Add( baseVis + d ); vis.Indices.Add( baseVis + c );
						}
					}
				}
			}
		}

		// Pass 1: traverse BVH and weld every terrain vertex height into the unified grid.
		var todo = new Stack<uint>();
		todo.Push( root );
		var visited = new bool[nodeCount];
		while ( todo.Count > 0 )
		{
			var idx = todo.Pop();
			if ( idx >= nodeCount || visited[idx] )
				continue;
			visited[idx] = true;
			var meta = (int)idx * 64 + 48;
			for ( var j = 0; j < 4; j++ )
			{
				var field = meta + 4 * j;
				var tag = meta + 8 + 4 * (j / 2);
				var shift = 4 * (j % 2);
				var type = (nodes[tag] >> shift) & 15;
				var ptr = BinaryPrimitives.ReadUInt32LittleEndian( nodes.AsSpan( field ) ) >> 8;
				if ( type == 0 )
				{
					var child = root + ptr;
					if ( child < nodeCount )
						todo.Push( child );
					continue;
				}
				if ( type == 10 )
				{
					RecordPatch( (int)((firstLeaf + ptr) * 4) );
				}
				else if ( type == 3 )
				{
					var lo = (int)((firstLeaf + ptr) * 4);
					if ( lo < 0 || lo + 4 > leaves.Length )
						continue;
					var count = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( lo ) );
					if ( count == 0 || count > 65536 || lo + 4 + count * 4 > leaves.Length )
						continue;
					var at = lo + 4 + (int)count * 4;
					for ( uint k = 0; k < count && at < leaves.Length; k++ )
					{
						var desc = BinaryPrimitives.ReadUInt32LittleEndian( leaves.AsSpan( lo + 4 + (int)k * 4 ) );
						var partType = (int)((desc >> 8) & 255);
						var partBytes = (int)(desc >> 16) * 4;
						if ( partType == 10 )
							RecordPatch( at );
						at += partBytes;
					}
				}
			}
		}

		// Pass 2: emit seamlessly welded terrain patches with global central-difference normals!
		for ( var pi = 0; pi < patchOffsets.Count; pi++ )
			EmitPatch( patchOffsets[pi] );

		Material fallbackMat = null;
		if ( !useRmap )
		{
			foreach ( var spId in spTileCounts.OrderByDescending( kv => kv.Value ).Select( kv => kv.Key ) )
			{
				var m = ResolveFallbackTerrainMaterial( spId );
				fallbackMat ??= m;
			}
		}
		fallbackMat ??= Material.Load( "materials/default/default.vmat" );

		// Build chunked Rubikon collision meshes so each chunk cooks in milliseconds.
		var totalTris = 0;
		var go = new GameObject( true, "terrain_collision" ) { Parent = world, IsStatic = true };
		go.Tags.Add( "world" );
		var chunkIdx = 0;
		foreach ( var (_, col) in colChunks )
		{
			if ( col.Positions.Count == 0 || col.Indices.Count < 3 )
				continue;
			var colModel = Model.Builder
				.WithName( $"respawn/r5/maps/{mapName}/terrain_col_{chunkIdx++}.vmdl" )
				.AddCollisionMesh( col.Positions, col.Indices )
				.Create();
			_models.Add( colModel );
			var cgo = new GameObject( true, $"terrain_col_{chunkIdx}" ) { Parent = go, IsStatic = true };
			cgo.Tags.Add( "world" );
			cgo.AddComponent<ModelCollider>().Model = colModel;
			totalTris += col.Indices.Count / 3;
		}
		if ( chunkIdx == 0 )
		{
			go.Destroy();
			return;
		}

		// Build chunked full-resolution PBR visual heightfield terrain meshes (8192u spatial chunks matching world_chunk_*).
		var rmapTerrainMat = useRmap ? rmapResolver.CreateTerrainMaterial() : null;
		var visRoot = new GameObject( true, "terrain_visual" ) { Parent = world, IsStatic = true };
		visRoot.Tags.Add( "world" );
		var visChunkIdx = 0;
		var usedMatNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (_, byMat) in visChunks )
		{
			var builder = Model.Builder.WithName( $"respawn/r5/maps/{mapName}/terrain_vis_{visChunkIdx}.vmdl" );
			var addedMesh = false;
			foreach ( var (matKey, group) in byMat )
			{
				if ( group.Vertices.Count == 0 || group.Indices.Count < 3 )
					continue;
				Material mat;
				if ( useRmap )
				{
					mat = rmapTerrainMat ?? fallbackMat;
				}
				else
				{
					var spId = (byte)matKey;
					mat = ResolveFallbackTerrainMaterial( spId ) ?? fallbackMat;
					if ( resolvedTerrainMats.TryGetValue( spId, out var r ) && r.Name is not null )
						usedMatNames.Add( r.Name );
				}
				var renderMesh = new Mesh( mat );
				renderMesh.CreateVertexBuffer<ApexWorldVertex>( group.Vertices.Count, group.Vertices );
				renderMesh.CreateIndexBuffer( group.Indices.Count, group.Indices );
				var verts = CollectionsMarshal.AsSpan( group.Vertices );
				var bounds = new BBox( verts[0].Position, verts[0].Position );
				foreach ( var v in verts )
					bounds = bounds.AddPoint( v.Position );
				renderMesh.Bounds = bounds;
				builder.AddMesh( renderMesh );
				addedMesh = true;
			}
			if ( !addedMesh )
				continue;
			var visModel = builder.Create();
			_models.Add( visModel );
			var vgo = new GameObject( true, $"terrain_vis_{visChunkIdx++}" ) { Parent = visRoot, IsStatic = true };
			vgo.Tags.Add( "world" );
			var mr = vgo.AddComponent<ModelRenderer>();
			mr.Model = visModel;
			mr.RenderType = ModelRenderer.ShadowRenderType.TwoSided;
		}
		if ( visChunkIdx == 0 )
			visRoot.Destroy();

		Log.Info( $"Apex Legends {mapName}: built heightfield terrain ({totalTris} tris, {chunkIdx} col chunks, {visChunkIdx} visual chunks, {(useRmap ? $"RMAP per-pixel GPU splat ({rmapResolver.Biomes.Count} biomes, 1 shader mat)" : $"{usedMatNames.Count} surface mats: {string.Join( ", ", usedMatNames.Take( 6 ) )}")})" );
	}

	/// <summary>
	/// Builds subdivided animated ocean water bodies from BSP Lumps 44-48 (<c>water_body</c> / <c>water_global_settings</c>),
	/// uploading the 1024x1024 coastal wave-parameter texture (Lump 48) and binding <c>r5_ocean.shader</c> with each
	/// body's authored ocean textures for real-time 3D wave swells, shoreline rollers, depth absorption, and foam.
	/// </summary>
	private void BuildDynamicWater( ApexAssets assets, ApexBsp bsp, List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var bodies = bsp.Lump<ApexBsp.WaterBodyEntry>( ApexBsp.WaterBodies );
		var nodes = bsp.Lump<ApexBsp.WaterNodeEntry>( ApexBsp.WaterNodes );
		if ( bodies.Length == 0 || nodes.Length == 0 )
			return;

		// Read global ocean wave parameters from water_global_settings.
		var globalSettings = entities.FirstOrDefault( e => string.Equals( e.GetValueOrDefault( "classname" ), "water_global_settings", StringComparison.OrdinalIgnoreCase ) );
		var waveSpeed = ParseFloat( globalSettings?.GetValueOrDefault( "wavespeed" ), 200f );
		var waveScaleParam = ParseFloat( globalSettings?.GetValueOrDefault( "wavescale" ), 2000f );
		var waveScale = waveScaleParam > 1f ? 1f / waveScaleParam : 0.0005f;

		// Match water_body entities to BSP bodies by origin proximity to resolve authored ocean material names.
		var bodyEntities = entities
			.Where( e => string.Equals( e.GetValueOrDefault( "classname" ), "water_body", StringComparison.OrdinalIgnoreCase ) )
			.Select( e => (
				Origin: ParseVector( e.GetValueOrDefault( "origin" ) ),
				Name: e.GetValueOrDefault( "targetname" ) ?? "",
				Material: e.GetValueOrDefault( "material" ) ?? "" ) )
			.ToList();
		var defaultMatName = bodyEntities.FirstOrDefault( b => !string.IsNullOrWhiteSpace( b.Material ) ).Material ?? "";

		// Compute square map-wide water mask bounds matching Water_FinalizeMapLoad.
		var bbMin = new Vector3( float.MaxValue );
		var bbMax = new Vector3( float.MinValue );
		for ( var i = 0; i < bodies.Length; i++ )
		{
			bbMin = Vector3.Min( bbMin, bodies[i].Mins );
			bbMax = Vector3.Max( bbMax, bodies[i].Maxs );
		}
		var extX = bbMax.x - bbMin.x;
		var extY = bbMax.y - bbMin.y;
		var maxExt = MathF.Max( MathF.Max( extX, extY ), 1f );
		var maskMinX = extY > extX ? bbMin.x - (extY - extX) * 0.5f : bbMin.x;
		var maskMinY = extY <= extX ? bbMin.y - (extX - extY) * 0.5f : bbMin.y;
		var waterMaskBounds = new Vector4( maskMinX, maskMinY, 1f / maxExt, bodies[0].WaterHeight );
		var oceanWaveParams = new Vector4( waveSpeed, waveScale, 1f, 2f );

		// Collect water_wave_volume brushes (cove/pier wave dampening) and water_envmap_volume spheres
		// (darkened reflections under buildings/docks/covered caves) to bake into WaveParam.ba (and vertex Color.rg).
		var bspModels = bsp.Lump<ApexBsp.ModelEntry>( ApexBsp.Models );
		var waveVols = new List<(BBox WorldBox, float Falloff)>();
		var envVols = new List<(Vector3 Origin, float MinR, float MaxR, float Scale)>();
		foreach ( var e in entities )
		{
			var cls = e.GetValueOrDefault( "classname" ) ?? "";
			if ( cls.Equals( "water_wave_volume", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( TryResolveVolumeHulls( e, bspModels, out _, out var lb ) )
				{
					var orig = ParseVector( e.GetValueOrDefault( "origin" ) );
					var wb = new BBox( orig + lb.Mins, orig + lb.Maxs );
					var falloff = Math.Clamp( ParseFloat( e.GetValueOrDefault( "wavefalloff" ), 1000f ), 64f, 6000f );
					waveVols.Add( (wb, falloff) );
				}
			}
			else if ( cls.Equals( "water_envmap_volume", StringComparison.OrdinalIgnoreCase ) )
			{
				var envName = e.GetValueOrDefault( "envmap" ) ?? "";
				var isShaded = envName.Contains( "under_building", StringComparison.OrdinalIgnoreCase )
					|| envName.Contains( "covered_cave", StringComparison.OrdinalIgnoreCase )
					|| envName.Contains( "cave", StringComparison.OrdinalIgnoreCase )
					|| envName.Contains( "interior", StringComparison.OrdinalIgnoreCase );
				var isForest = envName.Contains( "forest", StringComparison.OrdinalIgnoreCase )
					|| envName.Contains( "cenote", StringComparison.OrdinalIgnoreCase );
				if ( !isShaded && !isForest )
					continue;
				var orig = ParseVector( e.GetValueOrDefault( "origin" ) );
				var minR = MathF.Max( ParseFloat( e.GetValueOrDefault( "minradius" ), 500f ), 64f );
				var maxR = MathF.Max( ParseFloat( e.GetValueOrDefault( "maxradius" ), minR * 1.5f ), minR + 64f );
				envVols.Add( (orig, minR, maxR, isShaded ? 0.22f : 0.72f) );
			}
		}

		Color32 SampleWaterVolumeMod( float wx, float wy )
		{
			var waveScaleMod = 1f;
			for ( var i = 0; i < waveVols.Count; i++ )
			{
				var (box, falloff) = waveVols[i];
				var dx = wx < box.Mins.x ? box.Mins.x - wx : (wx > box.Maxs.x ? wx - box.Maxs.x : 0f);
				var dy = wy < box.Mins.y ? box.Mins.y - wy : (wy > box.Maxs.y ? wy - box.Maxs.y : 0f);
				var distSq = dx * dx + dy * dy;
				if ( distSq >= falloff * falloff ) continue;
				var t = distSq <= 0f ? 0f : MathF.Sqrt( distSq ) / falloff;
				var damped = MathX.Lerp( 0.18f, 1f, t * t * (3f - 2f * t) );
				if ( damped < waveScaleMod ) waveScaleMod = damped;
			}
			var envScaleMod = 1f;
			for ( var i = 0; i < envVols.Count; i++ )
			{
				var (orig, minR, maxR, sc) = envVols[i];
				var dx = wx - orig.x;
				var dy = wy - orig.y;
				var distSq = dx * dx + dy * dy;
				if ( distSq >= maxR * maxR ) continue;
				var dist = MathF.Sqrt( distSq );
				var t = Math.Clamp( (dist - minR) / MathF.Max( maxR - minR, 1f ), 0f, 1f );
				var mod = MathX.Lerp( sc, 1f, t * t * (3f - 2f * t) );
				if ( mod < envScaleMod ) envScaleMod = mod;
			}
			return new Color32(
				(byte)Math.Clamp( (int)MathF.Round( waveScaleMod * 255f ), 0, 255 ),
				(byte)Math.Clamp( (int)MathF.Round( envScaleMod * 255f ), 0, 255 ),
				255, 255 );
		}

		// Upload BSP Lump 48 (1024x1024 RGBA8_UNORM coastal wave parameter texture), baking wave/env volume modulation into BA.
		Texture waveParamTex = null;
		var waveData = bsp.Lump( ApexBsp.WaterWaveData );
		if ( waveData.Length == 1024 * 1024 * 4 )
		{
			var baked = waveData.AsSpan().ToArray();
			if ( waveVols.Count > 0 || envVols.Count > 0 )
			{
				for ( var ty = 0; ty < 1024; ty++ )
				{
					var wy = maskMinY + (1f - (ty + 0.5f) / 1024f) * maxExt;
					for ( var tx = 0; tx < 1024; tx++ )
					{
						var wx = maskMinX + ((tx + 0.5f) / 1024f) * maxExt;
						var mod = SampleWaterVolumeMod( wx, wy );
						var ofs = (ty * 1024 + tx) * 4;
						baked[ofs + 2] = mod.r;
						baked[ofs + 3] = mod.g;
					}
				}
			}
			else
			{
				for ( var i = 0; i < 1024 * 1024; i++ )
				{
					baked[i * 4 + 2] = 255;
					baked[i * 4 + 3] = 255;
				}
			}
			waveParamTex = new Texture2DBuilder()
				.WithFormat( ImageFormat.RGBA8888 )
				.WithSize( 1024, 1024 )
				.WithData( baked )
				.WithStaticUsage()
				.Finish();
		}

		var root = new GameObject( true, "dynamic_water" ) { Parent = world, IsStatic = true };
		var matsByName = new Dictionary<string, Material>( StringComparer.OrdinalIgnoreCase );
		var builtBodies = 0;
		var totalTris = 0;
		const int Subdiv = 12; // 12x12 quads per 2048u root tile (~171u spacing, well above Nyquist for ocean swells)

		// Collect the union of all water_body node grid cells so outer open-ocean perimeter vertices can compute
		// true Euclidean distance to the outer rim and blend invisibly into the outer vista ocean without seams between bodies.
		var gridCellSize = bodies[0].NodeExtent > 1f ? bodies[0].NodeExtent * 2f : 2048f;
		var allNodeCells = new HashSet<(int Cx, int Cy)>( nodes.Length );
		for ( var bi = 0; bi < bodies.Length; bi++ )
		{
			var b = bodies[bi];
			if ( b.NodeCount <= 0 || b.FirstNode < 0 || b.FirstNode + b.NodeCount > nodes.Length )
				continue;
			for ( var ni = 0; ni < b.NodeCount; ni++ )
			{
				var c = nodes[b.FirstNode + ni].Center;
				allNodeCells.Add( ((int)MathF.Floor( c.x / gridCellSize ), (int)MathF.Floor( c.y / gridCellSize )) );
			}
		}

		byte ComputeEdgeFadeByte( float wx, float wy )
		{
			var cx = (int)MathF.Floor( wx / gridCellSize );
			var cy = (int)MathF.Floor( wy / gridCellSize );
			var minDistSq = gridCellSize * gridCellSize;
			for ( var dy = -1; dy <= 1; dy++ )
			{
				for ( var dx = -1; dx <= 1; dx++ )
				{
					var nx = cx + dx;
					var ny = cy + dy;
					if ( allNodeCells.Contains( (nx, ny) ) )
						continue;
					var xMin = nx * gridCellSize;
					var xMax = xMin + gridCellSize;
					var yMin = ny * gridCellSize;
					var yMax = yMin + gridCellSize;
					var ex = wx < xMin ? xMin - wx : (wx > xMax ? wx - xMax : 0f);
					var ey = wy < yMin ? yMin - wy : (wy > yMax ? wy - yMax : 0f);
					var d2 = ex * ex + ey * ey;
					if ( d2 < minDistSq ) minDistSq = d2;
				}
			}
			var t = Math.Clamp( MathF.Sqrt( minDistSq ) / (gridCellSize * 0.92f), 0f, 1f );
			return (byte)Math.Clamp( (int)MathF.Round( t * 255f ), 0, 255 );
		}

		for ( var bi = 0; bi < bodies.Length; bi++ )
		{
			var body = bodies[bi];
			if ( body.NodeCount <= 0 || body.FirstNode < 0 || body.FirstNode + body.NodeCount > nodes.Length )
				continue;
			if ( !keep( (body.Mins + body.Maxs) * 0.5f ) )
				continue;

			// Find matching water_body entity for material & name.
			var bodyMatName = defaultMatName;
			var bodyName = $"water_body_{bi}";
			var bestDistSq = float.MaxValue;
			foreach ( var be in bodyEntities )
			{
				var d2 = (be.Origin - body.Origin).WithZ( 0f ).LengthSquared;
				if ( d2 < bestDistSq )
				{
					bestDistSq = d2;
					if ( !string.IsNullOrWhiteSpace( be.Material ) )
						bodyMatName = be.Material;
					if ( !string.IsNullOrWhiteSpace( be.Name ) )
						bodyName = be.Name;
				}
			}

			if ( !matsByName.TryGetValue( bodyMatName, out var oceanMat ) )
			{
				var resName = $"respawn/r5/maps/{mapName}/ocean_{ApexAssets.NormalizeMaterialName( string.IsNullOrWhiteSpace( bodyMatName ) ? "water" : bodyMatName )}.vmat";
				oceanMat = assets.CreateOceanWaterMaterial( bodyMatName, resName, waveParamTex, waterMaskBounds.WithW( body.WaterHeight ), oceanWaveParams );
				matsByName[bodyMatName] = oceanMat;
			}

			var extent = body.NodeExtent > 1f ? body.NodeExtent : 1024f;
			var step = (extent * 2f) / Subdiv;
			var vertices = new List<ApexWorldVertex>( body.NodeCount * 16 );
			var indices = new List<int>( body.NodeCount * Subdiv * Subdiv * 6 );
			var vertMap = new Dictionary<(int Gx, int Gy), int>( body.NodeCount * 16 );
			var normal = Vector3.Up;
			var tangent = new Vector4( 1f, 0f, 0f, -1f );
			var white = new Color32( 255, 255, 255, 255 );
			var bounds = new BBox( body.Mins.WithZ( body.WaterHeight - 64f ), body.Maxs.WithZ( body.WaterHeight + 64f ) );

			int GetOrAddVertex( float wx, float wy, float wz )
			{
				var key = ((int)MathF.Round( wx / step ), (int)MathF.Round( wy / step ));
				if ( vertMap.TryGetValue( key, out var idx ) )
					return idx;
				idx = vertices.Count;
				vertMap[key] = idx;
				var u = (wx - maskMinX) / maxExt;
				var v = 1f - (wy - maskMinY) / maxExt;
				var col = (waveVols.Count > 0 || envVols.Count > 0) ? SampleWaterVolumeMod( wx, wy ) : white;
				col.b = ComputeEdgeFadeByte( wx, wy );
				vertices.Add( new ApexWorldVertex
				{
					Position = new Vector3( wx, wy, wz ),
					Normal = normal,
					Tangent = tangent,
					TexCoord0 = new Vector2( wx / 1024f, wy / 1024f ),
					TexCoord1 = new Vector2( u, v ),
					Color = col,
				} );
				return idx;
			}

			Span<int> row0 = stackalloc int[Subdiv + 1];
			Span<int> row1 = stackalloc int[Subdiv + 1];
			for ( var ni = 0; ni < body.NodeCount; ni++ )
			{
				var node = nodes[body.FirstNode + ni];
				var x0 = node.Center.x - extent;
				var y0 = node.Center.y - extent;
				var wz = body.WaterHeight;

				for ( var gx = 0; gx <= Subdiv; gx++ )
					row0[gx] = GetOrAddVertex( x0 + gx * step, y0, wz );

				for ( var gy = 0; gy < Subdiv; gy++ )
				{
					var wy = y0 + (gy + 1) * step;
					for ( var gx = 0; gx <= Subdiv; gx++ )
						row1[gx] = GetOrAddVertex( x0 + gx * step, wy, wz );

					for ( var gx = 0; gx < Subdiv; gx++ )
					{
						var i00 = row0[gx];
						var i10 = row0[gx + 1];
						var i01 = row1[gx];
						var i11 = row1[gx + 1];
						indices.Add( i00 ); indices.Add( i10 ); indices.Add( i11 );
						indices.Add( i00 ); indices.Add( i11 ); indices.Add( i01 );
					}
					row1.CopyTo( row0 );
				}
			}

			if ( vertices.Count == 0 || indices.Count < 3 )
				continue;

			var renderMesh = new Mesh( oceanMat );
			renderMesh.CreateVertexBuffer<ApexWorldVertex>( vertices.Count, vertices );
			renderMesh.CreateIndexBuffer( indices.Count, indices );
			renderMesh.Bounds = bounds;
			var waterModel = Model.Builder
				.WithName( $"respawn/r5/maps/{mapName}/water_body_{bi}.vmdl" )
				.AddMesh( renderMesh )
				.Create();
			_models.Add( waterModel );

			var bgo = new GameObject( true, bodyName ) { Parent = root, IsStatic = true };
			bgo.Tags.Add( "water" );
			var mr = bgo.AddComponent<ModelRenderer>();
			mr.Model = waterModel;
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;
			builtBodies++;
			totalTris += indices.Count / 3;
		}

		if ( builtBodies == 0 )
		{
			root.Destroy();
			return;
		}
		Log.Info( $"Apex Legends {mapName}: built dynamic ocean water ({builtBodies} bodies, {nodes.Length} nodes, {totalTris} tris, waveTex={(waveParamTex is not null ? "1024x1024" : "none")})" );
	}

	private static Vector3 ParseVector( string text )
	{
		var parts = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		float Part( int i ) => i < parts.Length && float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : 0f;
		return new Vector3( Part( 0 ), Part( 1 ), Part( 2 ) );
	}

	private static float ParseFloat( string text, float fallback ) =>
		float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : fallback;

	private static Color ParseColor( string text, float scale )
	{
		var c = ParseVector( text );
		var parts = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		var brightness = parts.Length > 3 && float.TryParse( parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var b ) ? b / 255f : 1f;
		static float Linear( float v ) => MathF.Pow( Math.Clamp( v, 0f, 255f ) / 255f, 2.2f );
		return new Color( Linear( c.x ), Linear( c.y ), Linear( c.z ) ) * brightness * scale;
	}
}
