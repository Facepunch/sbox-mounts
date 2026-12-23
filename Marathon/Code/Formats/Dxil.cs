namespace Marathon.Formats;

/// <summary>
/// A compiled shader (DXIL: LLVM 3.7 bitcode in a DXBC container), read far enough to run the main
/// function of a pixel shader. See <see cref="DxilRunner"/>.
/// </summary>
public sealed class Dxil
{
	public enum Kind { Void, Float, Int, Struct, Function, Other }

	/// <param name="Elements">Struct fields, or a function's return type and then its parameters.</param>
	public sealed record Type( Kind Kind, int Bits, int[] Elements );

	public enum Op { Binary, Cast, Extract, Select, Compare, Branch, Switch, Phi, Call, Return, Memory }

	/// <summary>One instruction. What Args and Code mean depends on the operation; Result is a value number or -1.</summary>
	public sealed record Instruction( Op Op, int Code, int[] Args, int Result );

	/// <summary>A constant: a number, a list of other values, or null where the value isn't constant.</summary>
	public sealed record Constant( int Type, int Bits, int[] Parts, bool Undefined );

	/// <summary>Input element: semantic index, first register and system value (0 for an ordinary TEXCOORD).</summary>
	public readonly record struct Input( int Index, int Register, int System );

	public readonly List<Type> Types = new();
	public readonly List<Constant> Values = new();
	public readonly List<int> ValueTypes = new();
	public readonly List<List<Instruction>> Blocks = new();
	public readonly List<Input> Inputs = new();

	readonly byte[] _data;
	readonly int _start;
	long _bit;
	readonly Dictionary<int, List<Abbreviation>> _blockInfo = new();
	bool _relative;
	readonly Queue<int> _bodies = new();

	sealed record Abbreviation( List<(int Encoding, ulong Value)> Ops );

	Dxil( byte[] data, int start )
	{
		_data = data;
		_start = start;
	}

	public static Dxil Read( byte[] container )
	{
		if ( container.Length < 32 || BitConverter.ToUInt32( container, 0 ) != 0x43425844 ) throw new InvalidDataException( "not a shader" );
		int parts = BitConverter.ToInt32( container, 28 );
		Dxil shader = null;
		var inputs = new List<Input>();
		for ( int i = 0; i < parts; i++ )
		{
			int part = BitConverter.ToInt32( container, 32 + i * 4 );
			uint name = BitConverter.ToUInt32( container, part );
			int body = part + 8;
			if ( name == 0x4C495844 ) // DXIL
				shader = new Dxil( container, body + 8 + BitConverter.ToInt32( container, body + 16 ) );
			else if ( name == 0x31475349 ) // ISG1
				for ( int e = 0; e < BitConverter.ToInt32( container, body ); e++ )
				{
					int o = body + 8 + e * 32;
					inputs.Add( new Input( BitConverter.ToInt32( container, o + 8 ), BitConverter.ToInt32( container, o + 20 ), BitConverter.ToInt32( container, o + 12 ) ) );
				}
		}
		if ( shader is null ) throw new InvalidDataException( "no DXIL in the shader" );
		shader.Inputs.AddRange( inputs );
		if ( shader.Fixed( 32 ) != 0xDEC04342 ) throw new InvalidDataException( "not LLVM bitcode" );
		while ( shader.Blocks.Count == 0 )
		{
			if ( shader.Fixed( 2 ) != 1 ) throw new InvalidDataException( "unexpected bitcode" );
			shader.ReadBlock();
		}
		return shader;
	}

	ulong Fixed( int width )
	{
		ulong value = 0;
		for ( int got = 0; got < width; )
		{
			int at = _start + (int)(_bit >> 3), shift = (int)(_bit & 7);
			int take = Math.Min( 8 - shift, width - got );
			value |= (ulong)(_data[at] >> shift & (1 << take) - 1) << got;
			got += take;
			_bit += take;
		}
		return value;
	}

	ulong Vbr( int width )
	{
		ulong value = 0, high = 1ul << width - 1;
		for ( int shift = 0; ; shift += width - 1 )
		{
			ulong piece = Fixed( width );
			value |= (piece & high - 1) << shift;
			if ( (piece & high) == 0 ) return value;
		}
	}

	void Align() => _bit = _bit + 31 & ~31L;

