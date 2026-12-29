using System;
using System.Collections.Generic;
using Sandbox;

namespace DeadRising.Mount;

/// <summary>
/// One of an area's own sounds where the game's sound layout puts it (a fountain, a fan): its clip plays over and
/// over from the zone's middle while someone is near enough to hear it, and stops when they leave.
/// </summary>
public sealed class AreaSound : Component
{
	[Property] public string Clip { get; set; }
	[Property] public float Volume { get; set; } = 1;
	[Property] public int Seed { get; set; }

	/// <summary>How far it carries (inches): about 12 m.</summary>
	const float Distance = 480;

	SoundHandle _sound;
	float _wait;
	uint _state;
	static readonly Dictionary<string, SoundFile> Files = new( StringComparer.Ordinal );

	protected override void OnStart()
	{
		_state = (uint)Seed * 2654435761u | 1;
		_wait = Next() * 2;   // zones sharing a sound don't start in step
	}

	protected override void OnUpdate()
	{
		bool near = Scene.Camera is { } ear && ear.WorldPosition.Distance( WorldPosition ) < Distance;
		if ( !near )
		{
			if ( _sound is { IsPlaying: true } ) _sound.Stop( 0.5f );
			return;
		}
		if ( _sound is { IsPlaying: true } ) return;
		_wait -= Time.Delta;
		if ( _wait > 0 ) return;
		_wait = Next() * 0.3f;   // a breath between plays, so a short clip doesn't drone
		if ( Load( Clip ) is not { } file ) return;
		_sound = Sound.PlayFile( file );
		if ( !_sound.IsValid() ) return;
		_sound.Position = WorldPosition;
		_sound.Volume = Volume;
		_sound.Distance = Distance;
		_sound.Parent = GameObject;
	}

	protected override void OnDestroy() => _sound?.Stop();

	float Next()
	{
		_state ^= _state << 13; _state ^= _state >> 17; _state ^= _state << 5;
		return (_state % 10000) / 9999f;
	}

	static SoundFile Load( string clip )
	{
		if ( Files.TryGetValue( clip, out var file ) ) return file;
		file = SoundFile.Load( clip + ".vsnd" );
		if ( file is null || !file.IsValid() ) { Log.Warning( $"{clip}: can't load this area sound" ); file = null; }
		return Files[clip] = file;
	}
}
