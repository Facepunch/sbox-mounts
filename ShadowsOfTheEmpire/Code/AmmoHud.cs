using Sandbox;
using System;
using System.Buffers.Binary;
using System.IO;

namespace ShadowsOfTheEmpire;

// DATA04 HUD slots 0..5 point into the PC sprite bank, not the level
// picture table. Font 3 is in the read-only section with a different bias.
internal sealed class AmmoHud
{
	internal readonly Sprite[] Badges = new Sprite[6];
	readonly Texture[] panels = new Texture[6];
	readonly Texture[] digits = new Texture[10];
	readonly int[] advance = new int[10];
	readonly int[] threshold = new int[6];

	static int U16( ReadOnlySpan<byte> b, int i ) => BinaryPrimitives.ReadUInt16LittleEndian( b[i..] );
	static int Word( ReadOnlySpan<byte> b, int i ) => BinaryPrimitives.ReadInt32LittleEndian( b[i..] );
	static void Check( bool ok ) { if ( !ok ) throw new InvalidDataException( "Invalid PC weapon HUD" ); }
	static byte Expand( int x ) => (byte)((x & 31) * 255 / 31);
	static Texture Image( string name, int w, int h, Color32[] pixels ) =>
		Texture.Create( w, h, ImageFormat.RGBA8888 ).WithName( $"sote/ammo/{name}" ).WithData( pixels ).Finish();

	internal AmmoHud( Stream source )
	{
		Span<byte> info = stackalloc byte[72];
		source.Position = 0x6f0880 - 0x401c00;
		source.ReadExactly( info );
		for ( int i = 0; i < 6; i++ )
		{
			Check( Word( info, 12*i + 4 ) == i );
			threshold[i] = Word( info, 12*i + 8 );
		}
		source.Position = 0x6f2be0 - 0x401c00 + 63*4;
		source.ReadExactly( info[..24] );
		ReadOnlySpan<int> slots = [65,66,64,67,68,63];
		var bytes = new byte[4096];
		for ( int i = 0; i < slots.Length; i++ )
		{
			int address = Word( info, (slots[i]-63)*4 );
			Check( address == 0x71e008 + (slots[i]-63)*0x728 );
			source.Position = address - 0x401c00 - 1792;
			source.ReadExactly( bytes.AsSpan( 0, 1832 ) );
			panels[i] = Panel( bytes, address, i );
		}
		source.Position = 0xbcc80;
		source.ReadExactly( bytes );
		source.Position = 0xbdd64;
		for ( int i = 0; i < 10; i++ )
		{
			source.ReadExactly( info[..14] );
			int x = U16( info, 8 ), y = U16( info, 10 ), width = U16( info, 12 );
			advance[i] = U16( info, 2 );
			Check( U16( info, 0 ) == 16 && width is >= 7 and <= 11 && x+width <= 64 &&
				y is 16 or 32 && advance[i] == width+1 );
			var pixels = new Color32[width*16];
			for ( int j = 0; j < pixels.Length; j++ )
			{
				int p = (y + j/width)*64 + x + j%width;
				int a = bytes[p/2] >> ((1-(p&1))*4) & 15;
				pixels[j] = new Color32( 255,255,255,(byte)(a*17) );
			}
			digits[i] = Image( $"digit{i}", width, 16, pixels );
		}
	}

	Texture Panel( byte[] bytes, int address, int slot )
	{
		Check( Word( bytes, 1796 ) == 0x240060 && Word( bytes, 1816 ) == address-1792 &&
			Word( bytes, 1828 ) == address-32 );
		var pixels = new Color32[96*36];
		int start = 32;
		for ( int tile = 0; tile < 4; tile++ )
		{
			int w = tile%2 == 0 ? 64 : 32, h = tile < 2 ? 32 : 4;
			int offset = (tile/2)*32*96 + (tile%2)*64;
			Check( Word( bytes, 1760+tile*8 ) == (h<<16 | w) &&
				Word( bytes, 1764+tile*8 ) == address-1792+start );
			for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
			{
				int p = start + (y*w+x)/2;
				if ( (y&1) != 0 ) p ^= 4;
				int index = bytes[p] >> ((1-(x&1))*4) & 15;
				int c = U16( bytes, 2*index );
				pixels[offset+y*96+x] = new Color32( Expand(c>>11), Expand(c>>6), Expand(c>>1), (byte)((c&1)*255) );
			}
			start += w*h/2;
		}
		// Lower-left weapon glyph, including the blue frame.
		var badge = new Color32[18*15];
		for ( int row = 0; row < 15; row++ )
			Array.Copy( pixels, (20+row)*96+1, badge, row*18, 18 );
		Badges[slot] = Sprite.FromTexture( Image( $"badge{slot}", 18, 15, badge ) );
		return Image( $"panel{slot}", 96, 36, pixels );
	}

	internal void Draw( Painter painter, int mode, float charge )
	{
		var bounds = painter.Bounds;
		float scale = bounds.Height / 240f;
		float right = bounds.Right, bottom = bounds.Bottom;
		painter.Texture( panels[mode], new Rect( right-106*scale, bottom-55*scale, 96*scale, 36*scale ), Color.White );
		int amount = Math.Max( 0, (int)(charge+0.5f) );
		var tint = amount < threshold[mode] ? new Color( 1,0,0,(int)((1-Time.Now%1)*200)/255f ) : new Color( 0,1,0,128/255f );
		// 47A5D2 anchors slot 25 at right-33. The ~r scan at 427F09
		// skips the tilde but counts the eight-unit advance of the o in ~o.
		float x = right-(33+8)*scale;
		do
		{
			int digit = amount%10;
			x -= advance[digit]*scale;
			var rect = new Rect( x, bottom-52*scale, (advance[digit]-1)*scale, 16*scale );
			painter.Texture( digits[digit], rect + new Vector2( scale, scale ), new Color( tint.r*0.2f,tint.g*0.2f,0,tint.a ) );
			painter.Texture( digits[digit], rect, tint );
			amount /= 10;
		} while ( amount > 0 );
	}
}
