namespace BlackOps2;

// Every machine works out the sounds for itself from the animation it shows
public sealed partial class Zombie
{
	TimeSince _clipTime;
	TimeUntil _nextVoice, _nextPain;
	List<ZombieCue> _cues = [];
	float _clipLength;
	int _nextCue;
	bool _loops, _started;
	SoundHandle _voice, _hum;

	static SoundLibrary Library => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	Vector3 Mouth => Vector3.Up * EyeHeight;

	/// <summary>The clip before this one, which is still visible while they blend.</summary>
	string _oldClip, _playing;
	float _oldLength, _oldTime;
	bool _oldLoops;

	/// <summary>Show the pose that belongs to this moment of the clip.</summary>
	void UpdateClipTime()
	{
		if ( !Renderer.IsValid() || !Renderer.Animation.IsValid || _clipLength <= 0 ) return;
		if ( Pace < 1 && !Dying ) _clipTime = _clipTime + (Pace - 1) * Time.Delta;
		if ( _loops && _clipTime >= _clipLength )
		{
			// Sounds near the end first, before starting over
			PlayCues( _clipLength );
			_clipTime = _clipTime % _clipLength;
			_nextCue = 0;
		}
		Renderer.Animation.Parameters.Set( ClipGraph.TimeOf( _shownClip ), MathF.Min( 1, _clipTime / _clipLength ) );
		if ( _oldClip is not null && _oldClip != _shownClip )
		{
			float done = (_oldTime + _clipTime) / _oldLength;
			Renderer.Animation.Parameters.Set( ClipGraph.TimeOf( _oldClip ), _oldLoops ? done % 1 : MathF.Min( 1, done ) );
		}
	}

	/// <summary>Begin with the sounds of the clip that just started.</summary>
	void StartCues()
	{
		(_oldClip, _oldLength, _oldTime) = _clipLength > 0 ? (_playing, _clipLength, _clipTime) : (null, 0, 0);
		_oldLoops = _loops;
		_playing = Clip;
		var gait = Gaits.Concat( Crawls ).FirstOrDefault( x => x.Name == Clip );
		var clip = gait ?? (Idle?.Name == Clip ? Idle : Attacks.Concat( CrawlAttacks ).Concat( Deaths ).Concat( CrawlDeaths ).Concat( Rises ).Concat( BuriedDeaths ).Concat( RisingDeaths ).Concat( Reactions ).Concat( Tears ).Concat( Reaches ).Concat( Climbs ).FirstOrDefault( x => x.Name == Clip ));
		_loops = clip is not null && (clip == gait || clip == Idle || Repeats( clip ));
		_cues = clip?.Cues ?? [];
		_clipLength = clip?.Duration ?? 0;
		_clipTime = 0;
		_nextCue = 0;
	}

	void UpdateSound()
	{
		if ( !_started )
		{
			_started = true;
			Say( Voice.Spawn );
			_hum = Play( Voice.Hum, Mouth );
			_nextVoice = Game.Random.Float( 1, 4 );
		}

		PlayCues( _clipTime );
		if ( Dying )
		{
			_hum?.Stop( 0.5f );
			_hum = null;
		}
		else if ( (_loops || IsClipOf( Tears )) && _nextVoice ) Mutter( Clip == Idle?.Name ? Voice.Ambient : Voice.Chase );
	}

	void PlayCues( float until )
	{
		while ( _nextCue < _cues.Count && until >= _cues[_nextCue].Time )
		{
			var cue = _cues[_nextCue++];
			if ( !cue.Voice ) Play( cue.Sound, Vector3.Zero );
			// An animation that repeats asks for the same groan every time around: wait a bit in between
			else if ( !_loops ) Say( cue.Sound );
			else if ( _nextVoice ) Mutter( cue.Sound );
		}
	}

	/// <summary>Make a sound with the mouth, cutting off the one before.</summary>
	void Say( string sound )
	{
		if ( sound is null || (Lost | _torn).HasFlag( Gibs.Head ) ) return;
		_voice?.Stop( 0.1f );
		_voice = Play( sound, Mouth );
		_nextVoice = Game.Random.Float( 2, 5 );
	}

	/// <summary>Make a sound with the mouth, unless it's still busy.</summary>
	void Mutter( string sound )
	{
		if ( _voice.IsValid() && _voice.IsPlaying ) _nextVoice = Game.Random.Float( 1, 3 );
		else Say( sound );
	}

	SoundHandle Play( string sound, Vector3 offset )
	{
		if ( sound is null || Library is not { } library ) return null;
		if ( sound.EndsWith( '*' ) ) sound = library.Find( sound[..^1] ) is { Length: > 0 } names ? Game.Random.FromArray( names ) : null;
		return library.Play( sound, GameObject, offset );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void CryOut() => Say( Voice.Pain );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HeadHit( Vector3 position ) => Library?.PlayAt( "prj_bullet_impact_headshot", position );

	protected override void OnDestroy()
	{
		_hum?.Stop();
		// Some cry out just as they go limp, which is when the body is left to itself
		if ( Dying && GameObject.IsValid() && !GameObject.IsDestroyed ) PlayCues( _clipLength );
		base.OnDestroy();
	}
}
