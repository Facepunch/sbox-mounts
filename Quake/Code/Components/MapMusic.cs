namespace Quake;

[Hide]
public sealed class MapMusic : Component
{
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnTrackChanged ) )] public string Track { get; set; }
	[Property] public string IntermissionTrack { get; set; }
	[Property] public string EpisodeTrack { get; set; }
	private SoundHandle playback;

	protected override void OnEnabled() => Play( GetComponent<LevelTransition>() switch
	{
		{ ShowingStory: true } => EpisodeTrack,
		{ Intermission: true } => IntermissionTrack,
		_ => Track
	} );

	public void SelectTrack( string track )
	{
		if ( Networking.IsHost && Track != track ) Track = track;
	}

	private void OnTrackChanged( string previous, string current )
	{
		if ( GetComponent<LevelTransition>() is not { Intermission: true } ) Play( current );
	}

	internal void Play( string track )
	{
		if ( Application.IsHeadless || Scene.IsEditor || !Active ) return;
		playback?.Stop();
		playback = MapAudio.PlayNonSpatial( track );
		if ( playback is null ) return;
		playback.ReverbEnabled = false;
		playback.TargetMixer = Sandbox.Audio.Mixer.FindMixerByName( "Music" ) ?? Sandbox.Audio.Mixer.Default;
	}

	protected override void OnDisabled() => playback?.Stop();
}
