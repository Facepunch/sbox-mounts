using System;
using Sandbox.Audio;

namespace SithEngine;

[Title( "Sith Music Player" )]
[Category( "Sith Engine" )]
[Icon( "music_note" )]
[Library( "sith_music_player" )]
public sealed class SithMusicPlayer : Component
{
	[Property] public List<string> TrackUrls { get; set; } = [];
	[Property] public int LoopIndex { get; set; } = 0;
	[Property] public float Volume { get; set; } = 0.5f;

	private int _currentIndex = -1;
	private SoundHandle _handle;

	protected override void OnStart()
	{
		if ( TrackUrls.Count == 0 )
			return;

		_currentIndex = 0;
		PlayCurrentTrack();
	}

	protected override void OnUpdate()
	{
		if ( TrackUrls.Count == 0 || _currentIndex < 0 )
			return;

		if ( _handle is null || !_handle.IsValid() || _handle.IsStopped )
		{
			_currentIndex++;
			if ( _currentIndex >= TrackUrls.Count )
				_currentIndex = Math.Clamp( LoopIndex, 0, TrackUrls.Count - 1 );

			PlayCurrentTrack();
		}
		else
		{
			_handle.Volume = Math.Clamp( Volume, 0f, 1f );
		}
	}

	protected override void OnDisabled() => StopMusic();

	protected override void OnDestroy() => StopMusic();

	private void PlayCurrentTrack()
	{
		if ( (uint)_currentIndex >= (uint)TrackUrls.Count )
			return;

		var file = SoundFile.Load( TrackUrls[_currentIndex] );
		if ( file is null )
			return;

		_handle = Sound.PlayFile( file, Math.Clamp( Volume, 0f, 1f ) );
		if ( _handle.IsValid() )
		{
			_handle.SpacialBlend = 0f;
			_handle.DistanceAttenuation = false;
			_handle.OcclusionEnabled = false;
			_handle.ReverbEnabled = false;
			if ( Mixer.FindMixerByName( "Music" ) is { } musicMixer )
				_handle.TargetMixer = musicMixer;
		}
	}

	private void StopMusic()
	{
		if ( _handle is not null && _handle.IsValid() )
			_handle.Stop( 0.1f );
		_handle = null;
	}
}
