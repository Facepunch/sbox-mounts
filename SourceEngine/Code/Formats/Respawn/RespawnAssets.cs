using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using Sandbox.Engine.Settings;

namespace Source1;

/// <summary>
/// Materials and textures from Titanfall 2's RPaks. Models and maps name materials; the RPaks hold them by GUID.
/// </summary>
internal sealed partial class RespawnAssets
{
	private readonly record struct MaterialRenderState( bool IsDecal, bool Translucent, bool Additive, bool StraightAlpha, bool AlphaTest, bool DoubleSided );
	private static readonly Lazy<Texture> flatNormal = new( () =>
		Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish() );
	private static readonly ConcurrentDictionary<float, Texture> solids = new();
	private static Texture FlatNormal => flatNormal.Value;

	private static readonly uint Matl = RPakFile.FourCC( "matl" );
	private static readonly uint Txtr = RPakFile.FourCC( "txtr" );
	private static readonly uint Shds = RPakFile.FourCC( "shds" );
	private static readonly string[] MaterialSuffixes = ["_skn", "_fix", "_wld", "_gen", "_rgd"];

	private readonly BaseFileSystem _fileSystem;
	private readonly string _gameDirectory;
	private readonly List<string> _paks = [];
	private readonly string[] _pakFamilies = [];
	private readonly bool[] _persistentPaks = [];
	private readonly Dictionary<ulong, (int Pak, RPakFile.Asset Asset)> _assets = new();
	// Common/UI assets stay strongly cached; map-specific materials and textures use weak references so switching maps frees VRAM.
	private readonly ConcurrentDictionary<string, Material> _commonMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, WeakReference<Material>> _weakMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _effectCards = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _waterMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _vcolaWaterMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _slimeMaterials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Whether a material is an atmosphere effect card: the unlit, distance-faded godrays, dust and haze sheets
	/// (shader sets "uberUnlit...Adf..."). They're left out of maps; they don't hold up outside the game's renderer.
	/// </summary>
	public bool IsEffectCard( Material material )
	{
		if ( material?.Name is not { } name ) return false;
		if ( _effectCards.ContainsKey( name ) ) return true;
		// Variants and copies keep the shader feature but have their own resource name.
		return string.Equals( material.ShaderName, "shaders/source1/r2_model.shader", StringComparison.OrdinalIgnoreCase )
			&& material.GetFeature( "F_R2_HIDDEN" ) != 0;
	}

	/// <summary>Whether a material was routed to the R2 water shader.</summary>
	public bool IsWaterMaterial( Material material ) => material?.Name is { } name && _waterMaterials.ContainsKey( name );

	public bool IsSlimeMaterial( string materialName ) =>
		materialName is not null && _slimeMaterials.ContainsKey( NormalizeName( materialName ) );
	private const long MipCacheBudget = 256L * 1024 * 1024;
	private const int HeadlessMaxTextureDimension = 1024;
	private const int DefaultMaxTextureDimension = 2048;
	private readonly ConcurrentDictionary<TextureKey, ConcurrentDictionary<int, Texture>> _commonTextures = new();
	private readonly ConcurrentDictionary<TextureKey, ConcurrentDictionary<int, WeakReference<Texture>>> _weakTextures = new();
	private readonly ConcurrentDictionary<MissingTextureKey, byte> _missingTextures = new();
	private readonly object _weakTextureCacheLock = new();

	private readonly record struct TextureKey( int Pak, ulong Guid );
	private readonly record struct MissingTextureKey( TextureKey Texture, int MaxDimension );
	// Keeps textures bound to a Material (and copies made from it) alive as long as the Material is reachable.
	private readonly ConditionalWeakTable<Material, Texture[]> _materialTextures = new();
	private readonly ConcurrentDictionary<int, Lazy<PakData>> _extracted = new();
	private string _activeMap;
	private volatile int _preferredPak = -1;
	private volatile int _preferredCommonPak = -1;
	private readonly ConcurrentDictionary<int, WeakReference<PakMips>> _weakMips = new();
	private readonly Dictionary<int, (PakMips Mips, LinkedListNode<int> Node)> _strongMips = [];
	private readonly LinkedList<int> _mipLru = new();
	private long _strongMipBytes;
	private readonly object _loadLock = new();
	private readonly object _mipCacheLock = new();
	private readonly object _timingLock = new();
	/// <summary>Paks decompressed so far and the time it took, for build timings.</summary>
	internal static int PakLoads;
	internal static double PakSeconds;

	private static readonly Regex PakNamePattern = new( @"^(?<family>.+?)(\((?<patch>\d+)\))?\.rpak$", RegexOptions.IgnoreCase );

	public int AssetCount => _assets.Count;
	public IReadOnlyList<string> Paks => _paks;

	// Standalone paths outlive a map. Only publish supported materials from shared packages.
	internal IEnumerable<ulong> MaterialGuids() => _assets.Values.Where( IsSharedMaterial ).Select( entry => entry.Asset.Guid );

	private bool IsSharedMaterial( (int Pak, RPakFile.Asset Asset) entry )
	{
		var (pak, asset) = entry;
		if ( asset.Type != Matl || asset.Version != MaterialVersion || asset.HeaderSize != MaterialHeaderSize || !asset.Header.IsValid )
			return false;

		var family = _pakFamilies[pak];
		return family.Equals( "common", StringComparison.OrdinalIgnoreCase )
			|| family.Equals( "common_mp", StringComparison.OrdinalIgnoreCase )
			|| family.Equals( "common_sp", StringComparison.OrdinalIgnoreCase );
	}

	public RespawnAssets( BaseFileSystem fileSystem, string gameDirectory )
	{
		_fileSystem = fileSystem;
		_gameDirectory = gameDirectory;
		var directory = $"{gameDirectory}/paks/Win64";
		if ( !fileSystem.DirectoryExists( directory ) )
			return;

		// The game loads the newest pak of each family; patched ones rebuild their older pages from the chain below them.
		var families = new Dictionary<string, (int Patch, string Path)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in fileSystem.FindFile( directory, "*.rpak" ) )
		{
			var path = $"{directory}/{name}";
			var match = PakNamePattern.Match( Path.GetFileName( path ) );
			if ( !match.Success )
				continue;
			var patch = match.Groups["patch"].Success ? int.Parse( match.Groups["patch"].Value ) : 0;
			var family = match.Groups["family"].Value;
			if ( !families.TryGetValue( family, out var current ) || current.Patch < patch )
				families[family] = (patch, path);
		}
		var ordered = families
			.OrderBy( f => !f.Key.Equals( "common", StringComparison.OrdinalIgnoreCase ) )
			.ThenBy( f => f.Key.EndsWith( "_loadscreen", StringComparison.OrdinalIgnoreCase ) )
			.ThenBy( f => f.Key, StringComparer.OrdinalIgnoreCase )
			.ToArray();
		_paks.AddRange( ordered.Select( f => f.Value.Path ) );
		_pakFamilies = ordered.Select( f => f.Key ).ToArray();
		_persistentPaks = ordered.Select( f => f.Key.Equals( "common", StringComparison.OrdinalIgnoreCase )
			|| f.Key.StartsWith( "ui", StringComparison.OrdinalIgnoreCase ) ).ToArray();

