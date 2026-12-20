using Sandbox.Mounting;
using System;
using System.IO;
using System.Threading.Tasks;

namespace HedgehogEngine;

/// <summary>
/// Sonic Generations: every archive inside disk/*.cpk is listed from its .arl at mount time, and its
/// splits are only inflated when one of its models, materials or textures is loaded. Stages also get
/// a scene, and a model per terrain group out of Stage.pfd.
/// </summary>
public class GenerationsMount : BaseGameMount
{
	public override string Ident => "sonicgenerations";
	public override string Title => "Sonic Generations";
	public override long? SteamAppId => AppId;

	const long AppId = 71340;
	BaseFileSystem disk;
	readonly List<Cpk> cpks = new();
	readonly List<Archive> archives = new();
	readonly Dictionary<string, StoredFile> files = new( StringComparer.OrdinalIgnoreCase );

	// First archive to list a file wins when another archive references it by name, as the game resolves by name too.
	readonly Dictionary<string, Archive> byName = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		var app = context.GetFileSystem( AppId );
		if ( app is null || !app.DirectoryExists( "disk" ) ) return;
		executable = () => app.ReadAllBytes( "SonicGenerations.exe" ).ToArray();
		disk = app.CreateSubSystem( "disk" );
		IsInstalled = true;
	}

	/// <summary>
	/// The game characters and objects take their sounds, effects and extra models from: the original while it's
	/// mounted, else the remaster. Both hold the same ones under the same names.
	/// </summary>
	internal static GenerationsMount Current =>
		Sandbox.Mounting.Directory.Get( "sonicgenerations" ) is GenerationsMount { IsMounted: true } original ? original
		: Sandbox.Mounting.Directory.Get( "sonicxshadowgenerations" ) as GenerationsMount;

	/// <summary>The mount path of <paramref name="file"/> (archive/name.vmdl) in <see cref="Current"/>.</summary>
	internal static string Asset( string file ) => $"mount://{Current?.Ident}/{file}";

	/// <summary>The game's executable, which holds the name tables its particle files index.</summary>
	protected Func<byte[]> executable;
	(string[] Names, string[] Enums)? glitterNames;
	internal (string[] Names, string[] Enums) GlitterNames => glitterNames ??= Glitter.ReadTables( executable() );

	/// <summary>Every file the game ships its archives in, by the path the game knows it by.</summary>
	protected virtual IEnumerable<StoredFile> Stored()
	{
		// bb.cpk, bb2.cpk, bb3.cpk: later archives replace earlier ones.
		foreach ( var file in disk.FindFile( "/", "*.cpk" ).Order( StringComparer.OrdinalIgnoreCase ) )
		{
			var cpk = new Cpk( disk, file );
			cpks.Add( cpk );
			foreach ( var entry in cpk.Entries )
				yield return entry;
		}
	}

	protected override Task Mount( MountContext context )
	{
		var lists = new Dictionary<string, StoredFile>( StringComparer.OrdinalIgnoreCase );
		var splits = new Dictionary<string, SortedList<int, StoredFile>>( StringComparer.OrdinalIgnoreCase );

		foreach ( var entry in Stored() )
		{
			files[entry.Path] = entry;
			if ( entry.Path.EndsWith( ".arl", StringComparison.OrdinalIgnoreCase ) )
				lists[entry.Path[..^4]] = entry;
			else if ( entry.Path.LastIndexOf( ".ar.", StringComparison.OrdinalIgnoreCase ) is > 0 and var dot
				&& int.TryParse( entry.Path.AsSpan( dot + 4 ), out var part ) )
			{
				var key = entry.Path[..dot];
				if ( !splits.TryGetValue( key, out var parts ) )
					splits[key] = parts = new();
				parts[part] = entry;
			}
		}

		foreach ( var (path, list) in lists )
		{
			if ( !splits.TryGetValue( path, out var parts ) ) continue;
			var names = Archive.ReadList( list.Read() );
			var archive = new Archive( path, parts.Values.ToArray(), names );
			archives.Add( archive );

			foreach ( var name in names )
			{
				byName.TryAdd( name, archive );
				var resource = $"{path}/{Path.GetFileNameWithoutExtension( name )}";
				switch ( Path.GetExtension( name ).ToLowerInvariant() )
				{
					case ".model":
					case ".terrain-model":
						context.Add( ResourceType.Model, resource, new ModelLoader( archive, name ) );
						break;
					case ".material":
						context.Add( ResourceType.Material, resource, new MaterialLoader( archive, name ) );
						break;
					case ".dds":
						context.Add( ResourceType.Texture, resource, new DdsLoader( archive, name ) );
						break;
					case ".gtm":
						context.Add( ResourceType.GameResource, resource + ".sprite", new GlitterSpriteLoader( archive, name ) );
						context.Add( ResourceType.Material, resource + "_trail", new GlitterTrailLoader( archive, name ) );
						break;
					case ".terrain-group":
						context.Add( ResourceType.Model, resource, new TerrainGroupLoader( archive, name ) );
						break;
					case ".terrain":
						context.Add( ResourceType.Scene, path, new StageLoader( archive ) );
						break;
					case ".hkx" when path.StartsWith( '#' ) && name.EndsWith( ".phy.hkx", StringComparison.OrdinalIgnoreCase ):
						// #stage.ar's rigid bodies; '#' would read as a URL fragment, so they live under the stage's name.
						context.Add( ResourceType.Model, $"{path.TrimStart( '#' )}/{name[..^".phy.hkx".Length]}", new CollisionLoader( archive, name ) );
						break;
					case ".xml" when path.StartsWith( '#' ) && name.EndsWith( ".path.xml", StringComparison.OrdinalIgnoreCase ):
						// Its grind rails are only splines the player snaps to; this makes them solid.
						context.Add( ResourceType.Model, $"{path.TrimStart( '#' )}/{name[..^".path.xml".Length]}_rails", new RailLoader( archive, name ) );
						break;
				}
			}
		}

		NpcDefinition.Mount( this, context );
		ObjectDefinition.Mount( this, context );
		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		foreach ( var cpk in cpks )
			cpk.Dispose();
		cpks.Clear();
		archives.Clear();
		files.Clear();
		glitterNames = null;
		packIndices.Clear();
		giIndices.Clear();
		giGroups.Clear();
		variants.Clear();
		byName.Clear();
		EyeAnimations.Clear();
		ClipSpeeds.Clear();
		ClipEvents.Clear();
		ClipLayers.Clear();
		SoundBank.Clear();
	}

	/// <summary>
	/// The archive holding <paramref name="file"/>: the one that referenced it, then its neighbours (a stage's
	/// terrain shares textures with its objects), then whichever listed it first.
	/// </summary>
	internal Archive Locate( Archive near, string file )
	{
		if ( near.Names.Contains( file ) ) return near;
		var directory = Folder( near.Path );
		return archives.FirstOrDefault( a => a.Names.Contains( file ) && Folder( a.Path ) == directory )
			?? byName.GetValueOrDefault( file );
	}

	// CPK paths always use '/', which Path.GetDirectoryName would rewrite on Windows.
	static string Folder( string path ) => path[..Math.Max( 0, path.LastIndexOf( '/' ) )];

	readonly Dictionary<Archive, Dictionary<string, (StoredFile Pack, int Offset, int Size)>> packIndices = new();

	/// <summary>A file packed into Stage.pfd or Stage-Add.pfd beside a stage archive, found through the matching .pfi.</summary>
	internal byte[] ReadPacked( Archive stage, string name )
	{
		Dictionary<string, (StoredFile Pack, int Offset, int Size)> index;
		lock ( packIndices )
		{
			if ( !packIndices.TryGetValue( stage, out index ) )
			{
				packIndices[stage] = index = new( StringComparer.OrdinalIgnoreCase );
				var directory = Folder( stage.Path );
				foreach ( var pack in new[] { "Stage", "Stage-Add" } )
				{
					if ( stage.TryRead( pack + ".pfi" ) is not { } pfi || !files.TryGetValue( $"{directory}/{pack}.pfd", out var pfd ) )
						continue;

					// .pfi: { u32 count, entry*[]* } with entries { name*, u32 offset, u32 size } into the .pfd.
					var m = new Mirage( pfi );
					var root = m.At( m.Root );
					int count = root.I32(), table = root.Ptr();
					for ( int i = 0; i < count; i++ )
					{
						var entry = m.At( m.Ptr( table + i * m.PointerSize ) );
						index.TryAdd( m.Str( entry.Ptr() ), (pfd, entry.I32(), entry.I32()) );
					}
				}
			}
		}
		if ( !index.TryGetValue( name, out var e ) ) return null;
		var data = e.Pack.Read( e.Offset, e.Size );
		return Cab.Is( data ) ? Cab.Extract( data ) : data; // the remaster stores them as they are
	}

	// Per stage: instance name -> (gia group, level). Per gia group: atlas texture name -> (page, uv scale/offset).
	readonly Dictionary<Archive, Dictionary<string, (int Group, int Level)>> giIndices = new();
	readonly Dictionary<string, Dictionary<string, GI>> giGroups = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>A terrain instance's baked lighting: its atlas page and where its rectangle sits on it (xy scale, zw offset).</summary>
	internal record GI( Texture Page, Vector4 Rect, string Label );

	/// <summary>
	/// Baked GI for a terrain instance, at the best level the stage has. The stage's .gi-texture-group-info
	/// assigns instances to groups; group N is gia-N.ar in Stage(-Add).pfd, holding atlas pages and an atlasinfo.
	/// </summary>
	internal GI LoadGI( Archive stage, string instance )
	{
		// ponytail: one lock for all GI lookups; per-stage locks if terrain groups ever load in parallel at scale.
		lock ( giIndices )
		{
			if ( !giIndices.TryGetValue( stage, out var index ) )
				giIndices[stage] = index = ReadGIIndex( stage );
			if ( !index.TryGetValue( instance, out var entry ) )
				return null;

			var key = $"{stage.Path}/gia-{entry.Group}";
			if ( !giGroups.TryGetValue( key, out var textures ) )
				giGroups[key] = textures = ReadGIGroup( stage, entry.Group );
			return textures.GetValueOrDefault( $"{instance}-level{entry.Level}" );
		}
	}

	// { u32 instanceCount, name*[]*, bounds*[]*, u32 groupCount, group*[]* } with groups { u32 level, u32 count, u32 instance[]*, ... }.
	Dictionary<string, (int Group, int Level)> ReadGIIndex( Archive stage )
	{
		var index = new Dictionary<string, (int Group, int Level)>( StringComparer.OrdinalIgnoreCase );
		var file = stage.Names.FirstOrDefault( n => n.EndsWith( ".gi-texture-group-info", StringComparison.OrdinalIgnoreCase ) );
		if ( file is null || stage.TryRead( file ) is not { } data )
			return index;

		var m = new Mirage( data );
		var root = m.At( m.Root );
		root.I32();
		int names = root.Ptr();
		root.Ptr();
		int groupCount = root.I32(), groups = root.Ptr();
		for ( int g = 0; g < groupCount; g++ )
		{
			var group = m.At( m.Ptr( groups + g * m.PointerSize ) );
			int level = group.I32(), count = group.I32(), members = group.Ptr();
			for ( int i = 0; i < count; i++ )
			{
				var name = m.Str( m.Ptr( names + m.I32( members + i * 4 ) * m.PointerSize ) );
				if ( !index.TryGetValue( name, out var best ) || level < best.Level ) // level 0 is full resolution
					index[name] = (g, level);
			}
		}
		return index;
	}

	Dictionary<string, GI> ReadGIGroup( Archive stage, int group )
	{
		var textures = new Dictionary<string, GI>( StringComparer.OrdinalIgnoreCase );
		if ( ReadPacked( stage, $"gia-{group}.ar" ) is not { } ar )
			return textures;

		var files = Archive.Entries( ar ).ToDictionary( e => e.Name, e => ar.AsSpan( e.Offset, e.Size ).ToArray(), StringComparer.OrdinalIgnoreCase );
		var pages = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		// atlasinfo, little-endian: { u8 empty, u16 atlasCount, { u8 len, page name, u16 count, { u8 len, name, u8 log2 1/width,
		// u8 log2 1/height, u8 x * 256, u8 y * 256 } } }
		if ( files.TryGetValue( "atlasinfo", out var info ) && info[0] == 0 )
		{
			int p = 1;
			string Name() { var s = System.Text.Encoding.ASCII.GetString( info, p + 1, info[p] ); p += 1 + info[p]; return s; }
			int U16() { p += 2; return info[p - 2] | info[p - 1] << 8; }

			for ( int atlases = U16(); atlases > 0; atlases-- )
			{
				var page = Name();
				pages.Add( page + ".dds" );
				var texture = files.TryGetValue( page + ".dds", out var dds ) ? NamedDds( dds, $"{stage.Path}/gia-{group}/{page}" ) : null;
				for ( int count = U16(); count > 0; count-- )
				{
					var name = Name();
					var rect = new Vector4( 1f / (1 << info[p]), 1f / (1 << info[p + 1]), info[p + 2] / 256f, info[p + 3] / 256f );
					p += 4;
					if ( texture is not null )
						textures[name] = new GI( texture, rect, $"gia{group}_{page}" );
				}
			}
		}

		// An instance alone at its level gets its own texture instead of an atlas page.
		foreach ( var (name, data) in files )
		{
			if ( name.EndsWith( ".dds", StringComparison.OrdinalIgnoreCase ) && !pages.Contains( name ) )
				textures[name[..^4]] = new GI( NamedDds( data, $"{stage.Path}/gia-{group}/{name[..^4]}" ), new Vector4( 1, 1, 0, 0 ), $"gia{group}_{name[..^4]}" );
		}
		return textures;
	}

	/// <summary>
	/// A DXT1/DXT5 texture under a stable name, like Source 1's lightmap pages: materials re-resolve textures by name
	/// when hedgehog.shader reloads, and an anonymous one comes back as the error texture.
	/// </summary>
	Texture NamedDds( byte[] dds, string name )
	{
		if ( dds.Length <= 128 || dds[84] != 'D' || dds[85] != 'X' || dds[86] != 'T' || dds[87] is not ((byte)'1' or (byte)'5') )
			return TextureLoader.FromDds( dds );
		int height = BitConverter.ToInt32( dds, 12 ), width = BitConverter.ToInt32( dds, 16 );
		int mips = (BitConverter.ToInt32( dds, 8 ) & 0x20000) != 0 ? Math.Max( 1, BitConverter.ToInt32( dds, 28 ) ) : 1;
		int blockSize = dds[87] == '1' ? 8 : 16;
		var levels = new List<byte[]>();
		for ( int mip = 0, at = 128; mip < mips; mip++ )
		{
			int size = Math.Max( 1, ((width >> mip) + 3) / 4 ) * Math.Max( 1, ((height >> mip) + 3) / 4 ) * blockSize;
			levels.Add( dds[at..(at + size)] );
			at += size;
		}
		return Texture.Create( width, height, blockSize == 8 ? ImageFormat.DXT1 : ImageFormat.DXT5 )
			.WithName( $"hedgehog/{Ident}/{name}" ).WithData( SmallestFirst( levels ) ).WithMips( mips ).WithStaticUsage().Finish();
	}

	/// <summary>Texture data takes its mips smallest first, the reverse of DDS (as TextureLoader.FromDds does).</summary>
	internal static byte[] SmallestFirst( List<byte[]> levels ) => levels.AsEnumerable().Reverse().SelectMany( l => l ).ToArray();

	internal byte[] Read( Archive near, string file ) => Locate( near, file )?.TryRead( file );

	internal Archive FindArchive( string path ) => archives.FirstOrDefault( a => string.Equals( a.Path, path, StringComparison.OrdinalIgnoreCase ) );

	// Shared by every model, so a stage holds one material per material, slot and GI page rather than one per instance.
	readonly Dictionary<(string, int, Texture), Material> variants = new();

	/// <summary>
	/// A submesh's material as its <paramref name="slot"/> draws it, lit by a GI atlas page when it's terrain. The
	/// instance's rectangle on the page lives in its UVs.
	/// </summary>
	internal Material Variant( Archive near, string name, int slot, GI gi )
	{
		if ( Locate( near, name + ".material" ) is not { } archive )
		{
			Log.Warning( $"Missing material {name} (referenced from {near.Path})" );
			return Material.Load( "materials/error.vmat" );
		}

		var path = $"mount://{Ident}/{archive.Path}/{name}";
		if ( slot == 0 && gi is null )
			return Material.Load( path + ".vmat" );
		lock ( variants )
		{
			if ( variants.TryGetValue( (path, slot, gi?.Page), out var variant ) )
				return variant;
			var suffix = (slot == 2 ? "_punch" : slot != 0 ? "_trans" : "") + (gi is null ? "" : $"_{gi.Label}");
			return variants[(path, slot, gi?.Page)] = MaterialLoader.Create( this, archive, name + ".material", path + suffix + ".vmat", slot, gi );
		}
	}

	internal Texture LoadTexture( Archive near, string name )
	{
		if ( Locate( near, name + ".dds" ) is { } archive )
			return Texture.Load( $"mount://{Ident}/{archive.Path}/{name}.vtex" );
		Log.Warning( $"Missing texture {name} (referenced from {near.Path})" );
		return null;
	}
}

