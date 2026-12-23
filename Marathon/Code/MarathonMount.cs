using System.Threading;
using Marathon.Tiger;

namespace Marathon;

/// <summary>
/// Mounts Marathon (Bungie, 2026; Steam app 3065800).
///
/// Everything is read straight out of the game's Tiger packages (packages/*.pkg) at runtime:
/// blocks are AES-GCM decrypted and Oodle Kraken decompressed in managed code, nothing is
/// extracted to disk.
/// </summary>
public sealed class MarathonMount : BaseGameMount
{
	public const long AppId = 3065800;
	const string PackageFolder = "packages";

	public override string Ident => "marathon";
	public override string Title => "Marathon";
	public override long? SteamAppId => AppId;

	internal static MarathonMount Current { get; private set; }

	internal BaseFileSystem FileSystem { get; private set; }

	/// <summary>Open packages by package id (the high bits of a tag hash).</summary>
	internal Dictionary<ushort, TigerPackage> Packages { get; } = new();

	readonly KrakenPool _kraken = new();
	readonly BlockCache _blocks = new();
	/// <summary>How many decoded blocks of the packages are kept; see <see cref="BlockCache"/>.</summary>
	internal void KeepBlocks( int most ) => _blocks.Keep( most );


	/// <summary>64-bit hash -> tag hash, gathered from every package.</summary>
	internal Dictionary<ulong, uint> Hash64 { get; } = new();

	/// <summary>Textures already built, by header tag hash (null = couldn't be read).</summary>
	internal Dictionary<uint, WeakReference<Texture>> Textures { get; } = new();

	/// <summary>The runner skeleton that bodies and first-person clips share.</summary>
	internal const uint RunnerRig = 0x80AA6FF0;

	/// <summary>The runner body whose arms are shown in first person.</summary>
	const uint ArmsBody = 0x80AB7E8C;
	internal const string ArmsPath = "characters/first_person_arms";

	readonly Dictionary<uint, Formats.TigerClip> _clips = new();
	readonly Dictionary<uint, Dictionary<uint, Formats.GunMarkers.Marker>> _markers = new();

	/// <summary>An animation clip, read once (null if it can't be).</summary>
	internal Formats.TigerClip Clip( uint tag )
	{
		if ( tag == 0 ) return null;
		lock ( _clips )
		{
			if ( _clips.TryGetValue( tag, out var cached ) ) return cached;
			Formats.TigerClip clip = null;
			try { clip = Formats.TigerClip.Read( ReadTag( tag ) ); }
			catch ( Exception e ) { Log.Warning( $"Marathon: clip {tag:x8}: {e.Message}" ); }
			return _clips[tag] = clip;
		}
	}

	readonly Dictionary<uint, (int Frame, uint Cue)[]> _cues = new();

	/// <summary>The sound cues in a clip.</summary>
	internal (int Frame, uint Cue)[] Cues( uint clip )
	{
		if ( clip == 0 ) return [];
		lock ( _cues ) return _cues.TryGetValue( clip, out var cached ) ? cached : _cues[clip] = Audio.GunCues.InClip( ReadTag( clip ) );
	}

	/// <summary>A gun's mounting points.</summary>
	internal Dictionary<uint, Formats.GunMarkers.Marker> Markers( GunRecord record )
	{
		lock ( _markers )
			return _markers.TryGetValue( record.Markers, out var m ) ? m : _markers[record.Markers] = Formats.GunMarkers.Read( ReadTag( record.Markers ) );
	}

	/// <summary>Prefabs built for this mount, destroyed again on shutdown.</summary>
	readonly List<PrefabFile> _prefabs = new();

	internal void TrackPrefab( PrefabFile prefab )
	{
		if ( prefab is null ) return;
		lock ( _prefabs ) _prefabs.Add( prefab );
	}

	/// <summary>Entry type and subtype of a tag, or (0, 0) if it isn't in an open package.</summary>
	internal (int Type, int SubType) TagKind( uint tagHash )
	{
		var (packageId, index) = TigerPackage.SplitTagHash( tagHash );
		if ( !Packages.TryGetValue( packageId, out var package ) || index >= package.Entries.Length ) return (0, 0);
		var e = package.Entries[index];
		return (e.Type, e.SubType);
	}

	/// <summary>Largest side of a one-channel texture, which has to be stored uncompressed.</summary>
	const int MaxExpanded = 512;

	/// <summary>
	/// The texture of a texture header tag (type 32.1). Its pixels are the "large buffer" (top mips,
	/// if it has one) followed by the header's own data entry (the rest). They stay in the packages:
	/// the engine reads the levels it wants, when something on screen needs them.
	/// </summary>
	internal Texture LoadTexture( uint headerHash )
	{
		lock ( Textures )
		{
			if ( Textures.TryGetValue( headerHash, out var weak ) )
			{
				if ( weak is null ) return null;
				if ( weak.TryGetTarget( out var cached ) && cached.IsValid() ) return cached;
			}
		}

		Texture texture = null;
		try { texture = ReadTexture( headerHash ); }
		catch ( Exception e ) { Log.Warning( $"Marathon: texture {headerHash:x8}: {e.Message}" ); }

		lock ( Textures ) Textures[headerHash] = texture is null ? null : new WeakReference<Texture>( texture );
		return texture;
	}

	Texture ReadTexture( uint headerHash )
	{
		if ( TextureInfo( headerHash ) is not { } info ) return null;

		var (pieces, available) = TextureParts( headerHash, info );
		var (mips, size) = info.Covered( available );

		if ( !info.NeedsExpansion )
		{
			var header = info.DdsHeader( 0, mips );
			return TextureLoader.FromDds( () => new Formats.TigerTextureStream( header, pieces, 0, size ) );
		}

		int mip = 0, skip = 0;
		while ( mip < mips - 1 && Math.Max( info.Width, info.Height ) >> mip > MaxExpanded ) skip += info.MipSize( mip++ );
		var data = new byte[info.MipSize( mip )];
		using var stream = new Formats.TigerTextureStream( [], pieces, skip, data.Length );
		stream.ReadExactly( data );
		return Texture.Create( Math.Max( 1, info.Width >> mip ), Math.Max( 1, info.Height >> mip ), ImageFormat.RGBA8888 )
			.WithData( info.ToRgba( data, mip ) ).WithMips().Finish();
	}

