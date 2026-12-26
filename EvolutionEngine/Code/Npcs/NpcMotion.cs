using System;

namespace EvolutionEngine;

/// <summary>The steps of an enemy and the other sounds that its animations make.</summary>
internal sealed class NpcMotion( WarframeMount mount, SoundSource source, FxAnchor anchor, string avatar, NpcDefinition definition )
{
	/// <summary>How far an animation can be when it is first seen, as a fraction. Later than that is joining in the middle.</summary>
	const float LatestStart = 0.25f;
	/// <summary>Between the steps of one enemy, in seconds. Animations can take turns quickly.</summary>
	const float ShortestStep = 0.06f;
	/// <summary>How long it has to be quiet before a step at the edge of hearing plays, in seconds. Near steps wait less.</summary>
	const float CrowdPause = 0.15f;

	/// <summary>All of them have this bone.</summary>
	const string Torso = "GAME_C1_SPINE2";
	/// <summary>How fast the torso drops when the body falls, in inches per second.</summary>
	const float FallSpeed = 1.5f * ModelLoader.InchesPerMeter;
	/// <summary>How much of its height the torso has left when it lies on the ground.</summary>
	const float LyingHeight = 0.6f;
	/// <summary>A new body needs a moment to take the first pose, which is not a fall.</summary>
	const float FallStart = 0.05f;

	/// <summary>The last step of any enemy.</summary>
	static RealTimeSince _anyStep;

	readonly NpcMoves _moves = NpcMoves.For( mount, avatar, definition );
	string _name;
	NpcMoves.Clip _clip;
	float _time, _top, _height;
	int _serial;
	bool _restarts, _falls, _hasFallen;
	TimeSince _step = 100;

	/// <summary>Runs every frame.</summary>
	/// <param name="clip">The name of the animation in the model, such as walk, attack0 or death1.</param>
	/// <param name="time">How far it is, as a fraction.</param>
	/// <param name="serial">Changes when the same animation starts again.</param>
	/// <param name="findGround">Finds the ground below a bone, or below the enemy for null.</param>
	public void Update( string clip, float time, int serial, Func<string, SceneTraceResult> findGround )
	{
		if ( _moves is null || !anchor.Root.IsValid() ) return;
		if ( clip != _name )
		{
			_name = clip;
			_clip = _moves.ClipOf( clip );
			Begin( time < LatestStart ? 0 : time );
		}
		else if ( serial != _serial ) _restarts = true;
		_serial = serial;
		if ( _clip is null ) return;

		bool wrapped = false;
		if ( time < _time )
		{
			if ( _clip.Loops ) wrapped = _time - time > 0.5f;
			// The number can change before the animation does.
			else if ( _restarts ) Begin( 0 );
			// A small step back is not a new round, and an animation that ended doesn't start by itself.
			if ( time < _time && !wrapped ) return;
		}
		foreach ( var cue in _clip.Cues )
			if ( wrapped ? cue.Time >= _time || cue.Time < time : cue.Time >= _time && cue.Time < time ) Play( cue, findGround );
		bool moved = time > _time;
		_time = time;
		if ( moved && _clip.Fall is not null && !_hasFallen ) WatchFall( time, findGround );
	}

	void Begin( float time )
	{
		(_time, _restarts, _top, _height, _falls, _hasFallen) = (time, false, 0, 0, false, false);
	}

	void Play( NpcMoves.Cue cue, Func<string, SceneTraceResult> findGround )
	{
		// Hands that crawl have no material, but are steps too.
		bool isStep = cue.Step is not null || _clip.Loops;
		if ( !isStep || HasRoom( MathF.Max( cue.Step?.Reach ?? 0, cue.Reach ) ) )
		{
			if ( cue.Step is { } step && findGround( step.Bone ) is { Hit: true } ground ) Touch( step, ground );
			foreach ( var (sound, chance) in cue.Sounds )
				if ( chance >= 1 || Game.Random.Float() < chance ) source.Play( sound );
		}
	}

	/// <summary>Whether a step can be heard, and is not lost among those of others.</summary>
	/// <param name="reach">In inches.</param>
	bool HasRoom( float reach )
	{
		if ( _step < ShortestStep || anchor.Root.Scene.Camera is not { } camera ) return false;
		float distance = camera.WorldPosition.Distance( anchor.Root.WorldPosition );
		if ( distance > reach || _anyStep < CrowdPause * distance / reach ) return false;
		(_step, _anyStep) = (0, 0);
		return true;
	}

	void Touch( NpcMoves.Contact contact, SceneTraceResult ground )
	{
		foreach ( var sound in contact.Sounds.For( SurfaceSounds.MaterialOf( ground.Surface ) ) ) source.Play( sound );
		if ( ground.Hit && !ground.StartedSolid ) FxPlayer.Hit( anchor.Root.Scene, contact.Effect, ground.HitPosition, ground.Normal, ground.Surface, ground.GameObject );
	}

	/// <summary>In the game a limp body makes the sound when it touches something. Here the animation shows when that is.</summary>
	void WatchFall( float time, Func<string, SceneTraceResult> findGround )
	{
		if ( time < FallStart || Time.Delta <= 0 || anchor.Bone?.Invoke( Torso ) is not { } torso ) return;
		float height = torso.Position.z - anchor.Root.WorldPosition.z;
		float speed = _top > 0 ? (_height - height) / Time.Delta : 0;
		(_height, _top) = (height, MathF.Max( _top, height ));
		if ( time < _clip.LimpTime ) return;
		if ( speed > FallSpeed ) _falls = true;
		else if ( _falls && speed < FallSpeed / 2 && height < _top * LyingHeight )
		{
			_hasFallen = true;
			Touch( _clip.Fall, findGround( Torso ) );
		}
	}

	/// <summary>Everything it plays ends by itself.</summary>
	public void Stop() { }
}
