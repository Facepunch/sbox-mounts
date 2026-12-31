using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using System.Text;

namespace Respawn;

/// <summary>
/// An Apex Legends RUI asset (<c>ui</c> v43) decoded from <c>ui(01).rpak</c>: canvas size, default data block,
/// argument slots, v43 transform ops (0x00/0x02/0x04/0x08/0x0C/0x0D), 68-byte styles (34 words), and render jobs
/// (Type 0 Text = 28B, Type 1 Image = 50B, Type 2 Shape = 30B).
/// </summary>
internal sealed class ApexRuiAsset
{
	public readonly record struct ArgSlot( int Type, int Offset, int NameOffset, ushort Hash )
	{
		public int DataType => Type & 0xFF;
		public int VarType => (Type >> 8) & 0xFF;
	}
	public readonly record struct SymTab( ushort HashBegin, ushort HashCount, byte MagicScale, byte MagicBias );
	public readonly record struct AnimCurve( int NumFrames, int NumDims, bool IsCubic, float[] Data )
	{
		public Vector4 Evaluate( float time )
		{
			if ( Data is null || NumFrames <= 0 || NumDims <= 0 ) return default;
			if ( NumFrames == 1 ) return ReadVec( NumFrames, 0 );

			int seg = 0;
			float t;
			float dt;
			float t0 = Data[0];
			if ( t0 < time )
			{
				float tLast = Data[NumFrames - 1];
				if ( time < tLast )
				{
					float t1 = Data[1];
					if ( time > t1 )
					{
						for ( int i = 2; i < NumFrames; i++ )
						{
							t0 = t1;
							seg++;
							t1 = Data[i];
							if ( time <= t1 ) break;
						}
					}
					dt = t1 - t0;
					t = dt > 1e-9f ? (time - t0) / dt : 0f;
				}
				else
				{
					seg = NumFrames - 2;
					t = 1f;
					dt = 1f;
				}
			}
			else
			{
				t = 0f;
				dt = 0f;
			}

			if ( IsCubic )
			{
				float t2 = t * t;
				float tm1 = t - 1f;
				float tm1Sq = tm1 * tm1;
				float wf0 = (2f * t + 1f) * tm1Sq;
				float wm0 = tm1Sq * dt * t;
				float wf1 = (3f - 2f * t) * t2;
				float wm1 = t2 * dt * tm1;
				int baseIdx = NumFrames + 2 * seg * NumDims;
				return ReadVec( baseIdx, 0 ) * wf0
					+ ReadVec( baseIdx, NumDims ) * wm0
					+ ReadVec( baseIdx, 2 * NumDims ) * wf1
					+ ReadVec( baseIdx, 3 * NumDims ) * wm1;
			}
			else
			{
				int baseIdx = NumFrames + seg * NumDims;
				return ReadVec( baseIdx, 0 ) * (1f - t) + ReadVec( baseIdx, NumDims ) * t;
			}
		}

		private Vector4 ReadVec( int baseIdx, int offset )
		{
			int idx = baseIdx + offset;
			float x = (uint)idx < (uint)Data.Length ? Data[idx] : 0f;
			float y = NumDims > 1 && (uint)(idx + 1) < (uint)Data.Length ? Data[idx + 1] : 0f;
			float z = NumDims > 2 && (uint)(idx + 2) < (uint)Data.Length ? Data[idx + 2] : 0f;
			float w = NumDims > 3 && (uint)(idx + 3) < (uint)Data.Length ? Data[idx + 3] : 1f;
			return new Vector4( x, y, z, w );
		}
	}
	public readonly record struct LayoutCmd( int Op, ushort[] Words );
	public readonly record struct Transform( int Kind, ushort[] Words );
	public readonly record struct Rotation( int Transform, ushort Turns, ushort PivotX, ushort PivotY );
	public readonly record struct Nest( int TargetTransform, int FirstTransform, int EndTransform );
	public readonly record struct Job( int Type, int Offset, ushort[] Words );

