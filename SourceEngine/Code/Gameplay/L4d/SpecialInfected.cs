using System;
using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>
/// What L4D2's special infected bots share: a move_x/move_y run grid, a chase that keeps after its survivor out of sight,
/// a claw for a survivor within 50 units, additive flinches, and a survivor's shove staggering it instead of hurting it.
/// </summary>
public abstract class SpecialInfected : CreatureNpc
{
	/// <summary>The game's z_difficulty: Easy, Normal, Hard or Impossible.</summary>
	[ConVar( "z_difficulty", ConVarFlags.Server | ConVarFlags.Replicated, Help = "Left 4 Dead difficulty: Easy, Normal, Hard or Impossible." )]
	public static string Difficulty { get; set; } = "Normal";

	/// <summary>z_difficulty as server.dll indexes it: 0 Easy, 1 Normal, 2 Hard (Advanced), 3 Impossible (Expert).</summary>
	internal static int Skill => Difficulty?.Trim().ToLowerInvariant() switch
	{
		"easy" => 0,
		"hard" or "advanced" => 2,
		"impossible" or "expert" => 3,
		_ => 1
	};

	/// <summary>INextBot::IsRangeLessThan's reach for the claw, to the nearest point of the survivor's body.</summary>
	internal const float ClawRange = 50;

	private protected override (string Idle, string Walk, string Run) LocomotionClips( ModelSequences sequences )
	{
		// As the commons: its swings pose only the upper body, so the creature times the hit from a name with no clip and
		// the behaviour layers a swing's delta over the run
		Attack = "ACT_TERROR_ATTACK";
		if ( sequences.Get( sequences.FindActivity( "ACT_TERROR_ATTACK" ) ) is { } swing
			&& swing.Events.FirstOrDefault( e => e.Name == "AE_ATTACK_HIT" ) is { } hit && Renderer.Model.AnimationClips().TryGetValue( swing.Name, out var clip ) )
			AttackDelay = hit.Cycle * clip.Duration;
		return (sequences.FindActivity( "ACT_IDLE", Idle ), sequences.FindActivity( "ACT_WALK", Move ), sequences.FindActivity( "ACT_RUN", Move ));
	}

	private protected override bool ChasesFacingTarget => false;

