using System;
using System.Collections.Generic;
using System.IO;

namespace PerfectDark.Formats;

public sealed class PdGlyph
{
	public char Character;

	/// <summary>How far below the top of the line the glyph starts, and its size without its edge.</summary>
	public int Baseline, Height, Width;

	/// <summary>Rows of sixteen pixels, each 0 (clear) to 15 (brightest). Null if the font does not draw this character.</summary>
	public byte[] Pixels;

	/// <summary>The glyph's rows: its height plus a row of edge above and below.</summary>
	public int Rows => Height + 2;

	public int Pixel( int x, int y ) => Pixels[y * PdFont.RowPixels + x];
}

/// <summary>
/// One of the game's fonts. A font is a table of 13 x 13 spacing adjustments, then 94 character
/// records for '!' to '~' (slot, offset from the line's top, height, width, spacing group, where
/// its pixels are), then the pixels. A glyph is stored as rows of sixteen 4-bit pixels with one
/// extra row above and below and one extra column either side for an outline.
///
/// Format reference: struct font in src/include/types.h and the drawing code in
/// src/game/game_1531a0.c, fgsfdsfgs/perfect_dark.
/// </summary>
public sealed class PdFont
{
	public const int RowPixels = 16;
	const int SpacingBytes = 13 * 13 * 4, Characters = 94, RecordBytes = 12, RowBytes = 8;

	public List<PdGlyph> Glyphs { get; } = new();

	/// <summary>
	/// How solid a glyph pixel is drawn. Pixels index the game's plain glyph table, which is white
	/// throughout: 0 to 8 see-through, 9 to 15 from faint to solid. (The game has a second table for
	/// text with an outline; that is not used here.) Reference: var8007fb3c in src/game/game_1531a0.c.
	/// </summary>
	public static int Alpha( int value ) => value is >= 9 and <= 15 ? (value == 15 ? 0xFF : (value - 8) * 0x24) : 0;

	public static PdFont Read( byte[] rom, int offset, int size )
	{
		int table = SpacingBytes, end = table + Characters * RecordBytes;
		if ( offset < 0 || size < end || offset + (long)size > rom.Length ) throw new InvalidDataException( "font is too small" );

		var font = new PdFont();
		for ( int i = 0; i < Characters; i++ )
		{
			int at = offset + table + i * RecordBytes;
			var glyph = new PdGlyph
			{
				Character = (char)('!' + i),
				Baseline = (sbyte)rom[at + 1],
				Height = rom[at + 2],
				Width = rom[at + 3],
			};

			long data = Be.U32( rom, at + 8 );
			int bytes = glyph.Rows * RowBytes;
			if ( data >= end && glyph.Height > 0 && data + bytes <= size )
			{
				glyph.Pixels = new byte[glyph.Rows * RowPixels];
				for ( int p = 0; p < glyph.Pixels.Length; p++ )
				{
					int b = rom[offset + (int)data + p / 2];
					glyph.Pixels[p] = (byte)((p & 1) == 0 ? b >> 4 : b & 0xF);
				}
			}

			font.Glyphs.Add( glyph );
		}
		return font;
	}

	/// <summary>
	/// Every character on one picture, sixteen to a row, in the order of their codes starting from
	/// the space, so a character's cell number is its code less 32. Each sits in its cell where it
	/// sits on a line of text. Pixels are white through grey; clear ones are transparent.
	/// </summary>
	public PdImage Sheet( out int cellWidth, out int cellHeight )
	{
		cellWidth = RowPixels;
		cellHeight = 1;
		foreach ( var glyph in Glyphs )
			if ( glyph.Pixels is not null ) cellHeight = Math.Max( cellHeight, Math.Max( glyph.Baseline, 0 ) + glyph.Rows );

		const int across = 16;
		int cells = Glyphs.Count + 1, down = (cells + across - 1) / across;
		var image = new PdImage { Width = across * cellWidth, Height = down * cellHeight, HasAlpha = true };
		image.Rgba = new byte[image.Width * image.Height * 4];

		for ( int i = 0; i < Glyphs.Count; i++ )
		{
			var glyph = Glyphs[i];
			if ( glyph.Pixels is null ) continue;

			int cell = i + 1, left = cell % across * cellWidth, top = cell / across * cellHeight + Math.Max( glyph.Baseline, 0 );
			for ( int y = 0; y < glyph.Rows; y++ )
			{
				for ( int x = 0; x < RowPixels; x++ )
				{
					int alpha = Alpha( glyph.Pixel( x, y ) );
					if ( alpha == 0 ) continue;
					int o = ((top + y) * image.Width + left + x) * 4;
					(image.Rgba[o], image.Rgba[o + 1], image.Rgba[o + 2], image.Rgba[o + 3]) = (255, 255, 255, (byte)alpha);
				}
			}
		}
		return image;
	}
}
