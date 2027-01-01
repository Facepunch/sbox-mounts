using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IWEngine.ModernWarfare2.Formats;

/// <summary>A location in one of a zone's memory blocks.</summary>
public readonly record struct ZonePtr( int Block, int Offset )
{
	public ZonePtr At( int delta ) => new( Block, Offset + delta );
}

/// <summary>
/// Walks an unpacked zone the way the game loads it. Data is stored in the order it is loaded with no
/// lengths to skip by, so every structure has to be visited to find the next one, see Zone.Walk.cs.
/// Assets we understand are handed to <see cref="ZoneAssets"/> while their header is still in memory.
/// </summary>
/// <remarks>This is the game's present 64-bit version, where pointers take eight bytes.</remarks>
public sealed partial class Zone
{
	const int Temp = 0, Runtime = 2, Virtual = 3, Vertex = 6, Index = 7, Blocks = 8;
	const ulong Follows = ulong.MaxValue, FollowsShared = ulong.MaxValue - 1;
	internal const int HeadSize = 8 + Blocks * 4;
	/// <summary>How much a pointer takes.</summary>
	public const int Wide = 8;

	byte[] _image;
	readonly byte[][] _blocks = new byte[Blocks][];
	readonly int[] _sizes = new int[Blocks];
	readonly int[] _positions = new int[Blocks];
	readonly Stack<(int Block, int Saved)> _stack = [];
	int _cursor;

	readonly Dictionary<ZonePtr, object> _assetAtSlot = [];
	readonly Dictionary<ZonePtr, object> _assetAtAlias = [];
	readonly HashSet<ZonePtr> _aliases = [];

	public string Name { get; }
	public ZoneAssets Assets { get; }
	public string[] ScriptStrings { get; private set; } = [];
	/// <summary>Bytes left over after the walk. Zero when every structure was understood.</summary>
	public int Remaining { get; }

	public static Zone Load( string path, byte[] file ) => new( Path.GetFileNameWithoutExtension( path ), FastFile.Unpack( file ) );

	Zone( string name, byte[] image )
	{
		Name = name;
		_image = image;
		Assets = new ZoneAssets( this );
		for ( int i = 0; i < Blocks; i++ )
		{
			_sizes[i] = BitConverter.ToInt32( image, 8 + i * 4 );
			// That one is only reserved by the file, never filled
			_blocks[i] = i == Runtime ? [] : new byte[_sizes[i]];
		}
		_cursor = HeadSize;
		Walk();
		_assetAtSlot.Clear();
		_assetAtAlias.Clear();
		_aliases.Clear();
		_blocks[Temp] = [];
		Remaining = image.Length - _cursor;
		_image = null;
	}

	void Walk()
	{
		int at = _cursor, strings = BitConverter.ToInt32( _image, at ), count = BitConverter.ToInt32( _image, at + 16 );
		bool hasStrings = BitConverter.ToUInt64( _image, at + 8 ) != 0;
		_cursor += 32;

		Push( Virtual );
		if ( hasStrings )
		{
			var list = Load( 4, strings * Wide );
			for ( int i = 0; i < strings; i++ ) Text( list.At( i * Wide ) );
			ScriptStrings = new string[strings];
			for ( int i = 0; i < strings; i++ ) ScriptStrings[i] = String( list.At( i * Wide ) );
		}

		var table = Load( 4, count * Wide * 2 );
		for ( int i = 0; i < count; i++ ) Asset( (ZoneKind)U32( table.At( i * Wide * 2 ) ), table.At( i * Wide * 2 + Wide ) );
		Pop();
	}

	// Block bookkeeping

	void Push( int block ) => _stack.Push( (block, _positions[block]) );

	void Pop()
	{
		var (block, saved) = _stack.Pop();
		if ( block == Temp ) _positions[Temp] = saved;
	}

	/// <summary>Take the next bytes of the file into the block that is on top.</summary>
	ZonePtr Load( int align, long size )
	{
		int top = _stack.Peek().Block, at = (_positions[top] + align - 1) & -align;
		if ( size < 0 || at + size > _sizes[top] ) throw new InvalidDataException( $"{Name}: block {top} overflow" );
		if ( top != Runtime )
		{
			if ( _cursor + size > _image.Length ) throw new InvalidDataException( $"{Name}: zone ends early" );
			Buffer.BlockCopy( _image, _cursor, _blocks[top], at, (int)size );
			_cursor += (int)size;
		}
		_positions[top] = at + (int)size;
		return new( top, at );
	}

	void Text( ZonePtr slot )
	{
		if ( !IsNew( slot, out var alias ) ) return;
		int length = Array.IndexOf( _image, (byte)0, _cursor ) - _cursor + 1;
		Settle( slot, alias, Load( 1, length ) );
	}

