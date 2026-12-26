using System;
using System.IO;

namespace Descent;

// Retail HMIMDRV.386 FMMIDI.COM (OPL2). Interpret only its FM routines in a private
// 64 KiB array. No native execution, machine I/O, host pointers or external calls.
// Segment bases are zero. The only output is the register pair at the AdLib writer.
internal sealed class HmiFm
{
	const int Melody = 0x4000, Drums = 0x6000, Message = 0x8000, Registers = 0x8100;
	readonly byte[] ram = new byte[65536];
	readonly Action<int, int> write;
	int ip, left, right;

	public HmiFm( byte[] driver, byte[] melody, byte[] drums, Action<int, int> output )
	{
		if ( driver.Length != 0x31ac || melody.Length != 5404 || drums.Length != 5404 )
			throw new InvalidDataException( "Unsupported FM driver or instrument bank" );
		long version = 0;
		for ( int i = 0; i < driver.Length; i++ ) version += (i + 1L) * driver[i];
		if ( version != 4902778164L ) throw new InvalidDataException( "Unknown FMMIDI revision" );
		driver.CopyTo( ram, 0 );
		melody.CopyTo( ram, Melody );
		drums.CopyTo( ram, Drums );
		write = output;
		Store( Message, 0x388 );
		Run( 0xa13, Message );
		Run( 0xbd2, Melody );
		Run( 0xbd2, Drums );
	}

	public void Send( int status, int a, int b )
	{
		Store( Message, status | a << 8 | b << 16 );
		Run( 0x816, Message );
	}

	static int Reg( int n ) => Registers + n * 4;
	int Read( int p, int size = 4 ) => size == 1 ? ram[p] : size == 2 ? BitConverter.ToUInt16( ram, p ) : BitConverter.ToInt32( ram, p );
	void Store( int p, int value, int size = 4 )
	{
		if ( p < 0x25c8 ) throw new InvalidDataException( "FM write outside data area" );
		for ( int i = 0; i < size; i++ ) ram[p + i] = (byte)(value >> (8 * i));
	}
	int Next( int n = 1 ) { int v = Read( ip, n ); ip += n; return v; }
	int Dword() => Next( 4 );
	int Signed() => (sbyte)Next();
	int Sp { get => Read( Reg( 4 ) ); set => Store( Reg( 4 ), value ); }
	void Push( int v ) { Sp -= 4; Store( Sp, v ); }
	int Pop() { int v = Read( Sp ); Sp += 4; return v; }
	int Address( int mod )
	{
		int mode = mod >> 6, r = mod & 7;
		if ( mode == 3 ) return Reg( r );
		int index = 0;
		if ( r == 4 )
		{
			int sib = Next();
			r = sib & 7;
			if ( (sib >> 3 & 7) != 4 ) index = Read( Reg( sib >> 3 & 7 ) ) << (sib >> 6);
		}
		int p = mode == 0 && r == 5 ? Dword() : Read( Reg( r ) );
		return p + index + (mode == 1 ? Signed() : mode == 2 ? Dword() : 0);
	}

