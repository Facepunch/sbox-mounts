namespace IdTech3.jedi;

public sealed partial class JediNpc
{
	private TimeUntil nextDroidPain;

	private void PlayDroidPain()
	{
		if ( !IsDroid || nextDroidPain > 0 )
			return;
		nextDroidPain = .45f;
		string model = Profile.Model;
		string cue = model switch
		{
			"r2d2" or "r5d2" or "protocol" or "probe" or "mouse" => $"sound/chars/{model}/misc/pain{Game.Random.Int( 1, 4 ) * 25}.wav",
			"sentry" => "sound/chars/sentry/misc/sentry_pain.mp3",
			_ => null
		};
		if ( cue != null )
			PresentDroidSound( cue, WorldPosition );
	}

	private void PlayDroidDeath()
	{
		if ( !IsDroid )
			return;
		string model = Profile.Model;
		string cue = model switch
		{
			"gonk" or "protocol" or "probe" => $"sound/chars/{model}/misc/death{Game.Random.Int( 1, 3 )}.mp3",
			"r2d2" => "sound/chars/r2d2/misc/falling1.wav",
			"mouse" => "sound/chars/mouse/misc/death1.mp3",
			"r5d2" => "sound/chars/r5d2/misc/r5explode.mp3",
			"sentry" => "sound/chars/sentry/misc/sentry_explo.mp3",
			"interrogator" => "sound/chars/interrogator/misc/int_droid_explo.mp3",
			"assassin_droid" => $"sound/chars/saberdroid/sd_bodyfall{Game.Random.Int( 1, 2 )}.mp3",
			"saber_droid" => "sound/chars/mark1/misc/mark1_fall.wav",
			_ => null
		};
		if ( cue != null )
			PresentDroidSound( cue, WorldPosition );
	}

	internal JediMount DroidSoundMount => Sandbox.Mounting.Directory.Get(
		ModelPath?.StartsWith( "mount://jk2/", StringComparison.Ordinal ) == true ? "jk2" : "jediacademy" ) as JediMount;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PresentDroidSound( string cue, Vector3 position ) => JediWeaponEffects.Sound( DroidSoundMount, cue, position );
}