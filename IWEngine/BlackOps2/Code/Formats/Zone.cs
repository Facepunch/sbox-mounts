using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BlackOps2.Formats;

/// <summary>A location in one of a zone's memory blocks.</summary>
public readonly record struct ZonePtr( int Block, int Offset )
{
	public ZonePtr At( int delta ) => new( Block, Offset + delta );
}

/// <summary>
/// Walks an unpacked zone the way the game loads it. Data is stored in the order it is loaded with no
/// lengths to skip by, so every structure has to be visited to find the next one.
/// Assets we understand are handed to <see cref="ZoneAssets"/> while their header is still in memory.
/// </summary>
public sealed class Zone
{
	const int Temp = 0, Virtual = 5, Physical = 6;
	const uint Follows = 0xFFFFFFFF, FollowsShared = 0xFFFFFFFE;

	byte[] _image;
	readonly byte[][] _blocks = new byte[8][];
	readonly int[] _sizes = new int[8];
	readonly int[] _positions = new int[8];
	readonly Stack<(int Block, int Saved)> _stack = [];
	readonly ZonePtr[] _current = new ZonePtr[512];
	readonly ZoneLayout _layout = ZoneLayout.Default;
	readonly Dictionary<int, int> _poolOfStruct = [];
	int _cursor;

	readonly Dictionary<ZonePtr, object> _assetAtSlot = [];
	readonly Dictionary<ZonePtr, object> _assetAtAlias = [];
	readonly HashSet<ZonePtr> _aliases = [];

	public string Name { get; }
	public ZoneAssets Assets { get; }
	public string[] ScriptStrings { get; private set; } = [];
	/// <summary>Bytes left over after the walk. Zero when every structure was understood.</summary>
	public int Remaining { get; }

	struct Frame
	{
		public ZonePtr P, B, E;
		public long N;
		public int I;
		public bool Header;
	}

	public static Zone Load( string path, byte[] file ) => new( Path.GetFileNameWithoutExtension( path ), FastFile.Unpack( path, file ) );

	Zone( string name, byte[] image )
	{
		Name = name;
		_image = image;
		Assets = new ZoneAssets( this );
		foreach ( var (id, pool) in _layout.Pools ) _poolOfStruct.TryAdd( pool.Struct, id );

		for ( int i = 0; i < 8; i++ )
		{
			_sizes[i] = BitConverter.ToInt32( image, 8 + i * 4 );
			// The other blocks are only reserved by the file, never filled
			_blocks[i] = i is Temp or Virtual or Physical ? new byte[_sizes[i]] : [];
		}

		_cursor = 40;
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
		var head = _image.AsSpan( _cursor, 24 );
		int strings = BitConverter.ToInt32( head ), depends = BitConverter.ToInt32( head[8..] ), count = BitConverter.ToInt32( head[16..] );
		bool hasStrings = BitConverter.ToUInt32( head[4..] ) != 0, hasDepends = BitConverter.ToUInt32( head[12..] ) != 0;
		_cursor += 24;

		Push( Virtual );
		if ( hasStrings )
		{
			var list = StringList( strings );
			ScriptStrings = new string[strings];
			for ( int i = 0; i < strings; i++ ) ScriptStrings[i] = String( list.At( i * 4 ) );
		}
		if ( hasDepends ) StringList( depends );

		Align( 4 );
		var table = Load( count * 8 );
		for ( int i = 0; i < count; i++ )
		{
			int id = (int)U32( table.At( i * 8 ) );
			if ( !_layout.Pools.TryGetValue( id, out var pool ) ) throw new InvalidDataException( $"{Name}: unknown asset type {id}" );
			LoadAsset( table.At( i * 8 + 4 ), pool.Struct, pool.Temp, pool.Align );
		}
		Pop();
	}

	ZonePtr StringList( int count )
	{
		Align( 4 );
		var list = Load( count * 4 );
		for ( int i = 0; i < count; i++ ) LoadString( list.At( i * 4 ) );
		return list;
	}

	// Block bookkeeping

	int Top => _stack.Peek().Block;
	void Push( int block ) => _stack.Push( (block, _positions[block]) );