	/// <summary>The entries holding a texture's mips, largest first, and their length together.</summary>
	internal ((TigerPackage, int)[] Parts, long Available) TextureParts( uint headerHash, Formats.TigerTexture info )
	{
		var parts = new List<(TigerPackage, int)>();
		long available = 0;
		void Add( uint tag )
		{
			var (packageId, index) = TigerPackage.SplitTagHash( tag );
			if ( !Packages.TryGetValue( packageId, out var package ) || index >= package.Entries.Length ) return;
			parts.Add( (package, index) );
			available += package.Entries[index].FileSize;
		}
		if ( info.LargeBuffer != 0xFFFFFFFF ) Add( info.LargeBuffer );
		var (headerPackage, headerIndex) = TigerPackage.SplitTagHash( headerHash );
		Add( Packages[headerPackage].Entries[headerIndex].Reference );
		return (parts.ToArray(), available);
	}

	/// <summary>Rough average colour of a BC7 texture, from a mip of a few blocks. Other formats give opaque grey.</summary>
	internal Color AverageColor( uint headerHash, Formats.TigerTexture info )
	{
		if ( info.Format is not (98 or 99) ) return new Color( 0.5f, 0.5f, 0.5f, 1 );
		var (pieces, available) = TextureParts( headerHash, info );
		var (mips, _) = info.Covered( available );
		int mip = 0, skip = 0;
		while ( mip < mips - 1 && Math.Max( info.Width, info.Height ) >> mip > 32 ) skip += info.MipSize( mip++ );
		var data = new byte[info.MipSize( mip )];
		using var stream = new Formats.TigerTextureStream( [], pieces, skip, data.Length );
		stream.ReadExactly( data );
		var (r, g, b, a) = Formats.Bc7Average.Of( data );
		return new Color( r, g, b, a );
	}

	/// <summary>A texture header, or null if the tag isn't a plain 2D texture the mount can show.</summary>
	internal Formats.TigerTexture? TextureInfo( uint headerHash )
	{
		if ( TagKind( headerHash ) != (32, 1) || ReadTag( headerHash ) is not { Length: >= 0x40 } header ) return null;
		var info = Formats.TigerTexture.Read( header );
		return info.IsSupported && info.Depth <= 1 && info.ArraySize <= 1 ? info : null;
	}

	/// <summary>
	/// The materials an object gives its model. A model part without a material of its own has a
	/// variant instead: an index into the owner's table of (count, first) runs of its material list.
	/// </summary>
	internal readonly record struct MaterialTable( uint[] First )
	{
		public uint Of( Formats.GearModel.Part part ) =>
			part.Material != 0xFFFFFFFF ? part.Material
			: First is not null && part.Variant < First.Length ? First[part.Variant] : 0xFFFFFFFF;
	}


	/// <summary>Finds the gear part that owns each model: it says what the model is made of.</summary>
	void FindOwners()
	{
		var parts = new List<(TigerPackage Package, int Index)>();
		foreach ( var package in Packages.Values )
			for ( int i = 0; i < package.Entries.Length; i++ )
				if ( package.Entries[i].Type == 8 && package.Entries[i].Reference == PartClass && package.Entries[i].FileSize >= 0x400 ) parts.Add( (package, i) );

		var owners = _index.Owners;
		InParallel( (parts.Count + ScanRun - 1) / ScanRun, r =>
		{
			for ( int k = r * ScanRun; k < Math.Min( parts.Count, (r + 1) * ScanRun ); k++ )
			{
				var (package, i) = parts[k];
				try
				{
					var model = ModelIn( package.ReadEntry( i ) );
					if ( model == 0 ) continue;
					var part = package.TagHash( i );
					lock ( owners )
						if ( !owners.TryGetValue( model, out var known ) || part < known ) owners[model] = part;
				}
				catch ( Exception e ) { Log.Warning( $"Marathon: {package.TagHash( i ):x8}: {e.Message}" ); }
			}
		} );
	}

	/// <summary>Places to start on a map, in s&amp;box units, and the way to face.</summary>
	internal static IEnumerable<(Vector3 Position, float Yaw)> MapSpawns( MapKind kind ) => kind.Spawns.Select( s => (new Vector3( s.x, s.y, s.z ) * MapModels.Metre, s.w) );

	/// <summary>The class of the structure a tag stands for, or 0 if it isn't one.</summary>
	internal uint TagClass( uint tag )
	{
		if ( tag < 0x80800000 || tag >= 0x81000000 ) return 0;
		var (id, index) = TigerPackage.SplitTagHash( tag );
		return Packages.TryGetValue( id, out var p ) && index < p.Entries.Length && p.Entries[index].Type == 8 ? p.Entries[index].Reference : 0;
	}

	/// <summary>The first gear model a gear part names, or 0.</summary>
	uint ModelIn( byte[] part )
	{
		for ( int o = 0; o + 4 <= part.Length; o += 4 )
		{
			uint v = BitConverter.ToUInt32( part, o );
			if ( v < 0x80800000 || v >= 0x81000000 ) continue;
			var (id, index) = TigerPackage.SplitTagHash( v );
			if ( Packages.TryGetValue( id, out var p ) && index < p.Entries.Length
				&& p.Entries[index].Type == 8 && p.Entries[index].Reference == Marathon.Formats.GearModel.ClassHash ) return v;
		}
		return 0;
	}

	const uint MaterialRunClass = 0x80808681, MaterialListClass = 0x80800014;