	/// <summary>Reads a block whose entry marker was just read.</summary>
	void ReadBlock()
	{
		int id = (int)Vbr( 8 ), width = (int)Vbr( 4 );
		Align();
		long end = (long)Fixed( 32 ) * 32 + _bit;
		// 0 abbreviations, 8 module, 11 constants, 12 function, 17 types.
		if ( id is not (0 or 8 or 11 or 12 or 17) ) { _bit = end; return; }

		if ( id == 12 ) BeginFunction();

		var abbreviations = new List<Abbreviation>( _blockInfo.GetValueOrDefault( id ) ?? [] );
		int described = -1, constantType = 0;
		var record = new List<ulong>();
		while ( true )
		{
			int code = (int)Fixed( width );
			if ( code == 0 ) { Align(); break; }
			if ( code == 1 ) { ReadBlock(); continue; }
			if ( code == 2 )
			{
				var a = ReadAbbreviation();
				if ( id != 0 ) abbreviations.Add( a );
				else if ( _blockInfo.TryGetValue( described, out var list ) ) list.Add( a );
				else _blockInfo[described] = [a];
				continue;
			}
			record.Clear();
			if ( code == 3 )
			{
				record.Add( Vbr( 6 ) );
				for ( int n = (int)Vbr( 6 ); n > 0; n-- ) record.Add( Vbr( 6 ) );
			}
			else ReadRecord( abbreviations[code - 4], record );

			switch ( id )
			{
				case 0: if ( record[0] == 1 ) described = (int)record[1]; break;
				case 8: ModuleRecord( record ); break;
				case 11: ConstantRecord( record, ref constantType ); break;
				case 12: FunctionRecord( record ); break;
				case 17: TypeRecord( record ); break;
			}
		}
	}

	Abbreviation ReadAbbreviation()
	{
		var ops = new List<(int, ulong)>();
		for ( int n = (int)Vbr( 5 ); n > 0; n-- )
		{
			if ( Fixed( 1 ) == 1 ) { ops.Add( (0, Vbr( 8 )) ); continue; }
			int encoding = (int)Fixed( 3 );
			ops.Add( (encoding, encoding is 1 or 2 ? Vbr( 5 ) : 0) );
		}
		return new Abbreviation( ops );
	}

	void ReadRecord( Abbreviation a, List<ulong> record )
	{
		for ( int i = 0; i < a.Ops.Count; i++ )
		{
			var op = a.Ops[i];
			if ( op.Encoding == 3 )
			{
				int n = (int)Vbr( 6 );
				var element = a.Ops[++i];
				for ( ; n > 0; n-- ) record.Add( Scalar( element ) );
			}
			else if ( op.Encoding == 5 )
			{
				int n = (int)Vbr( 6 );
				Align();
				for ( ; n > 0; n-- ) record.Add( Fixed( 8 ) );
				Align();
			}
			else record.Add( Scalar( op ) );
		}
	}

	ulong Scalar( (int Encoding, ulong Value) op ) => op.Encoding switch
	{
		0 => op.Value,
		1 => op.Value == 0 ? 0 : Fixed( (int)op.Value ),
		2 => op.Value == 0 ? 0 : Vbr( (int)op.Value ),
		4 => Fixed( 6 ),
		_ => throw new InvalidDataException( "bad abbreviation" )
	};

	void TypeRecord( List<ulong> r )
	{
		int[] Rest( int from ) { var e = new int[r.Count - from]; for ( int i = 0; i < e.Length; i++ ) e[i] = (int)r[from + i]; return e; }
		switch ( r[0] )
		{
			case 1 or 19: return; // count, struct name
			case 2: Types.Add( new Type( Kind.Void, 0, null ) ); break;
			case 3: Types.Add( new Type( Kind.Float, 32, null ) ); break;
			case 7: Types.Add( new Type( Kind.Int, (int)r[1], null ) ); break;
			case 18 or 20: Types.Add( new Type( Kind.Struct, 0, Rest( 2 ) ) ); break;
			case 21: Types.Add( new Type( Kind.Function, 0, Rest( 2 ) ) ); break;
			default: Types.Add( new Type( Kind.Other, 0, r[0] switch { 8 => [(int)r[1]], 11 => [(int)r[2]], _ => null } ) ); break;
		}
	}

	int AddValue( int type, Constant constant = null )
	{
		Values.Add( constant );
		ValueTypes.Add( type );
		return Values.Count - 1;
	}

	void ModuleRecord( List<ulong> r )
	{
		if ( r[0] == 1 ) _relative = r[1] >= 1;
		else if ( r[0] == 7 ) AddValue( (int)r[1] );
		else if ( r[0] == 8 )
		{
			int type = (int)r[1];
			if ( Types[type].Kind == Kind.Other && Types[type].Elements is { } pointed ) type = pointed[0];
			AddValue( type );
			if ( r[3] == 0 ) _bodies.Enqueue( type );
		}
	}

	void ConstantRecord( List<ulong> r, ref int type )
	{
		switch ( r[0] )
		{
			case 1: type = (int)r[1]; break;
			case 3: AddValue( type, new Constant( type, 0, null, true ) ); break;
			case 4: AddValue( type, new Constant( type, (int)((r[1] & 1) == 0 ? (long)(r[1] >> 1) : -(long)(r[1] >> 1)), null, false ) ); break;
			case 6: AddValue( type, new Constant( type, (int)(uint)r[1], null, false ) ); break;
			case 7:
				var parts = new int[r.Count - 1];
				for ( int i = 0; i < parts.Length; i++ ) parts[i] = (int)r[i + 1];
				AddValue( type, new Constant( type, 0, parts, false ) );
				break;
			default: AddValue( type, new Constant( type, 0, null, false ) ); break; // null and kinds the shaders don't use
		}
	}

