using System;
using System.Buffers.Binary;
using System.Text;

namespace Descent;

// The mounted D1 campaign uses eight-line END/TXB descriptions and uncompressed
// 8-bit Deluxe Paint PBM images. Data belongs to the loaded level, never a static cache.
internal sealed record MineExterior( string GroundName, string HeightName, string PlanetName,
	int ExitI, int ExitJ, int Heading, int PlanetHeading, int PlanetPitch, int PlanetSize,
	int StationHeading, int StationPitch, ReadOnlyMemory<byte> Ground, ReadOnlyMemory<byte> Heights,
	ReadOnlyMemory<byte> Planet )
{
	internal static MineExterior Read( HogFile hog, Stream file, string level )
	{
		string stem = level[..^4];
		byte[] bytes = hog.ReadBytes( file, stem + ".end" );
		if ( bytes == null )
		{
			bytes = hog.ReadBytes( file, stem + ".txb" );
			if ( bytes == null ) return stem.Equals( "level01", StringComparison.OrdinalIgnoreCase ) ? null
				: Read( hog, file, "level01.rdl" );
			// ENDLEVEL.C load_endlevel_data and COMPBIT.H.
			static int Rol( int c ) => ((c << 1) & 255) | (c >> 7);
			for ( int i = 0; i < bytes.Length; i++ )
				if ( bytes[i] != 10 ) bytes[i] = (byte)Rol( Rol( bytes[i] ) ^ 0xd3 );
		}
		var lines = Encoding.ASCII.GetString( bytes ).Split( '\n' )
			.Select( x => x.Split( ';' )[0].Trim() ).Where( x => x.Length > 0 ).ToArray();
		if ( lines.Length != 8 ) throw new InvalidDataException( "Invalid ending " + level );
		static int Number( string value ) => int.Parse( value, System.Globalization.CultureInfo.InvariantCulture );
		static (int, int) Pair( string value )
		{
			var pair = value.Split( ',' );
			if ( pair.Length != 2 ) throw new InvalidDataException( value );
			return (Number( pair[0] ), Number( pair[1] ));
		}
		var (exitI, exitJ) = Pair( lines[2] );
		var (ph, pp) = Pair( lines[5] );
		var (sh, sp) = Pair( lines[7] );
		var palette = hog.ReadBytes( file, "palette.256" );
		if ( palette is not { Length: >= 768 } ) throw new InvalidDataException( "palette.256" );
		byte[] Load( int line, int width ) => ReadPbm( hog.ReadBytes( file, lines[line] ), width, palette );
		return new( lines[0], lines[1], lines[4], exitI, exitJ, Number( lines[3] ), ph, pp, Number( lines[6] ),
			sh, sp, Load( 0, 64 ), Load( 1, 16 ), Load( 4, 64 ) );
	}

	// The briefing draws the PBM indices directly in the PCX palette.
	internal static byte[] ReadPortrait( byte[] bytes ) => ReadBody( bytes, 64, out _, out _ );

	static byte[] ReadBody( byte[] bytes, int width, out ReadOnlySpan<byte> header, out ReadOnlySpan<byte> map )
	{
		ReadOnlySpan<byte> data = bytes;
		if ( data.Length < 12 || !data[..4].SequenceEqual( "FORM"u8 ) ||
			BinaryPrimitives.ReadInt32BigEndian( data[4..] ) != data.Length - 8 ||
			!data[8..12].SequenceEqual( "PBM "u8 ) ) throw new InvalidDataException( "Expected PBM" );
		header = map = default;
		ReadOnlySpan<byte> body = default;
		for ( int p = 12; p < data.Length; )
		{
			if ( data.Length - p < 8 ) throw new InvalidDataException( "Truncated PBM" );
			var tag = data.Slice( p, 4 );
			int size = BinaryPrimitives.ReadInt32BigEndian( data[(p + 4)..] );
			p += 8;
			if ( (uint)size > data.Length - p ) throw new InvalidDataException( "Invalid PBM chunk" );
			var chunk = data.Slice( p, size );
			if ( tag.SequenceEqual( "BMHD"u8 ) ) header = chunk;
			if ( tag.SequenceEqual( "CMAP"u8 ) ) map = chunk;
			if ( tag.SequenceEqual( "BODY"u8 ) ) body = chunk;
			p += size + (size & 1);
		}
		if ( header.Length != 20 || BinaryPrimitives.ReadUInt16BigEndian( header ) != width ||
			BinaryPrimitives.ReadUInt16BigEndian( header[2..] ) != width || header[8] != 8 ||
			header[9] != 2 || header[10] != 0 || body.Length != width * width || map.Length != 768 )
			throw new InvalidDataException( "Unsupported ending bitmap" );
		return body.ToArray();
	}

	internal static byte[] ReadPbm( byte[] bytes, int width, byte[] palette )
	{
		var image = ReadBody( bytes, width, out var header, out var map );
		if ( width == 16 )
		{
			int low = image.Min();
			for ( int i = 0; i < image.Length; i++ ) image[i] -= (byte)low;
			return image;
		}

		// IFF.C reduces CMAP to VGA channels. PALETTE.C excludes 254 and 255
		// from nearest-color candidates and keeps the first entry on a tie.
		Span<byte> lookup = stackalloc byte[256];
		int transparent = BinaryPrimitives.ReadUInt16BigEndian( header[12..] );
		for ( int i = 0; i < 256; i++ )
		{
			if ( i == transparent ) { lookup[i] = 255; continue; }
			int best = int.MaxValue;
			for ( int k = 0; k < 254; k++ )
			{
				int r = (map[3 * i] >> 2) - palette[3 * k], g = (map[3 * i + 1] >> 2) - palette[3 * k + 1], b = (map[3 * i + 2] >> 2) - palette[3 * k + 2];
				int distance = r * r + g * g + b * b;
				if ( distance >= best ) continue;
				best = distance;
				lookup[i] = (byte)k;
				if ( best == 0 ) break;
			}
		}
		for ( int i = 0; i < image.Length; i++ ) image[i] = lookup[image[i]];
		return image;
	}
}

internal sealed partial class RetailMine
{
	internal readonly record struct Tunnel( int FirstSide, int Length, int Transition, int Last, int ExitSide );

	// ENDLEVEL.C selects by actual displacement, breaking ties in descending side order.
	internal int ExitSide( int segment, Point motion )
	{
		var direction = motion.QuickUnit();
		int side = -1, best = -131072;
		var center = Center( segment );
		for ( int i = 5; i >= 0; i-- )
		{
			if ( GetSide( segment, i ).Child == -1 ) continue;
			int dot = (Center( segment, i ) - center).QuickUnit().Dot( direction );
			if ( Math.Abs( dot ) < 256 ) dot = 0;
			if ( dot <= best ) continue;
			side = i;
			best = dot;
		}
		return side;
	}

	internal static int Opposite( int side ) => side < 4 ? side ^ 2 : side ^ 1;
	internal Tunnel? FindTunnel( int segment, Point motion )
	{
		int first = ExitSide( segment, motion );
		if ( first < 0 ) return null;
		int side = first, count = 0;
		Span<int> path = stackalloc int[Segments.Length];
		while ( count < path.Length )
		{
			int next = GetSide( segment, side ).Child;
			if ( next < 0 ) return next == -2 && count > 0 ? new Tunnel( first, count, path[count / 3], segment, side ) : null;
			int entry = ConnectedSide( segment, side );
			if ( entry < 0 ) return null;
			segment = path[count++] = next;
			side = Opposite( entry );
		}
		return null;
	}
}
