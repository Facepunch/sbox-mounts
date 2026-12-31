using Sandbox;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;

namespace ShadowsOfTheEmpire;

// DATA05 owns the immutable spellings and glyphs. EchoEncounter owns the timer.
internal sealed class EchoMessages
{
	readonly string[][] lines = new string[3][];
	readonly string alphabet;
	readonly VehicleHud.Glyph[] glyphs;

	internal EchoMessages( Stream file )
	{
		Span<byte> buffer = stackalloc byte[128];
		for ( int i = 0; i < lines.Length; i++ )
		{
			// 44E816. The pointer table and its strings occupy different PE sections.
			file.Position = 0x6f08d8 - 0x401c00 + (22+i)*4;
			file.ReadExactly( buffer[..4] );
			long offset = (long)BinaryPrimitives.ReadInt32LittleEndian( buffer ) - 0x401a00;
			if ( offset < 0xb7600 || offset > 0xc8400 - buffer.Length )
				throw new InvalidDataException( "Invalid Echo legend address" );
			file.Position = offset;
			file.ReadExactly( buffer );
			int end = buffer.IndexOf( (byte)0 );
			if ( end <= 4 || !buffer.StartsWith( "~h~o"u8 ) ) throw new InvalidDataException( "Invalid Echo legend" );
			lines[i] = Encoding.ASCII.GetString( buffer[4..end] ).Split( "~n" );
		}
		alphabet = new string( lines.SelectMany( message => message ).SelectMany( line => line ).Distinct().ToArray() );
		glyphs = new VehicleHud.Glyph[alphabet.Length];
		VehicleHud.ReadFont( file, alphabet, glyphs, null, "echo" );
	}

	internal void Draw( CameraComponent camera, int slot )
	{
		using var painter = camera.BeginHud();
		float scale = painter.Bounds.Height / 240f;
		float left = (painter.Bounds.Width - 320 * scale) / 2;
		// 47999B, 47A05F, 479D9A. Slot 31 follows the speaker by 50 pixels.
		Color tint = new Color32( 128,255,128,255 );
		int y = 75;
		foreach ( var line in lines[slot-22] )
		{
			int x = 125;
			foreach ( char ch in line )
			{
				var glyph = glyphs[alphabet.IndexOf( ch )];
				if ( glyph.Image != null )
					painter.Texture( glyph.Image, new Rect( left + (x+glyph.X)*scale, (y+glyph.Y)*scale,
						glyph.Image.Width*scale, glyph.Image.Height*scale ), tint );
				x += glyph.Advance;
			}
			y += 12;
		}
	}
}
