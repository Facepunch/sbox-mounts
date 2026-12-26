using System;

namespace Source1.Vtmb;

internal enum BspWorldLightType
{
	Surface = 0,
	Point = 1,
	Spotlight = 2,
	SkyLight = 3,
	QuakeLight = 4,
	SkyAmbient = 5
}

/// <summary>
/// A compiled light source (<c>dworldlight_t</c>, 88 bytes). <see cref="Intensity"/> is linear RGB scaled by the
/// light's falloff denominator at 100 units, so <c>Intensity / Falloff(100)</c> is its radiance there.
/// </summary>
internal readonly record struct BspWorldLight( Vector3 Origin, Vector3 Intensity, Vector3 Normal, int Cluster, BspWorldLightType Type,
	int Style, float StopDot, float StopDot2, float Exponent, float Radius, float Constant, float Linear, float Quadratic )
{
	public float Falloff( float distance ) => Constant + Linear * distance + Quadratic * distance * distance;
}

internal partial class BspFile
{
	public BspWorldLight[] WorldLights { get; private set; } = [];

	/// <summary>
	/// Reads lump 15 with the fixups <c>Mod_LoadWorldlights</c> applies on load: a point or spot light with no
	/// attenuation becomes quadratic, a spot light with no exponent gets 1, and a radius below 1 means no cutoff.
	/// </summary>
	internal void ReadWorldLights( Stream stream, long fileStart, (int offset, int length, int version) lump )
	{
		const int size = 88;
		if ( lump.length % size != 0 )
			throw new InvalidDataException( "BSP worldlight lump contains a partial record." );
		var data = ReadRaw( stream, fileStart, lump );
		var lights = new BspWorldLight[data.Length / size];
		for ( var i = 0; i < lights.Length; i++ )
		{
			var record = data.AsSpan( i * size, size );
			var type = (BspWorldLightType)BitConverter.ToInt32( record[40..] );
			var constant = BitConverter.ToSingle( record[64..] );
			var linear = BitConverter.ToSingle( record[68..] );
			var quadratic = BitConverter.ToSingle( record[72..] );
			if ( type is BspWorldLightType.Point or BspWorldLightType.Spotlight && constant == 0 && linear == 0 && quadratic == 0 )
				quadratic = 1;
			var exponent = BitConverter.ToSingle( record[56..] );
			if ( type == BspWorldLightType.Spotlight && exponent == 0 )
				exponent = 1;
			var radius = BitConverter.ToSingle( record[60..] );
			lights[i] = new BspWorldLight( ReadVector( record ), ReadVector( record[12..] ), ReadVector( record[24..] ), BitConverter.ToInt32( record[36..] ),
				type, BitConverter.ToInt32( record[44..] ), BitConverter.ToSingle( record[48..] ), BitConverter.ToSingle( record[52..] ), exponent,
				radius < 1 ? 0 : radius, constant, linear, quadratic );
		}

		WorldLights = lights;
	}
}