	/// <summary>Whether what a pointer names comes next in the file. A pointer to a shared pointer is made to skip that.</summary>
	bool IsNew( ZonePtr slot, out ZonePtr? alias )
	{
		alias = null;
		ulong raw = U64( slot );
		if ( raw is not (Follows or FollowsShared) )
		{
			if ( raw != 0 && Decode( raw ) is var target && _aliases.Contains( target ) ) BitConverter.TryWriteBytes( _blocks[slot.Block].AsSpan( slot.Offset ), U64( target ) );
			return false;
		}
		if ( raw == FollowsShared )
		{
			_positions[Virtual] = (_positions[Virtual] + Wide - 1) & -Wide;
			alias = new( Virtual, _positions[Virtual] );
			_positions[Virtual] += Wide;
			_aliases.Add( alias.Value );
		}
		return true;
	}

	void Settle( ZonePtr slot, ZonePtr? alias, ZonePtr target )
	{
		SetPointer( slot, target );
		if ( alias is { } shared ) SetPointer( shared, target );
	}

	void SetPointer( ZonePtr slot, ZonePtr target ) => BitConverter.TryWriteBytes( _blocks[slot.Block].AsSpan( slot.Offset ), (ulong)(((uint)target.Block << 28) | (uint)target.Offset) + 1 );

	/// <summary>Load what a pointer names, or null when it's already there or nothing.</summary>
	ZonePtr? New( ZonePtr slot, int align, long size )
	{
		if ( !IsNew( slot, out var alias ) ) return null;
		var at = Load( align, size );
		Settle( slot, alias, at );
		return at;
	}

	/// <summary>Load a list, and look into each of its items.</summary>
	void Each( ZonePtr slot, int size, int count, Action<ZonePtr> look, int align = 4 )
	{
		if ( New( slot, align, (long)size * count ) is not { } first ) return;
		for ( int i = 0; i < count; i++ ) look( first.At( i * size ) );
	}

	/// <summary>Memory that the game only sets aside.</summary>
	void Reserve( ZonePtr slot, int align, long size )
	{
		if ( U64( slot ) is not (Follows or FollowsShared) ) return;
		Push( Runtime );
		Load( align, size );
		Pop();
		SetPointer( slot, new( Runtime, 0 ) );
	}

	// Assets

	void Asset( ZoneKind kind, ZonePtr slot )
	{
		// Only the game itself knows what that one points at
		if ( kind == ZoneKind.SndDriverGlobals ) return;
		Push( Temp );
		ulong raw = U64( slot );
		object asset = null;
		if ( raw is Follows or FollowsShared )
		{
			IsNew( slot, out var alias );
			var at = Load( 4, SizeOf( kind ) );
			Push( Virtual );
			Look( kind, at );
			Pop();
			Settle( slot, alias, at );
			asset = Assets.Read( kind, at );
			if ( alias is { } shared ) _assetAtAlias[shared] = asset;
		}
		else if ( raw != 0 )
		{
			// Shared assets are named through their alias, or through the pointer that first loaded them
			var target = Decode( raw );
			if ( !_assetAtAlias.TryGetValue( target, out asset ) ) _assetAtSlot.TryGetValue( target, out asset );
		}
		_assetAtSlot[slot] = asset;
		Pop();
	}

	/// <summary>The asset a pointer names. Only meaningful while the zone is being walked.</summary>
	internal T AssetAt<T>( ZonePtr slot ) where T : class => _assetAtSlot.GetValueOrDefault( slot ) as T;

	// Reading

	static ZonePtr Decode( ulong raw ) => new( (int)((raw - 1) >> 28 & 0xF), (int)((raw - 1) & 0x0FFFFFFF) );

	public byte U8( ZonePtr p ) => _blocks[p.Block][p.Offset];
	public ushort U16( ZonePtr p ) => BitConverter.ToUInt16( _blocks[p.Block], p.Offset );
	public uint U32( ZonePtr p ) => BitConverter.ToUInt32( _blocks[p.Block], p.Offset );
	ulong U64( ZonePtr p ) => BitConverter.ToUInt64( _blocks[p.Block], p.Offset );
	int I32( ZonePtr p ) => (int)U32( p );
	public float F32( ZonePtr p ) => BitConverter.UInt32BitsToSingle( U32( p ) );
	public ReadOnlySpan<byte> Bytes( ZonePtr p, int count ) => _blocks[p.Block].AsSpan( p.Offset, count );

	/// <summary>Follow a pointer field, or null.</summary>
	public ZonePtr? Pointer( ZonePtr slot )
	{
		ulong raw = U64( slot );
		return raw is 0 or Follows or FollowsShared ? null : Decode( raw );
	}

	/// <summary>Read the string a pointer field names.</summary>
	public string String( ZonePtr slot )
	{
		if ( Pointer( slot ) is not { } p ) return "";
		var data = _blocks[p.Block];
		int end = Array.IndexOf( data, (byte)0, p.Offset );
		return Encoding.Latin1.GetString( data, p.Offset, end - p.Offset );
	}

	/// <summary>One of the names that the game keeps in a list for all of its assets.</summary>
	public string Word( ZonePtr p ) => U16( p ) is var i && i < ScriptStrings.Length ? ScriptStrings[i] ?? "" : "";
}