/// <summary>
/// Sonic X Shadow Generations' remaster of Sonic Generations: the same archives, loose and uncompressed under
/// image/x64/generations/raw, with Havok 2022 files and .acb sound banks inside. Shadow Generations isn't read.
/// </summary>
public class ShadowGenerationsMount : GenerationsMount
{
	public override string Ident => "sonicxshadowgenerations";
	public override string Title => "Sonic X Shadow Generations";
	public override long? SteamAppId => AppId;

	const long AppId = 2513280;
	BaseFileSystem raw;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		var app = context.GetFileSystem( AppId );
		if ( app is null || !app.DirectoryExists( "image/x64/generations/raw" ) ) return;
		executable = () => new LooseFile( app, "SONIC_GENERATIONS.exe" ).Read( 0, (int)app.FileSize( "SONIC_GENERATIONS.exe" ) ); // a stream: no second copy of its 360 MB
		raw = app.CreateSubSystem( "image/x64/generations/raw" );
		IsInstalled = true;
	}

	protected override IEnumerable<StoredFile> Stored() => raw.FindFile( "/", "*", true ).Select( file => new LooseFile( raw, file ) );
}

public class DdsLoader( Archive archive, string file ) : ResourceLoader<GenerationsMount>
{
	protected override object Load()
	{
		var dds = archive.Read( file );
		return Dxt1.HasCutout( dds ) ? Dxt1.ToRgba( dds ) : TextureLoader.FromDds( dds );
	}
}

