using System;

namespace EvolutionEngine;

public sealed partial class FxParticles
{
	/// <summary>The pictures of a flipbook that are used at most.</summary>
	const int MostFrames = 128;

	static readonly Dictionary<(Texture Texture, int Columns, int Rows), Texture> _flipbooks = [];

	/// <summary>A copy of a texture that the engine knows the pictures of. Returns null for a format that can't be copied.</summary>
	static Texture Flipbook( Texture source, int columns, int rows )
	{
		var key = (source, columns, rows);
		if ( _flipbooks.TryGetValue( key, out var texture ) && texture.IsValid() ) return texture;

		// The copy needs pixels when it is made. The real ones come from the source, which reads them when they are needed.
		int mips = Math.Max( source.Mips, 1 ), size = 0;
		for ( int i = 0; i < mips; i++ )
		{
			int level = LevelSize( source.ImageFormat, Math.Max( source.Width >> i, 1 ), Math.Max( source.Height >> i, 1 ) );
			if ( level == 0 ) return _flipbooks[key] = null;
			size += level;
		}

		var frames = new Rect[Math.Min( columns * rows, MostFrames )];
		for ( int i = 0; i < frames.Length; i++ )
		{
			float x = i % columns / (float)columns, y = i / columns / (float)rows;
			// Rounding must not put the last ones outside of the texture.
			frames[i] = new Rect( x, y, MathF.Min( 1f / columns, 1 - x ), MathF.Min( 1f / rows, 1 - y ) );
		}
		// Only one sequence, because the engine has room for few pictures in total.
		texture = Texture.Create( source.Width, source.Height, source.ImageFormat ).WithStaticUsage().WithMips( mips ).WithData( new byte[size] ).AddSequence( frames, frames.Length, true ).Finish();
		for ( int i = 0; i < mips; i++ ) Graphics.CopyTexture( source, texture, i, 0, i, 0 );
		return _flipbooks[key] = texture;
	}

	/// <summary>In bytes, or 0 when it is not known.</summary>
	static int LevelSize( ImageFormat format, int width, int height )
	{
		int blocks = (width + 3) / 4 * ((height + 3) / 4);
		return format switch
		{
			ImageFormat.DXT1 or ImageFormat.DXT1_ONEBITALPHA or ImageFormat.ATI1N => blocks * 8,
			ImageFormat.DXT3 or ImageFormat.DXT5 or ImageFormat.ATI2N or ImageFormat.BC6H or ImageFormat.BC7 => blocks * 16,
			ImageFormat.RGBA8888 or ImageFormat.BGRA8888 => width * height * 4,
			ImageFormat.RGBA16161616F => width * height * 8,
			ImageFormat.A8 or ImageFormat.I8 => width * height,
			_ => 0
		};
	}
}
