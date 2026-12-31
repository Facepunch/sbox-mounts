using System;
using System.Text;

namespace Descent;

// GAMESEQ.C DoEndLevelScoreGlitz, NEWMENU.C newmenu_do3 and nm_string.
// Compose once when the page opens. Only the finished texture survives the upload.
internal static class MineScorePage
{
	internal static string[] DecodeText( byte[] encoded )
	{
		static int Rol( int n ) => ((n << 1) & 255) | (n >> 7);
		for ( int i = 0; i < encoded.Length; i++ )
			if ( encoded[i] != 10 ) encoded[i] = (byte)Rol( Rol( encoded[i] ) ^ 0xd3 );
		return Encoding.ASCII.GetString( encoded ).Replace( "\\t", "\t" ).Split( '\n' );
	}

	internal static Color32[] Background( byte[] pcx, Color32[] palette, int width = 320, int height = 200 )
	{
		var pixels = new Color32[width * height];
		if ( pcx is not { Length: >= 128 } || pcx[0] != 10 || pcx[2] != 1 || pcx[3] != 8 || BitConverter.ToUInt16( pcx, 8 ) != width - 1 ||
			BitConverter.ToUInt16( pcx, 10 ) != height - 1 || BitConverter.ToUInt16( pcx, 66 ) != width )
			throw new InvalidDataException( "Invalid score background" );
		for ( int src = 128, dst = 0; dst < pixels.Length; )
		{
			if ( src >= pcx.Length ) throw new InvalidDataException( "Truncated PCX" );
			int code = pcx[src++], count = 1;
			if ( code >= 192 )
			{
				if ( src >= pcx.Length ) throw new InvalidDataException( "Truncated PCX run" );
				count = code & 63;
				code = pcx[src++];
			}
			if ( count == 0 || dst + count > pixels.Length ) throw new InvalidDataException( "Invalid score background run" );
			pixels.AsSpan( dst, count ).Fill( palette[code] );
			dst += count;
		}

		return pixels;
	}

	internal static Color32[] Compose( HogFile hog, Stream file, Color32[] palette, MineResult result,
		string name, int hostages, int prior, bool notice )
	{
		byte[] Read( string path ) => hog.ReadBytes( file, path ) ?? throw new InvalidDataException( path );
		var pixels = Background( Read( "menu.pcx" ), palette );
		string[] text = DecodeText( Read( "descent.txb" ) );
		var b = result.Bonus;
		string title = (result.CampaignComplete ? "\n\n\n" : "\n") +
			$"{text[result.Level < 0 ? 433 : 377]} {Math.Abs( result.Level )} {text[434]}\n" +
			(result.Level < 0 ? " " : "") + name + " " + text[435];
		var rows = new List<string>();
		if ( notice )
		{
			title = text[547].Replace( "\\n", "\n" );
			rows.Add( " " );
		}
		else
		{
			rows.Add( text[427] + b.Shield );
			rows.Add( text[428] + b.Energy );
			rows.Add( text[429] + b.Hostage );
			rows.Add( text[430] + b.Skill );
			rows.Add( result.Rescued == hostages ? text[426] + b.FullRescue + "\n" : "" );
			if ( result.CampaignComplete ) rows.Add( text[496] + b.Ships + "\n" );
			rows.Add( text[431] + b.Total + "\n" );
			rows.Add( text[432] + (prior + result.Total) );
		}

		// FONT.C. Retail FONT2-1 and FONT2-3 have identical metrics and kerning.
		var font = Read( "font2-3.fnt" );
		int height = BitConverter.ToInt16( font, 10 ), first = font[16], last = font[17];
		int offset = 8 + BitConverter.ToInt32( font, 20 ), widths = 8 + BitConverter.ToInt32( font, 28 );
		int kern = 8 + BitConverter.ToInt32( font, 32 ), colors = 8 + BitConverter.ToInt32( font, 4 );
		if ( !font.AsSpan( 0, 4 ).SequenceEqual( "PSFN"u8 ) || font[12] != 7 || height != 10 || colors + 768 != font.Length )
			throw new InvalidDataException( "FONT2-3.FNT" );
		var map = Read( "palette.256" );
		var ink = new Color32[255];
		for ( int i = 0; i < 255; i++ )
		{
			int nearest = 0, best = int.MaxValue;
			for ( int j = 0; j < 254; j++ )
			{
				int r = font[colors + i * 3] - map[j * 3], g = font[colors + i * 3 + 1] - map[j * 3 + 1], blue = font[colors + i * 3 + 2] - map[j * 3 + 2];
				int d = r * r + g * g + blue * blue;
				if ( d < best ) { best = d; nearest = j; }
			}
			ink[i] = palette[nearest];
		}
		int[] start = new int[last - first + 1];
		int Width( int index ) => BitConverter.ToInt16( font, widths + 2 * index );
		for ( int i = 0; i < start.Length; i++ ) { start[i] = offset; offset += Width( i ) * height; }
		int Line( string s, int x = 0, int y = 0, bool draw = false )
		{
			int left = x;
			for ( int i = 0; i < s.Length; i++ )
			{
				int c = s[i] - first;
				if ( c < 0 || c >= start.Length ) { x += font[8] / 2; continue; }
				int width = Width( c ), advance = width;
				if ( draw ) for ( int row = 0; row < height; row++ )
					for ( int col = 0; col < width; col++ )
					{
						int index = font[start[c] + row * width + col];
						if ( index != 255 && (uint)(x + col) < 320 && (uint)(y + row) < 200 )
							pixels[(y + row) * 320 + x + col] = ink[index];
					}
				if ( i + 1 < s.Length )
					for ( int k = kern; k < colors && font[k] != 255; k += 3 )
						if ( font[k] == c && font[k + 1] == s[i + 1] - first ) { advance = font[k + 2]; break; }
				x += advance;
			}
			return x - left;
		}
		var lines = title.Split( '\n' );
		int body = rows.Max( s => Line( s.TrimEnd( '\n' ) ) ), tw = lines.Max( s => Line( s ) );
		int h = lines.Length * height + 8 + rows.Sum( s => height + 1 + (s.EndsWith( '\n' ) ? height : 0) );
		int y0 = Math.Max( 0, (200 - h - 30) / 2 ) + 15;
		int w = Math.Min( 320, Math.Max( tw, body ) + 30 ), left = (320 - w) / 2;
		foreach ( var s in lines ) { Line( s, left + (w - Line( s )) / 2, y0, true ); y0 += height; }
		y0 += 8;
		int x0 = left + 15 + Math.Max( 0, (tw - body) / 2 );
		foreach ( var s in rows )
		{
			var parts = s.TrimEnd( '\n' ).Split( '\t' );
			Line( parts[0], x0, y0, true );
			if ( parts.Length > 1 ) Line( parts[1], x0 + body - Line( parts[1] ), y0, true );
			y0 += height + 1 + (s.EndsWith( '\n' ) ? height : 0);
		}
		return pixels;
	}
}
