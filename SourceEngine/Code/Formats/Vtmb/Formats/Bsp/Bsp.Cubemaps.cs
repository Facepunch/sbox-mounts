using System;

namespace Source1.Vtmb;

internal partial class BspFile
{
	/// <summary>Where an <c>env_cubemap</c> stood: <c>dcubemapsample_t</c>, an integer origin and a size, 16 bytes padded.</summary>
	internal readonly record struct CubemapSample( Vector3 Origin, int Size );

	/// <summary>Lump 42. VBSP removes the <c>env_cubemap</c> entities and keeps only these.</summary>
	internal CubemapSample[] CubemapSamples = [];

	private static CubemapSample[] ReadCubemapSamples( byte[] data )
	{
		const int size = 16;
		if ( data.Length % size != 0 )
			throw new InvalidDataException( "BSP cubemap lump contains a partial record." );
		var samples = new CubemapSample[data.Length / size];
		for ( int i = 0; i < samples.Length; i++ )
		{
			int offset = i * size;
			samples[i] = new CubemapSample( new Vector3( BitConverter.ToInt32( data, offset ), BitConverter.ToInt32( data, offset + 4 ),
				BitConverter.ToInt32( data, offset + 8 ) ), data[offset + 12] );
		}
		return samples;
	}
}
