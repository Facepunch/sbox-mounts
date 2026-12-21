using System;
using System.Buffers.Binary;
using System.Text;

namespace Source1;

/// <summary>Reads LLVM bitstream records from the DXIL reflection program, without loading executable code.</summary>
internal sealed class ApexDxil
{
	private readonly byte[] bytes;
	private int bit;
	private int limit;
	private readonly Dictionary<int,List<Field[]>> inherited = new();
	private readonly record struct Field( int Kind, int Width );
	private readonly List<string> names = new();

	private ApexDxil( byte[] data )
	{
		bytes = data;
		limit = data.Length * 8;
		bit = 32;
	}

	private int Read( int n )
	{
		if ( n < 1 || n > 32 || bit > limit - n ) throw new FormatException();
		int v = 0;
		for ( int i = 0; i < n; )
		{
			int k = Math.Min( n - i, 8 - (bit & 7) );
			v |= ((bytes[bit >> 3] >> (bit & 7)) & ((1 << k) - 1)) << i;
			i += k;
			bit += k;
		}
		return v;
	}

	private int Vbr( int n )
	{
		if ( n < 2 || n > 32 ) throw new FormatException();
		int v = 0, flag = 1 << (n - 1);
		for ( int shift = 0; shift < 72; shift += n - 1 )
		{
			int part = Read( n );
			if ( shift < 32 ) v |= (part & (flag - 1)) << shift;
			if ( (part & flag) == 0 ) return v;
		}
		throw new FormatException();
	}

	private int Value( Field f ) => f.Kind switch
	{
		0 => f.Width,
		1 => Read( f.Width ),
		2 => Vbr( f.Width ),
		4 => "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._"[Read( 6 )],
		_ => throw new FormatException()
	};

	private void Block( int id, int width, int depth )
	{
		if ( depth > 6 || width < 2 || width > 16 ) throw new FormatException();
		var defs = inherited.TryGetValue( id, out var shared ) ? new List<Field[]>( shared ) : new List<Field[]>();
		var dest = defs;
		var record = new List<int>();
		while ( bit < limit )
		{
			int abbrev = Read( width );
			if ( abbrev == 0 ) return;
			if ( abbrev == 1 )
			{
				int child = Vbr( 8 ), w = Vbr( 4 );
				bit = (bit + 31) & ~31;
				int words = Read( 32 ), prev = limit;
				if ( (uint)words > (limit - bit) / 32 ) throw new FormatException();
				limit = bit + words * 32;
				if ( child is 0 or 8 or 15 ) Block( child, w, depth + 1 );
				bit = limit;
				limit = prev;
				continue;
			}
			if ( abbrev == 2 )
			{
				int count = Vbr( 5 );
				if ( count < 1 || count > 128 ) throw new FormatException();
				var fields = new Field[count];
				for ( int j = 0; j < count; j++ )
				{
					int kind = Read( 1 ) == 1 ? 0 : Read( 3 );
					fields[j] = new Field( kind, kind == 0 ? Vbr( 8 ) : kind is 1 or 2 ? Vbr( 5 ) : 0 );
				}
				dest.Add( fields );
				continue;
			}
			record.Clear();
			if ( abbrev == 3 )
			{
				record.Add( Vbr( 6 ) );
				int count = Vbr( 6 );
				if ( (uint)count > 65536 ) throw new FormatException();
				for ( int i = 0; i < count; i++ ) record.Add( Vbr( 6 ) );
			}
			else
			{
				if ( abbrev - 4 >= defs.Count ) throw new FormatException();
				var fields = defs[abbrev - 4];
				for ( int j = 0; j < fields.Length; j++ )
				{
					var f = fields[j];
					if ( f.Kind == 3 )
					{
						int count = Vbr( 6 );
						if ( ++j >= fields.Length || (uint)count > 65536 ) throw new FormatException();
						for ( int k = 0; k < count; k++ ) record.Add( Value( fields[j] ) );
					}
					else if ( f.Kind == 5 )
					{
						int size = Vbr( 6 );
						bit = (bit + 31) & ~31;
						if ( bit > limit || (uint)size > (limit - bit) / 8 ) throw new FormatException();
						bit = (bit + size * 8 + 31) & ~31;
					}
					else record.Add( Value( f ) );
				}
			}
			if ( id == 0 && record.Count == 2 && record[0] == 1 )
			{
				if ( !inherited.TryGetValue( record[1], out dest ) )
					inherited[record[1]] = dest = new();
			}
			if ( id == 15 && record.Count > 1 && record[0] == 1 )
			{
				var str = new StringBuilder();
				for ( int i = 1; i < record.Count; i++ ) str.Append( (char)record[i] );
				names.Add( str.ToString() );
			}
		}
	}

	public static List<string> Names( ReadOnlySpan<byte> program )
	{
		if ( program.Length < 28 || program.Length > 1048576 ) return [];
		int offset = BinaryPrimitives.ReadInt32LittleEndian( program[16..] );
		int size = BinaryPrimitives.ReadInt32LittleEndian( program[20..] );
		if ( offset < 16 || offset > program.Length - 12 || size < 4 || size > program.Length - 8 - offset ) return [];
		var buf = program.Slice( 8 + offset, size );
		if ( BinaryPrimitives.ReadUInt32LittleEndian( buf ) != 0xDEC04342 ) return [];
		var reader = new ApexDxil( buf.ToArray() );
		try { reader.Block( -1, 2, 0 ); }
		catch ( FormatException ) { return []; }
		return reader.names;
	}
}