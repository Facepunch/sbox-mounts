using System;

namespace Descent;

internal sealed partial class PigFile
{
	// One entry per retail bitmap for the life of this PIG. Empty means a regular texture.
	internal readonly record struct SpriteCanvas( int Width, int Height, bool Blob = false );
	SpriteCanvas[] _canvases;
	internal SpriteCanvas Canvas( int bitmap ) => (_canvases ??= BuildCanvases())[bitmap];

	SpriteCanvas[] BuildCanvases()
	{
		// convert_descent_vclips.py centers all frames on the same power-of-two canvas.
		var result = new SpriteCanvas[Bitmaps.Count];
		for ( int id = 0; id < MaxVClips; id++ )
		{
			int count = ClipFrame( id, 0 ).Count;
			int width = 1, height = 1;
			for ( int frame = 0; frame < count; frame++ )
			{
				int index = ClipFrame( id, frame ).Bitmap;
				if ( (uint)index >= result.Length ) continue;
				var b = Bitmaps[index];
				while ( width < b.Width ) width *= 2;
				while ( height < b.Height ) height *= 2;
			}
			for ( int frame = 0; frame < count; frame++ )
			{
				int index = ClipFrame( id, frame ).Bitmap;
				if ( (uint)index < result.Length ) result[index] = new( width, height );
			}
		}
		foreach ( var weapon in Weapons )
		{
			if ( weapon.Render != 1 || (uint)weapon.Bitmap >= result.Length ) continue;
			var b = Bitmaps[weapon.Bitmap];
			result[weapon.Bitmap] = new( b.Width, b.Height, true );
		}
		return result;
	}

	// The addon's VGA conversion is value * 4. The mount expands to value * 255 / 63,
	// whose two low bits are precisely the extra expansion.
	internal static byte SpriteChannel( byte expanded ) => (byte)(expanded & 252);

	internal (byte[] Colors, byte[] Alpha) DecodeSprite( int bitmap )
	{
		var canvas = Canvas( bitmap );
		var b = Bitmaps[bitmap];
		var source = DecodeBitmap( b );
		var colors = new byte[canvas.Width * canvas.Height];
		var alpha = new byte[colors.Length];
		Array.Fill( colors, TransparentIndex );
		int left = (canvas.Width - b.Width) / 2, top = (canvas.Height - b.Height) / 2;
		for ( int y = 0; y < b.Height; y++ )
			for ( int x = 0; x < b.Width; x++ )
			{
				byte index = source[y * b.Width + x];
				if ( index == 255 && (canvas.Blob || (b.Flags & 1) != 0) ||
					index == 254 && (canvas.Blob || (b.Flags & 2) != 0) ) continue;
				int dst = (top + y) * canvas.Width + left + x;
				colors[dst] = index;
				alpha[dst] = 255;
			}
		Bleed( colors, alpha, canvas.Width );
		return (colors, alpha);
	}

	// build_descent_sprite_textures.py:bleed. Extend RGB only, retaining the alpha mask.
	// Queue and RGB indices belong to this decode only, never to the sprite or robot.
	static void Bleed( byte[] colors, byte[] alpha, int width )
	{
		if ( Array.IndexOf( alpha, (byte)0 ) < 0 ) return;
		var queue = new int[colors.Length];
		int tail = 0;
		for ( int i = 0; i < colors.Length; i++ )
			if ( alpha[i] != 0 ) queue[tail++] = i;

		int opaque = tail;
		for ( int head = 0; head < tail; head++ )
		{
			int i = queue[head];
			int x = i % width;
			if ( x > 0 ) Fill( i - 1 );
			if ( x + 1 < width ) Fill( i + 1 );
			if ( i >= width ) Fill( i - width );
			if ( i + width < colors.Length ) Fill( i + width );

			void Fill( int neighbor )
			{
				if ( alpha[neighbor] != 0 ) return;
				alpha[neighbor] = 1;
				colors[neighbor] = colors[i];
				queue[tail++] = neighbor;
			}
		}
		for ( int i = opaque; i < tail; i++ ) alpha[queue[i]] = 0;
	}
}
