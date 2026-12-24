using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>Which texture table and texDC file a model's texture numbers refer to.</summary>
public enum TextureSet { Common = 0, Stage1 = 1, Stage2 = 2, Stage3 = 3 }

/// <summary>
/// Crazy Taxi (the 2010 Steam release, which runs on the Dreamcast's data unchanged). The three stages (Arcade,
/// Original, Crazy Box) are maps: their world pieces (Binc*.afs), the objects placed on them (objDC*.bin) and their
/// textures (texDC*.bin, described by tables in the executable). Every model of polDC0-3 is listed too.
/// </summary>
public sealed class CrazyTaxiMount : BaseGameMount
{
	public const long AppId = 71230;
	const string DataFolder = "data_little";
	const string ExeName = "Crazy Taxi.exe";

	public override string Ident => "crazytaxi";
	public override string Title => "Crazy Taxi";
	public override long? SteamAppId => AppId;

	BaseFileSystem _fs;
	internal GameExe Exe { get; private set; }

	/// <summary>The stages' names, as the game's menus call them (stage 1 is Arcade, 2 Original, 3 Crazy Box).</summary>
	internal static readonly string[] StageNames = { "Arcade", "Original", "Crazy Box" };
	internal static readonly string[] StageFiles = { "arcade", "original" };

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		_fs = context.GetFileSystem( AppId );
		IsInstalled = _fs is not null && _fs.FileExists( ExeName ) && _fs.FileExists( $"{DataFolder}/polDC0.bin" )
			&& _fs.FileExists( $"{DataFolder}/texDC0.bin" ) && _fs.FileExists( "Binc1.afs" );
	}

	protected override Task Mount( MountContext context )
	{
		if ( _fs is null ) return Task.CompletedTask;
		Exe = new GameExe( _fs.ReadAllBytes( ExeName ).ToArray() );

		RegisterTextures( context, TextureSet.Common, Exe.CommonTextures );
		for ( int s = 1; s <= 3; s++ ) RegisterTextures( context, (TextureSet)s, Exe.StageTextures[s - 1] );

		// Every model of polDC0 (common: cars, people, props) and of each stage's polDC, by offset in its file
		for ( int f = 0; f <= 3; f++ )
		{
			var set = (TextureSet)f;
			foreach ( var offset in PolOffsets( f ) )
			{
				var loader = new PolModelLoader( f, offset );
				loader.Flags |= ResourceFlags.DeveloperOnly;
				context.Add( ResourceType.Model, PolModelPath( f, offset ), loader );
			}
		}

		for ( int i = 0; i < Taxis.Names.Length; i++ ) context.Add( ResourceType.Model, $"models/taxis/{Taxis.Names[i]}", new TaxiLoader( i ) );
		for ( int i = 0; i < DriverLoader.Names.Length; i++ ) context.Add( ResourceType.Model, $"models/drivers/{DriverLoader.Names[i]}", new DriverLoader( i ) );
		for ( int i = 0; i < Props.Named.Length; i++ ) context.Add( ResourceType.Model, $"models/props/{Props.Named[i].Name}", new PropLoader( i ) );

		// The sky, as the engine's sky pass draws it
		context.Add( ResourceType.Material, "materials/sky_dome", new SkyMaterialLoader( true ) );
		context.Add( ResourceType.Material, "materials/sky_dome_crazybox", new SkyMaterialLoader( false ) );
		// What darkens the screen where its shadow volumes are
		context.Add( ResourceType.Material, "materials/shade", new ShadeMaterialLoader() );

		// The stages' world pieces, and the stages as maps
		for ( int s = 1; s <= 3; s++ )
		{
			int count = AfsCount( $"Binc{s}.afs" );
			for ( int i = 0; i < count; i++ )
			{
				var loader = new WorldPieceLoader( s, i );
				loader.Flags |= ResourceFlags.DeveloperOnly;
				context.Add( ResourceType.Model, WorldPiecePath( s, i ), loader );
			}
			if ( s < 3 ) AddMap( context, s, -1, StageFiles[s - 1] );
			foreach ( var address in Exe.ShadowVolumes( s ) ) AddVolume( context, address, s, true );
			foreach ( var address in VehicleTypes( s ).Select( t => Exe.Vehicle( t ).Shadow ).Distinct() )
			{
				AddVolume( context, address, s, false );
				if ( s == 3 ) AddVolume( context, address, s, false, true );
			}
		}
		// Crazy Box's challenges share one space, so each is a map of its own
		for ( int c = 0; c < GameExe.Challenges.Length; c++ )
			AddMap( context, 3, c, $"crazybox/{GameExe.Challenges[c].ToLowerInvariant().Replace( ' ', '_' )}" );

		// The sound effects, and their numbers; without them the maps are only silent
		if ( _fs.FileExists( SoundList ) )
		{
			var rows = System.Text.Encoding.ASCII.GetString( File( SoundList ) ).Split( '\n' ).Select( l => l.Split( ',' ) ).ToList();
			// The last word of a row: played once, or started (L) and stopped (O)
			var loops = rows.Where( r => r.Length > 7 && r[7].Trim() == "L" ).Select( r => r[2].Trim().ToLowerInvariant() ).ToHashSet();
			foreach ( var row in rows )
			{
				if ( row.Length < 3 || !row[0].StartsWith( "0x" ) || !uint.TryParse( row[0][2..], System.Globalization.NumberStyles.HexNumber, null, out var id ) ) continue;
				var file = row[2].Trim().ToLowerInvariant();
				if ( !_fs.FileExists( $"SoundData/adx/{file}" ) ) continue;
				var path = $"sounds/{file[..^4]}";
				if ( !_sounds.ContainsValue( path ) ) context.Add( ResourceType.Sound, path, new AdxLoader( $"SoundData/adx/{file}", loops.Contains( file ) ) );
				_sounds[id] = path;
			}
		}

		Current = this;
		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>The vehicles that run on rails in a stage: the Arcade's cable car, the Original's two kinds of train.</summary>
	/// <summary>Traffic (0 to 13), and what runs on the stage's rails.</summary>
	static IEnumerable<int> VehicleTypes( int stage ) => Enumerable.Range( 0, 14 ).Concat( stage switch { 1 => [0xF], 2 => [0x10, 0x11, 0x12, 0x13, 0x14, 0x15], _ => [] } );

	const string SoundList = "SoundData/sedata_adx.dat";
	readonly Dictionary<uint, string> _sounds = new();

	/// <summary>One of the game's sound effects by its number, or null.</summary>
	internal SoundFile SoundAt( uint id ) => _sounds.TryGetValue( id, out var path ) ? Kept( FullPath( path, "vsnd" ), SoundFile.Load ) : null;

	/// <summary>The mount while it's mounted, for the maps' components.</summary>
	internal static CrazyTaxiMount Current { get; private set; }

	void AddVolume( MountContext context, uint address, int stage, bool place, bool shallow = false )
	{
		var loader = new VolumeLoader( address, stage, place, shallow );
		loader.Flags |= ResourceFlags.DeveloperOnly;
		context.Add( ResourceType.Model, VolumePath( address, stage, shallow ), loader );
	}

	internal static string VolumePath( uint address, int stage, bool shallow = false ) => $"models/stage{stage}/shadow_{address:X8}{(shallow ? "_shallow" : "")}";
	internal Model VolumeAt( uint address, int stage, bool shallow = false ) => Kept( FullPath( VolumePath( address, stage, shallow ), "vmdl" ), Model.Load );

	void AddMap( MountContext context, int stage, int challenge, string file )
	{
		var collision = new CollisionLoader( stage, challenge );
		collision.Flags |= ResourceFlags.DeveloperOnly;
		context.Add( ResourceType.Model, CollisionPath( stage, challenge ), collision );
		context.Add( ResourceType.Scene, $"maps/{file}", new StageLoader( stage, challenge ) );
	}

	protected override void Shutdown()
	{
		lock ( _files ) _files.Clear();
		lock ( _archives ) _archives.Clear();
		lock ( _polOffsets ) _polOffsets.Clear();
		lock ( _rgba ) _rgba.Clear();
		lock ( _materials ) _materials.Clear();
		_sounds.Clear();
		lock ( _kept ) _kept.Clear();
		Exe = null;
		if ( Current == this ) Current = null;
	}

	void RegisterTextures( MountContext context, TextureSet set, List<TextureInfo> table )
	{
		for ( int i = 0; i < table.Count; i++ )
		{
			var t = table[i];
			if ( t.Offset < 0 || t.Width <= 0 || t.Height <= 0 || Pvr.Size( t.Width, t.Height, t.Format ) < 0 ) continue;
			context.Add( ResourceType.Texture, TexturePath( set, i ), new PvrTextureLoader( set, i ) );
		}
	}

	internal static string SetFolder( TextureSet set ) => set == TextureSet.Common ? "common" : $"stage{(int)set}";
	internal static string TexturePath( TextureSet set, int index ) => $"textures/{SetFolder( set )}/{index:D3}";
	internal static string PolModelPath( int file, int offset ) => $"models/{SetFolder( (TextureSet)file )}/pol_{offset:X6}";
	internal static string WorldPiecePath( int stage, int index ) => $"models/stage{stage}/world/binc_{index:D3}";
	internal static string CollisionPath( int stage, int challenge ) => $"models/stage{stage}/collision{(challenge < 0 ? "" : $"_{challenge:D2}")}";
	internal string FullPath( string path, string extension ) => $"mount://{Ident}/{path}.{extension}";

	// --- Files -------------------------------------------------------------------------------------------------------

	readonly Dictionary<string, byte[]> _files = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>A game file, read once and kept until the mount is shut down.</summary>
	internal byte[] File( string path )
	{
		lock ( _files )
		{
			if ( _files.TryGetValue( path, out var data ) ) return data;
			data = _fs.ReadAllBytes( path ).ToArray();
			_files[path] = data;
			return data;
		}
	}

	internal byte[] PolFile( int file ) => File( $"{DataFolder}/polDC{file}.bin" );
	internal byte[] TexFile( TextureSet set ) => File( $"{DataFolder}/texDC{(int)set}.bin" );
	internal byte[] ObjFile( int stage ) => File( $"{DataFolder}/objDC{stage}.bin" );
	internal byte[] SplFile( int stage ) => File( $"{DataFolder}/splDC{stage}.bin" );
	internal byte[] MotionFile() => File( $"{DataFolder}/motDC.bin" );
	internal byte[] ColFile( int stage ) => File( $"{DataFolder}/colDC{stage}.bin" );

	/// <summary>A picture of one of a city's destinations as RGBA, or null.</summary>
	internal byte[] Picture( int stage, int index )
	{
		if ( !_fs.FileExists( $"Landdc{stage}.afs" ) ) return null;
		var afs = new Afs( _fs.ReadAllBytes( $"Landdc{stage}.afs" ).ToArray() );
		return index < afs.Entries.Length && afs.Entries[index].Size >= 0x8000 ? Pvr.Decode( afs.Data, afs.Entries[index].Offset, 128, 128, 0x101 ) : null;
	}

	readonly Dictionary<int, Afs> _archives = new();
	internal Afs Binc( int stage )
	{
		lock ( _archives )
		{
			if ( !_archives.TryGetValue( stage, out var afs ) ) _archives[stage] = afs = new Afs( File( $"Binc{stage}.afs" ) );
			return afs;
		}
	}

	int AfsCount( string path )
	{
		using var stream = _fs.OpenRead( path );
		Span<byte> head = stackalloc byte[8];
		stream.ReadExactly( head );
		if ( head[0] != 'A' || head[1] != 'F' || head[2] != 'S' ) throw new InvalidDataException( $"{path} is not an AFS archive" );
		return System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian( head[4..] );
	}

	readonly Dictionary<int, List<int>> _polOffsets = new();
	internal List<int> PolOffsets( int file )
	{
		lock ( _polOffsets )
		{
			if ( !_polOffsets.TryGetValue( file, out var list ) ) _polOffsets[file] = list = DcModel.ListOffsets( PolFile( file ) );
			return list;
		}
	}

	/// <summary>
	/// What's been loaded for the maps, held on to. The engine lists every resource as it's made, without a lock, and its
	/// render thread makes some too (ResourceSystem.RegisterWeak, 26.12.23): when both do at once the list breaks and nothing
	/// loads any more. So a map gets everything it may need at once (<see cref="Ready"/>), and nothing while it's played.
	/// </summary>
	readonly Dictionary<string, Sandbox.Resource> _kept = new();

	T Kept<T>( string path, Func<string, T> load ) where T : Sandbox.Resource
	{
		lock ( _kept ) if ( _kept.TryGetValue( path, out var known ) && known.IsValid() ) return (T)known;
		var made = load( path );
		if ( made.IsValid() ) lock ( _kept ) _kept[path] = made;
		return made;
	}

	/// <summary>Loads what a stage's traffic, people, props and sounds may ask for.</summary>
	internal void Ready( int stage )
	{
		foreach ( var offset in PolOffsets( 0 ) ) LoadAt( GameExe.CommonPolBase + (uint)offset, stage );
		foreach ( var offset in PolOffsets( stage ) ) LoadAt( GameExe.StagePolBase + (uint)offset, stage );
		foreach ( var type in VehicleTypes( stage ) )
		{
			VolumeAt( Exe.Vehicle( type ).Shadow, stage );
			if ( stage == 3 ) VolumeAt( Exe.Vehicle( type ).Shadow, stage, true );
		}
		foreach ( var id in _sounds.Keys ) SoundAt( id );
	}

	/// <summary>The model at a Dreamcast address, loaded.</summary>
	internal Model LoadAt( uint address, int stage ) => ModelAt( address, stage ) is { } path ? Kept( FullPath( path, "vmdl" ), Model.Load )
		: throw new InvalidDataException( $"No model at 0x{address:X8} for stage {stage}" );

	/// <summary>
	/// The model at a Dreamcast address, for a stage: polDC0 is loaded at 0x0C390000 and the stage's polDC at
	/// 0x0C5E0000. Null when nothing starts there.
	/// </summary>
	internal string ModelAt( uint address, int stage )
	{
		if ( address >= GameExe.StagePolBase )
		{
			int offset = (int)(address - GameExe.StagePolBase);
			return PolOffsets( stage ).BinarySearch( offset ) >= 0 ? PolModelPath( stage, offset ) : null;
		}
		if ( address >= GameExe.CommonPolBase )
		{
			int offset = (int)(address - GameExe.CommonPolBase);
			return PolOffsets( 0 ).BinarySearch( offset ) >= 0 ? PolModelPath( 0, offset ) : null;
		}
		return null;
	}

	// --- Textures ----------------------------------------------------------------------------------------------------

	internal sealed class DecodedTexture
	{
		public int Width, Height;
		public byte[] Rgba;
		/// <summary>Some texels are see-through.</summary>
		public bool HasAlpha;
	}

	readonly Dictionary<(TextureSet, int), DecodedTexture> _rgba = new();

	internal TextureInfo? TextureInfo( TextureSet set, int index )
	{
		var table = set == TextureSet.Common ? Exe.CommonTextures : Exe.StageTextures[(int)set - 1];
		return index >= 0 && index < table.Count && table[index].Offset >= 0 ? table[index] : null;
	}

	internal DecodedTexture Decoded( TextureSet set, int index )
	{
		lock ( _rgba )
		{
			if ( _rgba.TryGetValue( (set, index), out var d ) ) return d;
			d = null;
			if ( TextureInfo( set, index ) is { } t && Pvr.Size( t.Width, t.Height, t.Format ) >= 0 )
			{
				var rgba = Pvr.Decode( TexFile( set ), t.Offset, t.Width, t.Height, t.Format );
				if ( set == TextureSet.Stage3 && index == ForestEdge ) Fill( rgba, t.Width, 20 );
				bool any = false;
				for ( int i = 3; i < rgba.Length && !any; i += 4 ) any = rgba[i] != 255;
				if ( any ) Dilate( rgba, t.Width, t.Height );
				d = new DecodedTexture { Width = t.Width, Height = t.Height, Rgba = rgba, HasAlpha = any };
			}
			_rgba[(set, index)] = d;
			return d;
		}
	}

	/// <summary>
	/// The trees round Crazy Parking. Their picture has it the wrong way round at the foot, on the Dreamcast and the GameCube
	/// too: the trunks are cut out, and the dark between them isn't. The trunks are painted all the same, so there it's solid here.
	/// </summary>
	const int ForestEdge = 11;

	/// <summary>Makes the first rows of a picture solid.</summary>
	static void Fill( byte[] rgba, int w, int rows )
	{
		for ( int i = 3; i < rows * w * 4; i += 4 ) rgba[i] = 255;
	}

	/// <summary>
	/// Gives the clear texels (alpha under 16, usually white) the colour of their visible neighbours, a few texels
	/// out, so bilinear filtering at a cut-out's edge blends in the edge's own colour instead of a white rim. Alpha is
	/// left as it is.
	/// </summary>
	static void Dilate( byte[] rgba, int w, int h )
	{
		var known = new bool[w * h];
		for ( int i = 0; i < known.Length; i++ ) known[i] = rgba[i * 4 + 3] >= 16;
		for ( int pass = 0; pass < 4; pass++ )
		{
			var next = known.ToArray();
			for ( int y = 0; y < h; y++ )
				for ( int x = 0; x < w; x++ )
				{
					int i = y * w + x;
					if ( known[i] ) continue;
					int r = 0, g = 0, b = 0, n = 0;
					for ( int dy = -1; dy <= 1; dy++ )
						for ( int dx = -1; dx <= 1; dx++ )
						{
							// Neighbours wrap, as the texture repeats
							int j = ((y + dy + h) % h) * w + ((x + dx + w) % w);
							if ( !known[j] ) continue;
							r += rgba[j * 4]; g += rgba[j * 4 + 1]; b += rgba[j * 4 + 2]; n++;
						}
					if ( n == 0 ) continue;
					rgba[i * 4] = (byte)(r / n); rgba[i * 4 + 1] = (byte)(g / n); rgba[i * 4 + 2] = (byte)(b / n);
					next[i] = true;
				}
			known = next;
		}
	}

	// --- Materials ---------------------------------------------------------------------------------------------------

	internal const string ShaderPath = "shaders/crazytaxi/crazytaxi_lit.shader";
	readonly Dictionary<string, Material> _materials = new();

	/// <summary>
	/// Scenery textures the renderer cuts out rather than blends (FUN_00407770, FUN_00497160: lists of texture addresses,
	/// here as numbers in the stage's texture table): trees, railings, fences and the like.
	/// </summary>
	static readonly HashSet<int>[] CutOut =
	{
		new() { 19, 20, 21, 22, 66, 67, 73, 74, 90, 91, 92, 93, 126, 127, 128, 129, 130, 131, 132, 179, 205, 226, 237, 271, 291, 315, 316 },
		new() { 30, 31, 32, 33, 34, 35, 67, 68, 73, 74, 90, 91, 92, 93, 121, 122, 123, 124, 125, 126, 127, 172, 194, 214, 225, 258, 276, 302, 303 },
		new() { 10, 11, 12, 32, 33, 36, 37, 49, 50, 51, 52, 74, 75, 76, 110, 127, 145, 147, 172, 184, 208, 209 },
	};

	/// <summary>Models drawn solid whatever their textures and colours say (FUN_00495670), by address.</summary>
	static readonly HashSet<uint> SolidModels = new()
	{
		0x0C3A15F0, 0x0C3A2540, 0x0C3A34F0, 0x0C3A4440, 0x0C3A53F0, 0x0C3A5A30, 0x0C3B0240, 0x0C3B0880, 0x0C3EFA70, 0x0C3F08E8,
		0x0C3F17C0, 0x0C3F2638, 0x0C3F3510, 0x0C3F3A78, 0x0C3FCAB0, 0x0C3FD018, 0x0C40FB50, 0x0C4109C8, 0x0C4118A0, 0x0C412718,
		0x0C4135F0, 0x0C413B58, 0x0C420EE8, 0x0C421450, 0x0C424848, 0x0C4280B0, 0x0C434238, 0x0C434948, 0x0C437948, 0x0C43BA38,
		0x0C43F8F0, 0x0C4436F0, 0x0C4471E8, 0x0C44A248, 0x0C44E818, 0x0C461458, 0x0C4EA2A8, 0x0C5386F8, 0x0C5548A0, 0x0C562970,
		0x0C5634F8, 0x0C5638B8, 0x0C5675F8, 0x0C5680A0, 0x0C569030, 0x0C5693F0, 0x0C5698A0, 0x0C56EFA8, 0x0C5705B0, 0x0C5E9CA8,
		0x0C627F40,
	};

	internal static bool IsSolid( int file, int offset ) => SolidModels.Contains( (uint)offset + (file == 0 ? GameExe.CommonPolBase : GameExe.StagePolBase) );

	/// <summary>
	/// The material for one of a model's draws. Which pass it goes in is the renderer's rule (FUN_00407770): blended if its
	/// header says to use alpha (TSP bit 20), or if its texture has alpha that isn't to be ignored (bit 19, and texture
	/// modes 0 and 2), unless the texture is on the stage's cut-out list or the model is a solid one. Every draw writes
	/// depth and drops what's less than 1/255 opaque; the cut-out ones what's less than 240/255.
	/// </summary>
	internal Material MaterialFor( TextureSet set, DcMesh mesh, bool doubleSided, bool solid = false ) => MaterialFor( set, mesh, doubleSided, solid, false );

	/// <summary>
	/// The same with only the wholly opaque part of the picture, for the solid pass; null when it isn't see-through, or is all
	/// over. A see-through draw writes depth, so a shop's window hides the clothes behind it when it's drawn first, as it is
	/// in the data. The Dreamcast's chip sorts what's see-through by the pixel, which shows them. The engine doesn't, but
	/// with their opaque part in the solid pass they're there before any window.
	/// </summary>
	internal Material CoreFor( TextureSet set, DcMesh mesh, bool doubleSided, bool solid )
	{
		if ( mesh.Colors[1] < 0.999f && mesh.Mode != -3 || !mesh.Textured ) return null;
		if ( mesh.Mode == -3 && mesh.Triangles.Any( t => (t.A.Color & t.B.Color & t.C.Color) >> 24 != 0xFF ) ) return null;
		return Decoded( set, mesh.Texture ) is { HasAlpha: true } ? MaterialFor( set, mesh, doubleSided, solid, true ) : null;
	}

	Material MaterialFor( TextureSet set, DcMesh mesh, bool doubleSided, bool solid, bool core )
	{
		int tex = mesh.Textured ? mesh.Texture : -1;
		var decoded = tex >= 0 ? Decoded( set, tex ) : null;
		float a = mesh.Colors[1], r = mesh.Colors[2], g = mesh.Colors[3], b = mesh.Colors[4];
		// With no texture there's only the colour; 1 and 3 are the same here
		int mode = decoded is null || (mesh.TextureMode & 1) != 0 ? 1 : mesh.TextureMode;
		bool holes = decoded is not null && decoded.HasAlpha && (mesh.TextureMode & 1) != 0;
		bool texAlpha = holes && (mesh.Tsp & (1u << 19)) == 0;
		bool listed = texAlpha && set != TextureSet.Common && CutOut[(int)set - 1].Contains( tex );
		// 0 opaque, 1 cut out, 2 blended
		int blend = !solid && ((texAlpha && !listed) || (mesh.Tsp & (1u << 20)) != 0) ? 2 : holes ? 1 : 0;
		if ( core && (blend != 2 || !holes) ) return null;
		if ( core ) blend = 1;
		// One common texture is cut as hard as the listed ones, and drawn unfiltered, as is one of the Original's
		bool hard = (set == TextureSet.Common && tex == 247) || (set == TextureSet.Stage2 && tex == 33);
		float cut = (core ? 254 : listed || hard ? 240 : 1) / 255f;
		bool point = mesh.PointFilter || hard;
		int uv = (mesh.FlipU ? 1 : 0) | (mesh.FlipV ? 2 : 0) | (mesh.ClampU ? 4 : 0) | (mesh.ClampV ? 8 : 0);
		bool unlit = mesh.Mode < 0;
		// A vertex-coloured draw has its colours in the vertices, not in its header
		if ( mesh.Mode == -3 ) a = r = g = b = 1;
		var key = $"{SetFolder( set )}/{(tex >= 0 ? tex.ToString( "D3" ) : "none")}_b{blend}_uv{uv}{(doubleSided ? "_2s" : "")}{(unlit ? "_u" : "")}{(point ? "_pt" : "")}{(core ? "_k" : cut > 0.5f ? "_c" : "")}{(mode != 1 ? $"_m{mode}" : "")}"
			+ (unlit ? "" : $"_a{(int)MathF.Round( mesh.Colors[0] * 100 )}{(mesh.Mode > 0 ? $"_s{mesh.Mode}_{(int)(mesh.Colors[6] * 255):X2}{(int)(mesh.Colors[7] * 255):X2}{(int)(mesh.Colors[8] * 255):X2}" : "")}")
			+ $"_{(int)(a * 255):X2}{(int)(r * 255):X2}{(int)(g * 255):X2}{(int)(b * 255):X2}";
		lock ( _materials )
		{
			if ( _materials.TryGetValue( key, out var material ) ) return material;
			material = Material.Create( FullPath( $"materials/lit/{key}", "vmat" ), ShaderPath );
			if ( decoded is not null ) material.Set( "g_tColor", Texture.Load( FullPath( TexturePath( set, tex ), "vtex" ) ) );
			else material.Set( "g_tColor", Texture.White );
			material.Set( "g_vTint", new Vector4( r, g, b, a ) );
			material.Set( "g_vUvMode", new Vector4( mesh.FlipU ? 1 : 0, mesh.FlipV ? 1 : 0, mesh.ClampU ? 1 : 0, mesh.ClampV ? 1 : 0 ) );
			material.Set( "g_vTexSize", decoded is not null ? new Vector2( decoded.Width, decoded.Height ) : Vector2.One );
			material.Set( "g_flPointFilter", point ? 1f : 0f );
			material.Set( "g_flMode", (float)mode );
			material.Set( "g_flAmbient", mesh.Colors[0] );
			material.Set( "g_vSpecular", new Vector3( mesh.Colors[6], mesh.Colors[7], mesh.Colors[8] ) );
			material.Set( "g_flPower", mesh.Mode > 0 ? mesh.Mode * 10f : 0f );
			if ( blend == 2 ) material.SetFeature( "F_BLEND", 1 );
			if ( blend != 0 ) { material.SetFeature( "F_ALPHA_TEST", 1 ); material.Set( "g_flAlphaRef", cut ); }
			if ( doubleSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
			if ( unlit ) material.SetFeature( "F_UNLIT", 1 );
			_materials[key] = material;
			return material;
		}
	}
}
