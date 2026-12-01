using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// How a Titanfall 2 human dies: an authored death animation on its corpse, which then falls as a ragdoll, or straight to
/// the ragdoll for explosions and crushing. The clip follows the hit as the grunt's death set is laid out: ACT_DIE_HEADSHOT
/// for a headshot, ACT_DIE_RUNNING when it was running, otherwise ACT_DIEFORWARD when hit from the front and
/// ACT_DIEBACKWARD from behind, as the clips in each are named (CQB_Death_backshot, CQB_walk_death_backhit).
/// </summary>
[Title( "Titanfall 2 Death Animation" )]
[Category( "Titanfall 2" )]
public sealed class DeathAnimation : Component, Component.IDamageable.IEvents
{
	/// <summary>Faster than this, in units per second, it dies running.</summary>
	const float RunningSpeed = 120;

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( e.Victim != GameObject || !e.Ragdoll.IsValid() || e.Ragdoll.GetComponent<SkinnedModelRenderer>() is not { Model: { } model } )
			return;
		var tags = e.DamageInfo?.Tags;
		if ( tags is not null && (tags.Contains( DamageTags.Explosion ) || tags.Contains( DamageTags.Crush )) )
			return;

		var sequences = ModelSequences.Of( model );
		var speed = GetComponent<BaseNpc>()?.Animation?.MoveVelocity.WithZ( 0 ).Length ?? 0;
		var from = (e.DamageInfo?.Origin ?? WorldPosition) - WorldPosition;
		var fromFront = from.WithZ( 0 ).Normal.Dot( WorldRotation.Forward.WithZ( 0 ).Normal ) >= 0;
		// The game picks among an activity's sequences at random by their weights (SelectWeightedSequence); variants that
		// need modifiers (crawling, staggering) are left out.
		string Pick( string activity )
		{
			var choices = sequences.All.Where( x => !x.Delta && x.Activity == activity && x.ActivityModifiers is not { Length: > 0 }
				&& model.AnimationClips().ContainsKey( x.Name ) ).ToArray();
			var roll = Game.Random.Float( 0, choices.Sum( x => Math.Max( x.ActivityWeight, 1 ) ) );
			foreach ( var choice in choices )
				if ( (roll -= Math.Max( choice.ActivityWeight, 1 )) <= 0 )
					return choice.Name;
			return choices.LastOrDefault()?.Name;
		}
		var clip = (tags?.Contains( DamageTags.Headshot ) == true ? Pick( "ACT_DIE_HEADSHOT" ) : null)
			?? (speed > RunningSpeed ? Pick( "ACT_DIE_RUNNING" ) : null)
			?? Pick( fromFront ? "ACT_DIEFORWARD" : "ACT_DIEBACKWARD" )
			?? Pick( "ACT_DIESIMPLE" );
		if ( clip is null )
			return;
		// Before the ragdoll's first step: a moving root body would carry the corpse's origin to the hip.
		if ( e.Ragdoll.GetComponent<ModelPhysics>() is { } physics )
			physics.MotionEnabled = false;
		e.Ragdoll.WorldTransform = WorldTransform;
		var pose = e.Ragdoll.AddComponent<DeathPose>();
		pose.Clip = clip;
		pose.Anchor = WorldTransform;
	}
}

/// <summary>
/// Plays a death clip on a corpse with its ragdoll held to the animation (bodies keyframed while motion is off), then lets
/// the ragdoll fall from the last pose. The corpse travels along the clip's authored ground motion from where the NPC
/// stood, as the game moves the entity, stopping at walls. A corpse without physics keeps the clip's final pose.
/// </summary>
[Title( "Titanfall 2 Death Pose" )]
[Category( "Titanfall 2" )]
public sealed class DeathPose : Component
{
	/// <summary>Longer than this and the ragdoll takes over anyway.</summary>
	const float MaxDuration = 6;

	[Property] public string Clip { get; set; }
	/// <summary>Where the NPC stood: the clip's ground motion starts here.</summary>
	[Property] public Transform Anchor { get; set; }

	readonly AnimationPlayer _animation = new();
	ModelPhysics _physics;
	TimeSince _started;
	bool _playing;

	protected override void OnStart()
	{
		_physics = GetComponent<ModelPhysics>();
		if ( _physics.IsValid() )
			_physics.MotionEnabled = false;
		WorldTransform = Anchor;
		_started = 0;
	}

	protected override void OnUpdate()
	{
		if ( !_animation.Ensure( GetComponent<SkinnedModelRenderer>(), [(Clip, false)], Clip ) )
		{
			Release();
			return;
		}
		if ( !_playing )
		{
			_animation.Play( Clip, restart: true );
			_playing = true;
		}
		_animation.Tick();
		Travel();
		if ( _physics.IsValid() && (_animation.Finished || _started > MaxDuration) )
			Release();
	}

	void Travel()
	{
		if ( ModelSequences.Of( GetComponent<SkinnedModelRenderer>().Model ).Get( Clip ) is not { } sequence || _animation.Duration <= 0 )
			return;
		var cycle = Math.Clamp( _animation.Elapsed / _animation.Duration, 0, 1 );
		var (position, yaw) = (sequence.Movement * cycle, 0f);
		if ( sequence.MovementPath is { Length: > 1 } path )
		{
			var at = cycle * (path.Length - 1);
			var index = Math.Min( (int)at, path.Length - 2 );
			position = Vector3.Lerp( path[index], path[index + 1], at - index );
			if ( sequence.MovementYaw is { Length: > 1 } turn )
				yaw = MathX.Lerp( turn[index], turn[index + 1], at - index );
		}
		var target = Anchor.ToWorld( new Transform( position, Rotation.FromYaw( yaw ) ) );
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 36, target.Position + Vector3.Up * 36 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "ragdoll", "npc", "player", "trigger" ).Run();
		WorldTransform = tr.Hit ? WorldTransform.WithRotation( target.Rotation ) : target;
	}

	void Release()
	{
		if ( _physics.IsValid() )
			_physics.MotionEnabled = true;
		_animation.Dispose();
		Destroy();
	}

	protected override void OnDestroy() => _animation.Dispose();
}
