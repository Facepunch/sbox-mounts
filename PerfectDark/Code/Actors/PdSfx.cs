using PerfectDark.Formats;

namespace PerfectDark;

/// <summary>Plays one of the game's sounds by the game's name for it, from a place in the world.</summary>
public static class PdSfx
{
	public static SoundHandle Play( int name, Vector3 at )
	{
		if ( name <= 0 || GameMount.Current?.Rom is not { } rom ) return null;
		int number = PdSoundMap.Resolve( rom.DataSegment, name );
		if ( number < 1 ) return null;
		var sound = GameResource.Load<SoundEvent>( $"mount://{GameMount.Current.Ident}/sounds/sfx/{number:0000}.vsnd/play.sound" );
		return sound is null ? null : Sound.Play( sound, at );
	}
}
