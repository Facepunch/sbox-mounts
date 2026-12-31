using System;

namespace Source1;

internal sealed class BspProbeTextureData
{
	private static readonly int[] HammerSides = [0, 2, 4, 1, 3, 5];
	public byte[] Data { get; }
	public int ClampedValues { get; private set; }

	private readonly int probes;
	private readonly Vector3Int size;
	public BspProbeTextureData( Vector3Int counts )
	{
		if ( counts.x is < 1 or > 32 || counts.y is < 1 or > 32 || counts.z is < 1 or > 32 )
			throw new InvalidDataException( "Source BSP probe dimensions must be between 1 and 32." );
		Data = new byte[checked(counts.x * counts.y * counts.z * 60)];
		size = counts;
		probes = counts.x * counts.y * counts.z;
		Data.AsSpan( probes * 48, probes * 4 ).Fill( 255 );
	}

	internal Texture CreateAmbientTexture() => Texture.CreateVolume( size.x, size.y, size.z * 6, ImageFormat.RGBA16161616F )
		.WithStaticUsage().WithData( Data.AsSpan( 0, probes * 48 ).ToArray() ).Finish();

	public void Write( int probe, ReadOnlySpan<Vector3> cube, ReadOnlySpan<int> indices, ReadOnlySpan<float> strengths )
	{
		if ( (uint)probe >= probes || cube.Length != 6 || indices.Length != 4 || strengths.Length != 4 )
			throw new ArgumentException( "Invalid BSP probe texture sample." );
		for ( int layer = 0; layer < 6; layer++ )
		{
			var color = cube[HammerSides[layer]];
			int offset = (layer * probes + probe) * 8;
			WriteHalf( offset, color.x );
			WriteHalf( offset + 2, color.y );
			WriteHalf( offset + 4, color.z );
			WriteHalf( offset + 6, 1 );
		}

		for ( int channel = 0; channel < 4; channel++ )
		{
			int index = indices[channel];
			if ( index is < -1 or > 254 || float.IsNaN( strengths[channel] ) || strengths[channel] < 0 )
				throw new InvalidDataException( "Invalid BSP probe direct-light index or strength." );
			Data[probes * 48 + probe * 4 + channel] = index < 0 ? (byte)255 : (byte)index;
			WriteHalf( probes * 52 + probe * 8 + channel * 2, index < 0 ? 0 : MathF.Sqrt( strengths[channel] ) );
		}
	}

	// Each leaf uses a fixed set of direct lights. The GPU interpolates
	// their square-root strengths and the six linear irradiance faces.
	internal static void Sample( ReadOnlySpan<byte> data, Vector3Int counts, Vector3 uvw,
		Span<Vector3> cube, Span<int> indices, Span<float> strengths )
	{
		int count = counts.x * counts.y * counts.z;
		var p = Vector3.Clamp( uvw * (Vector3)counts - 0.5f, Vector3.Zero, (Vector3)counts - 1 );
		int x = (int)p.x, y = (int)p.y, z = (int)p.z;
		var f = p - new Vector3( x, y, z );
		cube.Clear();
		strengths.Clear();
		for ( int i = 0; i < 8; i++ )
		{
			var weight = ((i & 1) == 0 ? 1 - f.x : f.x)
				* ((i & 2) == 0 ? 1 - f.y : f.y)
				* ((i & 4) == 0 ? 1 - f.z : f.z);
			if ( weight == 0 ) continue;
			int probe = x + (i & 1) + counts.x * (y + (i >> 1 & 1) + counts.y * (z + (i >> 2)));
			for ( int layer = 0; layer < 6; layer++ )
			{
				int at = (layer * count + probe) * 8;
				cube[HammerSides[layer]] += new Vector3( Read( data, at ), Read( data, at + 2 ), Read( data, at + 4 ) ) * weight;
			}
			for ( int channel = 0; channel < 4; channel++ )
				strengths[channel] += Read( data, count * 52 + probe * 8 + channel * 2 ) * weight;
		}

		for ( int channel = 0; channel < 4; channel++ )
		{
			int id = data[count * 48 + channel];
			indices[channel] = id == 255 ? -1 : id;
			strengths[channel] *= strengths[channel];
		}

		static float Read( ReadOnlySpan<byte> source, int offset ) => (float)BitConverter.ToHalf( source.Slice( offset, 2 ) );
	}

	private void WriteHalf( int offset, float value )
	{
		// Extreme authored lights can overflow the half-float range; keep the map loadable and report it.
		var clamped = float.IsNaN( value ) ? 0 : Math.Clamp( value, 0, 65504 );
		if ( clamped != value )
			ClampedValues++;
		value = clamped;
		BitConverter.TryWriteBytes( Data.AsSpan( offset, 2 ), (Half)value );
	}
}
