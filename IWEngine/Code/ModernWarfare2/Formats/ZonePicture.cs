using System;

namespace IWEngine.ModernWarfare2.Formats;

/// <summary>Pictures that are in a zone instead of a file of their own.</summary>
public static class ZonePicture
{
	/// <summary>An image stored in a zone, which starts with its largest level.</summary>
	public static Pixels? Read( ZoneImage image )
	{
		PixelFormat? format = image.Format switch
		{
			21 or 22 => PixelFormat.Rgba8,
			20 => PixelFormat.Rgb8,
			28 => PixelFormat.Alpha,
			50 => PixelFormat.Luminance,
			51 => PixelFormat.LuminanceAlpha,
			0x31545844 => PixelFormat.Dxt1,
			0x33545844 => PixelFormat.Dxt3,
			0x35545844 => PixelFormat.Dxt5,
			_ => null
		};
		if ( format is not { } f || Pixels.SizeOf( f, image.Width, image.Height ) is var size && size > image.Embedded.Length ) return null;
		return new Pixels( f, image.Width, image.Height, Iwi.Cut( image.Embedded, f, 0, size ) );
	}
}
