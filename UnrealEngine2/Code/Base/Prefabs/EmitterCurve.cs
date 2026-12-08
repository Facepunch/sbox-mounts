using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine2.Base;

internal static class EmitterCurve
{
	// Unreal counts extra cycles after the first pass and can stop partway through the last cycle.
	public static IEnumerable<(float Time, float SourceTime)> Repeat<T>( IReadOnlyList<T> keys, Func<T, float> keyTime, float repeats )
	{
		float cycles = 1 + repeats;
		if ( !float.IsFinite( cycles ) || MathF.Ceiling( cycles ) * (keys.Count + 2) > 65536 )
			throw new InvalidDataException( "Particle curve has too many repeated keys." );

		for ( int cycle = 0; cycle < cycles; cycle++ )
		{
			yield return (cycle / cycles, 0);
			for ( int i = 0; i < keys.Count; i++ )
			{
				float source = keyTime( keys[i] );
				float time = (cycle + source) / cycles;
				if ( source > 0 && source < 1 && time < 1 ) yield return (time, source);
			}

			float end = (cycle + 1) / cycles;
			yield return end < 1 ? (MathF.BitDecrement( end ), 1f) : (1f, cycles - cycle);
		}
	}
}
