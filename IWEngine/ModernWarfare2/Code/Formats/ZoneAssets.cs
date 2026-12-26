using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ModernWarfareTwo.Formats;

public sealed class ZoneImage
{
	public string Name;
	public int Width, Height;
	/// <summary>Pictures stored in the zone itself: the graphics card's name for the format, and the levels.</summary>
	public uint Format;
	public byte[] Embedded;
	/// <summary>The zone to read <see cref="Embedded"/> from when it isn't kept in memory.</summary>
	public string EmbeddedZone;
}

public readonly record struct ZoneTexture( uint Slot, int Semantic, ZoneImage Image );

public sealed class ZoneMaterial
{
	public string Name;
	public int SortKey;
	public string TechniqueSet = "";
	public ZoneTexture[] Textures = [];
	/// <summary>First render state word: blend and alpha test bits.</summary>
	public uint StateBits;
	/// <summary>What it's made of, as a number for <see cref="ZoneWeapon.Grounds"/>.</summary>
	public int Ground;
	/// <summary>Settings for its shader, by the starts of their names.</summary>
	public Dictionary<string, (float X, float Y, float Z, float W)> Settings = [];
}

public readonly record struct ZoneBone( string Name, int Parent, float Qx, float Qy, float Qz, float Qw, float X, float Y, float Z )
{
	/// <summary>The position relative to the parent that animations add to. First-person arms leave it at zero.</summary>
	public (float X, float Y, float Z) Offset { get; init; }
}

public sealed class ZoneSurface
{
	public ZonePtr Vertices, Triangles;
	public int VertexCount, TriangleCount;
	/// <summary>Vertices with one to four bones, and where their weights are.</summary>
	public int[] BlendCounts;
	public ZonePtr? Blend;
	/// <summary>Runs of vertices that follow a single bone.</summary>
	public ZonePtr? Rigid;
	public int RigidCount;
	public ZoneMaterial Material;
	internal ZoneSurface With( ZoneMaterial material ) => new()
	{
		Vertices = Vertices,
		Triangles = Triangles,
		VertexCount = VertexCount,
		TriangleCount = TriangleCount,
		BlendCounts = BlendCounts,
		Blend = Blend,
		Rigid = Rigid,
		RigidCount = RigidCount,
		Material = material
	};
}

public sealed class ZoneModel
{
	public string Name;
	public ZoneSurface[] Surfaces = [];
	public ZoneBone[] Bones = [];
	public int LodCount;
}

/// <summary>One of the recordings that a sound picks from.</summary>
/// <param name="File">Its path without the folder that all of them are in.</param>
/// <param name="Layer">Another sound that is played along with it, or null.</param>
public readonly record struct ZoneSoundVariant( string File, string Layer, float MinVolume, float MaxVolume, float MinPitch, float MaxPitch, float MinDistance, float MaxDistance, uint Flags );

/// <summary>What the game calls a sound.</summary>
public sealed record ZoneSound( string Name, ZoneSoundVariant[] Variants );

/// <summary>A short recording that is stored in a zone.</summary>
/// <param name="Kind">1 is for plain numbers.</param>
public sealed record ZoneRecording( int Kind, int Channels, int Rate, int Bits, byte[] Data );

/// <summary>Where a letter is in the picture of all of them, and where it goes on a line.</summary>
public sealed record ZoneLetter( int Left, int Top, int Advance, int Width, int Height, float U0, float V0, float U1, float V1 );

/// <param name="Picture">The name of the material with all of its letters.</param>
public sealed record ZoneFont( string Name, int Height, string Picture, Dictionary<char, ZoneLetter> Letters );

/// <summary>The streak that a bullet draws: how fast it goes, and how long and wide it is.</summary>
public sealed record ZoneTracer( string Name, ZoneMaterial Material, float Speed, float Length, float Width );

