using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal static class WeaponAudio
{
	// 46F8A0 shapes the source level. 4AA6E0 truncates to hundredths of a dB.
	internal static float Gain( int volume )
	{
		int db = (int)(NpcFx.Gain( volume ) * 4000.0) - 4000;
		return MathF.Pow( 10, db / 2000f );
	}

	// 46F8F7 truncates the playback frequency to integer Hz.
	static float Pitch( float multiplier ) => (int)(11025.0 * multiplier) / 11025f;

	internal static SoundEvent Create( SoundFile file, int index )
	{
		var cue = new SoundEvent { Sounds = [file], ReverbEnabled = false };
		// Loop levels belong to the playing handle, never the shared event.
		switch ( index )
		{
			case 0: case 4: case 5: // 447184, 4478BE, 447B95
				cue.Pitch = index == 4 ? Pitch( .8f ) : 1f;
				cue.Volume = Gain( 28000 );
				break;
			case 6: // 447407 and the other four depletion branches
				cue.Pitch = Pitch( 1.5f );
				cue.Volume = Gain( 30000 );
				break;
			case 7: // 4406CD, 22050 Hz explosion
				cue.Pitch = 2f;
				cue.Volume = Gain( 32000 );
				break;
		}
		return cue;
	}

	static readonly float Searching = Gain( 20000 ), Tracking = Gain( 32000 );

	// 440C96..440D1A uses the five-second ramp even for the shorter Fett missile.
	internal static void Motor( SoundHandle motor, float life, bool locked )
	{
		motor.Pitch = locked ? 1f : Pitch( MathF.Max( .5f, life - 4 ) );
		motor.Volume = locked ? Tracking : Searching;
	}
}
