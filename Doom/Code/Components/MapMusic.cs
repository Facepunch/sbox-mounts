namespace Doom;

public sealed class MapMusic : Component
{
	[Property] public string Track { get; set; }
	private SoundHandle playback;
	private string currentTrack;

	protected override void OnStart() => Play( Track );
	protected override void OnEnabled() => Play( currentTrack );

	internal void Play( string track )
	{
		if ( Application.IsHeadless || track is null || SoundFile.Load( track ) is not { } file ) return;
		playback?.Stop();
		playback = Sound.PlayFile( file );
		if ( playback is null ) return;
		currentTrack = track;
		if ( Sandbox.Mounting.Directory.Get( "doom" )?.GetByPath( track ) is MusicLoader music )
			playback.Volume = music.Volume;
		playback.ListenLocal = true;
		playback.DopplerScale = 0;
		playback.SpacialBlend = 0;
		playback.ReverbEnabled = false;
		playback.DistanceAttenuation = false;
		playback.TargetMixer = Sandbox.Audio.Mixer.FindMixerByName( "Music" ) ?? Sandbox.Audio.Mixer.Default;
	}

	protected override void OnDisabled() => playback?.Stop();
}
