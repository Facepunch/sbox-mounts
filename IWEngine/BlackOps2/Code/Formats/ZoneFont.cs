using System;
using System.Collections.Generic;

namespace BlackOps2.Formats;

/// <param name="X">Where its picture starts from the pen, and <paramref name="Y"/> from the line the text stands on.</param>
/// <param name="Advance">How far it moves the pen.</param>
/// <param name="U0">Where it is in the font's picture, from 0 to 1.</param>
public readonly record struct ZoneGlyph( int X, int Y, int Advance, int Width, int Height, float U0, float V0, float U1, float V1 );

/// <summary>One of the game's typefaces: a picture with all of its letters.</summary>
public sealed class ZoneFont
{
	public string Name;
	public int Height;
	public ZoneMaterial Material;
	public readonly Dictionary<char, ZoneGlyph> Glyphs = [];

	internal static ZoneFont Read( Zone zone, ZonePtr at )
	{
		var font = new ZoneFont { Name = zone.String( at ), Height = (int)zone.U32( at.At( 4 ) ), Material = zone.AssetAt<ZoneMaterial>( at.At( 20 ) ) };
		if ( zone.Pointer( at.At( 28 ) ) is not { } glyphs ) return font;
		int count = (int)zone.U32( at.At( 12 ) );
		for ( int i = 0; i < count; i++ )
		{
			var g = glyphs.At( i * 24 );
			font.Glyphs[(char)zone.U16( g )] = new( (sbyte)zone.U8( g.At( 2 ) ), (sbyte)zone.U8( g.At( 3 ) ), zone.U8( g.At( 4 ) ), zone.U8( g.At( 5 ) ), zone.U8( g.At( 6 ) ),
				zone.F32( g.At( 8 ) ), zone.F32( g.At( 12 ) ), zone.F32( g.At( 16 ) ), zone.F32( g.At( 20 ) ) );
		}
		return font;
	}
}
