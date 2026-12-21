using System;

namespace Mgs2Tanker.Formats;

/// <summary>
/// The Tanker's cloud card, night fog and water. The horizon uses the colour
/// of the fog card and the unlit parts of the waves use the sea fade.
/// </summary>
public static class Backdrop
{
	/// <summary>The night and the fog: the fog card's colour (<c>w00_col_fog</c>).</summary>
	public static readonly (int R, int G, int B) Sky = (17, 33, 33);

	/// <summary>The sea: the colour the deck's edge fades to (<c>w00_fade2sea</c>).</summary>
	public static readonly (int R, int G, int B) Sea = (12, 27, 27);

	/// <summary>
	/// The waterline, MGS2 mm: just under the aft hull's lowest point (w00a reaches −19174). An estimate: the files
	/// don't place the sea; the hull is modelled down to about here.
	/// </summary>
	public const float WaterlineY = -19200;

	/// <summary>
	/// Whether a stage gets a sea: only when all of it lies above the waterline. The engine room and the holds go
	/// below it, and a sea there would cut through their rooms.
	/// </summary>
	public static bool HasSea( float levelMinY ) => levelMinY > WaterlineY;

	/// <summary>The card the game draws around the camera. Its position in
	/// the deck geometry would put it across the hull at deck height.</summary>
	public static CtxrImage? Clouds( IFileSource fs )
	{
		foreach ( var name in new[] { "w00_sky_add_alp_ovl.bmp.ctxr", "w00_sky_add_alp.bmp.ctxr" } )
		{
			if ( FileIndex.ResolveTexture( fs, name ) is not { } path ) continue;
			try { return CtxrReader.Read( fs.ReadAllBytes( path ) ); }
			catch ( FormatException ) { }
		}
		return null;
	}

	// Project the unlit cloud layer onto the upper hemisphere. Sampling
	// from a direction keeps the same cloud continuous across cube faces.
	public static (int R, int G, int B) SampleSky( CtxrImage? card, float x, float y, float z )
	{
		if ( card is null || z <= 0 ) return Sky;
		float up = z / MathF.Sqrt( x * x + y * y + z * z );
		float k = 0.27f * up / z / (up + 0.25f);
		float u = k * x, v = k * y;
		float shape = Light( card, u + 0.5f, v + 0.5f ) + 0.55f * Light( card, v * 1.8f + 0.4f, 0.6f - u * 1.8f );
		float light = shape * Math.Min( 1, up * 4 );
		return (Sky.R + (int)(light * 0.6f), Sky.G + (int)(light * 0.68f), Sky.B + (int)(light * 0.74f));
	}

	static float Light( CtxrImage card, float u, float v )
	{
		int x = (int)(card.Width * (u - MathF.Floor( u )));
		int y = (int)(card.Height * (v - MathF.Floor( v )));
		int pixel = 4 * (Math.Min( y, card.Height - 1 ) * card.Width + Math.Min( x, card.Width - 1 ));
		var map = card.Mips[0];
		return map[pixel + 1] * Math.Min( 1f, map[pixel + 3] / 128f );
	}

	public static bool Raining( string stage ) => stage is "w00a" or "w00b" or "w00c";

	// Three strips per bank. Keep the two ends of the channel open.
	public static CtxrImage?[] Riverbanks( IFileSource fs )
	{
		var cards = new CtxrImage?[6];
		for ( int i = 0; i < cards.Length; i++ )
		{
			string bank = i < 3 ? "mht" : "brk";
			var path = FileIndex.ResolveTexture( fs, $"env00_{bank}{i % 3 + 1}_alp_ovl.bmp.ctxr" );
			if ( path is null ) continue;
			try { cards[i] = CtxrReader.Read( fs.ReadAllBytes( path ) ); }
			catch ( FormatException ) { }
		}
		return cards;
	}

