using System;

namespace Source1.Hl2;

public sealed partial class AntlionGuardNpc
{
	// Source keeps four patches running and changes their envelopes at animation markers.
	sealed class Layer( string name )
	{
		SoundHandle _sound;
		(float Target, float Seconds)[] _points = [];
		int _next;
		float _startVolume, _startPitch, _targetPitch, _pitchDuration;
		TimeSince _volumeTime, _pitchTime;

		public void Start( GameObject owner )
		{
			if ( Sounds.Sound( name, MountContent.Of( owner ) ) is not { } sound ) return;
			_sound = owner.PlaySound( sound );
			if ( _sound is not null ) _sound.Volume = 0;
		}

		public void Stop()
		{
			_sound?.Stop();
			_sound = null;
			_points = [];
			_pitchDuration = 0;
		}

		public float Volume( params (float Target, float Seconds)[] points )
		{
			_points = points;
			_next = 0;
			_startVolume = _sound?.Volume ?? 0;
			_volumeTime = 0;
			float duration = 0;
			foreach ( var point in points ) duration += point.Seconds;
			return duration;
		}

		public void Pitch( float target, float duration )
		{
			_startPitch = _sound?.Pitch ?? 1;
			_targetPitch = target;
			_pitchDuration = duration;
			_pitchTime = 0;
		}

		public void Tick()
		{
			if ( _sound is null ) return;
			while ( _next < _points.Length )
			{
				var (target, seconds) = _points[_next];
				float value = target < 0 ? _startVolume : target;
				float elapsed = _volumeTime;
				if ( elapsed < seconds )
				{
					_sound.Volume = _startVolume.LerpTo( value, elapsed / seconds );
					break;
				}
				_sound.Volume = _startVolume = value;
				_volumeTime = elapsed - seconds;
				_next++;
			}
			if ( _pitchDuration > 0 )
			{
				_sound.Pitch = _startPitch.LerpTo( _targetPitch, Math.Clamp( _pitchTime / _pitchDuration, 0, 1 ) );
				if ( _pitchTime >= _pitchDuration ) _pitchDuration = 0;
			}
		}
	}

	readonly Layer _high = new( "NPC_AntlionGuard.GrowlHigh" ), _idleGrowl = new( "NPC_AntlionGuard.GrowlIdle" );
	readonly Layer _breath = new( "NPC_AntlionGuard.BreathSound" ), _confused = new( "NPC_AntlionGuard.Confused" );
	bool _voiceStarted, _walking;
	TimeUntil _nextBreath;

	static float RandomBetween( float min, float max ) => Game.Random.Float( min, max );

	void StartVoice()
	{
		if ( _voiceStarted ) return;
		_high.Start( GameObject );
		_idleGrowl.Start( GameObject );
		_breath.Start( GameObject );
		_confused.Start( GameObject );
		_voiceStarted = true;
	}