/// <summary>
/// s&amp;box creates DXT1 as opaque BC1, but the game (D3D9) cuts leaves and fences out with DXT1's 1-bit alpha: in
/// three-colour blocks (colour0 &lt;= colour1) index 3 is transparent black. Textures that use it are decoded to RGBA8.
/// </summary>
static class Dxt1
{
	static int I32( byte[] d, int at ) => BitConverter.ToInt32( d, at );

	public static bool HasCutout( byte[] dds )
	{
		if ( dds.Length < 128 || dds[84] != 'D' || dds[85] != 'X' || dds[86] != 'T' || dds[87] != '1' )
			return false;
		int blocks = Math.Max( 1, (I32( dds, 16 ) + 3) / 4 ) * Math.Max( 1, (I32( dds, 12 ) + 3) / 4 );
		for ( int b = 0, at = 128; b < blocks && at + 8 <= dds.Length; b++, at += 8 )
		{
			if ( BitConverter.ToUInt16( dds, at ) > BitConverter.ToUInt16( dds, at + 2 ) ) continue;
			uint indices = BitConverter.ToUInt32( dds, at + 4 );
			for ( int i = 0; i < 16; i++ )
				if ( ((indices >> (i * 2)) & 3) == 3 ) return true;
		}
		return false;
	}