/// <summary>Collects what is found while a zone is walked.</summary>
public sealed class ZoneAssets( Zone zone )
{
	public readonly Dictionary<string, ZoneModel> Models = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneMaterial> Materials = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneImage> Images = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneAnimation> Animations = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Short recordings, by their paths.</summary>
	public readonly Dictionary<string, ZoneSound> Sounds = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneRecording> Recordings = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneEffect> Effects = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneWeapon> Weapons = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Texts in the installed language, by their names.</summary>
	public readonly Dictionary<string, string> Texts = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The typefaces of the screens.</summary>
	public readonly Dictionary<string, ZoneFont> Fonts = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Lists of settings, by rows.</summary>
	public readonly Dictionary<string, string[][]> Tables = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Scripts and settings of the game, by their paths. Most are compressed.</summary>
	readonly Dictionary<string, (ZonePtr At, int Packed, int Size)> _files = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The level, in the zone of a map.</summary>
	public ZoneWorld World;
	public ZoneClip Clip;
	public Dictionary<string, string>[] Entities = [];
	/// <summary>How many of each asset type the zone holds, nested ones included.</summary>
	public readonly Dictionary<string, int> Counts = [];

	sealed record TechniqueSet( string Name );
	/// <summary>Where the game keeps a recording's name gets used again for others, so it has to be remembered.</summary>
	sealed record RecordingName( string Name );

	const int SurfaceSize = 88, TextureSize = 16, SettingSize = 32;

	internal object Read( ZoneKind kind, ZonePtr at )
	{
		Counts[kind.ToString()] = Counts.GetValueOrDefault( kind.ToString() ) + 1;
		return kind switch
		{
			ZoneKind.Image => Keep( Images, ReadImage( at ), x => x.Name ),
			ZoneKind.Material => Keep( Materials, ReadMaterial( at ), x => x.Name ),
			ZoneKind.XModel => Keep( Models, ReadModel( at ), x => x.Name ),
			ZoneKind.XAnimParts => Keep( Animations, AnimReader.ReadHeader( zone, at ), x => x.Name ),
			ZoneKind.LoadedSound => zone.String( at ) is { Length: > 0 } name ? new RecordingName( name.TrimStart( ',' ) ) : null,
			ZoneKind.Sound => Keep( Sounds, ReadSound( at ), x => x.Name ),
			ZoneKind.Weapon => Keep( Weapons, WeaponReader.Read( zone, at ), x => x.Name ),
			ZoneKind.ImpactFx => ReadImpacts( at ),
			ZoneKind.Fx => Keep( Effects, ZoneEffect.Read( zone, at ), x => x.Name ),
			ZoneKind.Localize => ReadText( at ),
			ZoneKind.Font => Keep( Fonts, ReadFont( at ), x => x.Name ),
			ZoneKind.StringTable => ReadTable( at ),
			ZoneKind.RawFile => ReadFile( at ),
			ZoneKind.GfxWorld => World = ZoneWorld.Read( zone, at ),
			ZoneKind.ComWorld => Lamps = ZoneLamp.Read( zone, at ),
			ZoneKind.ClipMap => Clip = ZoneClip.Read( zone, at ),
			ZoneKind.MapEnts => Entities = ZoneWorld.ReadEntities( zone, at ),
			ZoneKind.TechniqueSet => new TechniqueSet( zone.String( at ) ),
			ZoneKind.Tracer => new ZoneTracer( zone.String( at ), zone.AssetAt<ZoneMaterial>( at.At( 8 ) ), zone.F32( at.At( 20 ) ), zone.F32( at.At( 24 ) ), zone.F32( at.At( 28 ) ) ),
			_ => null
		};
	}

	/// <summary>Lights that shine by themselves instead of being painted on the walls. Surfaces call them by number.</summary>
	public ZoneLamp[] Lamps { get; private set; } = [];

