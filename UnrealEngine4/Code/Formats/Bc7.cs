using System;
using System.Buffers.Binary;

namespace UnrealEngine4.Formats;

/// <summary>
/// BC7 decoding on the CPU, for reading parts of Respawn's BC7 textures (the UI atlases) without the GPU. Modes 0-7 with
/// their partitions, anchors, p-bits, rotation and index selection, as the BC7 format defines them.
/// </summary>
internal static class Bc7
{
	/// <summary>Per mode: subsets, partition bits, rotation bits, index selection bits, colour and alpha bits, per-endpoint and shared p-bits, index bits.</summary>
	static readonly (int Subsets, int PartitionBits, int RotationBits, int SelectionBits, int ColorBits, int AlphaBits, int EndpointP, int SharedP, int IndexBits, int IndexBits2)[] Modes =
	[
		(3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
		(2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
		(3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
		(2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
		(1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
		(1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
		(1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
		(2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
	];

	static readonly byte[] Weights2 = [0, 21, 43, 64];
	static readonly byte[] Weights3 = [0, 9, 18, 27, 37, 46, 55, 64];
	static readonly byte[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

	static byte[] Weights( int bits ) => bits switch { 2 => Weights2, 3 => Weights3, _ => Weights4 };

	struct Bits( ulong low, ulong high )
	{
		int _at;

		public int Read( int count )
		{
			if ( count == 0 ) return 0;
			var value = _at < 64 ? (low >> _at) | (_at > 0 && _at + count > 64 ? high << (64 - _at) : 0) : high >> (_at - 64);
			_at += count;
			return (int)(value & ((1UL << count) - 1));
		}
	}

	/// <summary>Decodes a 16-byte block into 16 RGBA pixels, row by row. A reserved mode decodes to transparent black.</summary>
	public static void DecodeBlock( ReadOnlySpan<byte> block, Span<UeColor> pixels )
	{
		var bits = new Bits( BinaryPrimitives.ReadUInt64LittleEndian( block ), BinaryPrimitives.ReadUInt64LittleEndian( block[8..] ) );
		var mode = 0;
		while ( mode < 8 && bits.Read( 1 ) == 0 ) mode++;
		if ( mode == 8 )
		{
			pixels[..16].Fill( new UeColor( 0, 0, 0, 0 ) );
			return;
		}
		var m = Modes[mode];
		var partition = bits.Read( m.PartitionBits );
		var rotation = bits.Read( m.RotationBits );
		var selection = bits.Read( m.SelectionBits );

		// Endpoints by [endpoint * 4 + channel], endpoint = subset * 2 + 0 or 1.
		Span<int> endpoints = stackalloc int[24];
		var count = m.Subsets * 2;
		for ( var channel = 0; channel < 3; channel++ )
			for ( var e = 0; e < count; e++ )
				endpoints[e * 4 + channel] = bits.Read( m.ColorBits );
		for ( var e = 0; e < count; e++ )
			endpoints[e * 4 + 3] = m.AlphaBits > 0 ? bits.Read( m.AlphaBits ) : 255;
		var colorBits = m.ColorBits;
		var alphaBits = m.AlphaBits;
		if ( m.EndpointP > 0 || m.SharedP > 0 )
		{
			Span<int> p = stackalloc int[6];
			if ( m.EndpointP > 0 )
				for ( var e = 0; e < count; e++ ) p[e] = bits.Read( 1 );
			else
				for ( var s = 0; s < m.Subsets; s++ ) p[s * 2] = p[s * 2 + 1] = bits.Read( 1 );
			for ( var e = 0; e < count; e++ )
				for ( var channel = 0; channel < (alphaBits > 0 ? 4 : 3); channel++ )
					endpoints[e * 4 + channel] = (endpoints[e * 4 + channel] << 1) | p[e];
			colorBits++;
			if ( alphaBits > 0 ) alphaBits++;
		}
		for ( var e = 0; e < count; e++ )
			for ( var channel = 0; channel < 4; channel++ )
			{
				var precision = channel < 3 ? colorBits : alphaBits;
				if ( precision == 0 ) continue;
				var v = endpoints[e * 4 + channel] << (8 - precision);
				endpoints[e * 4 + channel] = v | (v >> precision);
			}

		Span<int> subsets = stackalloc int[16];
		for ( var i = 0; i < 16; i++ )
			subsets[i] = m.Subsets switch { 2 => Partitions2[partition * 16 + i], 3 => Partitions3[partition * 16 + i], _ => 0 };
		bool Anchor( int i ) => i == 0 || m.Subsets == 2 && i == Anchors2[partition]
			|| m.Subsets == 3 && (i == Anchors3a[partition] || i == Anchors3b[partition]);

		Span<int> primary = stackalloc int[16];
		Span<int> secondary = stackalloc int[16];
		for ( var i = 0; i < 16; i++ )
			primary[i] = bits.Read( m.IndexBits - (Anchor( i ) ? 1 : 0) );
		if ( m.IndexBits2 > 0 )
			for ( var i = 0; i < 16; i++ )
				secondary[i] = bits.Read( m.IndexBits2 - (i == 0 ? 1 : 0) );

		for ( var i = 0; i < 16; i++ )
		{
			var e0 = subsets[i] * 2 * 4;
			var e1 = e0 + 4;
			int colorIndex = primary[i], alphaIndex = primary[i], colorPrecision = m.IndexBits, alphaPrecision = m.IndexBits;
			if ( m.IndexBits2 > 0 )
				(colorIndex, colorPrecision, alphaIndex, alphaPrecision) = selection == 0
					? (primary[i], m.IndexBits, secondary[i], m.IndexBits2)
					: (secondary[i], m.IndexBits2, primary[i], m.IndexBits);
			var cw = Weights( colorPrecision )[colorIndex];
			var aw = Weights( alphaPrecision )[alphaIndex];
			int r = Mix( endpoints, e0, e1, 0, cw ), g = Mix( endpoints, e0, e1, 1, cw ), b = Mix( endpoints, e0, e1, 2, cw );
			var a = m.AlphaBits > 0 ? Mix( endpoints, e0, e1, 3, aw ) : 255;
			(r, g, b, a) = rotation switch { 1 => (a, g, b, r), 2 => (r, a, b, g), 3 => (r, g, a, b), _ => (r, g, b, a) };
			pixels[i] = new UeColor( (byte)r, (byte)g, (byte)b, (byte)a );
		}
	}

	static int Mix( ReadOnlySpan<int> endpoints, int e0, int e1, int channel, int weight ) =>
		((64 - weight) * endpoints[e0 + channel] + weight * endpoints[e1 + channel] + 32) >> 6;

	/// <summary>A rect of a BC7 image's pixels, row by row; <paramref name="data"/> holds its blocks row by row.</summary>
	public static UeColor[] DecodeRect( ReadOnlySpan<byte> data, int width, int x, int y, int w, int h )
	{
		var result = new UeColor[w * h];
		var blocksWide = (width + 3) / 4;
		Span<UeColor> block = stackalloc UeColor[16];
		for ( var by = y / 4; by <= (y + h - 1) / 4; by++ )
			for ( var bx = x / 4; bx <= (x + w - 1) / 4; bx++ )
			{
				DecodeBlock( data.Slice( (by * blocksWide + bx) * 16, 16 ), block );
				for ( var i = 0; i < 16; i++ )
				{
					int px = bx * 4 + i % 4 - x, py = by * 4 + i / 4 - y;
					if ( px >= 0 && px < w && py >= 0 && py < h ) result[py * w + px] = block[i];
				}
			}
		return result;
	}

	// Subset per pixel for each partition, and the anchor pixels of subsets 1 and 2 (pixel 0 anchors subset 0), as the BC7
	// format defines them.
	static readonly byte[] Partitions2 =
	[
		0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1,
		0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1,
		0, 1, 1, 1, 0, 1, 1, 1, 0, 1, 1, 1, 0, 1, 1, 1,
		0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 1, 1,
		0, 0, 1, 1, 0, 1, 1, 1, 0, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 0, 1, 0, 0, 1, 1, 0, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 1, 1, 0, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 1, 1,
		0, 0, 1, 1, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 1, 1,
		0, 0, 0, 1, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1,
		0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 1, 0, 1, 1, 1, 1,
		0, 1, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0,
		0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 1, 0,
		0, 1, 1, 1, 0, 0, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0,
		0, 0, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0,
		0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 0, 0, 1, 1, 1, 0,
		0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 0, 0,
		0, 1, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 0, 1,
		0, 0, 1, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0,
		0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 1, 0, 0,
		0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0,
		0, 0, 1, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 1, 0, 0,
		0, 0, 0, 1, 0, 1, 1, 1, 1, 1, 1, 0, 1, 0, 0, 0,
		0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0,
		0, 1, 1, 1, 0, 0, 0, 1, 1, 0, 0, 0, 1, 1, 1, 0,
		0, 0, 1, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 1, 0, 0,
		0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1,
		0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0, 0, 1, 1, 1, 1,
		0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0,
		0, 0, 1, 1, 0, 0, 1, 1, 1, 1, 0, 0, 1, 1, 0, 0,
		0, 0, 1, 1, 1, 1, 0, 0, 0, 0, 1, 1, 1, 1, 0, 0,
		0, 1, 0, 1, 0, 1, 0, 1, 1, 0, 1, 0, 1, 0, 1, 0,
		0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1,
		0, 1, 0, 1, 1, 0, 1, 0, 1, 0, 1, 0, 0, 1, 0, 1,
		0, 1, 1, 1, 0, 0, 1, 1, 1, 1, 0, 0, 1, 1, 1, 0,
		0, 0, 0, 1, 0, 0, 1, 1, 1, 1, 0, 0, 1, 0, 0, 0,
		0, 0, 1, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 1, 0, 0,
		0, 0, 1, 1, 1, 0, 1, 1, 1, 1, 0, 1, 1, 1, 0, 0,
		0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0,
		0, 0, 1, 1, 1, 1, 0, 0, 1, 1, 0, 0, 0, 0, 1, 1,
		0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1,
		0, 0, 0, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 0, 0, 0,
		0, 1, 0, 0, 1, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0,
		0, 0, 1, 0, 0, 1, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0,
		0, 0, 0, 0, 0, 0, 1, 0, 0, 1, 1, 1, 0, 0, 1, 0,
		0, 0, 0, 0, 0, 1, 0, 0, 1, 1, 1, 0, 0, 1, 0, 0,
		0, 1, 1, 0, 1, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 1,
		0, 0, 1, 1, 0, 1, 1, 0, 1, 1, 0, 0, 1, 0, 0, 1,
		0, 1, 1, 0, 0, 0, 1, 1, 1, 0, 0, 1, 1, 1, 0, 0,
		0, 0, 1, 1, 1, 0, 0, 1, 1, 1, 0, 0, 0, 1, 1, 0,
		0, 1, 1, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 0, 0, 1,
		0, 1, 1, 0, 0, 0, 1, 1, 0, 0, 1, 1, 1, 0, 0, 1,
		0, 1, 1, 1, 1, 1, 1, 0, 1, 0, 0, 0, 0, 0, 0, 1,
		0, 0, 0, 1, 1, 0, 0, 0, 1, 1, 1, 0, 0, 1, 1, 1,
		0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1,
		0, 0, 1, 1, 0, 0, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0,
		0, 0, 1, 0, 0, 0, 1, 0, 1, 1, 1, 0, 1, 1, 1, 0,
		0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 1, 1, 0, 1, 1, 1,
	];
	static readonly byte[] Partitions3 =
	[
		0, 0, 1, 1, 0, 0, 1, 1, 0, 2, 2, 1, 2, 2, 2, 2,
		0, 0, 0, 1, 0, 0, 1, 1, 2, 2, 1, 1, 2, 2, 2, 1,
		0, 0, 0, 0, 2, 0, 0, 1, 2, 2, 1, 1, 2, 2, 1, 1,
		0, 2, 2, 2, 0, 0, 2, 2, 0, 0, 1, 1, 0, 1, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 2, 2, 1, 1, 2, 2,
		0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 2, 2, 0, 0, 2, 2,
		0, 0, 2, 2, 0, 0, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1,
		0, 0, 1, 1, 0, 0, 1, 1, 2, 2, 1, 1, 2, 2, 1, 1,
		0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2,
		0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2,
		0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2,
		0, 0, 1, 2, 0, 0, 1, 2, 0, 0, 1, 2, 0, 0, 1, 2,
		0, 1, 1, 2, 0, 1, 1, 2, 0, 1, 1, 2, 0, 1, 1, 2,
		0, 1, 2, 2, 0, 1, 2, 2, 0, 1, 2, 2, 0, 1, 2, 2,
		0, 0, 1, 1, 0, 1, 1, 2, 1, 1, 2, 2, 1, 2, 2, 2,
		0, 0, 1, 1, 2, 0, 0, 1, 2, 2, 0, 0, 2, 2, 2, 0,
		0, 0, 0, 1, 0, 0, 1, 1, 0, 1, 1, 2, 1, 1, 2, 2,
		0, 1, 1, 1, 0, 0, 1, 1, 2, 0, 0, 1, 2, 2, 0, 0,
		0, 0, 0, 0, 1, 1, 2, 2, 1, 1, 2, 2, 1, 1, 2, 2,
		0, 0, 2, 2, 0, 0, 2, 2, 0, 0, 2, 2, 1, 1, 1, 1,
		0, 1, 1, 1, 0, 1, 1, 1, 0, 2, 2, 2, 0, 2, 2, 2,
		0, 0, 0, 1, 0, 0, 0, 1, 2, 2, 2, 1, 2, 2, 2, 1,
		0, 0, 0, 0, 0, 0, 1, 1, 0, 1, 2, 2, 0, 1, 2, 2,
		0, 0, 0, 0, 1, 1, 0, 0, 2, 2, 1, 0, 2, 2, 1, 0,
		0, 1, 2, 2, 0, 1, 2, 2, 0, 0, 1, 1, 0, 0, 0, 0,
		0, 0, 1, 2, 0, 0, 1, 2, 1, 1, 2, 2, 2, 2, 2, 2,
		0, 1, 1, 0, 1, 2, 2, 1, 1, 2, 2, 1, 0, 1, 1, 0,
		0, 0, 0, 0, 0, 1, 1, 0, 1, 2, 2, 1, 1, 2, 2, 1,
		0, 0, 2, 2, 1, 1, 0, 2, 1, 1, 0, 2, 0, 0, 2, 2,
		0, 1, 1, 0, 0, 1, 1, 0, 2, 0, 0, 2, 2, 2, 2, 2,
		0, 0, 1, 1, 0, 1, 2, 2, 0, 1, 2, 2, 0, 0, 1, 1,
		0, 0, 0, 0, 2, 0, 0, 0, 2, 2, 1, 1, 2, 2, 2, 1,
		0, 0, 0, 0, 0, 0, 0, 2, 1, 1, 2, 2, 1, 2, 2, 2,
		0, 2, 2, 2, 0, 0, 2, 2, 0, 0, 1, 2, 0, 0, 1, 1,
		0, 0, 1, 1, 0, 0, 1, 2, 0, 0, 2, 2, 0, 2, 2, 2,
		0, 1, 2, 0, 0, 1, 2, 0, 0, 1, 2, 0, 0, 1, 2, 0,
		0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 0, 0, 0, 0,
		0, 1, 2, 0, 1, 2, 0, 1, 2, 0, 1, 2, 0, 1, 2, 0,
		0, 1, 2, 0, 2, 0, 1, 2, 1, 2, 0, 1, 0, 1, 2, 0,
		0, 0, 1, 1, 2, 2, 0, 0, 1, 1, 2, 2, 0, 0, 1, 1,
		0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 0, 0, 0, 0, 1, 1,
		0, 1, 0, 1, 0, 1, 0, 1, 2, 2, 2, 2, 2, 2, 2, 2,
		0, 0, 0, 0, 0, 0, 0, 0, 2, 1, 2, 1, 2, 1, 2, 1,
		0, 0, 2, 2, 1, 1, 2, 2, 0, 0, 2, 2, 1, 1, 2, 2,
		0, 0, 2, 2, 0, 0, 1, 1, 0, 0, 2, 2, 0, 0, 1, 1,
		0, 2, 2, 0, 1, 2, 2, 1, 0, 2, 2, 0, 1, 2, 2, 1,
		0, 1, 0, 1, 2, 2, 2, 2, 2, 2, 2, 2, 0, 1, 0, 1,
		0, 0, 0, 0, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1,
		0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 2, 2, 2, 2,
		0, 2, 2, 2, 0, 1, 1, 1, 0, 2, 2, 2, 0, 1, 1, 1,
		0, 0, 0, 2, 1, 1, 1, 2, 0, 0, 0, 2, 1, 1, 1, 2,
		0, 0, 0, 0, 2, 1, 1, 2, 2, 1, 1, 2, 2, 1, 1, 2,
		0, 2, 2, 2, 0, 1, 1, 1, 0, 1, 1, 1, 0, 2, 2, 2,
		0, 0, 0, 2, 1, 1, 1, 2, 1, 1, 1, 2, 0, 0, 0, 2,
		0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 2, 2, 2, 2,
		0, 0, 0, 0, 0, 0, 0, 0, 2, 1, 1, 2, 2, 1, 1, 2,
		0, 1, 1, 0, 0, 1, 1, 0, 2, 2, 2, 2, 2, 2, 2, 2,
		0, 0, 2, 2, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 2, 2,
		0, 0, 2, 2, 1, 1, 2, 2, 1, 1, 2, 2, 0, 0, 2, 2,
		0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 1, 1, 2,
		0, 0, 0, 2, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 1,
		0, 2, 2, 2, 1, 2, 2, 2, 0, 2, 2, 2, 1, 2, 2, 2,
		0, 1, 0, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2,
		0, 1, 1, 1, 2, 0, 1, 1, 2, 2, 0, 1, 2, 2, 2, 0,
	];
	static readonly byte[] Anchors2 =
	[
		15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
		15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
		15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
		6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
	];
	static readonly byte[] Anchors3a =
	[
		3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3,
		3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
		8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15,
		3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
	];
	static readonly byte[] Anchors3b =
	[
		15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8,
		15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
		15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8,
		15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
	];
}