	/// <summary>Crouched, its crouch-walk is a move_x/move_y grid as its run is.</summary>
	private protected virtual bool Crouched => false;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && WorldRotation.Angles() is { } angles && (angles.pitch != 0 || angles.roll != 0) )
			WorldRotation = Rotation.FromYaw( angles.yaw );
		if ( Crouched )
			CommonInfected.PoseRunGrid( Animator, WorldRotation, Animation.MoveVelocity );
		base.OnUpdate();
	}

	private protected override void PlayLocomotion( AnimationPlayer player, SourceModelSequenceData sequence, string clip, Vector3 velocity, float rate )
	{
		CommonInfected.PoseRunGrid( player, WorldRotation, velocity );
		base.PlayLocomotion( player, sequence, clip, velocity, rate );
	}

	protected override void OnStart()
	{
		base.OnStart();
		Animator.EventFired += PlayParticleEvent;
	}

	/// <summary>Particle events on its clips, such as Melee_Pounce's hunter_stab and hunter_claw at the Hunter's hands as it shreds.</summary>
	void PlayParticleEvent( SourceModelSequenceData.Event e )
	{
		if ( Application.IsHeadless || e.Name != "AE_CL_CREATE_PARTICLE_EFFECT"
			|| e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) is not [var name, var mode, var attachment]
			|| Renderer.GetAttachmentObject( attachment ) is not { } anchor || !anchor.IsValid() ) return;
		var mount = MountContent.Of( GameObject );
		if ( mode == "follow_attachment" ) MountedEffects.Attach( name, anchor, mount );
		else if ( mode == "start_at_attachment" ) MountedEffects.Spawn( name, anchor.WorldTransform, mount );
	}

	GameObject _chased;

	/// <summary>The special infected bots know where the survivors are: once after one, or sent at one, it keeps after them out of sight.</summary>
	protected override GameObject SelectCombatTarget()
	{
		var sensed = base.SelectCombatTarget();
		if ( sensed.IsValid() ) return _chased = sensed;
		if ( _chased.IsValid() && Npcs.HealthOf( _chased ) is { Health: > 0 } && !(NpcConVars.NoTarget && Npcs.IsPlayer( _chased )) ) return _chased;
		return _chased = null;
	}

	/// <summary>Host: the director sends it after a survivor.</summary>
	internal void Hunt( GameObject survivor ) => _chased = survivor;

	/// <summary>From a point to the nearest point of the target's body, as INextBot::IsRangeLessThan measures.</summary>
	internal static float Range( Vector3 from, GameObject target ) => CombatNpc.Body( target ).ClosestPoint( from ).Distance( from );

	/// <summary>Whether a special infected holds the survivor: pinned by a Hunter or held by a Smoker's tongue. None takes one another holds.</summary>
	internal static bool IsHeld( GameObject survivor ) => HunterPinned.IsPinned( survivor ) || SmokerTongued.IsHeld( survivor );

	/// <summary>The bot claws only a survivor within its attack range, to the nearest point of their body.</summary>
	protected override void UpdateAttack( GameObject target, float distance, float meleeRange )
	{
		if ( target.IsValid() ) distance = Range( WorldPosition, target );
		// The base turns to its target only as a swing starts: a marker turn left in place means it didn't swing
		if ( distance > AttackRange )
		{
			base.UpdateAttack( target, distance, meleeRange );
			return;
		}
		var facing = WorldRotation;
		WorldRotation = facing * Rotation.FromYaw( 0.5f );
		var marker = WorldRotation;
		base.UpdateAttack( target, distance, meleeRange );
		if ( WorldRotation == marker )
			WorldRotation = facing;
		else
			Swung();
	}

	/// <summary>Host: a claw swing has just started.</summary>
	private protected virtual void Swung() { }

	// Its flinches are all additive, standing and crouched alike; only a shove or a knock-off stops it
	private protected override bool IsFlinchGesture( string activity ) => activity?.StartsWith( "ACT_FLINCH_", StringComparison.Ordinal ) == true;
	private protected override bool IsFullFlinch( string activity ) => activity?.StartsWith( "ACT_TERROR_SHOVED_", StringComparison.Ordinal ) == true
		|| activity?.StartsWith( "ACT_TERROR_HUNTER_POUNCE_KNOCKOFF_", StringComparison.Ordinal ) == true;

	private protected override void ReactToHit( Component.IDamageable.DamageEvent damage )
	{
		if ( NextFlinch > 0 ) return;
		var duration = PlayFlinchGesture( NpcFlinch.HitRegion( damage.DamageInfo ).FullBody );
		if ( duration == 0 ) duration = PlayFlinchGesture( "ACT_FLINCH_CHEST" );
		if ( duration > 0 ) NextFlinch = duration;
	}

	/// <summary>A survivor's shove staggers it instead of hurting it.</summary>
	protected override void OnDamaging( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaging( damage );
		var info = damage.DamageInfo;
		// Hurt, it goes after whoever hurt it, seen or not
		if ( info.Attacker is { } attacker && attacker.IsValid() && GetDisposition( attacker ) == Disposition.Hostile && Npcs.HealthOf( attacker ) is { Health: > 0 } )
			_chased = attacker;
		if ( !info.Tags.Contains( "club" ) || info.Weapon?.GetComponent<SurvivorShove>() is null ) return;

		damage.Cancelled = true;
		var push = (WorldPosition - (info.Attacker?.WorldPosition ?? WorldPosition)).WithZ( 0 ).Normal;
		var away = WorldRotation.Inverse * push;
		var forward = MathF.Abs( away.x ) >= MathF.Abs( away.y );
		if ( Shoved( away, forward ) ) return;
		PlayFullFlinch( $"ACT_TERROR_SHOVED_{(forward ? away.x < 0 ? "BACKWARD" : "FORWARD" : away.y > 0 ? "LEFTWARD" : "RIGHTWARD")}", 0 );
	}

	/// <summary>Host: a shove, pushing it <paramref name="away"/> in its own frame; true when it played its own reaction in place of the stagger.</summary>
	private protected virtual bool Shoved( Vector3 away, bool forward ) => false;

	/// <summary>Living survivors it is hostile to.</summary>
	internal IEnumerable<PlayerController> Survivors() => Scene.GetAllComponents<PlayerController>()
		.Where( p => p.IsValid() && Npcs.HealthOf( p.GameObject ) is { Health: > 0 } && GetDisposition( p.GameObject ) == Disposition.Hostile );

	/// <summary>
	/// The bots' escape scan (HunterLeapToCover, SmokerRetreatToCover): of the places it can walk to within
	/// <paramref name="range"/>, not where it stands, one no survivor can see, the farthest from its nearest survivor; none, and null.
	/// </summary>
	internal Vector3? Cover( float range )
	{
		var survivors = Survivors().ToArray();
		Vector3? best = null;
		var bestDistance = 0f;
		// shortcut: navmesh spots sampled within range stand in for the nav areas the bot walks out to, a few traces for the survivors' area visibility; check if a bot misses obvious cover
		for ( var i = 0; i < 128; i++ )
		{
			if ( Scene.NavMesh.GetRandomPoint( WorldPosition, range ) is not { } spot || spot.Distance( WorldPosition ) < ClawRange ) continue;
			var nearest = survivors.Select( p => p.WorldPosition.Distance( spot ) ).DefaultIfEmpty( float.MaxValue ).Min();
			if ( nearest <= bestDistance || survivors.Any( p => Sees( p.EyePosition, spot ) ) || PathLength( spot ) is not { } length || length > range ) continue;
			best = spot;
			bestDistance = nearest;
		}
		return best;
	}

	bool Sees( Vector3 eye, Vector3 spot ) => !Scene.Trace.Ray( eye, spot + Vector3.Up * 8 ).WithTag( "world" ).WithoutTags( "trigger" ).Run().Hit
		|| !Scene.Trace.Ray( eye, spot + Vector3.Up * 56 ).WithTag( "world" ).WithoutTags( "trigger" ).Run().Hit;

	/// <summary>How far it walks to the spot along the navmesh; null when it can't get there.</summary>
	float? PathLength( Vector3 spot )
	{
		var path = Scene.NavMesh.GetSimplePath( WorldPosition, spot );
		if ( path is not { Count: > 0 } || path[^1].Distance( spot ) > 16 ) return null;
		var length = 0f;
		for ( var i = 1; i < path.Count; i++ ) length += path[i - 1].Distance( path[i] );
		return length + WorldPosition.Distance( path[0] );
	}
}
