namespace PerfectDark.Formats;

public static class PdImageOps
{
	/// <summary>The one colour that best stands for a whole image, ignoring see-through pixels. White if there is no image.</summary>
	public static (int R, int G, int B) Average( PdImage image )
	{
		if ( image?.Rgba is null ) return (255, 255, 255);
		long r = 0, g = 0, b = 0, n = 0;
		for ( int i = 0; i + 3 < image.Rgba.Length; i += 4 )
		{
			if ( image.Rgba[i + 3] < 32 ) continue;
			r += image.Rgba[i]; g += image.Rgba[i + 1]; b += image.Rgba[i + 2]; n++;
		}
		return n == 0 ? (255, 255, 255) : ((int)(r / n), (int)(g / n), (int)(b / n));
	}

	/// <summary>
	/// Unfold a texture that is drawn mirrored: the result is the image followed by its reflection, so
	/// that plain repeating gives the same picture mirrored repeating gave the original.
	/// </summary>
	public static PdImage Mirror( PdImage image, bool across, bool down )
	{
		if ( !across && !down ) return image;

		int w = image.Width, h = image.Height;
		int outW = across ? w * 2 : w, outH = down ? h * 2 : h;
		var rgba = new byte[outW * outH * 4];

		for ( int y = 0; y < outH; y++ )
		{
			int sy = y < h ? y : outH - 1 - y;
			for ( int x = 0; x < outW; x++ )
			{
				int sx = x < w ? x : outW - 1 - x;
				System.Buffer.BlockCopy( image.Rgba, (sy * w + sx) * 4, rgba, (y * outW + x) * 4, 4 );
			}
		}

		return new PdImage
		{
			Width = outW,
			Height = outH,
			Format = image.Format,
			Rgba = rgba,
			HasAlpha = image.HasAlpha,
			SurfaceType = image.SurfaceType,
			SoundSurfaceType = image.SoundSurfaceType,
		};
	}
}