	internal void ReadRecording( ZonePtr at )
	{
		if ( zone.String( at ) is not { Length: > 0 } name || zone.Pointer( at.At( 56 ) ) is not { } data ) return;
		Recordings.TryAdd( name, new( zone.U16( at.At( 8 ) ), zone.U16( at.At( 10 ) ), (int)zone.U32( at.At( 12 ) ), zone.U16( at.At( 22 ) ), zone.Bytes( data, (int)zone.U32( at.At( 32 ) ) ).ToArray() ) );
	}

	ZoneSound ReadSound( ZonePtr at )
	{
		const int size = 136;
		var variants = new List<ZoneSoundVariant>();
		if ( zone.Pointer( at.At( 8 ) ) is { } first )
			for ( int i = 0; i < zone.U32( at.At( 16 ) ); i++ )
			{
				var v = first.At( i * size );
				if ( FileOf( v ) is not { Length: > 0 } file ) continue;
				variants.Add( new( file, zone.String( v.At( 16 ) ), zone.F32( v.At( 52 ) ), zone.F32( v.At( 56 ) ), zone.F32( v.At( 60 ) ), zone.F32( v.At( 64 ) ), zone.F32( v.At( 68 ) ), zone.F32( v.At( 72 ) ), zone.U32( v.At( 80 ) ) ) );
			}
		return new( zone.String( at ), variants.ToArray() );
	}

	/// <summary>Short recordings are in a zone, and long ones are files of their own.</summary>
	string FileOf( ZonePtr variant )
	{
		const byte loaded = 1;
		if ( zone.Pointer( variant.At( 40 ) ) is not { } file ) return null;
		if ( zone.U8( file ) == loaded ) return zone.AssetAt<RecordingName>( file.At( 8 ) )?.Name;
		return zone.String( file.At( 16 ) ) is { Length: > 0 } name ? $"{zone.String( file.At( 8 ) ).TrimEnd( '/', '\\' )}/{name}".TrimStart( '/' ) : null;
	}

	/// <summary>What happens where something hits: first by what hits, and then by the ground, in the order of <see cref="ZoneWeapon.Grounds"/>.</summary>
	public string[][] Impacts = [];
	const int ImpactKinds = 15, ImpactGrounds = 35;

	object ReadImpacts( ZonePtr at )
	{
		if ( zone.Pointer( at.At( 8 ) ) is { } table )
			Impacts = Enumerable.Range( 0, ImpactKinds ).Select( kind => Enumerable.Range( 0, ImpactGrounds ).Select( ground => zone.AssetAt<ZoneEffect>( table.At( (kind * ImpactGrounds + ground) * Zone.Wide ) )?.Name?.TrimStart( ',' ) ).ToArray() ).ToArray();
		return null;
	}

	object ReadText( ZonePtr at )
	{
		if ( zone.String( at.At( 8 ) ) is { Length: > 0 } name ) Texts.TryAdd( name, zone.String( at ) );
		return null;
	}

	ZoneFont ReadFont( ZonePtr at )
	{
		const int size = 24;
		var letters = new Dictionary<char, ZoneLetter>();
		if ( zone.Pointer( at.At( 32 ) ) is { } first )
			for ( int i = 0; i < zone.U32( at.At( 12 ) ); i++ )
			{
				var g = first.At( i * size );
				letters[(char)zone.U16( g )] = new( (sbyte)zone.U8( g.At( 2 ) ), (sbyte)zone.U8( g.At( 3 ) ), zone.U8( g.At( 4 ) ), zone.U8( g.At( 5 ) ), zone.U8( g.At( 6 ) ), zone.F32( g.At( 8 ) ), zone.F32( g.At( 12 ) ), zone.F32( g.At( 16 ) ), zone.F32( g.At( 20 ) ) );
			}
		return new( zone.String( at ), (int)zone.U32( at.At( 8 ) ), zone.AssetAt<ZoneMaterial>( at.At( 16 ) )?.Name?.TrimStart( ',' ), letters );
	}

