using System;

namespace BlueCastle;

// The crowd's BC1/BC3 images store colour masks. Mix a small local
// palette per pose rather than displaying those masks as RGB clothing.
internal static class SpectatorColors
{
	static readonly Vector3[] Jerseys =
	[
		new( .62f, .16f, .14f ), new( .26f, .36f, .53f ), new( .51f, .45f, .35f ),
		new( .15f, .25f, .30f ), new( .17f, .17f, .23f ), new( .60f, .48f, .24f ),
		new( .20f, .37f, .28f ), new( .70f, .66f, .58f ), new( .20f, .26f, .38f ),
		new( .46f, .21f, .13f ), new( .32f, .20f, .37f ), new( .33f, .40f, .48f )
	];
	static readonly Vector3[] Tones =
	[
		new( .76f, .54f, .39f ), new( .55f, .33f, .24f ), new( .87f, .64f, .54f ),
		new( .69f, .44f, .30f ), new( .42f, .27f, .19f )
	];

	internal static bool TryRead( string key, int style, MapTextures.Image image, out byte[] pixels )
	{
		pixels = null;
		if ( key is not ("ben_arm_cm" or "ben_head_cm" or "ben_shirt_cm" or "ben_pants_cm" or "ben_shoes_cm") ) return false;
		var shirt = Jerseys[style];
		var skin = Tones[style % Tones.Length];
		var hair = new Vector3( .14f, .095f, .06f ) * (1 + style % 3);
		pixels = BlockColors.Read( image, ( mask, light ) => key switch
		{
			"ben_arm_cm" => skin * (mask.x * 1.52f + .06f),
			"ben_head_cm" => (skin * (1 - mask.y) + hair * mask.y) * (.22f + 1.58f * light),
			"ben_shirt_cm" => shirt * (.72f + .28f * mask.x - .46f * mask.z) + Vector3.One * (.29f * mask.y),
			"ben_pants_cm" => new Vector3( .20f, .23f, .29f ) * (.25f + 1.8f * light),
			_ => new Vector3( .21f, .18f, .16f ) * (.34f + light)
		} );
		return true;
	}
}

internal static class BlockColors
{
	static Vector3 Decode( ushort c ) => new( (c >> 11) / 31f, (c >> 5 & 63) / 63f, (c & 31) / 31f );
	static byte Channel( float value ) => (byte)Math.Clamp( (int)(value * 255 + 0.5f), 0, 255 );

	internal static byte[] Read( MapTextures.Image image, Func<Vector3, float, Vector3> resolve = null )
	{
		var header = image.Header;
		var top = header.Levels[0];
		var blocks = image.Data.AsSpan( top.Offset, top.Length );
		var pixels = new byte[checked(header.Width * header.Height * 4)];
		Span<Vector3> colors = stackalloc Vector3[4];
		Span<float> alpha = stackalloc float[8];
		alpha[0] = 1;
		for ( int y = 0; y < header.Height; y += 4 )
			for ( int x = 0; x < header.Width; x += 4 )
			{
				ulong shades = 0;
				if ( header.Dxt5 )
				{
					alpha[0] = blocks[0] / 255f;
					alpha[1] = blocks[1] / 255f;
					int steps = blocks[0] > blocks[1] ? 7 : 5;
					alpha[6] = 0;
					alpha[7] = 1;
					for ( int i = 1; i < steps; i++ )
						alpha[i + 1] = ((steps - i) * alpha[0] + i * alpha[1]) / steps;
					shades = BitConverter.ToUInt64( blocks ) >> 16;
					blocks = blocks[8..];
				}
				var a = BitConverter.ToUInt16( blocks );
				var b = BitConverter.ToUInt16( blocks[2..] );
				colors[0] = Decode( a );
				colors[1] = Decode( b );
				bool full = header.Dxt5 || a > b;
				colors[2] = full ? (2 * colors[0] + colors[1]) / 3 : (colors[0] + colors[1]) / 2;
				colors[3] = full ? (colors[0] + 2 * colors[1]) / 3 : Vector3.Zero;
				uint indices = BitConverter.ToUInt32( blocks[4..] );
				blocks = blocks[8..];
				for ( int i = 0; i < 16; ++i )
				{
					var mask = colors[(int)(indices & 3)];
					float light = alpha[(int)(shades & 7)];
					indices >>= 2;
					shades >>= 3;
					int u = x + i % 4, v = y + i / 4;
					if ( u >= header.Width || v >= header.Height ) continue;
					var color = resolve is null ? Vector3.One : resolve( mask, light );
					int offset = (v * header.Width + u) * 4;
					pixels[offset] = Channel( color.x );
					pixels[offset + 1] = Channel( color.y );
					pixels[offset + 2] = Channel( color.z );
					pixels[offset + 3] = resolve is null ? Channel( mask.x ) : (byte)255;
				}
			}
		return pixels;
	}
}