	internal void PlayVoiceMarker( string marker )
	{
		if ( marker?.StartsWith( "AE_ANTLIONGUARD_VOICE_", StringComparison.Ordinal ) != true || Application.IsHeadless ) return;
		StartVoice();
		float duration;
		switch ( marker )
		{
			case "AE_ANTLIONGUARD_VOICE_ROAR":
			case "AE_ANTLIONGUARD_VOICE_GROWL":
				bool roar = marker == "AE_ANTLIONGUARD_VOICE_ROAR";
				if ( roar || Game.Random.Int( 0, 10 ) < 6 )
					duration = _high.Volume( (1, RandomBetween( .2f, .4f )), (.1f, RandomBetween( .8f, 1 )), (0, RandomBetween( .4f, .8f )) );
				else
				{
					duration = 1;
					Call( "NPC_AntlionGuard.FrustratedRoar" );
					_high.Volume( (0, .5f) );
				}
				Call( roar ? "NPC_AntlionGuard.Roar" : "NPC_AntlionGuard.Anger" );
				break;
			case "AE_ANTLIONGUARD_VOICE_BARK":
				duration = _high.Volume( (1, RandomBetween( .1f, .2f )), (0, RandomBetween( .4f, .6f )) );
				Bark( _confused );
				break;
			case "AE_ANTLIONGUARD_VOICE_PAIN":
				duration = _confused.Volume( (1, RandomBetween( .1f, .2f )), (-1, RandomBetween( .5f, .8f )), (RandomBetween( .1f, .2f ), RandomBetween( .1f, .2f )), (0, RandomBetween( .5f, .75f )) );
				Bark( _high );
				break;
			case "AE_ANTLIONGUARD_VOICE_SQUEEZE":
				duration = _high.Volume( (1, RandomBetween( .1f, .2f )), (0, RandomBetween( 1, 1.5f )) );
				_breath.Volume( (.6f, RandomBetween( 2, 4 )) );
				_breath.Pitch( RandomBetween( .6f, .8f ), RandomBetween( 2, 4 ) );
				_idleGrowl.Volume( (0, .1f) );
				_nextBreath = duration * .5f;
				Call( "NPC_AntlionGuard.Anger" );
				return;
			case "AE_ANTLIONGUARD_VOICE_GRUNT":
				duration = _confused.Volume( (RandomBetween( .6f, 1 ), RandomBetween( .1f, .2f )), (0, RandomBetween( .1f, .2f )) );
				_high.Volume( (RandomBetween( .2f, .4f ), RandomBetween( .1f, .2f )), (0, RandomBetween( .4f, .6f )) );
				break;
			default: return;
		}
		_idleGrowl.Volume( (0, .1f) );
		_breath.Volume( (0, .1f) );
		_nextBreath = marker == "AE_ANTLIONGUARD_VOICE_GRUNT" ? duration : duration - .2f;
	}

	static void Bark( Layer layer ) => layer.Volume( (1, RandomBetween( .1f, .2f )), (RandomBetween( .2f, .3f ), RandomBetween( .1f, .2f )), (0, RandomBetween( .4f, .6f )) );

	void Call( string name )
	{
		if ( Sounds.Sound( name, MountContent.Of( GameObject ) ) is { } sound ) GameObject.PlaySound( sound );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsHeadless ) return;
		if ( Health <= 0 )
		{
			StopVoice();
			return;
		}
		StartVoice();
		bool walking = Animation.MoveVelocity.WithZ( 0 ).Length > 0;
		if ( walking != _walking )
		{
			_walking = walking;
			if ( walking )
			{
				_breath.Volume( (.6f, RandomBetween( 2, 4 )) );
				_breath.Pitch( RandomBetween( 1.4f, 1.6f ), RandomBetween( 2, 4 ) );
				_idleGrowl.Volume( (0, 1) );
				_idleGrowl.Pitch( RandomBetween( .9f, 1.1f ), .2f );
			}
			else
			{
				var duration = RandomBetween( 2, 8 );
				_breath.Volume( (0, duration) );
				_breath.Pitch( RandomBetween( .4f, .6f ), duration );
				_idleGrowl.Volume( (0, duration) );
				_idleGrowl.Pitch( RandomBetween( 1.2f, 1.4f ), duration );
				_nextBreath = duration * .25f;
			}
		}
		if ( !walking && _nextBreath <= 0 )
		{
			_idleGrowl.Volume( (RandomBetween( .2f, .3f ), RandomBetween( .5f, 1 )) );
			_idleGrowl.Pitch( RandomBetween( .8f, 1.2f ), RandomBetween( .5f, 1 ) );
			_nextBreath = RandomBetween( 1, 8 );
		}
		_high.Tick();
		_idleGrowl.Tick();
		_breath.Tick();
		_confused.Tick();
	}

	protected override void OnDisabled()
	{
		StopVoice();
		base.OnDisabled();
	}

	void StopVoice()
	{
		if ( !_voiceStarted ) return;
		_high.Stop();
		_idleGrowl.Stop();
		_breath.Stop();
		_confused.Stop();
		_walking = _voiceStarted = false;
		_nextBreath = 0;
	}
}