	object ReadTable( ZonePtr at )
	{
		int wide = (int)zone.U32( at.At( 8 ) ), high = (int)zone.U32( at.At( 12 ) );
		if ( zone.Pointer( at.At( 16 ) ) is { } cells ) Tables[zone.String( at )] = Enumerable.Range( 0, high ).Select( y => Enumerable.Range( 0, wide ).Select( x => zone.String( cells.At( (y * wide + x) * 16 ) ) ?? "" ).ToArray() ).ToArray();
		return null;
	}

	object ReadFile( ZonePtr at )
	{
		if ( zone.Pointer( at.At( 16 ) ) is { } text ) _files[zone.String( at )] = (text, (int)zone.U32( at.At( 8 ) ), (int)zone.U32( at.At( 12 ) ));
		return null;
	}

	public IEnumerable<string> Files => _files.Keys;

	/// <summary>A script or list of the game, or null.</summary>
	public string ReadFile( string path )
	{
		if ( !_files.TryGetValue( path, out var file ) ) return null;
		if ( file.Packed <= 0 ) return Encoding.Latin1.GetString( zone.Bytes( file.At, file.Size ) );
		// Two bytes of zlib header come first
		using var packed = new System.IO.Compression.DeflateStream( new System.IO.MemoryStream( zone.Bytes( file.At, file.Packed )[2..].ToArray() ), System.IO.Compression.CompressionMode.Decompress );
		using var reader = new System.IO.StreamReader( packed, Encoding.Latin1 );
		return reader.ReadToEnd().TrimEnd( '\0' );
	}

	static T Keep<T>( Dictionary<string, T> all, T item, Func<T, string> name )
	{
		// A leading comma marks a reference to an asset in another zone
		if ( name( item ) is { Length: > 0 } n && n[0] != ',' ) all[n] = item;
		return item;
	}

	ZoneImage ReadImage( ZonePtr at )
	{
		var image = new ZoneImage { Name = zone.String( at.At( 32 ) ), Width = zone.U16( at.At( 24 ) ), Height = zone.U16( at.At( 26 ) ) };
		if ( zone.Pointer( at ) is { } data && zone.U32( data.At( 12 ) ) is > 0 and var size )
		{
			image.Format = zone.U32( data.At( 8 ) );
			image.Embedded = zone.Bytes( data.At( 16 ), (int)size ).ToArray();
		}
		return image;
	}

	ZoneMaterial ReadMaterial( ZonePtr at )
	{
		var material = new ZoneMaterial
		{
			Name = zone.String( at ),
			SortKey = zone.U8( at.At( 9 ) ),
			Ground = zone.U32( at.At( 24 ) ) is > 0 and var made ? System.Numerics.BitOperations.TrailingZeroCount( made ) + 1 : 0,
			TechniqueSet = zone.AssetAt<TechniqueSet>( at.At( 88 ) )?.Name ?? ""
		};
		if ( zone.Pointer( at.At( 96 ) ) is { } table )
		{
			material.Textures = new ZoneTexture[zone.U8( at.At( 80 ) )];
			for ( int i = 0; i < material.Textures.Length; i++ )
			{
				var t = table.At( i * TextureSize );
				// Water keeps something else there, which isn't an image
				material.Textures[i] = new( zone.U32( t ), zone.U8( t.At( 7 ) ), zone.AssetAt<ZoneImage>( t.At( 8 ) ) );
			}
		}
		if ( zone.U8( at.At( 82 ) ) > 0 && zone.Pointer( at.At( 112 ) ) is { } states ) material.StateBits = zone.U32( states );
		if ( zone.Pointer( at.At( 104 ) ) is { } settings )
			for ( int i = 0; i < zone.U8( at.At( 81 ) ); i++ )
			{
				var s = settings.At( i * SettingSize );
				var name = Encoding.Latin1.GetString( zone.Bytes( s.At( 4 ), 12 ) ).TrimEnd( '\0' );
				material.Settings[name] = (zone.F32( s.At( 16 ) ), zone.F32( s.At( 20 ) ), zone.F32( s.At( 24 ) ), zone.F32( s.At( 28 ) ));
			}
		return material;
	}