	void BeginFunction()
	{
		if ( Blocks.Count > 0 ) throw new NotSupportedException( "more than one function" );
		var signature = Types[_bodies.Dequeue()].Elements;
		for ( int i = 1; i < signature.Length; i++ ) AddValue( signature[i] );
	}

	int _block;

	void FunctionRecord( List<ulong> r )
	{
		int at = 1;
		int Value() => _relative ? Values.Count - (int)(uint)r[at++] : (int)r[at++];
		int Typed() { int v = Value(); return v < Values.Count ? v : throw new NotSupportedException( "a loop" ); } // used before it is made
		void Add( Op op, int code, int[] args, int type )
		{
			int result = type < 0 || Types[type].Kind == Kind.Void ? -1 : AddValue( type );
			Blocks[_block].Add( new Instruction( op, code, args, result ) );
		}

		switch ( r[0] )
		{
			case 1: for ( int i = 0; i < (int)r[1]; i++ ) Blocks.Add( new List<Instruction>() ); break;
			case 2: { int a = Typed(), b = Value(); Add( Op.Binary, (int)r[at], [a, b], ValueTypes[a] ); break; }
			case 3: { int a = Typed(), t = (int)r[at++]; Add( Op.Cast, (int)r[at], [a], t ); break; }
			case 26:
				{
					int a = Typed();
					if ( at != r.Count - 1 ) throw new NotSupportedException( "nested struct" );
					int k = (int)r[at];
					Add( Op.Extract, k, [a], Types[ValueTypes[a]].Elements[k] );
					break;
				}
			case 28: { int a = Typed(), b = Value(); Add( Op.Compare, (int)r[at], [a, b], BoolType() ); break; }
			case 29: { int a = Typed(), b = Value(), c = Typed(); Add( Op.Select, 0, [a, b, c], ValueTypes[a] ); break; }
			case 10: Add( Op.Return, 0, [], -1 ); _block++; break;
			case 11:
				{
					int yes = (int)r[at++];
					if ( r.Count == 2 ) Add( Op.Branch, 0, [yes], -1 );
					else { int no = (int)r[at++]; Add( Op.Branch, 0, [yes, no, Value()], -1 ); }
					_block++;
					break;
				}
			case 12:
				{
					at++;
					var args = new List<int> { Value(), (int)r[at++] };
					while ( at < r.Count ) args.Add( (int)r[at++] );
					Add( Op.Switch, 0, args.ToArray(), -1 );
					_block++;
					break;
				}
			case 16:
				{
					int type = (int)r[at++];
					var args = new List<int>();
					while ( at + 1 < r.Count )
					{
						long v = (r[at] & 1) == 0 ? (long)(r[at] >> 1) : -(long)(r[at] >> 1);
						args.Add( _relative ? Values.Count - (int)v : (int)r[at] );
						args.Add( (int)r[at + 1] );
						at += 2;
					}
					Add( Op.Phi, 0, args.ToArray(), type );
					break;
				}
			case 34:
				{
					at++;
					ulong cc = r[at++];
					if ( (cc >> 17 & 1) != 0 ) at++;
					int signature = (cc >> 15 & 1) != 0 ? (int)r[at++] : -1;
					int callee = Typed();
					if ( signature < 0 ) signature = ValueTypes[callee];
					var elements = Types[signature].Elements;
					var args = new int[elements.Length - 1];
					for ( int i = 0; i < args.Length; i++ ) args[i] = Value();
					Add( Op.Call, Values[args[0]].Bits, args, elements[0] );
					break;
				}
			// Arrays of the shader's own. Read so that vertex shaders can be printed; the runner doesn't run them.
			case 19: Add( Op.Memory, 19, [], PointerTo( (r[4] >> 6 & 1) != 0 ? (int)r[1] : Types[(int)r[1]].Elements[0] ) ); break;
			case 20: { int a = Typed(); Add( Op.Memory, 20, [a], (int)r[at] ); break; }
			case 43:
				{
					at++;
					int type = (int)r[at++];
					var args = new List<int>();
					while ( at < r.Count ) args.Add( Typed() );
					for ( int i = 2; i < args.Count; i++ ) type = Types[type].Kind == Kind.Struct ? Types[type].Elements[Values[args[i]].Bits] : Types[type].Elements[0];
					Add( Op.Memory, 43, args.ToArray(), PointerTo( type ) );
					break;
				}
			case 44: { int a = Typed(), b = Typed(); Add( Op.Memory, 44, [a, b], -1 ); break; }
			case 33 or 35: break; // debug positions
			default: throw new NotSupportedException( $"instruction {r[0]}" );
		}
	}

	int PointerTo( int type )
	{
		int t = Types.FindIndex( t => t.Kind == Kind.Other && t.Elements is [var e] && e == type );
		if ( t < 0 ) { Types.Add( new Type( Kind.Other, 0, [type] ) ); t = Types.Count - 1; }
		return t;
	}

	int BoolType()
	{
		int t = Types.FindIndex( t => t.Kind == Kind.Int && t.Bits == 1 );
		if ( t < 0 ) { Types.Add( new Type( Kind.Int, 1, null ) ); t = Types.Count - 1; }
		return t;
	}
}