	public string Name { get; init; }
	public Vector2 Size { get; init; }
	public int DataSize { get; init; }
	public byte[] Defaults { get; init; }
	/// <summary>Static default text strings baked as RPak pointers inside <see cref="Defaults"/>, keyed by data offset.</summary>
	public Dictionary<int, string> DefaultStrings { get; init; }
	/// <summary>Argument slots sorted by <see cref="ArgSlot.NameOffset"/> (matching declaration order in the .rui source).</summary>
	public ArgSlot[] Args { get; init; }
	/// <summary>Raw argument hash table preserving native symbol-table slot indices for exact name hashing.</summary>
	public ArgSlot[] VarHash { get; init; }
	/// <summary>Root symbol table metadata for exact hash-based variable lookup.</summary>
	public SymTab RootSymTab { get; init; }
	/// <summary>Embedded linear and cubic Hermite animation curves (1D..4D) evaluated by RUI layout scripts.</summary>
	public AnimCurve[] Anims { get; init; }
	public LayoutCmd[] LayoutCmds { get; init; }
	public Transform?[] Transforms { get; init; }
	public Rotation[] Rotations { get; init; }
	public Nest[] Nests { get; init; }
	public ushort[][] Styles { get; init; }
	public Job[] Jobs { get; init; }
	/// <summary>Raw transform-op byte stream for partial/full RUI transform evaluation.</summary>
	public byte[] TransformOpBytes { get; init; }

	/// <summary>Resolves a RUI argument by its exact native symbol-table hash.</summary>
	public bool TryLookupVar( string name, out ArgSlot slot, byte varType = 0 )
	{
		slot = default;
		if ( string.IsNullOrEmpty( name ) || VarHash is null || RootSymTab.HashCount == 0 ) return false;
		uint h = varType;
		foreach ( var ch in name )
		{
			uint v12 = h >> 20;
			uint v13 = unchecked( (uint)(RootSymTab.MagicBias + h * RootSymTab.MagicScale + (sbyte)ch) );
			h = v12 ^ v13;
		}
		var idx = RootSymTab.HashBegin + (int)(h & (uint)(RootSymTab.HashCount - 1));
		if ( (uint)idx >= (uint)VarHash.Length ) return false;
		var candidate = VarHash[idx];
		if ( candidate.Hash != (ushort)(h >> 4) || candidate.VarType != varType ) return false;
		slot = candidate;
		return true;
	}
}

/// <summary>
/// An Apex Legends SDF font face (<c>font</c> v12) from <c>ui(01).rpak</c>.
/// Each 144-byte face entry indexes its 64-codepoint bitmask blocks starting at <see cref="CodepointOffset"/> (10)
/// and reads 36-byte glyph records (advance at +0, atlas origin at +12/+16, em-space bounding box at +20..+32)
/// into the shared 8192px R8 signed-distance-field atlas texture.
/// </summary>
internal sealed class ApexRuiFont
{
	public readonly record struct Glyph( float Advance, Vector2 Origin, Vector4 Box );

	public int Id { get; init; }
	public string Name { get; init; }
	public int CodepointOffset { get; init; }
	public Vector2 UvPerEm { get; init; }
	public float Ascent { get; init; }
	public float Descent { get; init; }
	public ushort[] Blocks { get; init; }
	public ushort[] BlockBase { get; init; }
	public ulong[] BlockBits { get; init; }
	public byte[] Glyphs { get; init; }
	public byte[] Atlas { get; init; }
	public int AtlasWidth { get; init; }
	public int AtlasHeight { get; init; }

	public Glyph? Find( int codepoint )
	{
		var cp = codepoint - CodepointOffset;
		if ( cp < 0 ) return null;
		var block = cp >> 6;
		if ( block >= Blocks.Length ) return null;
		var index = Blocks[block];
		if ( index >= BlockBits.Length ) return null;
		var bits = BlockBits[index];
		var bit = cp & 63;
		if ( ((bits >> bit) & 1UL) == 0 ) return null;
		var glyph = BlockBase[index] + BitOperations.PopCount( bits & ((1UL << bit) - 1UL) );
		if ( glyph < 0 || (glyph + 1) * 36 > Glyphs.Length ) return null;
		var start = glyph * 36;
		float F( int at ) => BinaryPrimitives.ReadSingleLittleEndian( Glyphs.AsSpan( start + at ) );
		return new Glyph( F( 0 ), new Vector2( F( 12 ), F( 16 ) ), new Vector4( F( 20 ), F( 24 ), F( 28 ), F( 32 ) ) );
	}
}

