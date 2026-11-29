using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Source1;

/// <summary>
/// A RUI asset (ui v30) as the ui RPaks ship it: a canvas size, a data block (its constants and arguments up front, then the
/// values its compiled function in r2/paks/Win64/ui(NN).dll computes), transforms placing rects on the canvas, styles colouring
/// them and render jobs drawing images or text into them.
/// </summary>
internal sealed class RuiAsset
{
	/// <summary>A placed rect: op 4/6 at a point of its parent (Kind 4) with its size from the size buffer; op 7 between two points.</summary>
	public readonly record struct Transform( int Kind, ushort[] Words );
	public readonly record struct Rotation( int Transform, ushort Turns, ushort PivotX, ushort PivotY );
	public readonly record struct Job( int Type, int Offset, ushort[] Words );

	public string Name { get; init; }
	public Vector2 Size { get; init; }
	public int DataSize { get; init; }
	public byte[] Defaults { get; init; }
	public Dictionary<string, (int Offset, int Type)> Args { get; init; }
	/// <summary>Indexed by transform; the first three are the canvas.</summary>
	public Transform?[] Transforms { get; init; }
	public Rotation[] Rotations { get; init; }
	public ushort[][] Styles { get; init; }
	public Job[] Jobs { get; init; }
}

/// <summary>
/// A RUI font: a face in the font asset's signed distance field atlas. Its characters map through 64-codepoint blocks (a bit
/// per present codepoint and the glyph count before the block); a glyph record holds its advance, its origin in the atlas and
/// its box in ems around that origin, the atlas having <see cref="UvPerEm"/> of itself per em.
/// </summary>
internal sealed class RuiFont
{
	public readonly record struct Glyph( float Advance, Vector2 Origin, Vector4 Box );

	public int Id { get; init; }
	public string Name { get; init; }
	public Vector2 UvPerEm { get; init; }
	public float Ascent { get; init; }
	public float Descent { get; init; }
	public int GlyphBase { get; init; }
	public ushort[] Blocks { get; init; }
	public ushort[] BlockBase { get; init; }
	public ulong[] BlockBits { get; init; }
	public byte[] Glyphs { get; init; }
	/// <summary>The atlas, one byte of distance per texel (R8), shared by every face.</summary>
	public byte[] Atlas { get; init; }
	public int AtlasWidth { get; init; }
	public int AtlasHeight { get; init; }

	public Glyph? Find( int codepoint )
	{
		var block = codepoint >> 6;
		if ( block >= Blocks.Length ) return null;
		var index = Blocks[block];
		if ( index >= BlockBits.Length ) return null;
		var bits = BlockBits[index];
		if ( ((bits >> (codepoint & 63)) & 1) == 0 ) return null;
		var glyph = BlockBase[index] + BitOperations.PopCount( bits & ((1UL << (codepoint & 63)) - 1) ) - GlyphBase;
		if ( glyph < 0 || (glyph + 1) * 32 > Glyphs.Length ) return null;
		var start = glyph * 32;
		float F( int at ) => BinaryPrimitives.ReadSingleLittleEndian( Glyphs.AsSpan( start + at ) );
		return new Glyph( F( 0 ), new Vector2( F( 8 ), F( 12 ) ), new Vector4( F( 16 ), F( 20 ), F( 24 ), F( 28 ) ) );
	}
}

internal sealed partial class RespawnAssets
{
	private static readonly uint Ui = RPakFile.FourCC( "ui\0\0" );
	private static readonly uint FontAsset = RPakFile.FourCC( "font" );
	private static readonly Dictionary<int, int> RuiJobSizes = new() { [0] = 18, [1] = 42 };