	void Run( int entry, int data )
	{
		Sp = 0xfffc;
		Push( 0 ); Push( data ); Push( 0 ); Push( 0 ); Push( 0 );
		ip = entry;
		for ( int budget = 100000; budget > 0 && ip >= 0x816 && ip < 0x25c8; budget-- )
		{
			int op = Next();
			if ( op == 0x65 ) op = Next();
			int size = 4;
			if ( op == 0x66 ) { size = 2; op = Next(); }
			if ( op == 15 ) op = 0x100 + Next();
			if ( op is >= 0x50 and <= 0x57 ) { Push( Read( Reg( op & 7 ) ) ); continue; }
			if ( op is >= 0x58 and <= 0x5f ) { Store( Reg( op & 7 ), Pop() ); continue; }
			if ( op is >= 0xb8 and <= 0xbb ) { Store( Reg( op & 7 ), Dword() ); continue; }
			if ( op is >= 0x72 and <= 0x7c or >= 0x183 and <= 0x186 )
			{
				int delta = op > 255 ? Dword() : Signed();
				bool branch = (op & 15) switch
				{
					2 => (uint)left < (uint)right,
					3 => (uint)left >= (uint)right,
					4 => left == right,
					5 => left != right,
					6 => (uint)left <= (uint)right,
					12 => left < right,
					_ => throw new InvalidDataException()
				};
				if ( branch ) ip += delta;
				continue;
			}
			switch ( op )
			{
				case 0xe8:
					int dest = Dword() + ip;
					if ( dest == 0x1d88 ) write( ram[Sp], ram[Sp + 4] );
					else { Push( ip ); ip = dest; }
					continue;
				case 0xc9: Sp = Read( Reg( 5 ) ); Store( Reg( 5 ), Pop() ); continue;
				case 0xc3: ip = Pop(); if ( ip == 0 ) return; continue;
				case 0xe9: ip = Dword() + ip; continue;
				case 0xeb: ip = Signed() + ip; continue;
				case 0x68: Push( Dword() ); continue;
				case 0x6a: Push( Signed() ); continue;
				case 0xa1: Store( Registers, Read( Dword(), size ), size ); continue;
				case 0xa2: Store( Dword(), ram[Registers], 1 ); continue;
				case 0xa3: Store( Dword(), Read( Registers ), size ); continue;
				case 4: ram[Registers] += (byte)Next(); continue;
				case 12: ram[Registers] |= (byte)Next(); continue;
				case 0x24: ram[Registers] &= (byte)Next(); continue;
				case 0x25: Store( Registers, Read( Registers ) & Dword() ); continue;
			}
			if ( op is 8 or 0x80 or 0x88 or 0x8a or 0xc6 or 0x3a or 0xf6 or 0xfe or 0x1b6 ) size = 1;
			if ( op is 0x1b7 or 0x1bf ) size = 2;
			int mod = Next(), field = mod >> 3 & 7, p = Address( mod ), r = Reg( field );
			// AH is the high byte of AX in the driver's volume calculation.
			if ( size == 1 && mod == 0xc4 ) p = Registers + 1;
			if ( size == 1 && field == 4 && op is 0x88 or 0x8a ) r = Registers + 1;
			int a = Read( p, size ), b = Read( r, size );
			switch ( op )
			{
				case 0x88: case 0x89: Store( p, b, size ); break;
				case 0x8a: case 0x8b: Store( r, a, size ); break;
				case 0x8c: Store( p, 0, mod >= 192 ? 4 : 2 ); break;
				case 0x8e: break;
				case 0x8d: Store( r, p ); break;
				case 0x1b5: case 0x1b6: case 0x1b7: Store( r, a ); break;
				case 0x1bf: Store( r, (short)a ); break;
				case 0xc6: case 0xc7: Store( p, Next( size ), size ); break;
				case 0x39: left = a; right = b; break;
				case 0x3a: case 0x3b: left = b; right = a; break;
				case 0xf6: left = a & Next(); right = 0; break;
				case 0x80:
				case 0x81:
				case 0x83:
					int k = op == 0x83 ? Signed() : Next( size );
					if ( field == 7 ) { left = a; right = k; }
					else Store( p, field switch { 0 => a + k, 4 => a & k, 5 => a - k, _ => throw new InvalidDataException() }, size );
					break;
				case 1: Store( p, a + b ); break;
				case 3: Store( r, b + a ); break;
				case 8: case 9: Store( p, a | b, size ); break;
				case 11: Store( r, b | a ); break;
				case 0x29: Store( p, a - b ); break;
				case 0x2b: Store( r, b - a ); break;
				case 0x31: Store( p, a ^ b ); break;
				case 0xfe:
				case 0xff:
					if ( field == 6 ) Push( a );
					else Store( p, a + (field == 0 ? 1 : -1), size );
					break;
				case 0x1af: Store( r, a * b ); break;
				case 0x69: case 0x6b: Store( r, a * (op == 0x69 ? Dword() : Signed()) ); break;
				case 0xf7:
					long dividend = ((long)Read( Reg( 2 ) ) << 32) | (uint)Read( Registers );
					long divisor = field == 7 ? a : (long)(uint)a;
					Store( Registers, (int)(dividend / divisor) );
					Store( Reg( 2 ), (int)(dividend % divisor) );
					break;
				case 0xc1:
				case 0xd1:
					int shift = op == 0xc1 ? Next() : 1;
					Store( p, field switch { 4 => a << shift, 5 => a >>> shift, 7 => a >> shift, _ => throw new InvalidDataException() } );
					break;
				default: throw new InvalidDataException( $"Unsupported FM operation {op:x} near {ip:x}" );
			}
		}
		throw new InvalidDataException( "Invalid FM routine" );
	}
}