	/// <param name="model">The gear model.</param>
	/// <param name="look">Which of the owner's looks: enemies come in one for every rank and map.</param>
	/// <param name="owner">The gear part that says what the model is made of; the first one found unless given.</param>
	internal MaterialTable OwnedMaterials( uint model, int look = 0, uint owner = 0 )
	{
		if ( owner == 0 && !_index.Owners.TryGetValue( model, out owner ) ) return default;

		var d = ReadTag( owner );
		var (runCount, runs) = Find( d, MaterialRunClass );
		var (count, list) = Find( d, MaterialListClass );
		if ( runCount == 0 || count == 0 ) return default;
		var first = new uint[runCount];
		for ( int i = 0; i < runCount; i++ )
		{
			int start = BitConverter.ToInt32( d, runs + i * 12 + 4 );
			if ( look < BitConverter.ToInt32( d, runs + i * 12 ) ) start += look;
			first[i] = start >= 0 && start < count ? BitConverter.ToUInt32( d, list + start * 4 ) : 0xFFFFFFFF;
		}
		return new MaterialTable( first );

		// Arrays are { u64 count, u32 class, u32 0 } and then their elements.
		static (int Count, int Offset) Find( byte[] d, uint type )
		{
			for ( int o = 8; o + 8 <= d.Length; o += 4 )
			{
				if ( BitConverter.ToUInt32( d, o ) != type || BitConverter.ToUInt32( d, o + 4 ) != 0 ) continue;
				long n = BitConverter.ToInt64( d, o - 8 );
				if ( n > 0 && o + 8 + n * (type == MaterialRunClass ? 12 : 4) <= d.Length ) return ((int)n, o + 8);
			}
			return (0, 0);
		}
	}

	sealed class MaterialSlot { public WeakReference<Material> Made; public bool Hidden; }
	readonly Dictionary<(uint Hash, int Paint), MaterialSlot> _materials = new();
	readonly Dictionary<uint, bool> _paints = new();

	readonly System.Collections.Concurrent.ConcurrentDictionary<(uint, bool, int), MaterialBake> _bakes = new();

	/// <summary>
	/// Does the slow part of making a material, on any thread. The engine only creates materials on the main
	/// thread, where <see cref="Material(uint, bool, int)"/> then has little left to do.
	/// </summary>
	/// <returns>Whether it was made in a <paramref name="hurry"/> and should be made again.</returns>
	internal bool Prepare( uint hash, bool blended, int paint, bool hurry = false )
	{
		lock ( _materials )
			if ( _materials.TryGetValue( (hash, paint), out var slot ) && (slot.Hidden || slot.Made?.TryGetTarget( out _ ) == true) ) return false;
		if ( _bakes.ContainsKey( (hash, blended, paint) ) || MaterialBake.Of( this, hash, GearModelLoader.MaterialTextures( this, hash ), blended, paint, null, hurry, hurry ) is not { } bake ) return false;
		_bakes[(hash, blended, paint)] = bake;
		return bake.Rough;
	}

	/// <summary>The materials a model is drawn with, found without making any of them. On any thread.</summary>
	internal List<(uint Hash, bool Blended, int Paint)> MaterialsOf( uint modelHash, int look = 0, uint owner = 0, uint? enemy = null )
	{
		var found = new HashSet<(uint, bool, int)>();
		if ( ReadTag( modelHash ) is not { } header ) return [];
		var model = Formats.GearModel.Read( header );
		var owned = OwnedMaterials( modelHash, look, owner );
		var hidden = enemy is { } version ? HiddenGroups( modelHash, model, owner, version ) : [];
		foreach ( var mesh in model.Meshes )
		{
			if ( ReadTag( mesh.VertexBuffers[0] ) is not { } vb0Header || Formats.BufferHeader.VertexStride( vb0Header ) != 24 ) continue;
			byte[] vb0 = null, uvs = null, ib = null;
			bool wide = false;
			foreach ( var part in mesh.Parts )
			{
				if ( !part.IsDrawn && !part.IsOverlay || hidden.Contains( part.Group ) ) continue;
				uint hash = owned.Of( part );
				if ( EnemyCatalog.HardLight.Contains( hash ) || RobotFace.Is( this, hash ) ) continue;
				if ( vb0 is null )
				{
					vb0 = ReadTagData( mesh.VertexBuffers[0] );
					uvs = mesh.VertexBuffers[1] != 0xFFFFFFFF && ReadTag( mesh.VertexBuffers[1] ) is { } h && Formats.BufferHeader.VertexStride( h ) == 4 ? ReadTagData( mesh.VertexBuffers[1] ) : null;
					wide = Formats.BufferHeader.Is32Bit( ReadTag( mesh.IndexBuffer ) );
					ib = ReadTagData( mesh.IndexBuffer );
				}
				int count = vb0.Length / 24;
				foreach ( var (paint, triangles) in ByPaint( hash, part.IsOverlay, GearModelLoader.Triangles( ib, wide, part ), i => i < count ? GearModelLoader.ReadVertex( model, vb0, uvs, i ).TexCoord : default ) )
					if ( triangles.Count > 0 ) found.Add( (hash, part.IsOverlay, paint) );
			}
		}
		return [.. found];
	}

	/// <summary>The groups of parts an enemy at full health doesn't show: broken and torn pieces, and those of other ranks.</summary>
	internal HashSet<int> HiddenGroups( uint modelHash, Formats.GearModel model, uint owner, uint version )
	{
		if ( owner == 0 && !_index.Owners.TryGetValue( modelHash, out owner ) ) return [];
		var sizes = model.Meshes.SelectMany( m => m.Parts ).Where( p => p.IsDrawn ).GroupBy( p => p.Group ).ToDictionary( g => g.Key, g => g.Sum( p => p.IndexCount ) );
		return Formats.PartGroups.Hidden( ReadTag( owner ), g => sizes.GetValueOrDefault( g ), version );
	}

	/// <summary>Works out the materials of some models on every core at once. Loading a model afterwards only has to put them together.</summary>
	internal void PrepareModels( params (uint Model, int Look, uint Owner, uint? Enemy)[] models )
	{
		if ( _warm ) return; // what is stored is read in no time
		var lists = new List<(uint Hash, bool Blended, int Paint)>[models.Length];
		Spread( models.Length, i => lists[i] = MaterialsOf( models[i].Model, models[i].Look, models[i].Owner, models[i].Enemy ) );
		var wanted = lists.Where( x => x is not null ).SelectMany( x => x ).Distinct().ToArray();
		Spread( wanted.Length, i => Prepare( wanted[i].Hash, wanted[i].Blended, wanted[i].Paint ) );
	}