/// <summary>
/// An Apex Legends RTK layout/style asset (<c>rtk</c> v2) from <c>ui(01).rpak</c>, ready for menu/HUD RTK consumers.
/// </summary>
internal sealed class ApexRtkAsset
{
	public ulong Guid { get; init; }
	public string Name { get; init; }
	public string SourcePath { get; init; }
	public byte[] RawData { get; init; }
	public byte[] CompiledData { get; init; }
}

internal sealed partial class ApexAssets
{
	private static readonly uint RuiFourCC = RPakFile.FourCC( "ui\0\0" );
	private static readonly uint FontFourCC = RPakFile.FourCC( "font" );
	private static readonly uint RtkFourCC = RPakFile.FourCC( "rtk\0" );

	private Dictionary<string, RPakFile.Asset> _ruiAssetsByName;
	private Dictionary<string, RPakFile.Asset> _rtkAssetsByName;
	private readonly ConcurrentDictionary<string, ApexRuiAsset> _ruiCache = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, ApexRtkAsset> _rtkCache = new( StringComparer.OrdinalIgnoreCase );
	private Dictionary<int, ApexRuiFont> _ruiFonts;
	private bool _ruiIndexBuilt;

	private void EnsureRuiIndexBuilt()
	{
		if ( _ruiIndexBuilt ) return;
		EnsureUiPakLoaded();
		lock ( _uiPakLock )
		{
			if ( _ruiIndexBuilt ) return;
			_ruiAssetsByName = new Dictionary<string, RPakFile.Asset>( StringComparer.OrdinalIgnoreCase );
			_rtkAssetsByName = new Dictionary<string, RPakFile.Asset>( StringComparer.OrdinalIgnoreCase );
			_ruiFonts = new Dictionary<int, ApexRuiFont>();
			if ( _uiPak is not null )
			{
				foreach ( var asset in _uiPak.Assets )
				{
					try
					{
						if ( asset.Type == RuiFourCC && asset.Version == 43 && asset.HeaderSize >= 120 )
						{
							var name = _uiPak.ReadString( _uiPak.ReadPointer( asset.Header, 0 ) );
							if ( !string.IsNullOrEmpty( name ) )
								_ruiAssetsByName.TryAdd( name, asset );
						}
						else if ( asset.Type == RtkFourCC && asset.Version == 2 && asset.HeaderSize >= 48 )
						{
							var name = _uiPak.ReadString( _uiPak.ReadPointer( asset.Header, 0 ) );
							if ( !string.IsNullOrEmpty( name ) )
								_rtkAssetsByName.TryAdd( name, asset );
						}
						else if ( asset.Type == FontFourCC && asset.Version == 12 && asset.HeaderSize >= 88 )
						{
							foreach ( var font in ReadApexFonts( _uiPak, asset ) )
								_ruiFonts.TryAdd( font.Id, font );
						}
					}
					catch ( Exception e ) when ( e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException )
					{
						Log.Trace( $"Apex RUI index skip {asset.Guid:X16}: {e.Message}" );
					}
				}
			}
			_ruiIndexBuilt = true;
		}
	}

