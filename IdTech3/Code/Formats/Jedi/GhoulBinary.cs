using System.Text;

namespace IdTech3.jedi;

internal sealed class GhoulBinary( byte[] bytes )
{
	public int Length => bytes?.Length ?? 0;

	public void Range( long offset, long size, long? end = null )
	{
		long limit = end ?? Length;
		if ( bytes == null || limit > Length || offset < 0 || size < 0 || offset > limit || size > limit - offset )
			throw new InvalidDataException( "Ghoul2 range outside file or section" );
	}

	public int Int( int offset )
	{
		Range( offset, 4 );
		return BitConverter.ToInt32( bytes, offset );
	}

	public uint UInt( int offset )
	{
		Range( offset, 4 );
		return BitConverter.ToUInt32( bytes, offset );
	}

	public ushort UShort( int offset )
	{
		Range( offset, 2 );
		return BitConverter.ToUInt16( bytes, offset );
	}

	public byte Byte( int offset )
	{
		Range( offset, 1 );
		return bytes[offset];
	}

	public float Float( int offset )
	{
		Range( offset, 4 );
		var value = BitConverter.ToSingle( bytes, offset );
		if ( !float.IsFinite( value ) )
			throw new InvalidDataException( "Non-finite Ghoul2 value" );
		return value;
	}

	public Vector3 Vector( int offset ) => new( Float( offset ), Float( offset + 4 ), Float( offset + 8 ) );
	public string Text( int offset, int length )
	{
		Range( offset, length );
		return Encoding.ASCII.GetString( bytes, offset, length ).Split( '\0' )[0];
	}

	public int Count( int offset, int maximum, bool allowZero = false )
	{
		var value = Int( offset );
		if ( value < (allowZero ? 0 : 1) || value > maximum )
			throw new InvalidDataException( "Invalid Ghoul2 count" );
		return value;
	}

	public void Header( string ident, int minimum )
	{
		Range( 0, minimum );
		if ( Text( 0, 4 ) != ident || Int( 4 ) != 6 )
			throw new InvalidDataException( "Expected Ghoul2 " + ident + " version 6" );
	}
}
