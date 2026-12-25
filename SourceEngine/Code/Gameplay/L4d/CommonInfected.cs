using System;
using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>
/// A common infected: its bodygroups, skin, idle, run and swing are picked per spawn from the model's ACT_TERROR_*
/// variants, seeded by its network id so every peer picks the same without syncing them.
/// </summary>
[Title( "L4D Common Infected" )]
[Category( "Left 4 Dead" )]
public sealed class CommonInfected : CreatureNpc
{
	private protected override (string Idle, string Walk, string Run) LocomotionClips( ModelSequences sequences )
	{
		var seed = GameObject.Id.GetHashCode();
		var random = new System.Random( seed );
		var model = Renderer.Model;
		foreach ( var part in model.Parts.All )
			if ( part.Choices.Count > 1 ) Renderer.SetBodyGroup( part.Name, random.Next( part.Choices.Count ) );
		// Most skin families swap in the _wounded and _burning textures the game shows for damage and fire, not at spawn
		var skins = Enumerable.Range( 0, model.MaterialGroupCount )
			.Where( i => !model.GetMaterials( i ).Any( m => m?.Name is { } n && (n.Contains( "_wounded" ) || n.Contains( "_burning" )) ) ).ToArray();
		if ( skins.Length > 1 ) Renderer.MaterialGroup = model.GetMaterialGroupName( skins[random.Next( skins.Length )] );

		// Configure plays Attack when the model has no ACT_MELEE_ATTACK1, which no infected model has. Its swings only pose the
		// upper body, and played whole their legs fall to the bind pose, which lies flat: the creature gets a name with no
		// clip, so it only times the hit, and InfectedState swings over the run
		Attack = "ACT_TERROR_ATTACK";
		_swing = sequences.PickActivity( "ACT_TERROR_ATTACK", seed );
		// Its swing's AE_ATTACK_HIT is a named event, which MeleeHitEvent's numeric id can't name: time the hit from it instead
		if ( sequences.Get( _swing )?.Events.FirstOrDefault( e => e.Name == "AE_ATTACK_HIT" ) is { } hit && model.AnimationClips().TryGetValue( _swing, out var swing ) )
			AttackDelay = hit.Cycle * swing.Duration;
		// The idle also plays between swings: only the looping standing alerts, not the crouches and wanders of the neutral idles
		var idles = sequences.WithActivity( "ACT_TERROR_IDLE_ALERT" ).Where( s => s.Looping && !s.Delta && model.AnimationClips().ContainsKey( s.Name ) ).ToArray();
		var idle = idles.Length > 0 ? ModelSequences.Pick( idles, random ) : Idle;
		return (idle, sequences.FindActivity( "ACT_TERROR_WALK_INTENSE", Move ), sequences.PickActivity( "ACT_TERROR_RUN_INTENSE", seed ) ?? Move);
	}

	string _swing;

	// The horde runs head first along its path, not strafing at whoever it chases
	private protected override bool ChasesFacingTarget => false;

	/// <summary>An infected only ever turns in yaw: a tilt the chase or a crowd puts on its body would lay it on the ground.</summary>
	protected override void OnUpdate()
	{
		if ( Networking.IsHost && WorldRotation.Angles() is { } angles && (angles.pitch != 0 || angles.roll != 0) )
			WorldRotation = Rotation.FromYaw( angles.yaw );
		base.OnUpdate();
	}

	protected override void UpdateAttack( GameObject target, float distance, float meleeRange )
	{
		// The base turns to its target only as a swing starts: a marker turn left exactly in place means it didn't. Out of
		// reach it can't swing, and the marker's rotation writes would cancel the body's turn into its run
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
			GetComponent<InfectedState>()?.Swing( _swing );
	}

	GameObject _chased;

	/// <summary>
	/// A hostile heard nearby wakes it as one seen does, and once it is after someone it keeps chasing them out of sight,
	/// as the horde runs down survivors it cannot see.
	/// </summary>
	protected override GameObject SelectCombatTarget()
	{
		// Keep temporary lures out of chase memory, so they expire even out of sight.
		if ( Bile.CoatedTarget( this ) is { } coated ) return coated;
		if ( !NpcConVars.NoTarget && L4d2.BileLure.Target( this ) is { } lure ) return lure;
		var sensed = base.SelectCombatTarget() ?? HeardPlayer();
		if ( sensed.IsValid() ) return _chased = sensed;
		if ( _chased.IsValid() && Npcs.HealthOf( _chased ) is { Health: > 0 } && !(NpcConVars.NoTarget && Npcs.IsPlayer( _chased )) ) return _chased;
		return _chased = null;
	}