	/// <summary>Returns a decoded Apex Legends <c>ui</c> v43 RUI asset by name (e.g. <c>"r101_ammo_counter"</c>).</summary>
	public ApexRuiAsset GetRui( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return null;
		var clean = name.Trim().Replace( '\\', '/' );
		if ( clean.StartsWith( "ui/", StringComparison.OrdinalIgnoreCase ) ) clean = clean[3..];
		if ( clean.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) ) clean = clean[..^5];
		return _ruiCache.GetOrAdd( clean, key =>
		{
			EnsureRuiIndexBuilt();
			if ( _uiPak is null || _ruiAssetsByName is null || !_ruiAssetsByName.TryGetValue( key, out var asset ) )
				return null;
			return ReadApexRui( _uiPak, asset, key );
		} );
	}

	/// <summary>Returns an Apex Legends <c>font</c> v12 SDF face by numeric face ID, falling back to face 11/26 if needed.</summary>
	public ApexRuiFont GetRuiFont( int id )
	{
		EnsureRuiIndexBuilt();
		if ( _ruiFonts is null || _ruiFonts.Count == 0 ) return null;
		if ( _ruiFonts.TryGetValue( id, out var f ) ) return f;
		if ( _ruiFonts.TryGetValue( 26, out var bold ) ) return bold;
		if ( _ruiFonts.TryGetValue( 11, out var reg ) ) return reg;
		return _ruiFonts.Values.FirstOrDefault();
	}

	/// <summary>Resolves Apex RUI named font styles (<c>"DefaultBoldFont"</c>, <c>"DefaultRegularFont"</c>, etc.) to face IDs.</summary>
	public static int ResolveRuiFontId( string fontName )
	{
		if ( string.IsNullOrEmpty( fontName ) ) return 26;
		if ( fontName.Contains( "Arame", StringComparison.OrdinalIgnoreCase ) ) return 19;
		if ( fontName.Contains( "Bold", StringComparison.OrdinalIgnoreCase ) ) return 26;
		if ( fontName.Contains( "Italic", StringComparison.OrdinalIgnoreCase ) ) return 22;
		if ( fontName.Contains( "Mono", StringComparison.OrdinalIgnoreCase ) || fontName.Contains( "Fixed", StringComparison.OrdinalIgnoreCase ) ) return 14;
		if ( fontName.Contains( "Display", StringComparison.OrdinalIgnoreCase ) || fontName.Contains( "Title", StringComparison.OrdinalIgnoreCase ) ) return 19;
		return 26;
	}

	/// <summary>Returns a decoded Apex Legends <c>rtk</c> v2 layout/style asset by name.</summary>
	public ApexRtkAsset GetRtk( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return null;
		var clean = name.Trim().Replace( '/', '\\' );
		return _rtkCache.GetOrAdd( clean, key =>
		{
			EnsureRuiIndexBuilt();
			if ( _uiPak is null || _rtkAssetsByName is null || !_rtkAssetsByName.TryGetValue( key, out var asset ) )
				return null;
			return ReadApexRtk( _uiPak, asset );
		} );
	}

	public IReadOnlyCollection<string> ListRuiNames()
	{
		EnsureRuiIndexBuilt();
		return _ruiAssetsByName?.Keys ?? (IReadOnlyCollection<string>)Array.Empty<string>();
	}

	public IReadOnlyCollection<string> ListRtkNames()
	{
		EnsureRuiIndexBuilt();
		return _rtkAssetsByName?.Keys ?? (IReadOnlyCollection<string>)Array.Empty<string>();
	}

	/// <summary>Loads an Apex <c>uiia</c> v2 UI image by direct GUID (fast path used by real RUI code) or path fallback.</summary>
	public Texture LoadUiIconByGuid( ulong guid, string fallbackPath = null )
	{
		if ( guid != 0 )
		{
			var key = $"guid:{guid:X16}";
			var tex = _uiIcons.GetOrAdd( key, _ =>
			{
				EnsureUiPakLoaded();
				if ( _uiImagesByGuid is null || !_uiImagesByGuid.TryGetValue( guid, out var entry ) )
					return null;
				return ApexUiImage.LoadUiIcon( _fileSystem, entry.Pak, entry.Asset, $"respawn/r5/ui/{guid:X16}.vtex" );
			} );
			if ( tex is not null ) return tex;
		}
		return string.IsNullOrEmpty( fallbackPath ) ? null : LoadUiIcon( fallbackPath );
	}

	private static ApexRuiAsset ReadApexRui( RPakFile pak, RPakFile.Asset asset, string name )
	{
		try
		{
			var h = pak.Read( asset.Header, 128 ).ToArray();
			int U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( at ) );
			var canvasW = BinaryPrimitives.ReadSingleLittleEndian( h.AsSpan( 0x18 ) );
			var canvasH = BinaryPrimitives.ReadSingleLittleEndian( h.AsSpan( 0x1C ) );
			if ( canvasW <= 0 || canvasH <= 0 ) { canvasW = 512; canvasH = 512; }

			var slots = U16( 0x48 );
			var animCount = U16( 0x4A );
			var dataSize = U16( 0x4C );
			var defaultsSize = U16( 0x4E );
			var styleCount = U16( 0x50 );
			var transformCount = U16( 0x52 );
			var jobCount = U16( 0x54 );
			var symTabCount = U16( 0x56 );

			var defaultsPtr = pak.ReadPointer( asset.Header, 0x08 );
			var defaults = defaultsSize > 0 && defaultsPtr.IsValid ? pak.Read( defaultsPtr, defaultsSize ).ToArray() : [];

			ApexRuiAsset.SymTab rootSymTab = default;
			var symTabPtr = pak.ReadPointer( asset.Header, 0x30 );
			if ( symTabCount > 0 && symTabPtr.IsValid && (symTabPtr.Index != 0 || symTabPtr.Offset != 0) )
			{
				var symBytes = pak.Read( symTabPtr, 6 );
				if ( symBytes.Length >= 6 )
				{
					rootSymTab = new ApexRuiAsset.SymTab(
						BinaryPrimitives.ReadUInt16LittleEndian( symBytes ),
						BinaryPrimitives.ReadUInt16LittleEndian( symBytes[2..] ),
						symBytes[4],
						symBytes[5] );
				}
			}

			var argsList = new List<ApexRuiAsset.ArgSlot>();
			var varHash = slots > 0 ? new ApexRuiAsset.ArgSlot[slots] : [];
			var tablePtr = pak.ReadPointer( asset.Header, 0x38 );
			if ( slots > 0 && tablePtr.IsValid )
			{
				var tbl = pak.Read( tablePtr, slots * 8 );
				for ( var i = 0; i < slots; i++ )
				{
					var s = tbl.Slice( i * 8, 8 );
					int type = BinaryPrimitives.ReadUInt16LittleEndian( s );
					int ofs = BinaryPrimitives.ReadUInt16LittleEndian( s[2..] );
					int nofs = BinaryPrimitives.ReadUInt16LittleEndian( s[4..] );
					ushort hash = BinaryPrimitives.ReadUInt16LittleEndian( s[6..] );
					var entry = new ApexRuiAsset.ArgSlot( type, ofs, nofs, hash );
					varHash[i] = entry;
					if ( type == 0 && ofs == 0 ) continue;
					argsList.Add( entry );
				}
				argsList.Sort( ( a, b ) => a.NameOffset.CompareTo( b.NameOffset ) );
			}

			var anims = Array.Empty<ApexRuiAsset.AnimCurve>();
			var animsPtr = pak.ReadPointer( asset.Header, 0x70 );
			if ( animCount > 0 && animsPtr.IsValid && (animsPtr.Index != 0 || animsPtr.Offset != 0) )
			{
				var animBytes = pak.Read( animsPtr, animCount * 16 );
				if ( animBytes.Length >= animCount * 16 )
				{
					anims = new ApexRuiAsset.AnimCurve[animCount];
					for ( var i = 0; i < animCount; i++ )
					{
						var rec = animBytes.Slice( i * 16, 16 );
						int numFrames = (int)BinaryPrimitives.ReadUInt32LittleEndian( rec );
						int numDims = BinaryPrimitives.ReadUInt16LittleEndian( rec[4..] );
						bool isCubic = BinaryPrimitives.ReadUInt16LittleEndian( rec[6..] ) != 0;
						var rawPtr = pak.ReadPointer( animsPtr, i * 16 + 8 );
						if ( numFrames <= 0 || numFrames > 4096 || numDims is < 1 or > 4 || !rawPtr.IsValid )
							continue;
						int floatsPerFrame = isCubic ? 2 * numDims : numDims;
						int totalFloats = numFrames + numFrames * floatsPerFrame;
						var rawBytes = pak.Read( rawPtr, totalFloats * 4 );
						if ( rawBytes.Length < totalFloats * 4 ) continue;
						var values = new float[totalFloats];
						for ( var f = 0; f < totalFloats; f++ )
							values[f] = BinaryPrimitives.ReadSingleLittleEndian( rawBytes[(f * 4)..] );
						anims[i] = new ApexRuiAsset.AnimCurve( numFrames, numDims, isCubic, values );
					}
				}
			}

			var tfPtr = pak.ReadPointer( asset.Header, 0x10 );
			var tfAvail = tfPtr.IsValid ? Math.Min( pak.PageSize( tfPtr.Index ) - tfPtr.Offset, 32768 ) : 0;
			var tfBytes = tfAvail > 0 ? pak.Read( tfPtr, tfAvail ).ToArray() : [];

			var layoutCmds = new List<ApexRuiAsset.LayoutCmd>();
			var transforms = new ApexRuiAsset.Transform?[Math.Max( transformCount, 3 )];
			var rotations = new List<ApexRuiAsset.Rotation>();
			var nests = new List<ApexRuiAsset.Nest>();
			int tfEnd = 0;
			for ( int at = 0, next = 3; at < tfBytes.Length; )
			{
				int op = tfBytes[at];
				if ( op == 0x00 )
				{
					// Op 0x00 (ZeroPin_AutoSize): allocates 1 local sub-tree root transform at `next` (no count byte).
					layoutCmds.Add( new( 0x00, [] ) );
					if ( next < transforms.Length )
						transforms[next++] = new( 0x00, [] );
					at += 1;
					tfEnd = at;
					if ( next >= transformCount && (at >= tfBytes.Length || (tfBytes[at] != 0x0C && tfBytes[at] != 0x0D)) )
						break;
					continue;
				}
				if ( at + 2 > tfBytes.Length ) break;
				int count = tfBytes[at + 1];
				int words = op switch
				{
					0x01 => 1, // HalfPin_Clone (toXfrmIdx0)
					>= 0x02 and <= 0x07 => 6,
					>= 0x08 and <= 0x0A => 11,
					0x0B => 16,
					0x0C => 4,
					0x0D => 3,
					_ => -1
				};
				if ( words < 0 || count == 0 || at + 2 + count * words * 2 > tfBytes.Length ) break;
				at += 2;
				for ( var i = 0; i < count; i++, at += words * 2 )
				{
					var entry = new ushort[words];
					for ( var w = 0; w < words; w++ )
						entry[w] = BinaryPrimitives.ReadUInt16LittleEndian( tfBytes.AsSpan( at + w * 2 ) );
					layoutCmds.Add( new( op, entry ) );
					if ( op == 0x0C )
						rotations.Add( new( entry[0], entry[1], entry[2], entry[3] ) );
					else if ( op == 0x0D )
						nests.Add( new( entry[0], entry[1], entry[2] ) );
					else if ( next < transforms.Length )
						transforms[next++] = new( op, entry );
				}
				tfEnd = at;
				if ( next >= transformCount && (at >= tfBytes.Length || (tfBytes[at] != 0x0C && tfBytes[at] != 0x0D)) )
					break;
			}
			var trimmedTfBytes = tfEnd > 0 ? tfBytes[..tfEnd] : tfBytes;

			var styles = new ushort[styleCount][];
			var stylePtr = pak.ReadPointer( asset.Header, 0x60 );
			if ( styleCount > 0 && stylePtr.IsValid )
			{
				var styleBytes = pak.Read( stylePtr, styleCount * 68 );
				for ( var i = 0; i < styleCount; i++ )
				{
					styles[i] = new ushort[34];
					for ( var w = 0; w < 34; w++ )
						styles[i][w] = BinaryPrimitives.ReadUInt16LittleEndian( styleBytes[(i * 68 + w * 2)..] );
				}
			}

			var jobs = new List<ApexRuiAsset.Job>( jobCount );
			var jobPtr = pak.ReadPointer( asset.Header, 0x68 );
			if ( jobCount > 0 && jobPtr.IsValid )
			{
				var jobAvail = Math.Min( pak.PageSize( jobPtr.Index ) - jobPtr.Offset, 65536 );
				var jobBytes = pak.Read( jobPtr, jobAvail );
				for ( int i = 0, at = 0; i < jobCount && at + 2 <= jobBytes.Length; i++ )
				{
					int type = BinaryPrimitives.ReadUInt16LittleEndian( jobBytes[at..] );
					int size = type switch { 0 => 28, 1 => 50, 2 or 3 => 30, _ => -1 };
					if ( size < 0 || at + size > jobBytes.Length ) break;
					var words = new ushort[size / 2];
					for ( var w = 0; w < words.Length; w++ )
						words[w] = BinaryPrimitives.ReadUInt16LittleEndian( jobBytes[(at + w * 2)..] );
					jobs.Add( new( type, at, words ) );
					at += size;
				}
			}

			var defaultStrings = new Dictionary<int, string>();
			if ( defaults.Length >= 8 && defaultsPtr.IsValid )
			{
				foreach ( var job in jobs )
				{
					if ( job.Type != 0 || job.Words.Length <= 6 ) continue;
					int textOfs = job.Words[6];
					if ( textOfs + 8 > defaults.Length || defaultStrings.ContainsKey( textOfs ) ) continue;
					var strPtr = pak.ReadPointer( defaultsPtr, textOfs );
					if ( !strPtr.IsValid ) continue;
					var text = pak.ReadString( strPtr );
					if ( !string.IsNullOrEmpty( text ) )
						defaultStrings[textOfs] = text;
				}
			}

			return new ApexRuiAsset
			{
				Name = name,
				Size = new Vector2( canvasW, canvasH ),
				DataSize = Math.Max( dataSize, defaults.Length ),
				Defaults = defaults,
				DefaultStrings = defaultStrings.Count > 0 ? defaultStrings : null,
				Args = argsList.ToArray(),
				VarHash = varHash,
				RootSymTab = rootSymTab,
				Anims = anims,
				LayoutCmds = layoutCmds.ToArray(),
				Transforms = transforms,
				Rotations = rotations.ToArray(),
				Nests = nests.ToArray(),
				Styles = styles,
				Jobs = jobs.ToArray(),
				TransformOpBytes = trimmedTfBytes,
			};
		}
		catch ( Exception e ) when ( e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException )
		{
			Log.Trace( $"Apex RUI '{name}' parse failed: {e.Message}" );
			return null;
		}
	}

	private static ApexRuiFont[] ReadApexFonts( RPakFile pak, RPakFile.Asset asset )
	{
		var h = pak.Read( asset.Header, 104 ).ToArray();
		int faceCount = BinaryPrimitives.ReadUInt16LittleEndian( h );
		int width = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 4 ) );
		int height = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 6 ) );
		var texGuid = BinaryPrimitives.ReadUInt64LittleEndian( h.AsSpan( 0x48 ) );
		if ( faceCount <= 0 || width <= 0 || height <= 0 ) return [];

		var atlasAsset = pak.Assets.FirstOrDefault( a => a.Guid == texGuid );
		if ( atlasAsset.Guid != texGuid || !atlasAsset.Cpu.IsValid ) return [];
		var atlas = pak.Read( atlasAsset.Cpu, width * height ).ToArray();

		var facesPtr = pak.ReadPointer( asset.Header, 0x38 );
		if ( !facesPtr.IsValid ) return [];

		var result = new List<ApexRuiFont>( faceCount );
		for ( var i = 0; i < faceCount; i++ )
		{
			var fp = facesPtr with { Offset = facesPtr.Offset + i * 144 };
			var e = pak.Read( fp, 144 ).ToArray();
			float F( int at ) => BinaryPrimitives.ReadSingleLittleEndian( e.AsSpan( at ) );
			int id = BinaryPrimitives.ReadUInt16LittleEndian( e.AsSpan( 8 ) );
			int cpOffset = BinaryPrimitives.ReadInt32LittleEndian( e.AsSpan( 0x14 ) );
			int glyphCount = BinaryPrimitives.ReadInt32LittleEndian( e.AsSpan( 0x18 ) );
			if ( glyphCount <= 0 || glyphCount > 65536 ) continue;

			var blocksPtr = pak.ReadPointer( fp, 0x40 );
			var basePtr = pak.ReadPointer( fp, 0x50 );
			var bitsPtr = pak.ReadPointer( fp, 0x60 );
			var glyphsPtr = pak.ReadPointer( fp, 0x78 );
			if ( !blocksPtr.IsValid || !basePtr.IsValid || !bitsPtr.IsValid || !glyphsPtr.IsValid ) continue;

			var blocksBytesLen = Math.Min( 2048, Math.Max( 2, basePtr.Offset - blocksPtr.Offset ) );
			var blockCount = blocksBytesLen / 2;
			var blocks = new ushort[blockCount];
			var blockSpan = pak.Read( blocksPtr, blockCount * 2 );
			int maxIdx = 0;
			for ( var b = 0; b < blockCount; b++ )
			{
				blocks[b] = BinaryPrimitives.ReadUInt16LittleEndian( blockSpan[(b * 2)..] );
				if ( blocks[b] > maxIdx ) maxIdx = blocks[b];
			}
			var used = maxIdx + 1;
			var bases = new ushort[used];
			var baseSpan = pak.Read( basePtr, used * 2 );
			for ( var b = 0; b < used; b++ ) bases[b] = BinaryPrimitives.ReadUInt16LittleEndian( baseSpan[(b * 2)..] );
			var bits = new ulong[used];
			var bitSpan = pak.Read( bitsPtr, used * 8 );
			for ( var b = 0; b < used; b++ ) bits[b] = BinaryPrimitives.ReadUInt64LittleEndian( bitSpan[(b * 8)..] );

			result.Add( new ApexRuiFont
			{
				Id = id,
				Name = pak.ReadString( pak.ReadPointer( fp, 0 ) ) ?? $"font_{id}",
				CodepointOffset = cpOffset,
				UvPerEm = new Vector2( F( 0x20 ), F( 0x24 ) ),
				Ascent = F( 0x28 ),
				Descent = F( 0x2C ),
				Blocks = blocks,
				BlockBase = bases,
				BlockBits = bits,
				Glyphs = pak.Read( glyphsPtr, glyphCount * 36 ).ToArray(),
				Atlas = atlas,
				AtlasWidth = width,
				AtlasHeight = height,
			} );
		}
		return result.ToArray();
	}

	private static ApexRtkAsset ReadApexRtk( RPakFile pak, RPakFile.Asset asset )
	{
		var h = pak.Read( asset.Header, 48 ).ToArray();
		var name = pak.ReadString( pak.ReadPointer( asset.Header, 0x00 ) );
		var src = pak.ReadString( pak.ReadPointer( asset.Header, 0x08 ) );
		var dataPtr = pak.ReadPointer( asset.Header, 0x10 );
		var dataSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( h.AsSpan( 0x18 ) );
		var compPtr = pak.ReadPointer( asset.Header, 0x28 );
		byte[] raw = dataPtr.IsValid && dataSize > 0 && dataSize < 1024 * 1024 ? pak.Read( dataPtr, Math.Min( dataSize, pak.PageSize( dataPtr.Index ) - dataPtr.Offset ) ).ToArray() : [];
		byte[] comp = compPtr.IsValid && dataSize > 0 && dataSize < 1024 * 1024 ? pak.Read( compPtr, Math.Min( dataSize, pak.PageSize( compPtr.Index ) - compPtr.Offset ) ).ToArray() : [];
		return new ApexRtkAsset
		{
			Guid = asset.Guid,
			Name = name ?? "",
			SourcePath = src ?? "",
			RawData = raw,
			CompiledData = comp,
		};
	}
}
