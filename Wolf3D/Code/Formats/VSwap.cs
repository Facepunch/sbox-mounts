using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Wolf3D;

/// <summary>Offsets are absolute, page numbers are zero-based. Keep one directory in the source bytes.</summary>
internal sealed class VSwap : IDisposable
{
	volatile byte[] archive;
	readonly byte[] rgb;
	public int Count { get; }
	public int SpriteStart { get; }
	public int SoundStart { get; }

	public VSwap( byte[] data, byte[] rgb )
	{
		archive = data;
		this.rgb = rgb;
		if ( data.Length < 6 ) throw new InvalidDataException( "Truncated VSWAP header" );
		Count = ReadUInt16LittleEndian( data );
		SpriteStart = ReadUInt16LittleEndian( data.AsSpan( 2 ) );
		SoundStart = ReadUInt16LittleEndian( data.AsSpan( 4 ) );
		if ( SpriteStart == 0 || SpriteStart >= SoundStart || SoundStart > Count || 6 + Count * 6 > data.Length )
			throw new InvalidDataException( "Invalid VSWAP directory" );

		for ( int i = 0; i < SoundStart; i++ )
		{
			var page = Page( i );
			if ( page.IsEmpty ) continue;
			if ( i < SpriteStart && page.Length != 4096 ) throw new InvalidDataException( $"Invalid wall {i}" );
			if ( i >= SpriteStart ) Sprite( page, default );
		}
	}

	public ReadOnlySpan<byte> Page( int index )
	{
		// Streaming reads may overlap shutdown. A read already in progress keeps its own span alive.
		var data = archive ?? throw new ObjectDisposedException( nameof( VSwap ) );
		if ( (uint)index >= Count ) throw new ArgumentOutOfRangeException( nameof( index ) );
		int offset = ReadInt32LittleEndian( data.AsSpan( 6 + index * 4 ) );
		int length = ReadUInt16LittleEndian( data.AsSpan( 6 + Count * 4 + index * 2 ) );
		if ( offset == 0 || length == 0 ) return default;
		if ( offset < 6 + Count * 6 || offset > data.Length - length )
			throw new InvalidDataException( $"Invalid VSWAP page {index}" );
		return data.AsSpan( offset, length );
	}

	public void Dispose() => archive = null;

	// ReadDigiSoundTable uses the running page count only to find the end
	// of the directory. Each entry supplies its own relative start page.
	public int SoundCount
	{
		get
		{
			if ( SoundStart >= Count - 1 ) return 0;
			var table = Page( Count - 1 );
			int page = SoundStart, n = 0;
			while ( page < Count - 1 && n < Math.Min( table.Length, 4096 ) / 4 )
			{
				int length = ReadUInt16LittleEndian( table.Slice( n * 4 + 2 ) );
				page += (length + 4095) / 4096;
				n++;
			}
			return n;
		}
	}

	public byte[] SoundPcm( int sound )
	{
		if ( (uint)sound >= SoundCount ) throw new ArgumentOutOfRangeException( nameof( sound ) );
		var data = archive ?? throw new ObjectDisposedException( nameof( VSwap ) );
		var entry = Page( Count - 1 ).Slice( sound * 4 );
		int page = SoundStart + ReadUInt16LittleEndian( entry );
		int length = ReadUInt16LittleEndian( entry.Slice( 2 ) );
		if ( page >= Count - 1 || length == 0 ) throw new InvalidDataException( "Invalid digi entry" );
		int offset = ReadInt32LittleEndian( data.AsSpan( 6 + page * 4 ) );
		if ( offset < 6 + 6 * Count || offset > data.Length - length ) throw new InvalidDataException( "Invalid digi range" );
		int count = (int)(length * (44100d / 7042));
		var pcm = new byte[count * 2];
		for ( int i = 0; i < count; i++ )
		{
			int source = (int)(i * (7042d / 44100));
			pcm[i * 2 + 1] = (byte)(data[offset + source] ^ 128);
		}
		return pcm;
	}

	public void WriteColor( int index, Span<byte> pixel )
	{
		rgb.AsSpan( index * 3, 3 ).CopyTo( pixel );
		pixel[3] = 255;
	}

	public void WriteRgba( int index, Span<byte> pixels )
	{
		if ( pixels.Length != 64 * 64 * 4 || (uint)index >= SoundStart ) throw new ArgumentException();
		var page = Page( index );
		if ( page.IsEmpty ) throw new InvalidDataException( "Missing VSWAP picture" );
		if ( index >= SpriteStart )
		{
			pixels.Clear();
			Sprite( page, pixels );
			return;
		}

		for ( int x = 0; x < 64; x++ )
			for ( int y = 0; y < 64; y++ )
				Pixel( pixels, x, y, page[x * 64 + y] );
	}

	void Pixel( Span<byte> pixels, int x, int y, byte color )
	{
		int at = (y * 64 + x) * 4;
		rgb.AsSpan( color * 3, 3 ).CopyTo( pixels[at..] );
		pixels[at + 3] = 255;
	}

	// DecodeSprite's retail path consumes texels sequentially, ignoring the middle command word.
	// An empty destination validates column spans without allocating or rendering a picture.
	void Sprite( ReadOnlySpan<byte> page, Span<byte> pixels )
	{
		if ( page.Length < 4 ) throw new InvalidDataException( "Truncated sprite" );
		int left = ReadUInt16LittleEndian( page ), right = ReadUInt16LittleEndian( page[2..] );
		int texel = 4 + (right - left + 1) * 2;
		if ( right >= 64 || left > right || texel > page.Length ) throw new InvalidDataException( "Invalid sprite columns" );

		for ( int x = left; x <= right; x++ )
		{
			int command = ReadUInt16LittleEndian( page[(4 + (x - left) * 2)..] );
			for ( int segment = 0; segment < 64; segment++, command += 6 )
			{
				if ( command + 2 > page.Length ) throw new InvalidDataException( "Truncated sprite command" );
				int end = ReadUInt16LittleEndian( page[command..] );
				if ( end == 0 ) break;
				if ( command + 6 > page.Length ) throw new InvalidDataException( "Truncated sprite run" );
				int start = ReadUInt16LittleEndian( page[(command + 4)..] ) / 2;
				end /= 2;
				if ( start > end || end > 64 || texel + end - start > page.Length )
					throw new InvalidDataException( "Invalid sprite run" );
				if ( pixels.IsEmpty ) texel += end - start;
				else for ( int y = start; y < end; y++ ) Pixel( pixels, x, y, page[texel++] );
			}
		}
	}
}