	/// <summary>The triangles of a model for one distance. Several models can share them.</summary>
	internal ZoneSurface[] ReadSurfaces( ZonePtr at, int count )
	{
		if ( zone.Pointer( at.At( 8 ) ) is not { } first ) return [];
		var surfaces = new ZoneSurface[count];
		for ( int i = 0; i < count; i++ )
		{
			var s = first.At( i * SurfaceSize );
			var surface = surfaces[i] = new();
			if ( zone.Pointer( s.At( 40 ) ) is not { } vertices || zone.Pointer( s.At( 16 ) ) is not { } triangles ) continue;
			surface.Vertices = vertices;
			surface.Triangles = triangles;
			surface.VertexCount = zone.U16( s.At( 2 ) );
			surface.TriangleCount = zone.U16( s.At( 4 ) );
			surface.BlendCounts = [zone.U16( s.At( 24 ) ), zone.U16( s.At( 26 ) ), zone.U16( s.At( 28 ) ), zone.U16( s.At( 30 ) )];
			surface.Blend = zone.Pointer( s.At( 32 ) );
			surface.RigidCount = (int)zone.U32( s.At( 48 ) );
			surface.Rigid = zone.Pointer( s.At( 56 ) );
		}
		return surfaces;
	}

	ZoneModel ReadModel( ZonePtr at )
	{
		const int levels = 96;
		var model = new ZoneModel { Name = zone.String( at ), LodCount = zone.U8( at.At( 321 ) ) };

		// The first level of detail is the best one
		int total = zone.U8( at.At( 10 ) ), first = zone.U16( at.At( levels + 6 ) );
		if ( zone.AssetAt<ZoneSurface[]>( at.At( levels + 8 ) ) is { } shared )
		{
			var materials = zone.Pointer( at.At( 88 ) );
			model.Surfaces = new ZoneSurface[Math.Max( 0, Math.Min( shared.Length, total - first ) )];
			for ( int i = 0; i < model.Surfaces.Length; i++ )
				model.Surfaces[i] = shared[i].With( materials is { } m ? zone.AssetAt<ZoneMaterial>( m.At( (first + i) * Zone.Wide ) ) : null );
		}

		int bones = zone.U8( at.At( 8 ) ), roots = zone.U8( at.At( 9 ) );
		if ( bones > 0 && zone.Pointer( at.At( 40 ) ) is { } names && zone.Pointer( at.At( 80 ) ) is { } pose )
		{
			var parents = zone.Pointer( at.At( 48 ) );
			var offsets = zone.Pointer( at.At( 64 ) );
			model.Bones = new ZoneBone[bones];
			for ( int i = 0; i < bones; i++ )
			{
				var b = pose.At( i * 32 );
				model.Bones[i] = new( zone.Word( names.At( i * 2 ) ) is { Length: > 0 } name ? name : $"bone{i}",
					i < roots || parents is not { } p ? -1 : i - zone.U8( p.At( i - roots ) ),
					zone.F32( b ), zone.F32( b.At( 4 ) ), zone.F32( b.At( 8 ) ), zone.F32( b.At( 12 ) ),
					zone.F32( b.At( 16 ) ), zone.F32( b.At( 20 ) ), zone.F32( b.At( 24 ) ) )
				{
					// Three numbers for each bone
					Offset = i >= roots && offsets is { } o ? (zone.F32( o.At( (i - roots) * 12 ) ), zone.F32( o.At( (i - roots) * 12 + 4 ) ), zone.F32( o.At( (i - roots) * 12 + 8 ) )) : default
				};
			}
		}
		return model;
	}
}