	/// <summary>
	/// Runs a job for every index on this thread and any worker that is free, and returns when all are done. Unlike
	/// <see cref="InParallel"/> it never waits for a worker that hasn't started, so busy workers can't hold it up.
	/// </summary>
	void Spread( int count, Action<int> job )
	{
		int next = -1, left = count;
		var finished = new SemaphoreSlim( 0 );
		void Work()
		{
			for ( int i = Interlocked.Increment( ref next ); i < count; i = Interlocked.Increment( ref next ) )
			{
				try { job( i ); }
				catch ( Exception e ) { Log.Warning( $"Marathon: {e.Message}" ); }
				finally { if ( Interlocked.Decrement( ref left ) == 0 ) finished.Release(); }
			}
		}
		if ( count == 0 ) return;
		for ( int i = 1; i < Math.Min( Workers, count ); i++ ) _ = GameTask.RunInThreadAsync( Work );
		Work();
		finished.Wait();
	}

	/// <summary>
	/// Works out the materials of every weapon and enemy in the background, once for each version of the game: what
	/// they look like is stored, and the spawn menu asks for all the weapons at the same moment.
	/// </summary>
	void WarmUp()
	{
		var key = $"marathon-warm-{MaterialBake.Version}-{EnemyCatalog.All.Length}-{PackageKey}";
		try { if ( Sandbox.FileSystem.Cache?.Get( key ) is { Length: 1 } ) { _warm = true; return; } }
		catch ( Exception ) { }

		var models = _index.Gear.Select( g => g.Model ).Where( m => _named.Contains( m ) )
			.Concat( GunRecord.Parts ).Append( ArmsBody ).Distinct()
			.Select( m => (Model: m, Look: 0, Owner: 0u, Enemy: (uint?)null) )
			.Concat( EnemyCatalog.All.Select( k => (Model: k.Model, Look: k.Look, Owner: k.Looks, Enemy: (uint?)k.Version) ) )
			.Concat( EnemyCatalog.All.SelectMany( k => k.Pieces ?? [] ).Select( p => p.Model ).Distinct().Select( m => (Model: m, Look: 0, Owner: 0u, Enemy: (uint?)0) ) ).ToArray();
		var done = new HashSet<(uint, bool, int)>();
		int next = -1, left = models.Length;
		for ( int w = 0; w < WarmWorkers; w++ )
			_ = GameTask.RunInThreadAsync( () =>
			{
				for ( int i = Interlocked.Increment( ref next ); i < models.Length && Current == this; i = Interlocked.Increment( ref next ) )
				{
					try
					{
						foreach ( var (hash, blended, paint) in MaterialsOf( models[i].Model, models[i].Look, models[i].Owner, models[i].Enemy ) )
						{
							lock ( done ) if ( !done.Add( (hash, blended, paint) ) ) continue;
							if ( Current != this ) return;
							MaterialBake.Of( this, hash, GearModelLoader.MaterialTextures( this, hash ), blended, paint );
						}
					}
					catch ( Exception e ) { Log.Info( $"Marathon: {models[i].Model:x8} couldn't be prepared: {e.Message}" ); }
					if ( Interlocked.Decrement( ref left ) > 0 ) continue;
					_warm = true;
					try { Sandbox.FileSystem.Cache?.Set( key, [1] ); }
					catch ( Exception ) { }
					Log.Info( $"Marathon: prepared {done.Count} materials of weapons and enemies" );
				}
			} );
	}

	/// <summary>Whether what every weapon and enemy looks like is stored.</summary>
	volatile bool _warm;

	/// <summary>Few enough that a game goes on smoothly beside them.</summary>
	const int WarmWorkers = 3;

	/// <summary>Materials of the map being shown, by what is making them. Emptied when it closes.</summary>
	internal readonly Dictionary<(uint, int), Task<Material>> MapMaterials = new();

	/// <summary>Those that were made in a hurry.</summary>
	internal readonly System.Collections.Concurrent.ConcurrentQueue<(uint Hash, bool Blended, int Paint, Material Material)> RoughMaterials = new();

	internal MaterialBake TakeBake( uint hash, bool blended, int paint ) => _bakes.TryRemove( (hash, blended, paint), out var bake ) ? bake : null;

	/// <summary>A game material, shared by every model that uses it. Different materials can be made at the same time. Null if it isn't to be drawn.</summary>
	internal Material Material( uint hash, bool blended = false, int paint = 0 )
	{
		MaterialSlot slot;
		lock ( _materials )
			if ( !_materials.TryGetValue( (hash, paint), out slot ) ) _materials[(hash, paint)] = slot = new();
		lock ( slot )
		{
			if ( slot.Hidden ) return null;
			if ( slot.Made is not null && slot.Made.TryGetTarget( out var cached ) && cached.IsValid() ) return cached;
			var material = MaterialBuilder.Build( this, hash, blended, paint );
			slot.Hidden = material is null;
			slot.Made = new WeakReference<Material>( material );
			return material;
		}
	}

	/// <summary>
	/// Sorts triangles by the paint they are in: the whole parts of U and V, for materials that hold several
	/// (see <see cref="MaterialBake.HasPaints"/>). Any other material keeps them together.
	/// </summary>
	internal IEnumerable<(int Paint, List<int> Triangles)> ByPaint( uint hash, bool blended, List<int> triangles, Func<int, Vector2> uv )
	{
		static int Of( Vector2 uv ) => Math.Clamp( (int)MathF.Floor( uv.x ), 0, MaterialBake.PaintColumns - 1 ) + (uv.y > 1 ? MaterialBake.PaintColumns : 0);
		var paints = new int[triangles.Count / 3];
		bool any = false;
		for ( int t = 0; t < paints.Length; t++ )
			any |= (paints[t] = Of( (uv( triangles[t * 3] ) + uv( triangles[t * 3 + 1] ) + uv( triangles[t * 3 + 2] )) / 3 )) != 0;
		if ( any )
		{
			bool known;
			lock ( _paints ) known = _paints.TryGetValue( hash, out any );
			if ( !known )
			{
				any = MaterialBake.HasPaints( this, hash, GearModelLoader.MaterialTextures( this, hash ), blended );
				lock ( _paints ) _paints[hash] = any;
			}
		}
		if ( !any ) return [(0, triangles)];
		return paints.Select( ( paint, t ) => (paint, t) ).GroupBy( x => x.paint, x => x.t )
			.Select( g => (g.Key, g.SelectMany( t => triangles.GetRange( t * 3, 3 ) ).ToList()) );
	}