	// Sample by azimuth so buildings stay vertical across cubemap seams.
	public static (int R, int G, int B) Shore( CtxrImage?[] cards, (int R, int G, int B) sky, float x, float y, float z )
	{
		float radius = MathF.Sqrt( x * x + y * y );
		if ( radius < 0.001f || z < -0.08f * radius || z > 0.38f * radius ) return sky;
		float along = 1.5f + MathF.Atan2( x < 0 ? -y : y, MathF.Abs( x ) ) / 0.92f;
		if ( along < 0 || along >= 3 ) return sky;
		int slot = (int)along;
		var card = cards[slot + (x < 0 ? 0 : 3)];
		if ( card is null ) return sky;
		float u = along - slot;
		// Break up the distant reflected windows at the fog line.
		// The moving sea hides the lower part of this band.
		float height = z / radius + 0.012f;
		bool reflected = height < 0;
		if ( reflected )
		{
			float ripple = MathF.Sin( height * 1064 + u * 20 ) * MathF.Cos( height * 327 - 36 * u );
			u = Math.Clamp( u + ripple * 0.012f, 0, 0.9999f );
			height *= -1.9f + 0.8f * ripple;
		}
		float v = 1 - height / (0.76f * card.Height / card.Width);
		if ( v < 0 || v >= 1 ) return sky;
		int p = 4 * ((int)(v * card.Height) * card.Width + (int)(u * card.Width));
		var data = card.Mips[0];
		float fade = Math.Clamp( MathF.Min( along, 3 - along ) * 3, 0, 1 ) * Math.Min( 1, (1 - v) * 30 );
		float alpha = Math.Min( 1, data[p + 3] / 128f ) * fade;
		if ( reflected ) alpha *= 0.48f * Math.Clamp( (z / radius + 0.08f) / 0.06f, 0, 1 );
		// The map supplies PS2 half-range alpha and dim window lights.
		int Blend( int background, int channel )
		{
			int value = data[p + channel];
			return (int)(background + alpha * (value + Math.Max( 0, value - 32 ) * 1.35f - background));
		}
		return (Blend( sky.R, 2 ), Blend( sky.G, 1 ), Blend( sky.B, 0 ));
	}

	// A cylindrical strip of the same skyline used by the sky cube. Sample
	// only the part of the bank that can reflect at shallow viewing angles.
	public static byte[] Reflection( CtxrImage?[] banks, int width, int height )
	{
		var pixels = new byte[width * height * 4];
		for ( int x = 0; x < width; x++ )
		{
			float theta = MathF.Tau * ((x + 0.5f) / width - 0.5f);
			float dx = MathF.Cos( theta ), dy = MathF.Sin( theta );
			for ( int y = 0; y < height; y++ )
			{
				var c = Shore( banks, Sky, dx, dy, 0.4f * (y + 0.5f) / height );
				int i = (y * width + x) * 4;
				pixels[i] = (byte)Math.Clamp( c.R, 0, 255 );
				pixels[i+1] = (byte)Math.Clamp( c.G, 0, 255 );
				pixels[i+2] = (byte)Math.Clamp( c.B, 0, 255 );
				pixels[i+3] = 255;
			}
		}
		return pixels;
	}

	/// <summary>Linear RGBA16F for s&amp;box's sky shader.</summary>
	public static byte[] SkyPixels( CtxrImage? card, int size, CtxrImage?[]? banks = null )
	{
		var values = new short[256];
		for ( int i = 0; i < values.Length; i++ ) values[i] = BitConverter.HalfToInt16Bits( (Half)Linear( i ) );
		var pixels = new byte[6 * size * size * 8];
		int offset = 0;
		void Store( int colour )
		{
			BitConverter.TryWriteBytes( pixels.AsSpan( offset, 2 ), values[Math.Min( 255, colour )] );
			offset += 2;
		}
		for ( int face = 0; face < 6; face++ )
		for ( int row = 0; row < size; row++ )
		for ( int col = 0; col < size; col++ )
		{
			float u = (col + 0.5f) * 2 / size - 1;
			float v = (row + 0.5f) * 2 / size - 1;
			var (x, y, z) = face switch
			{
				0 => (1f, -v, -u), 1 => (-1f, -v, u),
				2 => (u, 1f, v), 3 => (u, -1f, -v),
				4 => (u, -v, 1f), _ => (-u, -v, -1f)
			};
			var colour = SampleSky( card, x, y, z );
			if ( banks is not null ) colour = Shore( banks, colour, x, y, z );
			Store( colour.R );
			Store( colour.G );
			Store( colour.B );
			Store( 255 );
		}
		return pixels;
	}

	public static byte[] Waves( byte[] rgba )
	{
		for ( int i = 0; i < rgba.Length; i += 4 )
		{
			rgba[i] = (byte)(Sea.R + rgba[i] * 43 / 128);
			rgba[i+1] = (byte)(Sea.G + rgba[i+1] * 52 / 128);
			rgba[i+2] = (byte)(Sea.B + rgba[i+2] * 58 / 128);
			rgba[i+3] = 255;
		}
		return rgba;
	}

	/// <summary>An sRGB channel (0–255) as linear light (0–1), for shaders and fog that take linear colour.</summary>
	public static float Linear( int srgb )
	{
		float c = srgb / 255f;
		return c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
	}
}
