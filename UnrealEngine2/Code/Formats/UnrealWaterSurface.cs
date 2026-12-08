using System;
using System.IO;
using static UnrealEngine2.Formats.UnrealWetTexture.DropType;

namespace UnrealEngine2.Formats;

/// <summary>Advances the two staggered height fields used by UE2 wet textures.</summary>
internal sealed class UnrealWaterSurface
{
	readonly int width, height, amplitude;
	readonly UnrealWetTexture.Drop[] drops;
	readonly byte[][] fields;
	int phase;
	static readonly byte[] oscillator = BuildOscillator();

	public UnrealWaterSurface( UnrealWetTexture texture )
	{
		width = texture.Width / 2;
		height = texture.Height / 2;
		if ( texture.Width < 8 || texture.Height < 8 || (texture.Width & (texture.Width - 1)) != 0 || (texture.Height & (texture.Height - 1)) != 0 )
			throw new InvalidDataException( "Invalid water texture dimensions." );
		amplitude = texture.WaveAmplitude;
		drops = texture.Drops.AsSpan().ToArray();
		foreach ( var drop in drops )
			if ( drop.X >= width || drop.Y >= height || drop.Type is not (PhaseSpot or VerticalLine or HorizontalOscillator) )
				throw new InvalidDataException( "Unsupported water drop." );
		int length = checked(width * height);
		fields = [new byte[length], new byte[length]];
		Array.Fill( fields[0], (byte)128 );
		Array.Fill( fields[1], (byte)128 );
	}

	static byte[] BuildOscillator()
	{
		var values = new byte[256];
		for ( int i = 0; i < values.Length; i++ )
			values[i] = (byte)MathF.Round( (float)(127.45f + 127.5 * Math.Sin( i * (MathF.Tau / 256) )) );
		return values;
	}

	void DrawDrops()
	{
		foreach ( ref var drop in drops.AsSpan() )
		{
			bool spot = drop.Type == PhaseSpot;
			byte value = drop.Depth;
			if ( drop.Type != VerticalLine )
			{
				drop.Depth = unchecked((byte)(drop.Depth + (spot ? drop.D : drop.C)));
				value = oscillator[drop.Depth];
			}
			bool vertical = drop.Type == VerticalLine;
			int length = spot ? 1 : 1 + drop.D / 2;
			for ( int i = 0; i < length; i++ )
			{
				int x = (drop.X + (vertical ? 0 : i)) & (width - 1);
				int y = (drop.Y + (vertical ? i : 0)) & (height - 1);
				fields[0][y * width + x] = fields[1][y * width + x] = value;
			}
		}
	}

	// During warm-up only the height fields are needed. Refraction does not feed back into the waves.
	public void Step( Span<byte> displacement = default )
	{
		var source = fields[phase];
		var target = fields[1 - phase];
		if ( !displacement.IsEmpty && displacement.Length != checked(source.Length * 4) )
			throw new ArgumentException( "Expected one offset per output texel.", nameof(displacement) );
		DrawDrops();
		int direction = phase == 0 ? 1 : -1;
		for ( int y = 0; y < height; y++ )
		{
			int row = y * width, next = ((y + direction) & (height - 1)) * width;
			for ( int x = 0; x < width; x++ )
			{
				int nx = (x + direction) & (width - 1);
				int wave = source[row + x] + source[row + nx] + source[next + x] + source[next + nx] - 2 * target[row + x];
				target[row + x] = (byte)Math.Clamp( (wave >> 1) + (wave < 256 ? 1 : 0), 0, 255 );
			}
		}
		if ( !displacement.IsEmpty ) Refract( source, displacement );
		phase = 1 - phase;
	}

	byte Offset( int slope ) => unchecked((byte)Math.Clamp( ((slope + 1) * amplitude) / 512, -128, 127 ));

	void Refract( byte[] source, Span<byte> result )
	{
		int shift = 1 - phase;
		int stride = width * 2;
		for ( int y = 0; y < height; y++ )
		{
			int row = y * width, next = ((y + 1) & (height - 1)) * width;
			int top = ((2 * y - shift) & (height * 2 - 1)) * stride;
			int bottom = ((2 * y + 1 - shift) & (height * 2 - 1)) * stride;
			for ( int x = 0; x < width; x++ )
			{
				int prev = (x - 2) & (width - 1), nx = (x + 1) & (width - 1), left = (x - 1) & (width - 1);
				int a = source[row + x] - source[row + prev], b = source[row + nx] - source[row + left];
				int c = source[next + x] - source[next + prev], d = source[next + nx] - source[next + left];
				int u = (2 * x - shift) & (stride - 1), v = (2 * x + 1 - shift) & (stride - 1);
				result[top + u] = Offset( 2 * a );
				result[top + v] = Offset( a + b );
				result[bottom + u] = Offset( a + c );
				result[bottom + v] = Offset( (a + b + c + d) / 2 );
			}
		}
	}
}