		var indexed = ReadIndexCache() ?? BuildIndex();
		for ( var i = 0; i < indexed.Length; i++ )
			foreach ( var asset in indexed[i] )
				_assets.TryAdd( asset.Guid, (i, asset) );
	}

	/// <summary>Workers building the RPak index alongside the thread that asked for it.</summary>
	private const int IndexHelpers = 7;

	private RPakFile.Asset[][] BuildIndex()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var indexed = new RPakFile.Asset[_paks.Count][];
		var warnings = new string[_paks.Count];
		int next = -1;
		int workers = Math.Min( _paks.Count, IndexHelpers );
		Exception failure = null;
		using var finished = new SemaphoreSlim( 0 );
		int unfinished = workers;
		void Work()
		{
			for ( int i; (i = Interlocked.Increment( ref next )) < _paks.Count; )
			{
				try
				{
					indexed[i] = new RPakFile( _fileSystem, _paks[i] ).Assets.Where( a => a.Type == Matl || a.Type == Txtr ).ToArray();
				}
				catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
				{
					warnings[i] = $"{_paks[i]}: RPak was not indexed: {e.Message}";
					indexed[i] = [];
				}
				catch ( Exception e )
				{
					Interlocked.CompareExchange( ref failure, e, null );
				}
			}
		}
		void FinishedWork()
		{
			Work();
			if ( Interlocked.Decrement( ref unfinished ) == 0 )
				finished.Release();
		}
		for ( var helper = workers - 1; helper > 0; helper-- )
			_ = GameTask.RunInThreadAsync( FinishedWork );
		if ( workers > 0 )
		{
			FinishedWork();
			finished.Wait();
		}
		if ( failure is not null )
			throw failure;
		foreach ( var warning in warnings )
			if ( warning is not null )
				Log.Warning( warning );
		Log.Info( $"Titanfall 2: indexed {_paks.Count} RPaks in {timer.Elapsed.TotalSeconds:0.0}s" );
		WriteIndexCache( indexed );
		return indexed;
	}

	private const int CacheVersion = 2;
	private const string CacheKey = "source1:r2:rpak-index:v2";

	private (string Path, long Length) Signature( string path ) => (Path.GetFileName( path ), _fileSystem.FileSize( path ));

	private RPakFile.Asset[][] ReadIndexCache()
	{
		try
		{
			if ( !FileSystem.Cache.TryGet( CacheKey, out var bytes ) )
				return null;
			using var stream = new MemoryStream( bytes, writable: false );
			using var reader = new BinaryReader( stream );
			if ( reader.ReadInt32() != CacheVersion || reader.ReadInt32() != _paks.Count )
				return null;
			var indexed = new RPakFile.Asset[_paks.Count][];
			for ( var i = 0; i < _paks.Count; i++ )
			{
				if ( (reader.ReadString(), reader.ReadInt64()) != Signature( _paks[i] ) )
					return null;
				indexed[i] = new RPakFile.Asset[reader.ReadInt32()];
				for ( var j = 0; j < indexed[i].Length; j++ )
					indexed[i][j] = new RPakFile.Asset( reader.ReadUInt64(), reader.ReadUInt32(), reader.ReadInt32(),
						new RPakFile.PagePtr( reader.ReadInt32(), reader.ReadInt32() ), new RPakFile.PagePtr( reader.ReadInt32(), reader.ReadInt32() ),
						reader.ReadInt64(), reader.ReadInt32() );
			}
			Log.Info( $"Titanfall 2: loaded RPak index cache for {_paks.Count} RPaks" );
			return indexed;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or ArgumentOutOfRangeException )
		{
			Log.Trace( $"RPak index cache was not read: {e.Message}" );
			return null;
		}
	}

	private void WriteIndexCache( RPakFile.Asset[][] indexed )
	{
		try
		{
			using var memory = new MemoryStream();
			using ( var writer = new BinaryWriter( memory, System.Text.Encoding.UTF8, leaveOpen: true ) )
			{
				writer.Write( CacheVersion );
				writer.Write( _paks.Count );
				for ( var i = 0; i < _paks.Count; i++ )
				{
					var (name, length) = Signature( _paks[i] );
					writer.Write( name );
					writer.Write( length );
					writer.Write( indexed[i].Length );
					foreach ( var a in indexed[i] )
					{
						writer.Write( a.Guid );
						writer.Write( a.Type );
						writer.Write( a.Version );
						writer.Write( a.Header.Index );
						writer.Write( a.Header.Offset );
						writer.Write( a.Cpu.Index );
						writer.Write( a.Cpu.Offset );
						writer.Write( a.StarpakOffset );
						writer.Write( a.HeaderSize );
					}
				}
			}
			FileSystem.Cache.Set( CacheKey, memory.ToArray() );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"RPak index cache was not written: {e.Message}" );
		}
	}

	/// <summary>
	/// Lightweight material and texture metadata copied from one pak so the decompressed pak (hundreds of MB, and its whole
	/// patch chain for a patched one) can go. Texture permanent mips live in a separate bounded LRU cache and are dropped
	/// once uploaded to the GPU.
	/// </summary>
	private sealed class PakData
	{
		public string[] StarPaks;
		public readonly Dictionary<ulong, RPakFile.Asset> Assets = [];
		public readonly Dictionary<ulong, byte[]> MaterialHeaders = [];
		public readonly Dictionary<ulong, string> MaterialNames = [];
		public readonly Dictionary<ulong, ulong[]> MaterialTextures = [];
		public readonly Dictionary<ulong, byte[]> MaterialConstants = [];
		public readonly Dictionary<ulong, string> MaterialSurfaceProps = [];
		public readonly Dictionary<ulong, string> ShaderSetNames = [];
		public readonly Dictionary<ulong, (byte[] Header, string Name)> Textures = [];
		public readonly Dictionary<string, UiImage> UiImages = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, RuiAsset> Ruis = new( StringComparer.OrdinalIgnoreCase );
		public RuiFont[] Fonts;
	}

	private sealed class PakMips
	{
		public readonly ConcurrentDictionary<ulong, byte[]> ByGuid = new();
		public long Bytes;
	}

	private bool IsPersistentPak( int index ) => _persistentPaks[index];

	private static bool IsPakReadError( Exception e ) => e is IOException or InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or NotSupportedException;

	private int FindPakIndex( string family )
	{
		for ( var i = 0; i < _pakFamilies.Length; i++ )
			if ( _pakFamilies[i].Equals( family, StringComparison.OrdinalIgnoreCase ) )
				return i;
		return -1;
	}

	/// <summary>
	/// Prefers the active map's RPak (and its mode common pak) for non-common assets so loading a map
	/// does not pull in unrelated alphabetically-earlier map RPaks that also contain the same GUID.
	/// </summary>
	internal void SetPreferredMap( string mapName )
	{
		lock ( _loadLock )
		{
			_activeMap = mapName;
			_preferredPak = FindPakIndex( mapName );
			_preferredCommonPak = mapName.StartsWith( "sp_", StringComparison.OrdinalIgnoreCase ) ? FindPakIndex( "common_sp" )
				: mapName.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase ) ? FindPakIndex( "common_mp" )
				: -1;
		}
	}

	internal void ClearPreferredMap( string mapName )
	{
		lock ( _loadLock )
		{
			// Unloading the previous map must not clear the new map's preferences.
			if ( !string.Equals( _activeMap, mapName, StringComparison.OrdinalIgnoreCase ) ) return;
			_activeMap = null;
			_preferredPak = -1;
			_preferredCommonPak = -1;
		}
	}

	private bool TryResolveAsset( ulong guid, out int pakIndex, out RPakFile.Asset asset, bool usePrimary = false )
	{
		if ( !_assets.TryGetValue( guid, out var primary ) )
		{
			pakIndex = -1;
			asset = default;
			return false;
		}
		if ( usePrimary || IsPersistentPak( primary.Pak ) )
		{
			pakIndex = primary.Pak;
			asset = primary.Asset;
			return true;
		}

		var preferredPak = _preferredPak;
		if ( preferredPak >= 0 )
		{
			if ( primary.Pak == preferredPak )
			{
				pakIndex = primary.Pak;
				asset = primary.Asset;
				return true;
			}
			if ( Extract( preferredPak ).Assets.TryGetValue( guid, out var preferredAsset ) )
			{
				pakIndex = preferredPak;
				asset = preferredAsset;
				return true;
			}
		}

		var preferredCommon = _preferredCommonPak;
		if ( preferredCommon >= 0 )
		{
			if ( primary.Pak == preferredCommon )
			{
				pakIndex = primary.Pak;
				asset = primary.Asset;
				return true;
			}
			if ( preferredCommon != preferredPak && Extract( preferredCommon ).Assets.TryGetValue( guid, out var commonAsset ) )
			{
				pakIndex = preferredCommon;
				asset = commonAsset;
				return true;
			}
		}

		pakIndex = primary.Pak;
		asset = primary.Asset;
		return true;
	}

	private const int MaterialHeaderSize = 0xD0;
	private const int MaterialVersion = 12;
	private const int MaterialNameOffset = 0x18;
	private const int MaterialSurfacePropOffset = 0x20;
	/// <summary>The size of the game shaders' CBufUberStatic, the per-material constants.</summary>
	private const int UberStaticSize = 0xE0;

	/// <summary>Primary surfaceprop of a material from its winning RPak, without creating a GPU material.</summary>
	public string GetMaterialSurfaceProp( string name )
	{
		if ( !TryFindMaterial( name, out var guid ) )
			return null;
		return TryResolveAsset( guid, out var pak, out _ ) ? Extract( pak ).MaterialSurfaceProps.GetValueOrDefault( guid ) : null;
	}

	/// <summary>A material's CBufUberStatic bytes, or null.</summary>
	public byte[] GetMaterialConstants( ulong guid ) =>
		TryResolveAsset( guid, out var pak, out _ ) ? Extract( pak ).MaterialConstants?.GetValueOrDefault( guid ) : null;

	/// <summary>
	/// The name of a material's shader set (the material header's pointer at 0x90), e.g. "uberUnlitVcoltVcolaAdfAefAddNoCocNoTsaaSamp2_fix".
	/// Respawn names them after their features, so this is how a material says it's unlit, fades, scrolls or cuts out.
	/// </summary>
	public string GetShaderSetName( ulong material ) =>
		TryResolveAsset( material, out var pak, out _ ) ? GetShaderSetName( material, pak ) : null;

	private string GetShaderSetName( ulong material, int pak )
	{
		// Shader sets aren't indexed: they ship in the material's own pak or in common (the first pak).
		var data = Extract( pak );
		if ( !data.MaterialHeaders.TryGetValue( material, out var header ) )
			return null;
		var set = BinaryPrimitives.ReadUInt64LittleEndian( header.AsSpan( 0x90 ) );
		return data.ShaderSetNames?.GetValueOrDefault( set ) ?? (pak != 0 && _paks.Count > 0 ? Extract( 0 ).ShaderSetNames?.GetValueOrDefault( set ) : null);
	}
	private const int TextureHeaderSize = 56;

	/// <summary>Decompresses a pak once per session and keeps only its material and texture data.</summary>
	private PakData Extract( int index ) => _extracted.GetOrAdd( index, i => new Lazy<PakData>( () => Load( i ) ) ).Value;

	private PakData Load( int index )
	{
		// Serialize RPak decompression so worker threads do not hold multiple patched pak chains on the LOH at once.
		lock ( _loadLock )
		{
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var pak = new RPakFile( _fileSystem, _paks[index] );
			var data = new PakData { StarPaks = pak.StarPaks };
			var pakMips = new PakMips();
			foreach ( var asset in pak.Assets )
			{
				if ( asset.Type == Matl )
				{
					data.Assets.TryAdd( asset.Guid, asset );
					data.MaterialHeaders[asset.Guid] = pak.Read( asset.Header, MaterialHeaderSize ).ToArray();
					if ( IsSharedMaterial( (index, asset) )
						&& pak.TryReadPointer( asset.Header, MaterialNameOffset, out var namePtr )
						&& pak.ReadString( namePtr ) is { Length: > 0 } materialName )
						data.MaterialNames[asset.Guid] = materialName;
					if ( asset.Version == MaterialVersion
						&& pak.TryReadPointer( asset.Header, MaterialSurfacePropOffset, out var surfacePropPtr )
						&& pak.ReadString( surfacePropPtr ) is { Length: > 0 } surfaceProp )
						data.MaterialSurfaceProps[asset.Guid] = surfaceProp;
					// The header points to the texture GUIDs at 0x98 and to a second list at 0xA0 that follows them, which bounds the first.
					var handles = pak.ReadPointer( asset.Header, 0x98 );
					var streaming = pak.ReadPointer( asset.Header, 0xA0 );
					var count = handles.Index == streaming.Index ? (streaming.Offset - handles.Offset) / 8 : 0;
					var guids = new ulong[Math.Max( count, 0 )];
					var bytes = count > 0 ? pak.Read( handles, count * 8 ) : default;
					for ( var i = 0; i < guids.Length; i++ )
						guids[i] = BinaryPrimitives.ReadUInt64LittleEndian( bytes[(i * 8)..] );
					data.MaterialTextures[asset.Guid] = guids;
					// The CPU page starts with a pointer to the material's CBufUberStatic constants, their size and a version.
					if ( asset.Cpu.IsValid )
					{
						var cpu = pak.Read( asset.Cpu, 16 );
						var constants = new RPakFile.PagePtr( BinaryPrimitives.ReadInt32LittleEndian( cpu ), BinaryPrimitives.ReadInt32LittleEndian( cpu[4..] ) );
						var size = BinaryPrimitives.ReadInt32LittleEndian( cpu[8..] );
						if ( constants.IsValid && size is >= UberStaticSize and <= 0x1000 )
							data.MaterialConstants[asset.Guid] = pak.Read( constants, size ).ToArray();
					}
				}
				else if ( asset.Type == Shds )
					data.ShaderSetNames[asset.Guid] = pak.ReadString( pak.ReadPointer( asset.Header, 8 ) ) ?? "";
				else if ( asset.Type == Txtr )
				{
					data.Assets.TryAdd( asset.Guid, asset );
					var header = pak.Read( asset.Header, TextureHeaderSize ).ToArray();
					var name = pak.ReadString( pak.ReadPointer( asset.Header, 8 ) ) ?? "";
					data.Textures[asset.Guid] = (header, name);
					if ( !HasCachedTexture( new TextureKey( index, asset.Guid ) ) && PermanentMipBytes( header ) is var size and > 0 )
					{
						var mips = pak.Read( asset.Cpu, size ).ToArray();
						if ( pakMips.ByGuid.TryAdd( asset.Guid, mips ) )
							pakMips.Bytes += mips.Length;
					}
				}
				else if ( asset.Type == Uimg )
					ReadUiImages( pak, asset, data.UiImages );
				else if ( asset.Type == Ui )
					ReadRui( pak, asset, data.Ruis );
				else if ( asset.Type == FontAsset )
					data.Fonts = ReadFonts( pak, asset );
			}
			StoreMips( index, pakMips );
			lock ( _timingLock )
			{
				PakLoads++;
				PakSeconds += timer.Elapsed.TotalSeconds;
			}
			return data;
		}
	}

	private void StoreMips( int index, PakMips pakMips )
	{
		lock ( _mipCacheLock )
		{
			var existing = _strongMips.TryGetValue( index, out var entry )
				? entry.Mips
				: _weakMips.TryGetValue( index, out var weak ) && weak.TryGetTarget( out var weakMips ) ? weakMips : null;
			if ( existing is not null && !ReferenceEquals( existing, pakMips ) )
			{
				foreach ( var (guid, bytes) in pakMips.ByGuid )
				{
					if ( existing.ByGuid.TryAdd( guid, bytes ) )
						existing.Bytes += bytes.Length;
				}
				pakMips = existing;
			}
			_weakMips[index] = new WeakReference<PakMips>( pakMips );
			if ( _strongMips.Remove( index, out var replaced ) )
			{
				_mipLru.Remove( replaced.Node );
				_strongMipBytes -= replaced.Mips.Bytes;
			}
			if ( pakMips.Bytes <= 0 || pakMips.Bytes > MipCacheBudget )
				return;
			var node = _mipLru.AddFirst( index );
			_strongMips.Add( index, (pakMips, node) );
			_strongMipBytes += pakMips.Bytes;
			while ( _strongMipBytes > MipCacheBudget && _mipLru.Last is { } last )
			{
				_mipLru.RemoveLast();
				if ( _strongMips.Remove( last.Value, out var evicted ) )
					_strongMipBytes -= evicted.Mips.Bytes;
			}
		}
	}

	private bool TryGetCachedMip( int index, ulong guid, out byte[] mips )
	{
		PakMips pakMips = null;
		lock ( _mipCacheLock )
		{
			if ( _strongMips.TryGetValue( index, out var entry ) )
			{
				_mipLru.Remove( entry.Node );
				_mipLru.AddFirst( entry.Node );
				pakMips = entry.Mips;
			}
		}
		if ( pakMips is null && _weakMips.TryGetValue( index, out var weak ) && weak.TryGetTarget( out pakMips ) )
			StoreMips( index, pakMips );

		if ( pakMips is null )
		{
			mips = null;
			return false;
		}
		return pakMips.ByGuid.TryGetValue( guid, out mips );
	}

	private byte[] GetTextureMips( int index, ulong guid )
	{
		if ( TryGetCachedMip( index, guid, out var mips ) )
			return mips;

		lock ( _loadLock )
		{
			if ( TryGetCachedMip( index, guid, out mips ) )
				return mips;

			var timer = System.Diagnostics.Stopwatch.StartNew();
			var pak = new RPakFile( _fileSystem, _paks[index] );
			var pakMips = new PakMips();
			foreach ( var asset in pak.Assets )
			{
				if ( asset.Type != Txtr )
					continue;
				if ( asset.Guid != guid && HasCachedTexture( new TextureKey( index, asset.Guid ) ) )
					continue;
				var header = pak.Read( asset.Header, TextureHeaderSize ).ToArray();
				if ( PermanentMipBytes( header ) is var size and > 0 )
				{
					var bytes = pak.Read( asset.Cpu, size ).ToArray();
					if ( pakMips.ByGuid.TryAdd( asset.Guid, bytes ) )
						pakMips.Bytes += bytes.Length;
				}
			}
			StoreMips( index, pakMips );
			lock ( _timingLock )
			{
				PakLoads++;
				PakSeconds += timer.Elapsed.TotalSeconds;
			}
			return pakMips.ByGuid.GetValueOrDefault( guid );
		}
	}

	private void ReleaseTextureMip( int index, ulong guid )
	{
		lock ( _mipCacheLock )
		{
			PakMips pakMips = null;
			if ( _strongMips.TryGetValue( index, out var entry ) )
				pakMips = entry.Mips;
			if ( pakMips is null && _weakMips.TryGetValue( index, out var weak ) )
				weak.TryGetTarget( out pakMips );
			if ( pakMips is null || !pakMips.ByGuid.TryRemove( guid, out var removed ) )
				return;

			pakMips.Bytes -= removed.Length;
			if ( _strongMips.TryGetValue( index, out entry ) && ReferenceEquals( entry.Mips, pakMips ) )
			{
				_strongMipBytes -= removed.Length;
				if ( pakMips.ByGuid.IsEmpty )
				{
					_mipLru.Remove( entry.Node );
					_strongMips.Remove( index );
				}
			}
		}
	}

	/// <summary>Drops strong references to unused CPU-side permanent texture mips after a map build finishes.</summary>
	internal void ReleaseMipCache()
	{
		lock ( _mipCacheLock )
		{
			_strongMips.Clear();
			_mipLru.Clear();
			_strongMipBytes = 0;
		}
	}

	/// <summary>
	/// Releases transient per-map caches: CPU mip cache, non-persistent (map) extracted RPak metadata, and dead weak entries.
	/// Common and UI RPaks stay extracted across map switches.
	/// </summary>
	internal void ReleaseMapCache()
	{
		ReleaseMipCache();
		foreach ( var index in _extracted.Keys )
		{
			if ( !IsPersistentPak( index ) )
			{
				_extracted.TryRemove( index, out _ );
				_weakMips.TryRemove( index, out _ );
			}
		}
		lock ( _weakTextureCacheLock )
		{
			foreach ( var (key, weakByDimension) in _weakTextures )
			{
				foreach ( var (maxDimension, weak) in weakByDimension )
				{
					if ( !weak.TryGetTarget( out _ ) )
						weakByDimension.TryRemove( new KeyValuePair<int, WeakReference<Texture>>( maxDimension, weak ) );
				}
				if ( weakByDimension.IsEmpty )
					_weakTextures.TryRemove( new KeyValuePair<TextureKey, ConcurrentDictionary<int, WeakReference<Texture>>>( key, weakByDimension ) );
			}
		}
		foreach ( var (name, weak) in _weakMaterials )
		{
			if ( !weak.TryGetTarget( out _ ) )
				_weakMaterials.TryRemove( new KeyValuePair<string, WeakReference<Material>>( name, weak ) );
		}
	}

	/// <summary>How many bytes of a texture's permanent mips its CPU page holds (each mip padded to 16).</summary>
	private static int PermanentMipBytes( byte[] header )
	{
		var layout = TextureLayout.Read( header );
		if ( layout is null )
			return 0;
		var size = 0;
		for ( var mip = layout.Value.Streamed + layout.Value.Optional; mip < layout.Value.Total; mip++ )
			size += (layout.Value.SlicePitch( mip ) + 15) & ~15;
		return size;
	}

	/// <summary>Texture v8 header fields: size, format, and how many mips are permanent, streamed and optional.</summary>
	private readonly record struct TextureLayout( int Width, int Height, int SourceFormat, ImageFormat Format, int BlockBytes, int BlockSize,
		int Permanent, int Streamed, int Optional )
	{
		public int Total => Permanent + Streamed + Optional;

		public int SlicePitch( int mip ) => BlockBytes
			* ((Math.Max( 1, Width >> mip ) + BlockSize - 1) / BlockSize)
			* ((Math.Max( 1, Height >> mip ) + BlockSize - 1) / BlockSize);

		/// <summary>The layout, or null for formats and texture arrays this doesn't support.</summary>
		public static TextureLayout? Read( byte[] header )
		{
			int width = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 0x10 ) );
			int height = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 0x12 ) );
			int sourceFormat = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 0x16 ) );
			var arraySize = Math.Max( 1, (int)header[0x1E] );
			var (format, blockBytes, blockSize) = GetFormat( sourceFormat );
			if ( format == ImageFormat.None || arraySize != 1 || width == 0 || height == 0 )
				return null;
			return new( width, height, sourceFormat, format, blockBytes, blockSize, header[0x21], header[0x22], header[0x1D] );
		}
	}

	/// <summary>Finds the RPak material for a model or map material name ("models/weapons/r101/r101").</summary>
	public bool TryFindMaterial( string name, out ulong guid )
	{
		name = NormalizeName( name );
		foreach ( var suffix in MaterialSuffixes )
		{
			guid = RPakFile.Guid( $"material/{name}{suffix}.rpak" );
			if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Matl )
				return true;
		}
		guid = 0;
		return false;
	}

	internal static string NormalizeName( string name )
	{
		name = name.Replace( '\\', '/' );
		if ( name.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) )
			name = name[10..];
		if ( name.EndsWith( ".vmt", StringComparison.OrdinalIgnoreCase ) )
			name = name[..^4];
		return name;
	}

	private bool TryGetCachedMaterial( string resourceName, out Material material )
	{
		if ( _commonMaterials.TryGetValue( resourceName, out material ) )
			return true;
		if ( _weakMaterials.TryGetValue( resourceName, out var weak ) && weak.TryGetTarget( out material ) )
			return true;
		material = null;
		return false;
	}

	private bool TryGetCachedTexture( TextureKey key, int maxDimension, out Texture texture )
	{
		var common = _commonTextures.GetValueOrDefault( key );
		var weakByDimension = _weakTextures.GetValueOrDefault( key );
		if ( common is not null && common.TryGetValue( maxDimension, out texture ) && texture.IsValid )
			return true;
		if ( weakByDimension is not null )
		{
			lock ( _weakTextureCacheLock )
			{
				if ( weakByDimension.TryGetValue( maxDimension, out var exactWeak ) && exactWeak.TryGetTarget( out texture ) && texture.IsValid )
					return true;
			}
		}
		if ( common is not null )
		{
			foreach ( var (cap, candidate) in common )
			{
				if ( cap >= maxDimension && candidate.IsValid )
				{
					texture = candidate;
					return true;
				}
			}
		}
		if ( weakByDimension is not null )
		{
			lock ( _weakTextureCacheLock )
			{
				foreach ( var (cap, weak) in weakByDimension )
				{
					if ( cap >= maxDimension && weak.TryGetTarget( out texture ) && texture.IsValid )
						return true;
				}
			}
		}
		texture = null;
		return false;
	}

	// True only when the texture is cached at full resolution, so Load and GetTextureMips keep permanent mips otherwise.
	private bool HasCachedTexture( TextureKey key )
	{
		var fullCap = MaxTextureDimension();
		if ( _commonTextures.TryGetValue( key, out var common ) )
		{
			foreach ( var (cap, texture) in common )
				if ( cap >= fullCap && texture.IsValid )
					return true;
		}
		if ( _weakTextures.TryGetValue( key, out var weakByDimension ) )
		{
			lock ( _weakTextureCacheLock )
			{
				foreach ( var (cap, weak) in weakByDimension )
					if ( cap >= fullCap && weak.TryGetTarget( out var texture ) && texture.IsValid )
						return true;
			}
		}
		return false;
	}

	private void TrackMaterialTextures( Material material, Texture[] textures )
	{
		if ( material is not null && textures is { Length: > 0 } )
			_materialTextures.AddOrUpdate( material, textures );
	}

	/// <summary>A plain surface of one grey level, for a material the paks don't have.</summary>
	public Material SolidMaterial( string resourceName, float level, float gloss = 0.3f ) => _commonMaterials.GetOrAdd( resourceName, _ =>
	{
		var material = Material.Create( resourceName, "shaders/source1/r2_model.shader", anonymous: false );
		material.Set( "g_tColor", SolidTexture( level ) );
		material.Set( "g_tNormal", FlatNormal );
		material.Set( "g_tGloss", SolidTexture( gloss ) );
		material.Set( "g_tSpecular", SolidTexture( 0.04f ) );
		material.Set( "g_tEmissive", Texture.Black );
		material.Set( "g_tLayerBlend", Texture.Black );
		material.Set( "g_tColor2", Texture.White );
		material.Set( "g_tNormal2", FlatNormal );
		material.Set( "g_tGloss2", SolidTexture( gloss ) );
		material.Set( "g_tSpecular2", SolidTexture( 0.04f ) );
		foreach ( var attribute in new[] { "g_tOcclusion", "g_tCavity", "g_tOpacity", "g_tEmissiveMultiply" } )
			material.Set( attribute, Texture.White );
		return material;
	} );

	public Material LoadMaterial( string name, string resourceName )
	{
		if ( TryGetCachedMaterial( resourceName, out var cached ) )
			return cached;
		if ( !TryFindMaterial( name, out var guid ) || !TryResolveAsset( guid, out var pakIndex, out _ ) )
			return null;
		var material = CreateMaterial( guid, name, resourceName, pakIndex, usePrimary: false );
		if ( IsPersistentPak( pakIndex ) )
			return _commonMaterials.GetOrAdd( resourceName, material );
		_weakMaterials[resourceName] = new WeakReference<Material>( material );
		return material;
	}

	internal Material LoadMaterial( ulong guid, string resourceName )
	{
		try
		{
			if ( !_assets.TryGetValue( guid, out var entry ) || !IsSharedMaterial( entry ) )
				throw new InvalidDataException( "Not a supported shared material." );
			if ( !Extract( entry.Pak ).MaterialNames.TryGetValue( guid, out var name ) || string.IsNullOrWhiteSpace( name ) )
				throw new InvalidDataException( $"{_paks[entry.Pak]}: missing material name." );

			// The loader owns the cache. Never look up a same-name variant or use the current map's overrides.
			return CreateMaterial( guid, name, resourceName, entry.Pak, usePrimary: true );
		}
		catch ( Exception e ) when ( IsPakReadError( e ) )
		{
			Log.Warning( $"Titanfall 2: cannot load RPak material {guid:x16}: {e.Message}" );
			return null;
		}
	}

	/// <summary>
	/// Creates a per-map copy of an RPak material without caching the copy in <see cref="RespawnAssets"/>.
	/// Callers own the returned copy and should release it via <see cref="Material.ReleaseCopy"/> when unloading.
	/// </summary>
	public Material CreateMaterialCopy( string name, string baseResourceName, string copyResourceName )
	{
		var baseMaterial = LoadMaterial( name, baseResourceName );
		if ( baseMaterial is null )
			return null;
		var copy = baseMaterial.CreateCopy( copyResourceName );
		if ( baseMaterial.Flags.IsTranslucent )
		{
			copy.Attributes.Set( "translucent", 1 );
			copy.Attributes.Set( "DoNotCastShadows", 1 );
		}
		if ( IsWaterMaterial( baseMaterial ) )
			copy.Attributes.Set( "bWantsFBCopyTexture", 1 );
		if ( _materialTextures.TryGetValue( baseMaterial, out var textures ) )
			TrackMaterialTextures( copy, textures );
		return copy;
	}

	/// <summary>Loads a variant of an RPak material enabled to read embedded MDL53 VVC vertex colours (COLOR0).</summary>
	public Material LoadVertexColorMaterial( string name, string baseResourceName )
	{
		var baseMaterial = LoadMaterial( name, baseResourceName );
		if ( baseMaterial is null )
			return null;
		var isWater = IsWaterMaterial( baseMaterial );
		var needsWaterAlpha = isWater && _vcolaWaterMaterials.ContainsKey( baseMaterial.Name );
		var isR2Surface = string.Equals( baseMaterial.ShaderName, "shaders/source1/r2_model.shader", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( baseMaterial.ShaderName, "shaders/source1/r2_decal.shader", StringComparison.OrdinalIgnoreCase );
		if ( !needsWaterAlpha && !isR2Surface )
			return baseMaterial;
		var vcolResourceName = $"source1/r2/materials/vcol/{NormalizeName( name )}.vmat";
		if ( TryGetCachedMaterial( vcolResourceName, out var cached ) )
			return cached;
		var copy = CreateMaterialCopy( name, baseResourceName, vcolResourceName );
		if ( copy is null )
			return baseMaterial;
		if ( isWater )
		{
			_waterMaterials[copy.Name] = true;
			copy.SetFeature( "F_R2_VERTEX_ALPHA", 1 );
		}
		else
		{
			copy.SetFeature( "F_R2_VERTEX_COLOR", 1 );
		}
		if ( TryFindMaterial( name, out var guid ) && TryResolveAsset( guid, out var pakIndex, out _ ) && IsPersistentPak( pakIndex ) )
			return _commonMaterials.GetOrAdd( vcolResourceName, copy );
		_weakMaterials[vcolResourceName] = new WeakReference<Material>( copy );
		return copy;
	}

	/// <summary>Decompresses the paks a material and its textures are in, about a second each, so creating it later doesn't.</summary>
	public void Warm( string name )
	{
		if ( TryFindMaterial( name, out var guid ) && TryResolveAsset( guid, out var pak, out _ ) )
			GetMaterialTextureSlots( guid, pak, usePrimary: false );
	}

	/// <summary>Texture GUIDs bound by a material, with the texture names that identify their slots.</summary>
	public IReadOnlyList<(ulong Guid, string Name)> GetMaterialTextures( ulong guid ) =>
		TryResolveAsset( guid, out var pak, out _ )
			? GetMaterialTextureSlots( guid, pak, usePrimary: false ).Textures.Select( t => (t.Key.Guid, t.Name) ).ToList() : [];

	private const int NormalSlot = 1;
	private const int GlossSlot = 2;
	private const int SpecularSlot = 3;
	private const int EmissiveSlot = 4;
	private const int OpacitySlot = 13;
	private const int EmissiveMultiplySlot = 17;
	private const int LayerBlendSlot = 22;
	private const int Albedo2Slot = 23;
	private const int Normal2Slot = 24;
	private const int Gloss2Slot = 25;
	private const int Specular2Slot = 26;
	private static readonly Regex UvChannelPattern = new( @"UV[1-4](?<channels>[0-3]+)(?=Samp|_)", RegexOptions.CultureInvariant );

	private readonly record struct TextureSlot( int HandleIndex, TextureKey Key, string Name );

	private (List<int> RawHandles, List<TextureSlot> Textures) GetMaterialTextureSlots( ulong guid, int materialPak, bool usePrimary )
	{
		var rawHandles = new List<int>();
		var textures = new List<TextureSlot>();
		var handles = Extract( materialPak ).MaterialTextures.GetValueOrDefault( guid ) ?? [];
		for ( var handleIndex = 0; handleIndex < handles.Length; handleIndex++ )
		{
			var texture = handles[handleIndex];
			if ( texture == 0 )
				continue;
			rawHandles.Add( handleIndex );
			if ( TryResolveAsset( texture, out var texPak, out var texAsset, usePrimary ) && texAsset.Type == Txtr
				&& Extract( texPak ).Textures.TryGetValue( texture, out var data ) )
				textures.Add( new TextureSlot( handleIndex, new TextureKey( texPak, texture ), data.Name ) );
		}
		return (rawHandles, textures);
	}

	private static readonly (string Suffix, string Attribute)[] Slots =
	[
		("_col", "g_tColor"), ("_nml", "g_tNormal"), ("_gls", "g_tGloss"), ("_exp", "g_tGloss"), ("_spc", "g_tSpecular"),
		("_ao", "g_tOcclusion"), ("_cav", "g_tCavity"), ("_ilm", "g_tEmissive"), ("_opa", "g_tOpacity"),
	];

	private static bool IsWaterNormalTexture( string name ) =>
		name.EndsWith( "_nml", StringComparison.OrdinalIgnoreCase )
		|| name.EndsWith( "_nrm", StringComparison.OrdinalIgnoreCase )
		|| name.EndsWith( "_nor", StringComparison.OrdinalIgnoreCase )
		|| name.EndsWith( "_normal", StringComparison.OrdinalIgnoreCase );

	private static bool IsWaterAuxiliaryTexture( string name ) =>
		IsWaterNormalTexture( name )
		|| Slots.Any( slot => name.EndsWith( slot.Suffix, StringComparison.OrdinalIgnoreCase ) )
		|| name.EndsWith( "_dist", StringComparison.OrdinalIgnoreCase );

	private static readonly string[] LiquidNameTokens = ["water", "puddle", "sludge", "pool", "river", "ocean", "canal", "stream"];

	private static HashSet<string> ParseShaderFeatures( string shaderSetName ) => shaderSetName is null
		? []
		: Regex.Matches( shaderSetName.Split( '_' )[0], "[A-Z][a-z0-9]*" ).Select( m => m.Value ).ToHashSet();

	private static bool IsLiquidWaterMaterial( string name, string surfaceProp, HashSet<string> features, bool additive, bool alphaTest, bool hasOpacity )
	{
		if ( surfaceProp is null || !(surfaceProp.Equals( "water", StringComparison.OrdinalIgnoreCase ) || surfaceProp.Equals( "slime", StringComparison.OrdinalIgnoreCase )) )
			return false;
		if ( additive || alphaTest || hasOpacity )
			return false;
		if ( features.Contains( "Unlit" ) || features.Contains( "Cut" ) || features.Contains( "Lyr" ) || features.Contains( "Lyrtrans" ) )
			return false;
		var normalized = NormalizeName( name );
		if ( normalized.StartsWith( "world/decal/", StringComparison.OrdinalIgnoreCase ) )
			return false;
		// Allow Opam only for flat lake water like mp_thaw's homestead_test_water_01 (which lacks _opa/Cut).
		if ( features.Contains( "Opam" ) && !normalized.EndsWith( "homestead_test_water_01", StringComparison.OrdinalIgnoreCase ) )
			return false;
		return LiquidNameTokens.Any( token => normalized.Contains( token, StringComparison.OrdinalIgnoreCase ) );
	}

	private Material CreateMaterial( ulong guid, string name, string resourceName, int pak, bool usePrimary )
	{
		var data = Extract( pak );
		var constants = data.MaterialConstants.GetValueOrDefault( guid );
		var shaderSetName = GetShaderSetName( guid, pak );
		var features = ParseShaderFeatures( shaderSetName );
		var (rawHandles, textures) = GetMaterialTextureSlots( guid, pak, usePrimary );
		var hasOpacityTexture = textures.Any( t => t.Name.EndsWith( "_opa", StringComparison.OrdinalIgnoreCase ) );
		var hasRenderState = TryReadRenderState( data.MaterialHeaders.GetValueOrDefault( guid ), features, out var renderState );
		if ( hasRenderState )
		{
			var surfaceProp = data.MaterialSurfaceProps.GetValueOrDefault( guid );
			if ( !usePrimary && string.Equals( surfaceProp, "slime", StringComparison.OrdinalIgnoreCase ) )
				_slimeMaterials[NormalizeName( name )] = true;
			if ( !renderState.IsDecal && IsLiquidWaterMaterial( name, surfaceProp, features, renderState.Additive, renderState.AlphaTest, hasOpacityTexture ) )
				return CreateWaterMaterial( constants, name, surfaceProp, resourceName, textures, features, renderState.Translucent, renderState.DoubleSided );
		}

		var isEffectCard = features.Contains( "Unlit" ) && features.Contains( "Adf" );
		var isDecal = hasRenderState && renderState.IsDecal && !isEffectCard;
		var shaderPath = isDecal ? "shaders/source1/r2_decal.shader" : "shaders/source1/r2_model.shader";
		var material = Material.Create( resourceName, shaderPath, anonymous: false );

		var boundSlots = new Dictionary<string, int>();
		var boundTextures = new List<Texture>();
		var hasEmul = features.Contains( "Emul" );
		var hasEmit = features.Contains( "Emit" );
		var isLayered = !isDecal && features.Contains( "Lyr" );
		var isLayeredOpacity = features.Contains( "Lyrtrans" );
		bool HasBaseSuffix( string suffix ) => textures.Any( t =>
			t.HandleIndex <= OpacitySlot
			&& !(t.HandleIndex == EmissiveSlot && hasEmit)
			&& t.Name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) );
		foreach ( var (index, (handleIndex, texture, textureName)) in textures.Index() )
		{
			string attribute = null;
			if ( handleIndex == EmissiveMultiplySlot && hasEmul )
				attribute = "g_tEmissiveMultiply";
			else if ( handleIndex == LayerBlendSlot && (isLayered || isLayeredOpacity) )
				attribute = "g_tLayerBlend";
			else if ( isLayered && handleIndex == Albedo2Slot )
				attribute = "g_tColor2";
			else if ( isLayered && handleIndex == Normal2Slot )
				attribute = "g_tNormal2";
			else if ( isLayered && handleIndex == Gloss2Slot )
				attribute = "g_tGloss2";
			else if ( isLayered && handleIndex == Specular2Slot )
				attribute = "g_tSpecular2";
			else if ( handleIndex == EmissiveSlot && hasEmit )
				attribute = "g_tEmissive";
			else if ( handleIndex <= OpacitySlot && Slots.FirstOrDefault( s => textureName.EndsWith( s.Suffix, StringComparison.OrdinalIgnoreCase ) ).Attribute is { } matched )
				attribute = matched;
			else if ( handleIndex == NormalSlot && !HasBaseSuffix( "_nml" ) )
				attribute = "g_tNormal";
			else if ( handleIndex == GlossSlot && textureName.Contains( "_gls", StringComparison.OrdinalIgnoreCase ) && !HasBaseSuffix( "_gls" ) )
				attribute = "g_tGloss";
			else if ( handleIndex == SpecularSlot && textureName.Contains( "_spc", StringComparison.OrdinalIgnoreCase ) && !HasBaseSuffix( "_spc" ) )
				attribute = "g_tSpecular";
			else if ( handleIndex == OpacitySlot && (textureName.EndsWith( "_msk", StringComparison.OrdinalIgnoreCase ) || !HasBaseSuffix( "_opa" )) )
				attribute = "g_tOpacity";
			// The first handle is the albedo even when its name lacks "_col" (e.g. foliage "..._mip0").
			else if ( index == 0 && handleIndex <= OpacitySlot && !HasBaseSuffix( "_col" ) )
				attribute = "g_tColor";
			if ( attribute is null || boundSlots.ContainsKey( attribute ) )
				continue;
			if ( LoadTexture( texture, MaxTextureDimensionForSlot( attribute ) ) is not { } loaded )
				continue;
			if ( !material.Set( attribute, loaded ) )
			{
				Log.Warning( $"{resourceName}: could not bind texture {texture.Guid:x16} to {attribute}." );
				continue;
			}
			boundSlots.Add( attribute, handleIndex );
			boundTextures.Add( loaded );
		}

		var standardSurface = hasRenderState && !string.IsNullOrEmpty( shaderSetName ) && !isDecal && !isLayered && !isLayeredOpacity
			&& !features.Contains( "Unlit" ) && !name.Contains( "_screen_bg", StringComparison.OrdinalIgnoreCase );
		if ( standardSurface )
			SetMaterialInfo( material, boundSlots );

		if ( !boundSlots.ContainsKey( "g_tNormal" ) )
			material.Set( "g_tNormal", FlatNormal );
		if ( !isDecal && !boundSlots.ContainsKey( "g_tNormal2" ) )
			material.Set( "g_tNormal2", FlatNormal );
		foreach ( var (attribute, value) in new[] { ("g_tGloss", 0.3f), ("g_tSpecular", 0.04f), ("g_tEmissive", 0f), ("g_tLayerBlend", 0f) } )
			if ( !boundSlots.ContainsKey( attribute ) )
				material.Set( attribute, value == 0 ? Texture.Black : SolidTexture( value ) );
		if ( !isDecal )
		{
			foreach ( var (attribute, value) in new[] { ("g_tGloss2", 0.3f), ("g_tSpecular2", 0.04f) } )
				if ( !boundSlots.ContainsKey( attribute ) )
					material.Set( attribute, SolidTexture( value ) );
			if ( !boundSlots.ContainsKey( "g_tColor2" ) )
				material.Set( "g_tColor2", Texture.White );
		}
		foreach ( var attribute in new[] { "g_tColor", "g_tOcclusion", "g_tCavity", "g_tOpacity", "g_tEmissiveMultiply" } )
			if ( !boundSlots.ContainsKey( attribute ) )
				material.Set( attribute, Texture.White );
		if ( boundSlots.ContainsKey( "g_tEmissiveMultiply" ) )
			material.Set( "g_flR2EmissiveMultiply", 1f );
		var hasBoundOpacity = boundSlots.ContainsKey( "g_tOpacity" );
		material.Set( "g_flR2HasNormal", boundSlots.ContainsKey( "g_tNormal" ) ? 1f : 0f );
		material.Set( "g_flR2HasGloss", boundSlots.ContainsKey( "g_tGloss" ) ? 1f : 0f );
		material.Set( "g_flR2HasSpecular", boundSlots.ContainsKey( "g_tSpecular" ) ? 1f : 0f );
		material.Set( "g_flR2HasOpacity", hasBoundOpacity ? 1f : 0f );
		material.Set( "g_flR2HasEmissive", boundSlots.ContainsKey( "g_tEmissive" ) ? 1f : 0f );
		material.Set( "g_flR2HasOcclusion", boundSlots.ContainsKey( "g_tOcclusion" ) ? 1f : 0f );
		material.Set( "g_flR2HasCavity", boundSlots.ContainsKey( "g_tCavity" ) ? 1f : 0f );
		material.Set( "g_flR2HasUvTransform", 0f );
		TrackMaterialTextures( material, boundTextures.ToArray() );
		var hasLayerMask = isLayeredOpacity && boundSlots.ContainsKey( "g_tLayerBlend" );
		var hasVertexAlpha = features.Contains( "Vcola" );
		var useCoverageBlend = isDecal && (renderState.StraightAlpha || hasVertexAlpha || hasLayerMask || hasBoundOpacity);

		// Color-alpha decals fade highlights too, except vertex-faded stencils.
		var usesColorMask = !hasLayerMask && !hasBoundOpacity && boundSlots.ContainsKey( "g_tColor" );
		if ( isDecal && usesColorMask )
			useCoverageBlend = !hasVertexAlpha;

		ApplyRenderState( material, hasRenderState, renderState, hasBoundOpacity, useCoverageBlend );
		ApplyShaderFeatures( material, constants, shaderSetName, features, rawHandles, boundSlots );
		return material;
	}

	// g_vR2MaterialInfo: x = version (zero means unknown), y = real bindings before defaults, in this bit order.
	private static readonly string[] MaterialInputsV1 =
	[
		"g_tColor", "g_tNormal", "g_tGloss", "g_tSpecular", "g_tEmissive", "g_tOcclusion", "g_tCavity", "g_tOpacity"
	];

	private static void SetMaterialInfo( Material material, Dictionary<string, int> boundSlots )
	{
		var mask = 0;
		for ( var i = 0; i < MaterialInputsV1.Length; i++ )
			if ( boundSlots.ContainsKey( MaterialInputsV1[i] ) ) mask |= 1 << i;
		if ( !material.Set( "g_vR2MaterialInfo", new Vector4( 1, mask, 0, 0 ) ) )
			Log.Warning( $"{material.Name}: could not record RPak texture bindings." );
	}

	private Material CreateWaterMaterial( byte[] constants, string name, string surfaceProp, string resourceName,
		IReadOnlyList<TextureSlot> textures, HashSet<string> features, bool translucent, bool doubleSided )
	{
		var normalized = NormalizeName( name );
		var material = Material.Create( resourceName, "shaders/source1/r2_water.shader", anonymous: false );
		_waterMaterials[material.Name] = true;
		if ( features.Contains( "Vcola" ) )
			_vcolaWaterMaterials[material.Name] = true;
		// Borealis does not auto-populate runtime material flags from standalone shader attributes;
		// set them before Model.Builder bakes mesh/SceneObject render pass flags.
		material.Attributes.Set( "translucent", 1 );
		material.Attributes.Set( "bWantsFBCopyTexture", 1 );
		material.SetFeature( "F_RENDER_BACKFACES", doubleSided ? 1 : 0 );
		// Base material defaults F_R2_VERTEX_ALPHA=0; models with embedded VVC enable it on their vcol variant.
		material.SetFeature( "F_R2_VERTEX_ALPHA", 0 );

		Texture tintTexture = null;
		Texture normal1 = null;
		Texture normal2 = null;
		foreach ( var (handleIndex, texture, textureName) in textures )
		{
			if ( tintTexture is null && (textureName.EndsWith( "_col", StringComparison.OrdinalIgnoreCase )
				|| (handleIndex == 0 && !textures.Any( t => t.Name.EndsWith( "_col", StringComparison.OrdinalIgnoreCase ) )
					&& !IsWaterAuxiliaryTexture( textureName ))) )
			{
				tintTexture = LoadTexture( texture, MaxTextureDimension() );
			}
			else if ( IsWaterNormalTexture( textureName ) )
			{
				if ( normal1 is null )
					normal1 = LoadTexture( texture, MaxTextureDimension() );
				else if ( normal2 is null )
					normal2 = LoadTexture( texture, MaxTextureDimension() );
			}
		}

		material.Set( "g_tNormal", normal1 ?? FlatNormal );
		if ( normal1 is not null )
		{
			material.Set( "g_tNormal2", normal2 ?? normal1 );
			material.Set( "g_flR2HasNormal2", 1f );
		}

		if ( tintTexture is not null )
		{
			material.Set( "g_tColor", tintTexture );
			material.Set( "g_flR2HasColor", 1f );
		}
		var waterTextures = new List<Texture>( 3 );
		if ( tintTexture is not null ) waterTextures.Add( tintTexture );
		if ( normal1 is not null ) waterTextures.Add( normal1 );
		if ( normal2 is not null ) waterTextures.Add( normal2 );
		TrackMaterialTextures( material, waterTextures.ToArray() );

		float F( int offset ) => BinaryPrimitives.ReadSingleLittleEndian( constants.AsSpan( offset ) );

		var refractTint = Vector3.One;
		var alpha = 1f;
		var scroll1 = Vector2.Zero;
		var scroll2 = Vector2.Zero;
		if ( constants is not null )
		{
			var r = F( 96 );
			var g = F( 100 );
			var b = F( 104 );
			if ( r > 0f || g > 0f || b > 0f )
				refractTint = new Vector3( Math.Clamp( r, 0f, 1f ), Math.Clamp( g, 0f, 1f ), Math.Clamp( b, 0f, 1f ) );
			if ( translucent && F( 108 ) is > 0f and < 1f )
				alpha = Math.Clamp( F( 108 ), 0.35f, 1f );

			if ( features.Any( f => f.StartsWith( "Uv1", StringComparison.Ordinal ) ) )
			{
				var sx = F( 0 );
				var sy = F( 4 );
				var tx = F( 8 );
				var ty = F( 12 );
				if ( sx * sx + sy * sy > 1e-6f && tx * tx + ty * ty > 1e-6f )
				{
					material.Set( "g_vR2NormalTransformU", new Vector3( sx, sy, 0 ) );
					material.Set( "g_vR2NormalTransformV", new Vector3( tx, ty, 0 ) );
				}
			}
			if ( features.Any( f => f.StartsWith( "Uv1", StringComparison.Ordinal ) && f.Contains( 'a' ) ) )
				scroll1 = new Vector2( F( 16 ), F( 20 ) );
			if ( features.Any( f => f.StartsWith( "Uv2", StringComparison.Ordinal ) && f.Contains( 'a' ) ) )
				scroll2 = new Vector2( F( 40 ), F( 44 ) );
		}

		if ( !name.Contains( "frozen", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( scroll1 == Vector2.Zero && scroll2 == Vector2.Zero )
			{
				scroll1 = new Vector2( 0.02f, 0.01f );
				scroll2 = new Vector2( -0.015f, 0.02f );
			}
			else if ( scroll1 == Vector2.Zero )
				scroll1 = scroll2 * 0.5f;
			else if ( scroll2 == Vector2.Zero || scroll2 == scroll1 )
				scroll2 = new Vector2( scroll1.x * 0.7f - scroll1.y * 0.3f, scroll1.y * 0.7f + scroll1.x * 0.3f );
		}

		var isSlimeOrRed = string.Equals( surfaceProp, "slime", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "red_water", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "stream_red", StringComparison.OrdinalIgnoreCase );
		var isDirty = normalized.Contains( "dirty", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "waterpool", StringComparison.OrdinalIgnoreCase );
		var isFrozenOrCard = normalized.Contains( "frozen", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "puddle", StringComparison.OrdinalIgnoreCase )
			|| (normalized.Contains( "waterfall", StringComparison.OrdinalIgnoreCase ) && !normalized.Contains( "waterfall_stream", StringComparison.OrdinalIgnoreCase ));

		var absorption = isFrozenOrCard ? 0f : isSlimeOrRed ? 0.045f : isDirty ? 0.032f : 0.022f;
		var waterColor = isSlimeOrRed
			? new Vector3( 0.16f, 0.035f, 0.02f )
			: isDirty
				? new Vector3( 0.025f, 0.055f, 0.045f )
				: new Vector3( 0.025f, 0.068f, 0.075f );

		material.Set( "g_vR2NormalLayerScroll", new Vector4( scroll1.x, scroll1.y, scroll2.x, scroll2.y ) );
		material.Set( "g_vR2RefractTint", refractTint );
		material.Set( "g_vR2WaterColor", waterColor );
		material.Set( "g_flR2WaterAbsorption", absorption );
		material.Set( "g_flR2Alpha", alpha );
		material.Set( "g_flR2RefractAmount", isFrozenOrCard ? 0.04f : 0.03f );
		material.Set( "g_flR2ReflectAmount", 0.92f );
		material.Set( "g_vR2ReflectTint", Vector3.One );
		return material;
	}

	/// <summary>
	/// What the material's shader set does with its CBufUberStatic (see r2_model.shader), going by the feature names Respawn
	/// builds shader set names from: Unlit, Adf (alpha distance fade), Aef (alpha edge fade), Emit, Emul (emissive multiply),
	/// Opam (opacity multiply), Cut (alpha test), Lyr / Lyrtrans (vertex-alpha + blend mask), Vcolt / Vcola (vertex colour
	/// tint / alpha), Uv1..3... (UV transforms, "a" when translation scrolls with time), and UV&lt;n&gt;&lt;digits&gt;
	/// (per-texture UV channel selectors in register order, with Emul's t17 immediately after t4).
	/// </summary>
	private void ApplyShaderFeatures( Material material, byte[] constants, string name, HashSet<string> features, List<int> rawHandles, Dictionary<string, int> boundSlots )
	{
		if ( name is null || constants is null )
			return;
		float F( int offset ) => BinaryPrimitives.ReadSingleLittleEndian( constants.AsSpan( offset ) );

		// Unlit + Adf shader sets are atmosphere effect cards (godrays, dust, haze); hide them.
		if ( features.Contains( "Unlit" ) && features.Contains( "Adf" ) )
		{
			_effectCards[material.Name] = true;
			material.SetFeature( "F_TRANSLUCENT", 0 );
			material.SetFeature( "F_ADDITIVE", 0 );
			material.SetFeature( "F_ALPHA_TEST", 0 );
			material.SetFeature( "F_R2_HIDDEN", 1 );
			material.Attributes.Set( "translucent", 1 );
			material.Attributes.Set( "DoNotCastShadows", 1 );
		}

		material.Set( "g_vR2AlbedoTint", new Vector4( F( 96 ), F( 100 ), F( 104 ), F( 108 ) ) );
		if ( features.Contains( "Unlit" ) )
			material.Set( "g_flR2Unlit", 1f );
		if ( features.Contains( "Emit" ) )
			material.Set( "g_vR2EmissiveTint", new Vector4( F( 160 ), F( 164 ), F( 168 ), F( 128 ) > 0f ? 1f : 0f ) );
		if ( features.Contains( "Aef" ) )
			material.Set( "g_vR2AlphaEdgeFade", new Vector4( F( 116 ), F( 120 ), F( 124 ), 1f ) );
		if ( features.Contains( "Adf" ) )
			material.Set( "g_vR2AlphaDistanceFade", new Vector3( F( 144 ), F( 148 ), 1f ) );
		if ( features.Contains( "Opam" ) )
			material.Set( "g_flUseColorAlpha", 1f );
		if ( features.Contains( "Cut" ) )
		{
			var alphaReference = F( 152 );
			if ( alphaReference > 0f && alphaReference <= 1f )
				material.Set( "g_flR2AlphaReference", alphaReference );
		}
		if ( features.Contains( "Lyr" ) && boundSlots.ContainsKey( "g_tColor2" ) )
		{
			material.Set( "g_flR2Layered", 1f );
			material.Set( "g_flR2LayerBlendRamp", MathF.Max( F( 92 ), 0f ) );
		}
		if ( features.Contains( "Lyrtrans" ) && boundSlots.ContainsKey( "g_tLayerBlend" ) )
		{
			material.Set( "g_flR2LayeredOpacity", 1f );
			material.Set( "g_flR2LayerBlendRamp", MathF.Max( F( 92 ), 0f ) );
		}
		if ( features.Contains( "Vcolt" ) )
			material.Set( "g_flR2VertexTint", 1f );
		if ( features.Contains( "Vcola" ) )
			material.Set( "g_flR2VertexAlpha", 1f );

		ApplyUvTransform( "Uv1", 0, "g_vR2UvRotScale", "g_vR2UvTranslate" );
		ApplyUvTransform( "Uv2", 24, "g_vR2Uv2RotScale", "g_vR2Uv2Translate" );
		ApplyUvTransform( "Uv3", 48, "g_vR2Uv3RotScale", "g_vR2Uv3Translate" );
		ApplyUvChannels( material, name, rawHandles, boundSlots );

		void ApplyUvTransform( string prefix, int offset, string rotScaleAttr, string translateAttr )
		{
			var hasPrefix = features.Any( f => f.StartsWith( prefix ) );
			var rotScale = new Vector4( F( offset ), F( offset + 4 ), F( offset + 8 ), F( offset + 12 ) );
			var tx = F( offset + 16 );
			var ty = F( offset + 20 );
			if ( !IsValidUvValue( rotScale.x ) || !IsValidUvValue( rotScale.y )
				|| !IsValidUvValue( rotScale.z ) || !IsValidUvValue( rotScale.w )
				|| !IsValidUvValue( tx ) || !IsValidUvValue( ty ) )
				return;

			var isIdentity = rotScale == new Vector4( 1f, 0f, 0f, 1f ) && tx == 0f && ty == 0f;
			if ( !hasPrefix && isIdentity )
				return;

			var animated = features.Any( f => f.StartsWith( prefix ) && f.Contains( 'a' ) );
			material.Set( "g_flR2HasUvTransform", 1f );
			material.Set( rotScaleAttr, rotScale );
			material.Set( translateAttr, new Vector3( tx, ty, animated ? 1 : 0 ) );

			static bool IsValidUvValue( float v ) => float.IsFinite( v ) && MathF.Abs( v ) <= 1_000_000f;
		}
	}

	private static void ApplyUvChannels( Material material, string shaderSetName, List<int> rawHandles, Dictionary<string, int> boundSlots )
	{
		var match = UvChannelPattern.Match( shaderSetName );
		if ( !match.Success )
			return;
		var channels = match.Groups["channels"].Value;
		if ( channels.Length != rawHandles.Count )
			return;

		material.Set( "g_vR2SurfaceUvChannels", new Vector4(
			ChannelOf( "g_tColor" ), ChannelOf( "g_tNormal" ), ChannelOf( "g_tGloss" ), ChannelOf( "g_tSpecular" ) ) );
		material.Set( "g_vR2AuxUvChannels", new Vector4(
			ChannelOf( "g_tOcclusion" ), ChannelOf( "g_tCavity" ), ChannelOf( "g_tEmissive" ), ChannelOf( "g_tOpacity" ) ) );
		material.Set( "g_flR2EmissiveMultiplyUvChannel", ChannelOf( "g_tEmissiveMultiply" ) );

		// Emul (t17) sits immediately after _ilm (t4) in the shader set's UV selector order.
		static int ChannelOrder( int handleIndex ) => handleIndex == EmissiveMultiplySlot ? 9 : handleIndex * 2;
		float ChannelOf( string attribute )
		{
			if ( !boundSlots.TryGetValue( attribute, out var handleIndex ) )
				return -1f;
			var order = ChannelOrder( handleIndex );
			var slotOrderIndex = rawHandles.Count( candidate => ChannelOrder( candidate ) < order );
			return slotOrderIndex < channels.Length ? channels[slotOrderIndex] - '0' : -1f;
		}
	}

	/// <summary>
	/// Reads blending, alpha testing, culling and decal preset bits from the material's D3D states (0x50 and 0x70): a blend
	/// word per render target (bit 1 enables it; bits 2-6 and 7-11 are D3D11_BLEND src/dst minus one) and raster flags.
	/// </summary>
	private static bool TryReadRenderState( byte[] header, HashSet<string> features, out MaterialRenderState result )
	{
		result = default;
		if ( header is null )
			return false;

		const uint BlendEnabledBit = 2;
		const uint BlendOne = 2;
		const uint BlendSourceAlpha = 5;
		const int DecalPresetMask = 0x70;
		const int DecalPreset = 0x10;
		const int CullModeMask = 0b110;
		const int CullModeNone = 0b010;
		const uint AlphaTestFlag = 0x10;

		var firstState = header.AsSpan( 0x50, 0x20 );
		var secondState = header.AsSpan( 0x70, 0x20 );
		var firstBlend = BinaryPrimitives.ReadUInt32LittleEndian( firstState );
		var secondBlend = BinaryPrimitives.ReadUInt32LittleEndian( secondState );
		var blend = (firstBlend & BlendEnabledBit) != 0 ? firstBlend : secondBlend;
		var firstRasterizer = BinaryPrimitives.ReadUInt16LittleEndian( firstState[0x16..] );
		var secondRasterizer = BinaryPrimitives.ReadUInt16LittleEndian( secondState[0x16..] );

		var isDecal = (firstRasterizer & DecalPresetMask) == DecalPreset || (secondRasterizer & DecalPresetMask) == DecalPreset;
		var doubleSided = (firstRasterizer & CullModeMask) == CullModeNone || (secondRasterizer & CullModeMask) == CullModeNone;
		var translucent = (blend & BlendEnabledBit) != 0;
		var sourceBlend = ((blend >> 2) & 0x1F) + 1;
		var destBlend = ((blend >> 7) & 0x1F) + 1;
		var additive = translucent && destBlend == BlendOne;
		var straightAlpha = translucent && !additive && sourceBlend == BlendSourceAlpha;
		var alphaTest = (BinaryPrimitives.ReadUInt32LittleEndian( header.AsSpan( 0xC0 ) ) & AlphaTestFlag) != 0
			|| features.Contains( "Cut" );

		result = new MaterialRenderState( isDecal, translucent, additive, straightAlpha, alphaTest, doubleSided );
		return true;
	}

	private static void ApplyRenderState( Material material, bool hasRenderState, MaterialRenderState renderState, bool hasOpacity, bool useCoverageBlend )
	{
		if ( !hasRenderState )
			return;

		var alphaTest = renderState.AlphaTest || hasOpacity;
		if ( renderState.Translucent )
		{
			var feature = renderState.Additive
				? "F_ADDITIVE"
				: useCoverageBlend ? "F_ALPHA_BLEND" : "F_TRANSLUCENT";
			material.SetFeature( feature, 1 );
			material.Attributes.Set( "translucent", 1 );
			material.Attributes.Set( "DoNotCastShadows", 1 );
			if ( !hasOpacity )
				material.Set( "g_flUseColorAlpha", 1f );
		}
		else if ( alphaTest )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( !hasOpacity )
				material.Set( "g_flUseColorAlpha", 1f );
		}
		if ( renderState.DoubleSided )
			material.SetFeature( "F_DOUBLE_SIDED", 1 );
	}

	private static Texture SolidTexture( float value ) => solids.GetOrAdd( value, v =>
	{
		var b = (byte)Math.Round( v * 255f );
		return Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[] { b, b, b, 255 } ).Finish();
	} );

	public Texture LoadTexture( ulong guid ) =>
		TryResolveAsset( guid, out var pak, out var asset ) && asset.Type == Txtr
			? LoadTexture( new TextureKey( pak, guid ), MaxTextureDimension() ) : null;

	private Texture LoadTexture( TextureKey key, int maxDimension )
	{
		if ( TryGetCachedTexture( key, maxDimension, out var cached ) )
			return cached;
		var missingKey = new MissingTextureKey( key, maxDimension );
		if ( _missingTextures.ContainsKey( missingKey ) )
			return null;
		var (pakIndex, guid) = key;
		var texture = CreateTexture( guid, pakIndex, maxDimension );
		if ( texture is not { IsValid: true, IsError: false } )
		{
			_missingTextures.TryAdd( missingKey, 0 );
			return null;
		}
		if ( IsPersistentPak( pakIndex ) )
		{
			var common = _commonTextures.GetOrAdd( key, _ => new ConcurrentDictionary<int, Texture>() );
			common[maxDimension] = texture;
		}
		else
		{
			lock ( _weakTextureCacheLock )
			{
				var weak = _weakTextures.GetOrAdd( key, _ => new ConcurrentDictionary<int, WeakReference<Texture>>() );
				weak[maxDimension] = new WeakReference<Texture>( texture );
			}
		}
		if ( maxDimension >= MaxTextureDimension() )
			ReleaseTextureMip( pakIndex, guid );
		return texture;
	}

	private static (ImageFormat Format, int BlockBytes, int BlockSize) GetFormat( int format ) => format switch
	{
		0 or 1 => (ImageFormat.DXT1, 8, 4),
		2 or 3 => (ImageFormat.DXT3, 16, 4),
		4 or 5 => (ImageFormat.DXT5, 16, 4),
		6 or 7 => (ImageFormat.ATI1N, 8, 4),
		8 or 9 => (ImageFormat.ATI2N, 16, 4),
		10 or 11 => (ImageFormat.BC6H, 16, 4),
		12 or 13 => (ImageFormat.BC7, 16, 4),
		14 => (ImageFormat.RGBA32323232F, 16, 1),
		20 => (ImageFormat.RGBA16161616F, 8, 1),
		31 or 32 => (ImageFormat.RGBA8888, 4, 1),
		_ => (ImageFormat.None, 0, 0),
	};

	private static int MaxTextureDimension()
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless )
			return HeadlessMaxTextureDimension;
		return Application.RenderSettings?.TextureQuality switch
		{
			TextureQuality.Low => 512,
			TextureQuality.Medium => 1024,
			TextureQuality.High => 2048,
			TextureQuality.Ultra => 4096,
			_ => DefaultMaxTextureDimension
		};
	}

	private static int MaxTextureDimensionForSlot( string attribute )
	{
		var maxDimension = MaxTextureDimension();
		return attribute switch
		{
			"g_tNormal" or "g_tNormal2" => Math.Max( 256, maxDimension >> 1 ),
			"g_tCavity" or "g_tGloss2" or "g_tOcclusion" or "g_tSpecular2" or "g_tGloss" or "g_tSpecular" or "g_tLayerBlend"
				=> Math.Max( 256, Math.Min( 1024, maxDimension >> 2 ) ),
			_ => maxDimension,
		};
	}

	/// <summary>
	/// Texture v8: mips are stored smallest first. Permanent mips sit in the asset's CPU page; streamed (largest) mips in the
	/// starpak at the asset's stream offset. Each mip is padded to 16 bytes.
	/// </summary>
	private Texture CreateTexture( ulong guid, int pakIndex, int maxDimension )
	{
		var pak = Extract( pakIndex );
		if ( !pak.Textures.TryGetValue( guid, out var texture ) || TextureLayout.Read( texture.Header ) is not { } layout )
		{
			Log.Trace( $"RPak texture {guid:X16}: its format or layer count is not supported." );
			return null;
		}
		var asset = pak.Assets[guid];
		var (width, height, format) = (layout.Width, layout.Height, layout.Format);
		var (permanent, streamed, optional, total) = (layout.Permanent, layout.Streamed, layout.Optional, layout.Total);
		int SlicePitch( int mip ) => layout.SlicePitch( mip );
		static int Align( int value ) => (value + 15) & ~15;

		// In TF2 RPak v8, optional and streamed mips are stored contiguously (smallest to largest) in the StarPak entry.
		var streamedCount = streamed + optional;
		var first = 0;
		string starpak = null;
		if ( streamedCount > 0 )
		{
			starpak = asset.StarpakIndex >= 0 && asset.StarpakIndex < pak.StarPaks.Length
				? $"{_gameDirectory}/{pak.StarPaks[asset.StarpakIndex]}" : null;
			if ( starpak is null || !_fileSystem.FileExists( starpak ) )
			{
				first = streamedCount;
				starpak = null;
			}
		}

		// Cap the largest mip uploaded so 2K/4K StarPak textures follow the player's TextureQuality setting.
		while ( first + 1 < total
			&& Math.Max( Math.Max( 1, width >> first ), Math.Max( 1, height >> first ) ) > maxDimension )
		{
			first++;
		}
		if ( first >= streamedCount )
			starpak = null;

		using var stream = starpak is null ? null : _fileSystem.OpenRead( starpak );
		if ( stream is not null )
		{
			long requiredStreamBytes = 0;
			for ( var mip = streamedCount - 1; mip >= first; mip-- )
			{
				var pitch = SlicePitch( mip );
				requiredStreamBytes += mip == first ? pitch : Align( pitch );
			}
			if ( asset.StarpakDataOffset < 0 || asset.StarpakDataOffset + requiredStreamBytes > stream.Length )
			{
				first = streamedCount;
				starpak = null;
			}
		}

		if ( first >= total )
			return null;

		// Drop <4x4 tail mips for block-compressed formats while keeping at least one mip.
		var uploadCount = total - first;
		if ( layout.BlockSize > 1 )
		{
			uploadCount = 1;
			while ( first + uploadCount < total
				&& Math.Max( 1, width >> (first + uploadCount) ) >= 4
				&& Math.Max( 1, height >> (first + uploadCount) ) >= 4 )
			{
				uploadCount++;
			}
		}
		var lastMip = first + uploadCount - 1;

		byte[] permanentMips = null;
		if ( permanent > 0 && lastMip >= streamedCount )
		{
			permanentMips = GetTextureMips( pakIndex, guid );
			if ( permanentMips is null )
			{
				Log.Trace( $"RPak texture {guid:X16}: permanent mips are unavailable." );
				return null;
			}
		}

		var size = 0;
		for ( var mip = first; mip <= lastMip; mip++ )
			size += SlicePitch( mip );
		var data = new byte[size];
		var written = 0;
		var permanentOffset = 0;
		long streamOffset = asset.StarpakDataOffset;
		for ( var mip = total - 1; mip >= first; mip-- )
		{
			var pitch = SlicePitch( mip );
			if ( mip > lastMip )
			{
				if ( mip >= streamedCount )
					permanentOffset += Align( pitch );
				else
					streamOffset += Align( pitch );
				continue;
			}

			var destination = data.AsSpan( written, pitch );
			if ( mip >= streamedCount )
			{
				permanentMips.AsSpan( permanentOffset, pitch ).CopyTo( destination );
				permanentOffset += Align( pitch );
			}
			else
			{
				stream.Position = streamOffset;
				stream.ReadExactly( destination );
				streamOffset += Align( pitch );
			}
			written += pitch;
		}

		return new Texture2DBuilder()
			.WithFormat( format )
			.WithSize( Math.Max( 1, width >> first ), Math.Max( 1, height >> first ) )
			.WithData( data )
			.WithMips( uploadCount )
			.WithStaticUsage()
			.Finish();
	}
}
