using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class WeaponSound( string samplePath, float volume = 1, RangedFloat? pitch = null ) : ResourceLoader<GameMount>
{
	public float? Distance { get; init; }

	protected override object Load()
	{
		var sound = new SoundEvent { Pitch = pitch ?? Host.FirearmPitch, Volume = volume };
		// The server needs the event reference so clients can resolve its local sample.
		if ( !Application.IsHeadless )
		{
			var sample = SoundFile.Load( $"mount://{Host.Ident}/{samplePath}" );
			if ( sample is null ) return null;
			sound.Sounds = [sample];
		}
		if ( Distance is { } distance ) sound.Distance = distance;
		return sound;
	}
}