	/// <summary>The nearest hostile player in hearing range moving faster than a creep.</summary>
	GameObject HeardPlayer() => Senses is not { } senses || NpcConVars.NoTarget ? null : Scene.GetAllComponents<PlayerController>()
		.Where( p => p.Velocity.Length > senses.QuietSpeed && p.WorldPosition.Distance( WorldPosition ) < senses.HearingRange
			&& GetDisposition( p.GameObject ) == Disposition.Hostile && Npcs.HealthOf( p.GameObject ) is { Health: > 0 } )
		.OrderBy( p => p.WorldPosition.DistanceSquared( WorldPosition ) ).FirstOrDefault()?.GameObject;

	// The run and walk are 9-way grids around a standing centre cell, diagonals in the corners: move_x and move_y pick the
	// full-stride direction, move_y positive to the right as in Source
	private protected override void PlayLocomotion( AnimationPlayer player, SourceModelSequenceData sequence, string clip, Vector3 velocity, float rate )
	{
		PoseRunGrid( player, WorldRotation, velocity );
		base.PlayLocomotion( player, sequence, clip, velocity, rate );
	}

	/// <summary>Points an infected's 9-way run or walk grid (the special infected use the same) along its velocity.</summary>
	internal static void PoseRunGrid( AnimationPlayer player, Rotation rotation, Vector3 velocity )
	{
		var local = rotation.Inverse * velocity.WithZ( 0 );
		var edge = MathF.Max( MathF.Abs( local.x ), MathF.Abs( local.y ) );
		var stride = local.Length > GroundMoveThreshold ? 1 / edge : 0;
		player.SetPoseParameter( "move_x", local.x * stride );
		player.SetPoseParameter( "move_y", -local.y * stride );
	}

	// Flinch_01/02 are additive: they play over whatever the infected is doing, its only reaction to a shot it lives through
	private protected override bool IsFlinchGesture( string activity ) => activity == "ACT_TERROR_FLINCH";
	private protected override bool IsFullFlinch( string activity ) => activity?.StartsWith( "ACT_TERROR_SHOVED_", StringComparison.Ordinal ) == true;

	private protected override void ReactToHit( Component.IDamageable.DamageEvent damage )
	{
		GetComponent<InfectedState>()?.Alert();
		if ( NextFlinch > 0 ) return;
		var duration = PlayFlinchGesture( "ACT_TERROR_FLINCH" );
		if ( duration > 0 ) NextFlinch = duration;
	}

	/// <summary>A survivor's shove staggers the infected away from the shover instead of hurting it.</summary>
	protected override void OnDamaging( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaging( damage );
		var info = damage.DamageInfo;
		var state = GetComponent<InfectedState>();
		// Hurt, it goes after whoever hurt it, seen or not
		if ( info.Attacker is { } attacker && attacker.IsValid() && GetDisposition( attacker ) == Disposition.Hostile && Npcs.HealthOf( attacker ) is { Health: > 0 } )
			_chased = attacker;
		if ( (info.Tags.Contains( DamageTags.Burn ) || info.Tags.Contains( "fire" )) && state is { Burning: false } )
		{
			state.Ignite();
			// Burning goes on after the flames it walked through: the fire on its body keeps hurting it
			if ( info.Weapon.IsValid() || info.Attacker.IsValid() ) L4d2.IncendiaryFire.Ignite( GameObject, info.Attacker, info.Weapon );
		}

		// The shove's own hit: its weapon also fires bullets, which hurt as usual
		if ( !info.Tags.Contains( "club" ) || info.Weapon?.GetComponent<SurvivorShove>() is null ) return;

		damage.Cancelled = true;
		var seated = state?.Seated == true;
		state?.Alert( rise: false );
		var push = (WorldPosition - (info.Attacker?.WorldPosition ?? WorldPosition)).WithZ( 0 ).Normal;
		var away = WorldRotation.Inverse * push;
		var direction = MathF.Abs( away.x ) >= MathF.Abs( away.y ) ? away.x < 0 ? "BACKWARD" : "FORWARD" : away.y > 0 ? "LEFTWARD" : "RIGHTWARD";
		// A wall right behind where it is pushed: it slams into it
		var wall = Scene.Trace.Ray( WorldPosition + Vector3.Up * 40, WorldPosition + Vector3.Up * 40 + push * 48 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "ragdoll", "trigger" ).Run().Hit;
		_ = (seated && PlayFullFlinch( $"ACT_TERROR_SHOVED_{direction}_FROM_SIT", 0 ))
			|| (wall && PlayFullFlinch( $"ACT_TERROR_SHOVED_{direction}_INTO_WALL", 0 ))
			|| PlayFullFlinch( $"ACT_TERROR_SHOVED_{direction}", 0 );
	}
}
