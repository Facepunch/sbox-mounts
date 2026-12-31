using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>Plays a sequence for as long as its state lasts.</summary>
internal sealed class SequencePlayer( SoundLibrary library, SoundSource source, SoundSequence sequence )
{
	/// <summary>Loops don't start or change all at once.</summary>
	const float FadeIn = 0.25f;

	sealed class Track( SoundSequence.Channel channel )
	{
		public SoundSequence.Channel Channel => channel;
		public SoundSequence.Step[] Steps = channel.Startup;
		public int Next;
		public TimeUntil Wait;
		public bool IsWaiting;
		public SoundHandle Handle;
		public WarframeSound Loop;
		public bool IsVoice;
		public float Volume, Pitch, Level;
	}

	/// <summary>How loud voices are, from 0 to 1. Other sounds of the sequence don't change.</summary>
	public float VoiceLevel { get; set; } = 1;

	readonly List<Track> _tracks = [];
	bool _active;

	/// <param name="own">Whether the player at this computer drives what makes the sounds.</param>
	/// <param name="speed">In metres per second.</param>
	public void Update( bool active, bool own, float speed )
	{
		if ( sequence is null ) return;
		if ( active != _active )
		{
			if ( active ) _tracks.AddRange( sequence.Channels.Select( x => new Track( x ) ) );
			else Stop( own );
			_active = active;
		}
		foreach ( var track in _tracks ) Advance( track, own, speed );
	}

	/// <summary>Ends the loops without the sounds for it.</summary>
	public void Cut()
	{
		foreach ( var track in _tracks ) EndLoop( track );
		_tracks.Clear();
		_active = false;
	}

	void Stop( bool own )
	{
		foreach ( var track in _tracks )
		{
			EndLoop( track );
			foreach ( var step in track.Channel.Shutdown ) source.Play( library.Find( step.Sound )?.For( own ), own );
		}
		_tracks.Clear();
	}

	static void EndLoop( Track track )
	{
		if ( track.Loop is not null && track.Handle.IsValid() ) track.Handle.Stop( MathF.Max( track.Loop.FadeTime, 0.1f ) );
		track.Loop = null;
	}

	void Advance( Track track, bool own, float speed )
	{
		if ( track.Handle.IsValid() && track.Handle.IsPlaying )
		{
			if ( track.Loop is not null ) Shape( track, speed );
			else if ( track.IsVoice ) track.Handle.Volume = track.Volume * (track.Level = track.Level.Approach( VoiceLevel, Time.Delta / FadeIn ));
			return;
		}
		if ( track.Next >= track.Steps.Length )
		{
			if ( track.Steps != track.Channel.Startup && !track.Channel.Repeats ) return;
			(track.Steps, track.Next) = (track.Channel.Events, 0);
			if ( track.Steps.Length == 0 ) return;
		}
		var step = track.Steps[track.Next];
		if ( !track.IsWaiting ) (track.IsWaiting, track.Wait) = (true, Game.Random.Float( step.Wait.Min, step.Wait.Max ));
		if ( track.Wait > 0 ) return;
		track.IsWaiting = false;

		var sound = library.Find( step.Sound )?.For( own );
		track.Handle = source.Play( sound, own );
		track.Loop = sound?.Loops == true ? sound : null;
		track.IsVoice = step.Sound.Contains( "Vocal", StringComparison.Ordinal );
		if ( track.Loop is null && track.IsVoice && track.Handle.IsValid() )
		{
			(track.Volume, track.Level) = (track.Handle.Volume, VoiceLevel);
			track.Handle.Volume *= VoiceLevel;
		}
		// A loop that ends anyway starts again. Everything else makes room for the next.
		if ( track.Loop is null ) track.Next++;
		else if ( track.Handle.IsValid() )
		{
			(track.Volume, track.Pitch, track.Level) = (track.Handle.Volume, track.Handle.Pitch, 0);
			Shape( track, speed );
		}
	}

	static void Shape( Track track, float speed )
	{
		track.Level = track.Level.Approach( 1, Time.Delta / FadeIn );
		track.Handle.Volume = track.Volume * track.Level * SoundLibrary.ToVolume( track.Loop.GainCurve?.At( speed ) ?? 0 );
		track.Handle.Pitch = track.Pitch * (track.Loop.PitchCurve?.At( speed ) ?? 1);
	}
}
