using System;
using System.Collections.Generic;
using DeadRising.Formats.Audio;
using DeadRising.Formats.Models;
using Sandbox;

namespace DeadRising.Mount;

/// <summary>
/// Now and then a zombie moans from its kit's voice bank where it stands: seldom at rest, more often while it
/// follows someone (see <see cref="ZombieVoice"/>). Each zombie keeps its own seeded rhythm, so a crowd doesn't moan
/// in step.
/// </summary>
public sealed class ZombieMoan : Component
{
	/// <summary>Clips (mount paths) and volumes at rest and while following someone.</summary>
	[Property] public List<string> Rest { get; set; } = [];
	[Property] public List<float> RestVolume { get; set; } = [];
	[Property] public List<string> Chase { get; set; } = [];
	[Property] public List<float> ChaseVolume { get; set; } = [];
	[Property] public int Seed { get; set; }

	/// <summary>How far a moan carries (inches): about 15 m, across a hall but not the whole plaza.</summary>
	const float Distance = 600;

	Wander _stream;
	ZombieWalk _walk;
	float _wait;
	bool _wasChasing;
	SoundHandle _voice;
	static readonly Dictionary<string, SoundFile> Files = new( StringComparer.Ordinal );

	protected override void OnStart()
	{
		_stream = new Wander( Seed ^ 0x5bd1 );
		_walk = GetComponent<ZombieWalk>();
		_wait = ZombieVoice.Gap( _stream, false ) * _stream.Between( 0, 1 );   // spread the first moans out
	}

	protected override void OnUpdate()
	{
		bool chasing = _walk is { Chasing: true };
		if ( chasing && !_wasChasing ) _wait = MathF.Min( _wait, _stream.Between( 0.2f, 1.2f ) );   // moans as it turns to them
		_wasChasing = chasing;
		_wait -= Time.Delta;
		if ( _wait > 0 ) return;
		_wait = ZombieVoice.Gap( _stream, chasing );
		if ( Scene.Camera is not { } ear || ear.WorldPosition.Distance( WorldPosition ) > Distance ) return;   // nobody near enough to hear it
		var clips = chasing && Chase.Count > 0 ? Chase : Rest;
		var volumes = chasing && Chase.Count > 0 ? ChaseVolume : RestVolume;
		if ( clips.Count == 0 || _voice is { IsPlaying: true } ) return;
		int i = (int)_stream.Between( 0, clips.Count - 0.001f );
		if ( Load( clips[i] ) is not { } file ) return;
		_voice = Sound.PlayFile( file );
		if ( !_voice.IsValid() ) return;
		_voice.Position = WorldPosition + Vector3.Up * 60;
		_voice.Volume = i < volumes.Count ? volumes[i] : 0.5f;
		_voice.Pitch = _stream.Between( 0.94f, 1.06f );
		_voice.Distance = Distance;
		_voice.Parent = GameObject;
	}

	protected override void OnDestroy() => _voice?.Stop();

	/// <summary>A clip, loaded once for the whole crowd.</summary>
	static SoundFile Load( string clip )
	{
		if ( Files.TryGetValue( clip, out var file ) ) return file;
		file = SoundFile.Load( clip + ".vsnd" );
		if ( file is null || !file.IsValid() ) file = SoundFile.Load( clip );
		if ( file is null || !file.IsValid() ) { Log.Warning( $"{clip}: can't load this moan" ); file = null; }
		return Files[clip] = file;
	}
}