	/// <summary>
	/// A material made in code is emptied once nothing managed refers to it, even while a model is drawn
	/// with it. Reading a model's list of them makes the model hold on to them for as long as it lives.
	/// </summary>
	internal static Model Holding( Model model )
	{
		_ = model?.Materials.Length;
		return model;
	}

	readonly Dictionary<uint, RobotFace> _faces = new();

	/// <summary>The face a material draws, or null for any other material.</summary>
	internal RobotFace Face( uint hash )
	{
		lock ( _faces )
		{
			if ( !_faces.TryGetValue( hash, out var face ) ) _faces[hash] = face = RobotFace.Is( this, hash ) ? RobotFace.Build( this, hash ) : null;
			return face;
		}
	}

	/// <summary>The material a robot's face part needs for a mood, or null if this isn't part of a face.</summary>
	internal Material FaceFor( Material original, int mood )
	{
		if ( original is null || !original.Name.Contains( "marathon_face_" ) ) return null;
		lock ( _faces ) return _faces.Values.Where( x => x is not null ).Select( x => x.For( original, mood ) ).FirstOrDefault( x => x is not null );
	}

	/// <summary>Textures as numbers, for running shaders on them.</summary>
	internal ShaderImages Images => field ??= new( this );

	/// <summary>Changes when the game is patched.</summary>
	internal string PackageKey => field ??= MountIndex.Key( Packages.Values );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		FileSystem = context.GetFileSystem( AppId );
		IsInstalled = FileSystem?.DirectoryExists( PackageFolder ) == true;
	}

	protected override Task Mount( MountContext context )
	{
		if ( FileSystem is null ) return Task.CompletedTask;

		Current = this;
		Packages.Clear();

		var source = new MountPackageSource( FileSystem, PackageFolder );
		var files = FileSystem.FindFile( PackageFolder, "*.pkg" );

		var sw = System.Diagnostics.Stopwatch.StartNew();
		var newest = TigerPackage.NewestPatches( files ).ToArray();
		var opened = new TigerPackage[newest.Length];
		InParallel( newest.Length, i =>
		{
			try { opened[i] = TigerPackage.Open( source, _kraken, newest[i], _blocks ); }
			catch ( Exception e ) { Log.Warning( $"Marathon: couldn't open {newest[i]}: {e.Message}" ); }
		} );
		int entries = 0;
		foreach ( var package in opened )
		{
			if ( package is null ) continue;
			Packages[package.PackageId] = package;
			entries += package.Entries.Length;
		}

		Hash64.Clear();
		Textures.Clear();
		foreach ( var package in Packages.Values )
			foreach ( var (hash, tag) in package.Hash64 )
				Hash64[hash] = tag;

		Log.Info( $"Marathon: {Packages.Count} packages, {entries} entries, {Hash64.Count} 64-bit hashes in {sw.ElapsedMilliseconds} ms" );

		_index = MountIndex.Load( Packages.Values );
		if ( _index is null )
		{
			_index = new MountIndex();
			FindVisibleModels();
			ReadGearParts();
			FindGear();
			FindSkinned();
			_scan.Clear();
			FindOwners();
			_index.Save( Packages.Values );
			Log.Info( $"Marathon: searched the packages in {sw.ElapsedMilliseconds} ms" );
		}
		RegisterWeapons( context );
		RegisterBodies( context );
		RegisterEnemies( context );
		RegisterGearModels( context );
		foreach ( var map in MapKind.All ) if ( TagKind( map.Tag ).Type != 0 ) context.Add( ResourceType.Scene, $"maps/{map.Id}", new MapSceneLoader( map ) );
		SpawnLists.Register( context );
		Log.Info( $"Marathon: ready in {sw.ElapsedMilliseconds} ms" );

		IsMounted = true;
		// Started from a worker: a task reports back to where it was started, and by the time these are done the mounting
		// thread's own queue is gone, which takes the game down.
		_jobs.Add( GameTask.RunInThreadAsync( WarmUp ) );
		var jobs = GameTask.WhenAll( _jobs.ToArray() );
		_jobs.Clear();
		return jobs;
	}

	/// <summary>
	/// Every gear model tag becomes "gear/{package}/{tag hash}". The package name says
	/// roughly where a model comes from.
	/// </summary>
	void RegisterGearModels( MountContext context )
	{
		int count = 0;
		foreach ( var package in Packages.Values )
		{
			var folder = package.BaseName.StartsWith( "w64_" ) ? package.BaseName[4..] : package.BaseName;
			for ( int i = 0; i < package.Entries.Length; i++ )
			{
				var e = package.Entries[i];
				if ( e.Type != 8 || e.Reference != Marathon.Formats.GearModel.ClassHash ) continue;
				var hash = package.TagHash( i );
				var loader = new GearModelLoader( hash );
				if ( !_index.Visible.Contains( hash ) || _named.Contains( hash ) ) loader.Flags |= ResourceFlags.DeveloperOnly;
				context.Add( ResourceType.Model, $"gear/{folder}/{hash:x8}", loader );
				count++;
			}
		}
		Log.Info( $"Marathon: registered {count} gear models, {_index.Visible.Count} of them visible" );
	}

	/// <summary>
	/// Models with something solid to show. The rest are only effects, glass or shadow shapes, and
	/// would be empty squares in the spawn menu.
	/// </summary>
	void FindVisibleModels()
	{
		var models = new List<(TigerPackage Package, int Index)>();
		foreach ( var package in Packages.Values )
			for ( int i = 0; i < package.Entries.Length; i++ )
				if ( package.Entries[i].Type == 8 && package.Entries[i].Reference == Marathon.Formats.GearModel.ClassHash ) models.Add( (package, i) );
		var visible = _index.Visible;
		InParallel( (models.Count + ScanRun - 1) / ScanRun, r =>
		{
			for ( int k = r * ScanRun; k < Math.Min( models.Count, (r + 1) * ScanRun ); k++ )
			{
				var (package, i) = models[k];
				try
				{
					var model = Formats.GearModel.Read( package.ReadEntry( i ) );
					bool drawn = model.Meshes.Any( m => m.Parts.Any( p => p.IsDrawn && p.IndexCount > 0 )
						&& ReadTag( m.VertexBuffers[0] ) is { } header && Formats.BufferHeader.VertexStride( header ) == 24 );
					if ( drawn ) lock ( visible ) visible.Add( package.TagHash( i ) );
				}
				catch { /* a model that can't be read can't be shown */ }
			}
		} );
	}

	/// <summary>A gear model by tag, through the mount's own resource path.</summary>
	internal Model GearModel( uint tag )
	{
		var (packageId, _) = TigerPackage.SplitTagHash( tag );
		if ( !Packages.TryGetValue( packageId, out var package ) ) return null;
		var folder = package.BaseName.StartsWith( "w64_" ) ? package.BaseName[4..] : package.BaseName;
		return Model.Load( $"mount://marathon/gear/{folder}/{tag:x8}.vmdl" );
	}

	const uint PartClass = 0x8080BADB;

	const int Workers = 10;

	/// <summary>Neighbouring entries share compressed blocks, so each worker takes a run of them.</summary>
	const int ScanRun = 64;

	/// <summary>Runs a job for every index on the engine's worker threads, and waits for them: a mount context can't cross an await.</summary>
	/// <summary>
	/// Every worker task started by <see cref="Mount"/>. They report back to the thread that is mounting,
	/// so the mount isn't over until they all have: one that came later would take the game down.
	/// </summary>
	readonly List<Task> _jobs = new();

	internal void InParallel( int count, Action<int> job )
	{
		int next = -1;
		void Work()
		{
			for ( int i = Interlocked.Increment( ref next ); i < count; i = Interlocked.Increment( ref next ) ) job( i );
		}

		// Waiting on the tasks themselves would deadlock: they complete on the thread that is waiting.
		int helpers = Math.Min( Workers, count ) - 1;
		using var finished = new SemaphoreSlim( 0 );
		for ( int i = 0; i < helpers; i++ )
			_jobs.Add( GameTask.RunInThreadAsync( () => { try { Work(); } finally { finished.Release(); } } ) );
		Work();
		for ( int i = 0; i < helpers; i++ ) finished.Wait();
	}

	MountIndex _index;

	/// <summary>Models already offered as a gun or a character, hidden from the plain gear list.</summary>
	readonly HashSet<uint> _named = new();

	/// <summary>Gear parts and gear model headers, read once for both scans below.</summary>
	readonly Dictionary<uint, byte[]> _scan = new();

	/// <summary>Reads what the scans need on every core: decompressing it is most of the mount's start-up.</summary>
	void ReadGearParts()
	{
		var wanted = new List<(TigerPackage Package, int Index)>();
		foreach ( var package in Packages.Values )
		{
			bool gear = package.BaseName.Contains( "sr_gear" );
			if ( !gear && !package.BaseName.Contains( "sr_sandbox" ) ) continue;
			for ( int i = 0; i < package.Entries.Length; i++ )
			{
				var e = package.Entries[i];
				if ( e.Type == 8 && (e.Reference == PartClass || gear && e.Reference == Marathon.Formats.GearModel.ClassHash) ) wanted.Add( (package, i) );
			}
		}
		var read = new byte[wanted.Count][];
		InParallel( (wanted.Count + ScanRun - 1) / ScanRun, r =>
		{
			for ( int k = r * ScanRun; k < Math.Min( wanted.Count, (r + 1) * ScanRun ); k++ )
			{
				var (package, i) = wanted[k];
				try { read[k] = package.ReadEntry( i ); }
				catch ( Exception e ) { Log.Warning( $"Marathon: {package.TagHash( i ):x8}: {e.Message}" ); }
			}
		} );
		_scan.Clear();
		for ( int k = 0; k < read.Length; k++ )
			if ( read[k] is not null ) _scan[wanted[k].Package.TagHash( wanted[k].Index )] = read[k];
	}

	/// <summary>
	/// Skinned gear models (runner bodies, used for first person too) become
	/// "characters/{model}", rigged to the skeleton stored in the part that owns them.
	/// </summary>
	void FindSkinned()
	{
		// Rigs: parts holding a skeleton (bone node array 8080AF42), by bone count.
		var rigs = new Dictionary<int, uint>();
		var models = new List<(uint Model, int Bones)>();
		var seen = new HashSet<uint>();
		foreach ( var package in Packages.Values )
		{
			if ( !package.BaseName.Contains( "sr_" ) ) continue;
			for ( int i = 0; i < package.Entries.Length; i++ )
			{
				var e = package.Entries[i];
				if ( e.Type != 8 ) continue;
				if ( e.Reference == PartClass && package.BaseName.Contains( "sr_gear" ) || e.Reference == PartClass && package.BaseName.Contains( "sr_sandbox" ) )
				{
					if ( !_scan.TryGetValue( package.TagHash( i ), out var part ) ) continue;
					for ( int o = 8; o + 8 <= part.Length; o += 4 )
					{
						if ( BitConverter.ToUInt32( part, o ) != 0x8080AF42 || BitConverter.ToUInt32( part, o + 4 ) != 0 ) continue;
						int n = (int)BitConverter.ToInt64( part, o - 8 );
						if ( n > 0 && n < 512 ) rigs.TryAdd( n, package.TagHash( i ) );
						break;
					}
				}
				else if ( e.Reference == Marathon.Formats.GearModel.ClassHash && package.BaseName.Contains( "sr_gear" ) )
				{
					var md = _scan.GetValueOrDefault( package.TagHash( i ) );
					int bones = md is { Length: >= 0x9C } ? (int)BitConverter.ToUInt32( md, 0x98 ) : 0;
					if ( bones > 0 && seen.Add( package.TagHash( i ) ) ) models.Add( (package.TagHash( i ), bones) );
				}
			}
		}
		if ( rigs.TryGetValue( 81, out _ ) ) rigs[81] = RunnerRig;
		foreach ( var (model, bones) in models )
			if ( rigs.TryGetValue( bones, out var rig ) ) _index.Skinned.Add( (model, rig) );
	}

	void RegisterBodies( MountContext context )
	{
		context.Add( ResourceType.Model, ArmsPath, new BodyModelLoader( ArmsBody, RunnerRig, armsOnly: true ) );
		int count = 0;
		foreach ( var (model, rig) in _index.Skinned )
		{
			// A gun is offered as a weapon.
			// A runner comes whole, on the skeleton it was made for: several have the same number of bones.
			var runner = RunnerCatalog.Of( model );
			BodyModelLoader Loader() => new( model, runner?.Skeleton ?? rig, pieces: runner?.Pieces );
			var loader = Loader();
			// A runner is listed once, under its name. Add-ons that offer models as player models look for "character" in the path
			// and make the title from its last part.
			if ( runner is not null ) context.Add( ResourceType.Model, $"characters/runners/{FileName( RunnerCatalog.Title( runner ) )}", Loader() );
			if ( runner is not null || !_named.Add( model ) || !_index.Visible.Contains( model ) ) loader.Flags |= ResourceFlags.DeveloperOnly;
			else count++;
			context.Add( ResourceType.Model, $"characters/{model:x8}", loader );
		}
		Log.Info( $"Marathon: registered {_index.Skinned.Count} skinned models, {count} of them shown" );
	}

	/// <summary>
	/// A name as a file name. The spawn menu sorts by it, and shows it, until an item's icon has been drawn: so it has to
	/// say the same as the title.
	/// </summary>
	static string FileName( string title ) => title.ToLowerInvariant().Replace( "'", "" ).Replace( ' ', '_' );

	/// <summary>What the lists in the spawn menu show, see <see cref="SpawnLists"/>: the heading, the title and the prefab's path.</summary>
	internal readonly List<(string Heading, string Title, string Path)> WeaponItems = new(), EnemyItems = new();

	/// <summary>
	/// Adds a prefab for the spawn menu under its readable name, and once more under its lasting one without a tag, which
	/// isn't listed: saved games made before the readable names still find it there.
	/// </summary>
	static T AddSpawnable<T>( MountContext context, string folder, string title, string lasting, string tag, Func<T> make ) where T : ResourceLoader
	{
		var path = $"{folder}/{FileName( title )}";
		var prefab = make();
		prefab.Tags.Add( tag );
		context.Add( ResourceType.PrefabFile, path, prefab );
		if ( lasting != path ) context.Add( ResourceType.PrefabFile, lasting, make() );
		return prefab;
	}

	/// <summary>Every known enemy becomes a model "enemies/{id}" in its livery, and a prefab the spawn menu lists as an NPC.</summary>
	void RegisterEnemies( MountContext context )
	{
		EnemyItems.Clear();
		foreach ( var kind in EnemyCatalog.All )
		{
			if ( !Packages.ContainsKey( TigerPackage.SplitTagHash( kind.Model ).Item1 ) ) continue;
			context.Add( ResourceType.Model, $"enemies/{kind.Id}", new BodyModelLoader( kind.Model, kind.Skeleton, look: kind.Look, owner: kind.Looks, enemy: kind.Version, pieces: kind.Pieces ) );
			AddSpawnable( context, "enemies", kind.Name, $"enemies/{kind.Id}", "npc", () => new EnemyPrefabLoader( kind ) );
			EnemyItems.Add( (kind.Family, kind.Name, $"mount://marathon/enemies/{FileName( kind.Name )}.prefab") );
		}
		Log.Info( $"Marathon: registered {EnemyCatalog.All.Length} enemies" );
	}

	readonly Dictionary<uint, Formats.EnemyRig> _rigs = new();
	readonly Dictionary<(uint, Formats.TigerClip), float> _strides = new();

	/// <summary>An enemy's skeleton and animation rig, read once.</summary>
	internal Formats.EnemyRig EnemyRig( EnemyKind kind )
	{
		lock ( _rigs )
		{
			if ( _rigs.TryGetValue( kind.Rig, out var rig ) ) return rig;
			try { rig = Formats.EnemyRig.Read( ReadTag( kind.Rig ), Formats.TigerSkeleton.Read( ReadTag( kind.Skeleton ) ) ); }
			catch ( Exception e ) { Log.Warning( $"Marathon: rig {kind.Rig:x8}: {e.Message}" ); }
			if ( rig is null ) Log.Warning( $"Marathon: {kind.Id} has no usable rig" );
			return _rigs[kind.Rig] = rig;
		}
	}

	/// <summary>How fast a walk or run carries a body, in metres a second.</summary>
	internal float Stride( Formats.EnemyRig rig, Formats.TigerClip clip )
	{
		lock ( _strides )
		{
			var key = (rig.Skeleton.NameHash[^1] ^ (uint)rig.Count, clip);
			return _strides.TryGetValue( key, out var speed ) ? speed : _strides[key] = rig.Stride( clip );
		}
	}

	/// <summary>The loaders of the first model of each named weapon, for arming enemies.</summary>
	readonly Dictionary<string, WeaponPrefabLoader> _guns = new();
	internal WeaponPrefabLoader GunLoader( string name ) => name is not null && _guns.TryGetValue( name, out var gun ) ? gun : null;

	/// <summary>Every gear part's model, slot type and size.</summary>
	void FindGear()
	{
		var seen = new HashSet<uint>();
		foreach ( var package in Packages.Values )
		{
			if ( !package.BaseName.Contains( "sr_gear" ) ) continue;
			for ( int i = 0; i < package.Entries.Length; i++ )
			{
				var e = package.Entries[i];
				if ( e.Type != 8 || e.Reference != PartClass ) continue;
				if ( !_scan.TryGetValue( package.TagHash( i ), out var part ) || part.Length < 0x88 ) continue;
				uint model = ModelIn( part );
				if ( model == 0 || !seen.Add( model ) ) continue;
				var m = _scan.GetValueOrDefault( model ) ?? ReadTag( model );
				if ( m is null || m.Length < 0x100 ) continue;
				float F( int o ) => BitConverter.ToSingle( m, o ) * 39.37f;
				_index.Gear.Add( (model, BitConverter.ToUInt32( part, 0x84 ), new Vector3( F( 0xF0 ) - F( 0xE0 ), F( 0xF4 ) - F( 0xE4 ), F( 0xF8 ) - F( 0xE8 ) )) );
			}
		}
	}

	/// <summary>
	/// Gun-shaped gear models become "weapons/{slot type}/{model}". A gear part (class 8080BADB)
	/// names its slot type at 0x84 and owns one model; a model counts as a whole gun when it is
	/// 15–60 inches long along X (the barrel axis) and much thinner than that across. Optics,
	/// magazines and muzzles are separate models; <see cref="GunRecord"/> says which each gun
	/// comes with and where they mount.
	/// </summary>
	void RegisterWeapons( MountContext context )
	{
		_named.Clear();
		_guns.Clear();
		WeaponItems.Clear();
		int count = 0;
		WeaponPrefabLoader List( MountContext context, string heading, string title, string lasting, Func<WeaponPrefabLoader> make )
		{
			WeaponItems.Add( (heading, title, $"mount://marathon/weapons/{FileName( title )}.prefab") );
			count++;
			return AddSpawnable( context, "weapons", title, lasting, "weapon", make );
		}
		foreach ( var (model, slot, size) in _index.Gear )
		{
			bool known = WeaponCatalog.Models.TryGetValue( model, out var entry );
			if ( known && entry is null ) continue; // a loose barrel or scope
			bool gunShaped = size.x >= 15 && size.x <= 60 && size.y <= size.x * 0.35f && size.z <= size.x * 0.6f;
			if ( !gunShaped && entry is null ) continue;

			// A gun with a record is built on its own skeleton, so its parts can move.
			var record = GunRecord.For( entry?.Name );
			context.Add( ResourceType.Model, $"weapons/{slot:x8}/{model:x8}", record is null ? new GearModelLoader( model ) : new BodyModelLoader( model, record.Skeleton ) );
			_named.Add( model );

			WeaponPrefabLoader Gun() => new( model, slot, size.x, entry?.Name, entry?.Variant ?? 1 );
			var prefab = List( context, entry?.Name ?? "Unidentified", Gun().Title, $"weapons/{slot:x8}/{model:x8}", Gun );
			if ( entry is not null ) _guns.TryAdd( entry.Name, prefab );
			context.Add( ResourceType.Texture, WeaponIconLoader.PathOf( $"{model:x8}" ), new WeaponIconLoader( $"mount://marathon/weapons/{FileName( Gun().Title )}.prefab" ) );

			// Unique weapons share their base weapon's first model.
			if ( entry is not { Variant: 1 } ) continue;
			foreach ( var (unique, baseName) in WeaponCatalog.Uniques )
			{
				if ( baseName != entry.Name ) continue;
				List( context, baseName, unique, $"weapons/unique/{unique.ToLowerInvariant().Replace( ' ', '_' )}", () => new WeaponPrefabLoader( model, slot, size.x, unique ) );
			}
		}
		WeaponItems.Sort( ( a, b ) => string.Compare( a.Title, b.Title, StringComparison.OrdinalIgnoreCase ) );
		Log.Info( $"Marathon: registered {count} weapons" );
	}

	/// <summary>Reads the entry a tag hash points at, or null if it isn't in any open package.</summary>
	internal byte[] ReadTag( uint tagHash )
	{
		var (packageId, index) = TigerPackage.SplitTagHash( tagHash );
		if ( !Packages.TryGetValue( packageId, out var package ) || index >= package.Entries.Length ) return null;
		return package.ReadEntry( index );
	}

	/// <summary>
	/// Reads the data of a buffer header tag (vertex, index or texture header): the entry the
	/// header's own Reference field names.
	/// </summary>
	internal byte[] ReadTagData( uint headerHash )
	{
		var (packageId, index) = TigerPackage.SplitTagHash( headerHash );
		if ( !Packages.TryGetValue( packageId, out var package ) || index >= package.Entries.Length ) return null;
		return ReadTag( package.Entries[index].Reference );
	}

	/// <summary>
	/// Like <see cref="ReadTagData"/>, into an array of the shared pool that may be longer than the data. Large arrays are only
	/// cleaned up by the garbage collector's rare full collections, so what reads thousands of them borrows them instead.
	/// Give it back to ArrayPool&lt;byte&gt;.Shared.
	/// </summary>
	internal (byte[] Data, int Length) BorrowTagData( uint headerHash )
	{
		var (packageId, index) = TigerPackage.SplitTagHash( headerHash );
		if ( !Packages.TryGetValue( packageId, out var package ) || index >= package.Entries.Length ) return default;
		(packageId, index) = TigerPackage.SplitTagHash( package.Entries[index].Reference );
		if ( !Packages.TryGetValue( packageId, out package ) || index >= package.Entries.Length ) return default;
		int size = package.Entries[index].FileSize;
		var data = System.Buffers.ArrayPool<byte>.Shared.Rent( size );
		try { package.ReadEntry( index, 0, data.AsSpan( 0, size ) ); }
		catch
		{
			System.Buffers.ArrayPool<byte>.Shared.Return( data );
			throw;
		}
		return (data, size);
	}

	protected override void Shutdown()
	{
		Packages.Clear();
		Hash64.Clear();
		Textures.Clear();
		_blocks.Clear();
		lock ( _materials ) _materials.Clear();
		Images.Clear();
		lock ( _faces ) _faces.Clear();
		lock ( _clips ) _clips.Clear();
		lock ( _rigs ) _rigs.Clear();
		lock ( _strides ) _strides.Clear();
		lock ( _cues ) _cues.Clear();
		lock ( _markers ) _markers.Clear();
		lock ( _prefabs )
		{
			foreach ( var prefab in _prefabs ) Sandbox.Mounting.PrefabBuilder.Destroy( prefab );
			_prefabs.Clear();
		}
		if ( Current == this ) Current = null;
		base.Shutdown();
	}
}

/// <summary>Opens package files through the mount's game filesystem.</summary>
internal sealed class MountPackageSource( BaseFileSystem fs, string folder ) : IPackageSource
{
	public Stream OpenRead( string fileName ) => fs.OpenRead( $"{folder}/{fileName}" );
}