	void Pop()
	{
		var (block, saved) = _stack.Pop();
		if ( block == Temp ) _positions[Temp] = saved;
	}

	ZonePtr Align( int align )
	{
		int top = Top;
		_positions[top] = (_positions[top] + align - 1) & -align;
		return new( top, _positions[top] );
	}

	ZonePtr Load( long size )
	{
		int top = Top, at = _positions[top];
		if ( size < 0 || at + size > _sizes[top] ) throw new InvalidDataException( $"{Name}: block {top} overflow" );
		if ( top is Temp or Virtual or Physical )
		{
			if ( _cursor + size > _image.Length ) throw new InvalidDataException( $"{Name}: zone ends early" );
			Buffer.BlockCopy( _image, _cursor, _blocks[top], at, (int)size );
			_cursor += (int)size;
		}
		_positions[top] = at + (int)size;
		return new( top, at );
	}

	void LoadString( ZonePtr slot )
	{
		uint raw = U32( slot );
		if ( raw != Follows ) return;
		int length = Array.IndexOf( _image, (byte)0, _cursor ) - _cursor + 1;
		SetPointer( slot, Load( length ) );
	}

	void SetPointer( ZonePtr slot, ZonePtr target )
	{
		if ( _blocks[slot.Block].Length == 0 ) return;
		BitConverter.TryWriteBytes( _blocks[slot.Block].AsSpan( slot.Offset ), (((uint)target.Block << 29) | (uint)target.Offset) + 1 );
	}

	ZonePtr ReserveAlias()
	{
		_positions[Virtual] = (_positions[Virtual] + 3) & -4;
		var slot = new ZonePtr( Virtual, _positions[Virtual] );
		_positions[Virtual] += 4;
		_aliases.Add( slot );
		return slot;
	}

	// Structures

	void LoadAsset( ZonePtr slot, int type, bool temp, int align )
	{
		if ( temp ) Push( Temp );
		uint raw = U32( slot );
		object asset = null;
		if ( raw is Follows or FollowsShared )
		{
			var at = Align( align );
			ZonePtr? alias = raw == FollowsShared ? ReserveAlias() : null;
			Struct( type, at, true );
			SetPointer( slot, at );
			asset = Assets.Read( _layout.Pools[_poolOfStruct[type]].Name, at );
			if ( alias is { } a )
			{
				SetPointer( a, at );
				_assetAtAlias[a] = asset;
			}
		}
		else if ( raw != 0 )
		{
			// Shared assets are named through their alias, or through the pointer that first loaded them
			var target = Decode( raw );
			if ( !_assetAtAlias.TryGetValue( target, out asset ) ) _assetAtSlot.TryGetValue( target, out asset );
		}
		_assetAtSlot[slot] = asset;
		if ( temp ) Pop();
	}

	/// <summary>The asset a pointer names. Only meaningful while the zone is being walked.</summary>
	internal T AssetAt<T>( ZonePtr slot ) where T : class => _assetAtSlot.GetValueOrDefault( slot ) as T;

	void Struct( int index, ZonePtr at, bool header )
	{
		var frame = new Frame { P = at, Header = header };
		Run( _layout.Structs[index], ref frame );
	}

	static ZonePtr Address( ZoneOp op, in Frame f ) =>
		(op.Base switch { 'b' => f.B, 'e' => f.E, _ => f.P }).At( op.Offset + op.Stride * f.I );