	public static Texture ToRgba( byte[] dds )
	{
		int width = I32( dds, 16 ), height = I32( dds, 12 );
		int mips = (I32( dds, 8 ) & 0x20000) != 0 ? Math.Max( 1, I32( dds, 28 ) ) : 1;
		var levels = new List<byte[]>();
		int at = 128;
		for ( int mip = 0; mip < mips; mip++ )
		{
			int w = Math.Max( 1, width >> mip ), h = Math.Max( 1, height >> mip );
			var rgba = new byte[w * h * 4];
			for ( int by = 0; by < (h + 3) / 4; by++ )
				for ( int bx = 0; bx < (w + 3) / 4; bx++, at += 8 )
				{
					ushort c0 = BitConverter.ToUInt16( dds, at ), c1 = BitConverter.ToUInt16( dds, at + 2 );
					uint indices = BitConverter.ToUInt32( dds, at + 4 );
					var palette = Palette( c0, c1 );
					for ( int i = 0; i < 16; i++ )
					{
						int x = bx * 4 + i % 4, y = by * 4 + i / 4;
						if ( x < w && y < h )
							palette[(indices >> (i * 2)) & 3].CopyTo( rgba, (y * w + x) * 4 );
					}
				}
			levels.Add( rgba );
		}
		return Texture.Create( width, height, ImageFormat.RGBA8888 ).WithData( GenerationsMount.SmallestFirst( levels ) ).WithMips( mips ).WithStaticUsage().Finish();
	}

	static byte[][] Palette( ushort c0, ushort c1 )
	{
		static (int R, int G, int B) Rgb( ushort c ) => ((c >> 11) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31);
		var (r0, g0, b0) = Rgb( c0 );
		var (r1, g1, b1) = Rgb( c1 );
		byte[] Mix( int a, int b, int d ) => [(byte)((r0 * a + r1 * b) / d), (byte)((g0 * a + g1 * b) / d), (byte)((b0 * a + b1 * b) / d), 255];
		return c0 > c1
			? [Mix( 1, 0, 1 ), Mix( 0, 1, 1 ), Mix( 2, 1, 3 ), Mix( 1, 2, 3 )]
			: [Mix( 1, 0, 1 ), Mix( 0, 1, 1 ), Mix( 1, 1, 2 ), [0, 0, 0, 0]];
	}
}
