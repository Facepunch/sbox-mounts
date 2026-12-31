using System;
using System.Collections.Generic;

namespace IWEngine.CallOfDuty4.Formats;

/// <summary>One step of loading a structure.</summary>
sealed class ZoneOp
{
	public char Code;
	public int A, B, C;
	/// <summary>Address operand: 'p' the structure, 'b' the current array, 'e' the current element.</summary>
	public char Base;
	public int Offset, Stride;
	public ZoneExpr Value;
	public ZoneOp[] Body, Else;
}

/// <summary>A count or condition. Fields come from the most recently entered structure of a type.</summary>
sealed class ZoneExpr
{
	public string Op;
	public long Number;
	public int Type, Offset;
	/// <summary>For reads through a pointer: where the pointer is.</summary>
	public int Through;
	public string Kind;
	public ZoneExpr X, Y;
}

/// <summary>Parses the compact layout table.</summary>
sealed class ZoneLayout
{
	public readonly record struct Pool( string Name, int Struct, bool Temp, int Align );

	public static readonly ZoneLayout Default = new( ZoneLayoutData.Text );

	public readonly Dictionary<int, Pool> Pools = [];
	public readonly ZoneOp[][] Structs;
	public readonly string[] Names;

	string[] _tokens;
	int _at;

	ZoneLayout( string text )
	{
		var lines = text.Split( '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
		foreach ( var item in lines[0].Split( ' ' )[1..] )
		{
			var f = item.Split( ':' );
			Pools[int.Parse( f[0] )] = new( f[1], int.Parse( f[2] ), f[3] == "1", int.Parse( f[4] ) );
		}

		Structs = new ZoneOp[lines.Length - 1][];
		Names = new string[lines.Length - 1];
		for ( int i = 1; i < lines.Length; i++ )
		{
			_tokens = lines[i].Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			Names[i - 1] = _tokens[0];
			_at = 1;
			Structs[i - 1] = Ops();
		}
	}

	string Next() => _tokens[_at++];
	int Int() => int.Parse( Next() );

	ZoneOp[] Ops()
	{
		var list = new List<ZoneOp>();
		while ( _at < _tokens.Length && _tokens[_at] != "}" ) list.Add( Operation() );
		return list.ToArray();
	}

	ZoneOp[] Block()
	{
		if ( Next() != "{" ) throw new FormatException( "Layout block expected" );
		var ops = Ops();
		_at++;
		return ops;
	}

	ZoneOp Operation()
	{
		var op = new ZoneOp { Code = Next()[0] };
		switch ( op.Code )
		{
			case 'T': case 'P': op.A = Int(); break;                                      // enter type, push block
			case 'O': break;                                                              // pop block
			case 'X': case 'B': Address( op ); break;                                     // string, set array
			case 'Y': case 'L': Address( op ); op.Value = Expression(); break;             // strings, load bytes
			case 'N': op.Value = Expression(); break;                                     // set count
			case 'F': case 'S': op.Body = Block(); break;                                 // each element, own header
			case 'I': op.Value = Expression(); op.Body = Block(); op.Else = Block(); break;
			case 'C': op.A = Int(); Address( op ); op.B = Int(); break;                   // nested structure
			case 'A': op.A = Int(); op.B = Int(); op.C = Int(); Address( op ); break;     // asset pointer
			case 'M': Address( op ); op.A = Int(); op.B = Int(); op.Value = Expression(); op.Body = Block(); break;
			case 'E': Address( op ); op.A = Int(); op.Value = Expression(); op.Body = Block(); break;
			default: throw new FormatException( $"Unknown layout step {op.Code}" );
		}
		return op;
	}

	void Address( ZoneOp op )
	{
		var f = Next().Split( ':' );
		op.Base = f[0][0];
		op.Offset = int.Parse( f[1] );
		op.Stride = int.Parse( f[2] );
	}

	ZoneExpr Expression()
	{
		var t = Next();
		if ( t[0] == '#' ) return new() { Op = "#", Number = long.Parse( t.AsSpan( 1 ) ) };
		if ( t == "n" ) return new() { Op = t };
		if ( t.StartsWith( "r:" ) || t.StartsWith( "R:" ) )
		{
			var f = t.Split( ':' );
			var e = new ZoneExpr { Op = f[0], Type = int.Parse( f[1] ), Offset = int.Parse( f[2] ), Kind = f[3] };
			if ( e.Op == "R" ) e.X = Expression();
			return e;
		}
		if ( t.StartsWith( "t:" ) )
		{
			var f = t.Split( ':' );
			return new() { Op = "t", Type = int.Parse( f[1] ), Through = int.Parse( f[2] ), Offset = int.Parse( f[3] ), Kind = f[4] };
		}
		return new() { Op = t, X = Expression(), Y = Expression() };
	}
}