	void Run( ZoneOp[] ops, ref Frame f )
	{
		foreach ( var op in ops )
		{
			switch ( op.Code )
			{
				case 'T': _current[op.A] = f.P; break;
				case 'P': Push( op.A ); break;
				case 'O': Pop(); break;
				case 'S': if ( f.Header ) Run( op.Body, ref f ); break;
				case 'N': f.N = Evaluate( op.Value, f ); break;
				case 'B': f.B = Address( op, f ); break;
				case 'X': LoadString( Address( op, f ) ); break;
				case 'C': Struct( op.A, Address( op, f ), op.B != 0 ); break;
				case 'A': LoadAsset( Address( op, f ), op.A, op.B != 0, op.C ); break;

				case 'L':
					var target = Address( op, f );
					if ( target != Load( Evaluate( op.Value, f ) ) ) throw new InvalidDataException( $"{Name}: walk lost its place" );
					break;

				case 'Y':
					var strings = Address( op, f );
					long stringCount = Evaluate( op.Value, f );
					for ( int i = 0; i < stringCount; i++ ) LoadString( strings.At( i * 4 ) );
					break;

				case 'F':
					int outer = f.I;
					for ( f.I = 0; f.I < f.N; f.I++ ) Run( op.Body, ref f );
					f.I = outer;
					break;

				case 'I': Run( Evaluate( op.Value, f ) != 0 ? op.Body : op.Else, ref f ); break;

				case 'M':
				case 'E':
					var slot = Address( op, f );
					uint raw = U32( slot );
					if ( raw is not (Follows or FollowsShared) ) break;
					var at = Align( (int)Evaluate( op.Value, f ) );
					ZonePtr? alias = raw == FollowsShared ? ReserveAlias() : null;
					var inner = f;
					inner.I = 0;
					if ( op.Code == 'M' ) inner.B = at; else inner.E = at;
					Run( op.Body, ref inner );
					if ( alias is { } a ) SetPointer( a, at );
					SetPointer( slot, at );
					break;
			}
		}
	}

	long Evaluate( ZoneExpr e, in Frame f )
	{
		switch ( e.Op )
		{
			case "#": return e.Number;
			case "n": return f.N;
			case "r": return Field( _current[e.Type].At( e.Offset ), e.Kind );
			case "t":
				var target = Pointer( _current[e.Type].At( e.Through ) ) ?? throw new InvalidDataException( $"{Name}: count behind an empty pointer" );
				if ( _aliases.Contains( target ) ) target = Pointer( target ) ?? target;
				return Field( target.At( e.Offset ), e.Kind );
			case "R": return Field( _current[e.Type].At( (int)Evaluate( e.X, f ) ), e.Kind );
		}

		long x = Evaluate( e.X, f ), y = Evaluate( e.Y, f );
		return e.Op switch
		{
			"+" => x + y,
			"-" => x - y,
			"*" => x * y,
			"/" => x / y,
			"%" => x % y,
			"&" => x & y,
			"|" => x | y,
			"&&" => x != 0 && y != 0 ? 1 : 0,
			"||" => x != 0 || y != 0 ? 1 : 0,
			"==" => x == y ? 1 : 0,
			"!=" => x != y ? 1 : 0,
			"<" => x < y ? 1 : 0,
			">" => x > y ? 1 : 0,
			"<=" => x <= y ? 1 : 0,
			">=" => x >= y ? 1 : 0,
			_ => throw new InvalidDataException( e.Op )
		};
	}

	long Field( ZonePtr p, string kind ) => kind switch
	{
		"U8" => U8( p ),
		"I8" => (sbyte)U8( p ),
		"U16" => U16( p ),
		"I16" => (short)U16( p ),
		"I32" => (int)U32( p ),
		_ => U32( p )
	};

	// Reading

	static ZonePtr Decode( uint raw ) => new( (int)((raw - 1) >> 29), (int)((raw - 1) & 0x1FFFFFFF) );

	public byte U8( ZonePtr p ) => _blocks[p.Block].Length == 0 ? (byte)0 : _blocks[p.Block][p.Offset];
	public ushort U16( ZonePtr p ) => _blocks[p.Block].Length == 0 ? (ushort)0 : BitConverter.ToUInt16( _blocks[p.Block], p.Offset );
	public uint U32( ZonePtr p ) => _blocks[p.Block].Length == 0 ? 0 : BitConverter.ToUInt32( _blocks[p.Block], p.Offset );
	public float F32( ZonePtr p ) => BitConverter.UInt32BitsToSingle( U32( p ) );
	public ReadOnlySpan<byte> Bytes( ZonePtr p, int count ) => _blocks[p.Block].AsSpan( p.Offset, count );

	/// <summary>Follow a pointer field, or null.</summary>
	public ZonePtr? Pointer( ZonePtr slot )
	{
		uint raw = U32( slot );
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
}
