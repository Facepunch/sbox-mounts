using System;

namespace EvolutionEngine;

/// <summary>What an enemy says and shouts.</summary>
internal sealed class NpcVoice( WarframeMount mount, SoundSource source, string avatar )
{
	/// <summary>A line cuts off a less important one, and is not said during any other.</summary>
	enum Importance { Chatter, Attack, Pain, Spotted, Death }

	/// <summary>Who has which voice, for the body that takes the place of an enemy when it dies.</summary>
	sealed class Speaker
	{
		public string Avatar;
		public NpcVoiceBox Box;
		public Vector3 Place;
		public RealTimeSince Seen;
	}

	/// <summary>How many enemies talk at the same time. Deaths are always heard.</summary>
	const int MostVoices = 4, MostChatter = 1;
	/// <summary>Keeps a group from shouting as one.</summary>
	const float VoiceGap = 0.25f;
	/// <summary>In metres. Most voices carry further, but so far away they would only take the place of others.</summary>
	const float Earshot = 60;
	/// <summary>The game says how often a line may be said, but not how often there is a reason to.</summary>
	const float AttackChance = 0.35f, PainChance = 0.7f;
	const float CutTime = 0.05f, StopTime = 0.2f;
	/// <summary>How far a body can be from where the enemy was, and for how long that is known.</summary>
	const float BodyDistance = 100, BodyTime = 1;

	static readonly List<Speaker> _speakers = [];
	static readonly List<SoundHandle> _voices = [];
	static RealTimeSince _sinceVoice;

	Speaker _speaker;
	SoundHandle _handle;
	Importance _importance;
	bool _alert;
	TimeUntil _nextIdle, _nextAttack, _nextPain;

	/// <summary>Runs every frame.</summary>
	/// <param name="alert">Whether it knows of someone to fight.</param>
	public void Update( bool alert )
	{
		if ( _speaker is null )
		{
			Arrive();
			_nextIdle = Game.Random.Float( 5, 45 );
		}
		(_speaker.Place, _speaker.Seen) = (source.Position, 0);
		if ( _speaker.Box is not { } box ) return;
		if ( alert != _alert )
		{
			_alert = alert;
			_nextIdle = NextIdle();
			// The first shots already say enough.
			_nextAttack = 2;
			if ( alert ) Say( box.Spotted, Importance.Spotted );
			else Say( box.Lost, Importance.Chatter );
		}
		else if ( !alert && _nextIdle )
		{
			_nextIdle = NextIdle();
			Say( box.Idle, Importance.Chatter );
		}
	}

	public void Attack()
	{
		if ( _speaker?.Box?.Attack is { } phrase && _nextAttack && Say( phrase, Importance.Attack, AttackChance ) ) _nextAttack = WaitAfter( phrase, 4, 9 );
	}

	public void Hurt()
	{
		if ( _speaker?.Box?.Pain is { } phrase && _nextPain && Say( phrase, Importance.Pain, PainChance ) ) _nextPain = WaitAfter( phrase, 1, 2.5f );
	}

	public void Die()
	{
		var box = _speaker is not null ? _speaker.Box : FindVoiceHere() ?? PickVoice();
		Cut( CutTime );
		Say( box?.Death, Importance.Death );
	}

	public void Stop() => Cut( StopTime );

	void Arrive()
	{
		_speakers.RemoveAll( x => x.Seen > BodyTime );
		_speakers.Add( _speaker = new() { Avatar = avatar, Box = PickVoice() } );
	}

	NpcVoiceBox PickVoice()
	{
		var boxes = NpcVoiceSounds.Of( mount, avatar );
		return boxes.Length > 0 ? boxes[Game.Random.Int( 0, boxes.Length - 1 )] : null;
	}

	/// <summary>The voice of the enemy that was here a moment ago.</summary>
	NpcVoiceBox FindVoiceHere()
	{
		var place = source.Position;
		return _speakers.Where( x => x.Avatar == avatar && x.Seen < BodyTime && x.Place.Distance( place ) < BodyDistance ).MinBy( x => x.Place.Distance( place ) )?.Box;
	}

	static float NextIdle() => Game.Random.Float( 25, 60 );

	static float WaitAfter( NpcVoicePhrase phrase, float min, float max ) => Game.Random.Float( phrase.Interval.Min, phrase.Interval.Max ) + Game.Random.Float( min, max );

	/// <returns>Whether it said something.</returns>
	bool Say( NpcVoicePhrase phrase, Importance importance, float chance = 1 )
	{
		if ( phrase is null ) return false;
		if ( importance != Importance.Death )
		{
			if ( IsPlaying( _handle ) && importance <= _importance ) return false;
			if ( Game.Random.Float() > chance * phrase.Chance || !HasRoom( importance ) ) return false;
		}
		if ( NpcVoiceSounds.Find( mount, phrase.Pick( Game.Random.Float() ) ) is not { } sound ) return false;
		Cut( CutTime );
		_handle = source.Play( sound );
		if ( !_handle.IsValid() ) return false;
		_importance = importance;
		_voices.Add( _handle );
		_sinceVoice = 0;
		return true;
	}

	bool HasRoom( Importance importance )
	{
		_voices.RemoveAll( x => !IsPlaying( x ) );
		return _voices.Count < (importance == Importance.Chatter ? MostChatter : MostVoices) && _sinceVoice > VoiceGap
			&& source.Position.Distance( Sound.Listener.Position ) < Earshot * ModelLoader.InchesPerMeter;
	}

	static bool IsPlaying( SoundHandle handle ) => handle.IsValid() && handle.IsPlaying;

	void Cut( float fade )
	{
		if ( IsPlaying( _handle ) ) _handle.Stop( fade );
		_handle = null;
	}
}