	/// <summary>
	/// ui v30: name at 0, defaults at 8, transform ops at 0x10, canvas size at 0x18, argument names at 0x28, arguments (8 bytes a
	/// slot: type, data offset, name offset, hash) at 0x38; slot count, data size and defaults size at 0x40/0x44/0x46; style,
	/// transform and job counts at 0x48/0x4A/0x4C; styles (26 words each) at 0x50 and jobs at 0x58. Transform ops are a byte op
	/// and a byte count, then that many entries: 4 and 6 place a rect at a point of a parent, 7 spans two points, 0x0B turns one.
	/// </summary>
	private static void ReadRui( RPakFile pak, RPakFile.Asset asset, Dictionary<string, RuiAsset> ruis )
	{
		if ( asset.Version != 30 ) return;
		try
		{
			var h = pak.Read( asset.Header, 0x68 ).ToArray();
			int U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( at ) );
			var name = pak.ReadString( pak.ReadPointer( asset.Header, 0 ) );
			if ( string.IsNullOrEmpty( name ) ) return;
			var (slots, dataSize, defaultsSize) = (U16( 0x40 ), U16( 0x44 ), U16( 0x46 ));
			var (styleCount, transformCount, jobCount) = (U16( 0x48 ), U16( 0x4A ), U16( 0x4C ));
			var defaults = defaultsSize > 0 ? pak.Read( pak.ReadPointer( asset.Header, 0x08 ), defaultsSize ).ToArray() : [];

			var args = new Dictionary<string, (int, int)>( StringComparer.OrdinalIgnoreCase );
			var names = pak.ReadPointer( asset.Header, 0x28 );
			var table = pak.Read( pak.ReadPointer( asset.Header, 0x38 ), slots * 8 );
			for ( var i = 0; i < slots; i++ )
			{
				var slot = table.Slice( i * 8, 8 );
				int type = BinaryPrimitives.ReadUInt16LittleEndian( slot ), offset = BinaryPrimitives.ReadUInt16LittleEndian( slot[2..] );
				if ( type == 0 && offset == 0 ) continue;
				if ( names.IsValid && pak.ReadString( names with { Offset = names.Offset + BinaryPrimitives.ReadUInt16LittleEndian( slot[4..] ) } ) is { Length: > 0 } arg )
					args.TryAdd( arg, (offset, type) );
			}

			var transforms = new RuiAsset.Transform?[transformCount];
			var rotations = new List<RuiAsset.Rotation>();
			var ops = pak.Read( pak.ReadPointer( asset.Header, 0x10 ), 2048 );
			for ( int at = 0, next = 3; next < transformCount; )
			{
				int op = ops[at], count = ops[at + 1];
				at += 2;
				var words = op switch { 4 or 6 => 5, 7 => 10, 0xB => 4, _ => -1 };
				if ( words < 0 ) break;
				for ( var i = 0; i < count; i++, at += words * 2 )
				{
					var entry = new ushort[words];
					for ( var w = 0; w < words; w++ ) entry[w] = BinaryPrimitives.ReadUInt16LittleEndian( ops[(at + w * 2)..] );
					if ( op == 0xB ) rotations.Add( new( entry[0], entry[1], entry[2], entry[3] ) );
					else if ( next < transformCount ) transforms[next++] = new( op == 7 ? 7 : 4, entry );
				}
			}

			var styles = new ushort[styleCount][];
			var styleBytes = pak.Read( pak.ReadPointer( asset.Header, 0x50 ), styleCount * 52 );
			for ( var i = 0; i < styleCount; i++ )
			{
				styles[i] = new ushort[26];
				for ( var w = 0; w < 26; w++ ) styles[i][w] = BinaryPrimitives.ReadUInt16LittleEndian( styleBytes[(i * 52 + w * 2)..] );
			}

			var jobs = new RuiAsset.Job[jobCount];
			var jobBytes = pak.Read( pak.ReadPointer( asset.Header, 0x58 ), 2048 );
			for ( int i = 0, at = 0; i < jobCount; i++ )
			{
				int type = BinaryPrimitives.ReadUInt16LittleEndian( jobBytes[at..] );
				if ( !RuiJobSizes.TryGetValue( type, out var size ) ) { Array.Resize( ref jobs, i ); break; }
				var words = new ushort[size / 2];
				for ( var w = 0; w < words.Length; w++ ) words[w] = BinaryPrimitives.ReadUInt16LittleEndian( jobBytes[(at + w * 2)..] );
				jobs[i] = new( type, at, words );
				at += size;
			}

			ruis.TryAdd( name, new RuiAsset
			{
				Name = name,
				Size = new Vector2( BinaryPrimitives.ReadSingleLittleEndian( h.AsSpan( 0x18 ) ), BinaryPrimitives.ReadSingleLittleEndian( h.AsSpan( 0x1C ) ) ),
				DataSize = dataSize,
				Defaults = defaults,
				Args = args,
				Transforms = transforms,
				Rotations = rotations.ToArray(),
				Styles = styles,
				Jobs = jobs,
			} );
		}
		catch ( Exception e ) when ( e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException )
		{
			Log.Trace( $"RUI asset {asset.Guid:X16} was not read: {e.Message}" );
		}
	}

	/// <summary>
	/// font v7: face count at 0, atlas size at 4, the faces (96 bytes each) at 0x10 and the atlas texture's GUID at 0x20, an R8
	/// texture held whole in its CPU page. A face: its name, its id (the u16 at 8, which RUI text styles name), its first glyph's
	/// index at 20, glyph count at 24, uv per em and ascent/descent at 28, then pointers to its block map, block glyph bases,
	/// block bits, metrics, glyph records (32 bytes) and kerning.
	/// </summary>
	private static RuiFont[] ReadFonts( RPakFile pak, RPakFile.Asset asset )
	{
		try
		{
			var h = pak.Read( asset.Header, 0x28 ).ToArray();
			int count = BinaryPrimitives.ReadUInt16LittleEndian( h ), width = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 4 ) ), height = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 6 ) );
			var texture = BinaryPrimitives.ReadUInt64LittleEndian( h.AsSpan( 0x20 ) );
			if ( pak.Assets.FirstOrDefault( a => a.Guid == texture ) is not { Cpu.IsValid: true } atlasAsset || atlasAsset.Guid != texture ) return [];
			var atlas = pak.Read( atlasAsset.Cpu, width * height ).ToArray();
			var faces = pak.ReadPointer( asset.Header, 0x10 );
			var fonts = new RuiFont[count];
			for ( var i = 0; i < count; i++ )
			{
				var face = faces with { Offset = faces.Offset + i * 96 };
				var e = pak.Read( face, 96 ).ToArray();
				float F( int at ) => BinaryPrimitives.ReadSingleLittleEndian( e.AsSpan( at ) );
				RPakFile.PagePtr P( int table ) => pak.ReadPointer( face, 48 + table * 8 );
				var blocks = new ushort[1024];
				var blockBytes = pak.Read( P( 0 ), 2048 );
				for ( var b = 0; b < 1024; b++ ) blocks[b] = BinaryPrimitives.ReadUInt16LittleEndian( blockBytes[(b * 2)..] );
				var used = blocks.Max() + 1;
				var bases = new ushort[used];
				var baseBytes = pak.Read( P( 1 ), used * 2 );
				for ( var b = 0; b < used; b++ ) bases[b] = BinaryPrimitives.ReadUInt16LittleEndian( baseBytes[(b * 2)..] );
				var bits = new ulong[used];
				var bitBytes = pak.Read( P( 2 ), used * 8 );
				for ( var b = 0; b < used; b++ ) bits[b] = BinaryPrimitives.ReadUInt64LittleEndian( bitBytes[(b * 8)..] );
				var glyphCount = BinaryPrimitives.ReadInt32LittleEndian( e.AsSpan( 24 ) );
				fonts[i] = new RuiFont
				{
					Id = BinaryPrimitives.ReadUInt16LittleEndian( e.AsSpan( 8 ) ),
					Name = pak.ReadString( pak.ReadPointer( face, 0 ) ),
					GlyphBase = BinaryPrimitives.ReadInt32LittleEndian( e.AsSpan( 20 ) ),
					UvPerEm = new Vector2( F( 28 ), F( 32 ) ),
					Ascent = F( 36 ),
					Descent = F( 40 ),
					Blocks = blocks,
					BlockBase = bases,
					BlockBits = bits,
					Glyphs = pak.Read( P( 4 ), glyphCount * 32 ).ToArray(),
					Atlas = atlas,
					AtlasWidth = width,
					AtlasHeight = height,
				};
			}
			return fonts;
		}
		catch ( Exception e ) when ( e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException )
		{
			Log.Trace( $"RUI fonts were not read: {e.Message}" );
			return [];
		}
	}

	/// <summary>
	/// A pak's data with its RUI assets and fonts. A hotloaded session may hold pak data read before those were, so that pak is
	/// read again once for them.
	/// </summary>
	private PakData RuiData( int pak ) => Extract( pak ) is { Ruis: not null } data ? data : RuiPaks.GetOrCreateValue( this ).GetOrAdd( pak, Load );
	// Static: a hotloaded instance doesn't run new field initializers.
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RespawnAssets, System.Collections.Concurrent.ConcurrentDictionary<int, PakData>> RuiPaks = new();

	private IEnumerable<int> UiPaks() => Enumerable.Range( 0, _paks.Count ).Where( pak => Path.GetFileName( _paks[pak] ).StartsWith( "ui", StringComparison.OrdinalIgnoreCase ) );

	/// <summary>A RUI asset by name ("r101_ammo_counter"), from the ui RPaks; null when they lack it.</summary>
	public RuiAsset GetRui( string name ) =>
		UiPaks().Select( pak => RuiData( pak ).Ruis.GetValueOrDefault( name ) ).FirstOrDefault( rui => rui is not null );

	/// <summary>The RUI font face a text style names by id.</summary>
	public RuiFont GetRuiFont( int id ) =>
		UiPaks().SelectMany( pak => RuiData( pak ).Fonts ?? [] ).FirstOrDefault( font => font.Id == id );

	/// <summary>Where a UI image sits in its atlas, without reading the atlas back.</summary>
	public bool TryGetUiImage( string name, out UiImage image )
	{
		foreach ( var pak in UiPaks() )
			if ( Extract( pak ).UiImages?.TryGetValue( name, out image ) == true )
				return true;
		image = default;
		return false;
	}
}
