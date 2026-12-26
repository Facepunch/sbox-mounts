using Sandbox.Npcs.Layers;

namespace Source1.L4d;

/// <summary>
/// A common infected's state, as the game's infected behaviours run it:
/// <list type="bullet">
/// <item>it starts calm, standing, sitting or lying in one of the model's neutral idles; a standing one now and then
/// shuffles a few steps with its neutral walk;</item>
/// <item>calm, it sees z_vision_range (500) ahead, a seated or lying one a z_attention_range_sitting_modifier (0.35) of
/// that, and hears running survivors within z_hear_runner_near_range (500); alerted, it sees z_vision_range_alert (1500);</item>
/// <item>on its first target it gets up with the matching ACT_TERROR_*_TO_STAND_ALERT clip and joins the chase;</item>
/// <item>set on fire it stands and runs with its _OnFire clips (the flames are the fire_burning_infected effect).</item>
/// </list>
/// Ranges are the cvar defaults read from the game's server.dll.
/// </summary>
[Title( "L4D Infected State" )]
[Category( "Left 4 Dead" )]
public sealed class InfectedState : CreatureBehaviour
{
	const float VisionRange = 500, AlertVisionRange = 1500, SittingAttention = 0.35f, HearRunnerRange = 500;
	const float WanderRadius = 120;

	enum Posture { Standing, Sitting, Lying }

	[Sync( SyncFlags.FromHost )] bool Alerted { get; set; }
	[Sync( SyncFlags.FromHost )] string Rising { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Burning { get; private set; }
	/// <summary>Standing at its target, it swings in its looping full-body attack instead of the moving one.</summary>
	[Sync( SyncFlags.FromHost )] string Brawling { get; set; }
	/// <summary>Shut out by a closed door, it pounds on it until it breaks or opens.</summary>
	[Sync( SyncFlags.FromHost )] string Pounding { get; set; }
	/// <summary>Going up a link, it hauls itself up with the climb clip nearest the ledge's height.</summary>
	[Sync( SyncFlags.FromHost )] string Climbing { get; set; }
	/// <summary>Its ACT_TERROR_CLIMB_*_FROM_STAND clips, one per ledge height in 12 unit steps.</summary>
	(int Height, string Clip)[] _climbs = [];
	TimeUntil _nextPound;
	PropDoor _door;
	TimeUntil _risen, _nextWander;
	string _calm, _rise, _calmWalk, _fireIdle, _fireRun, _brawl, _pound;
	/// <summary>The upper-body swings, played over whatever the legs are doing.</summary>
	string[] _swings = [];
	float _calmWalkSpeed;
	int Seed => GameObject.Id.GetHashCode() ^ 0x5EED;
	Posture CalmPosture => (Posture)new System.Random( Seed ).Next( 3 );

	/// <summary>Seated and still calm: a shove makes it use its seated stagger.</summary>
	public bool Seated => !Alerted && CalmPosture == Posture.Sitting;

	public override string Animation => Rising ?? Climbing ?? Pounding ?? Brawling;
	public override IEnumerable<(string Name, bool Loop)> AnimationChoices =>
		[(_calm, true), (_rise, false), (_calmWalk, true), (_fireIdle, true), (_fireRun, true), (_brawl, true), (_pound, true), .. _climbs.Select( x => (x.Clip, false) )];

	public override IEnumerable<string> GestureChoices => _swings;

	/// <summary>Host: a swing the creature has just started.</summary>
	public void Swing( string clip )
	{
		if ( _swings.Contains( clip ) ) PlayGesture( clip );
	}

	public override string TranslateActivity( string activity ) => activity switch
	{
		"ACT_IDLE" when Burning => _fireIdle,
		"ACT_RUN" or "ACT_WALK" when Burning => _fireRun,
		"ACT_IDLE" when !Alerted => _calm,
		"ACT_WALK" or "ACT_RUN" when !Alerted => _calmWalk,
		_ => null
	};

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		// Seeded by the network id, as the model's look is, so every peer picks the same pose
		var seed = Seed;
		(_calm, _rise) = CalmPosture switch
		{
			Posture.Sitting => (sequences.PickActivity( "ACT_TERROR_SIT_IDLE", seed ), sequences.FindActivity( "ACT_TERROR_SIT_TO_STAND_ALERT" )),
			Posture.Lying => (sequences.PickActivity( "ACT_TERROR_LIE_IDLE", seed ), sequences.PickActivity( "ACT_TERROR_LIE_TO_STAND_ALERT", seed )),
			_ => (sequences.FindActivity( "ACT_TERROR_IDLE_NEUTRAL" ), sequences.FindActivity( "ACT_TERROR_NEUTRAL_TO_ALERT" ))
		};
		if ( _calm is null ) _rise = null;
		// Not the slowest walks, which would be under the creature's moving threshold and slide in the idle
		var walks = sequences.WithActivity( "ACT_TERROR_WALK_NEUTRAL" ).Where( s => s.GroundSpeed > 12 && model.AnimationClips().ContainsKey( s.Name ) ).ToArray();
		_calmWalk = walks.Length > 0 ? ModelSequences.Pick( walks, new System.Random( seed ) ) : null;
		_calmWalkSpeed = sequences.Get( _calmWalk )?.GroundSpeed ?? 0;
		_fireIdle = sequences.FindActivity( "ACT_TERROR_STANDING_ON_FIRE" );
		_fireRun = sequences.PickActivity( "ACT_TERROR_RUN_ON_FIRE", seed );
		_brawl = sequences.PickActivity( "ACT_TERROR_ATTACK_CONTINUOUSLY", seed );
		_swings = [.. sequences.WithActivity( "ACT_TERROR_ATTACK" ).Where( s => !s.Delta && model.AnimationClips().ContainsKey( s.Name ) ).Select( s => s.Name )];
		_pound = sequences.FindActivity( "ACT_TERROR_ATTACK_DOOR_CONTINUOUSLY" );
		_climbs = [.. Enumerable.Range( 2, 13 ).Select( i => (i * 12, sequences.FindActivity( $"ACT_TERROR_CLIMB_{i * 12}_FROM_STAND" )) ).Where( x => x.Item2 is not null )];
		_nextWander = new System.Random( seed ).Next( 4, 12 );
	}

	/// <summary>Host: alerted by a hit it gets up as on sight; a shove's stagger already puts it on its feet.</summary>
	public void Alert( bool rise = true )
	{
		if ( Alerted ) return;
		Alerted = true;
		if ( !rise || _rise is null ) return;
		Rising = _rise;
		_risen = Duration( _rise, 1 );
	}

	/// <summary>Host: set on fire it burns, as the game's burning infected do, until it dies.</summary>
	public void Ignite()
	{
		Burning = true;
		Alert();
	}

	// Before the first scan as well as on every think, so a fresh spawn doesn't see with the layer's default range
	protected override void OnStart() => ApplySenses();

	void ApplySenses()
	{
		if ( Npc?.Senses is not { } senses ) return;
		senses.SightRange = Alerted ? AlertVisionRange : CalmPosture == Posture.Standing ? VisionRange : VisionRange * SittingAttention;
		senses.HearingRange = HearRunnerRange;
	}

	public override bool Think( GameObject target )
	{
		var npc = Npc;
		ApplySenses();

		if ( Rising is not null )
		{
			if ( _risen > 0 ) return true;
			Rising = null;
		}
		if ( Alerted )
		{
			Climbing = Climb();
			Brawling = Brawl( npc, target ) ? _brawl : null;
			// Standing at its target it keeps turning to it between swings, as the creature only faces it as one starts
			if ( Brawling is not null && (target.WorldPosition - WorldPosition).WithZ( 0 ) is { Length: > 1 } toTarget )
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( toTarget ), Time.Delta * 8 );
			Pounding = Pound( npc, target ) ? _pound : null;
			// L4D2's infected never head back to where they spawned: with no one left to chase they stand where they lost them
			if ( target.IsValid() ) return false;
			npc.Movement?.Stop();
			return true;
		}
		if ( target.IsValid() )
		{
			Alert();
			if ( Rising is null ) return false;
			npc.Movement?.Stop();
			return true;
		}

		// Calm: only a standing infected shuffles about, a few steps at its neutral walk's pace, then stands again
		if ( CalmPosture == Posture.Standing && _calmWalk is not null && _nextWander <= 0 && npc.Movement is { } movement )
		{
			_nextWander = Game.Random.Float( 6, 15 );
			var point = Scene.NavMesh?.GetClosestPoint( WorldPosition + Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( 40, WanderRadius ) );
			// No slower than 25: below that the agent creeps in fits and starts and the walk reads as a slide
			if ( point is { } goal ) movement.MoveTo( goal, 10, System.Math.Max( _calmWalkSpeed, 25 ), null );
		}
		return true;
	}

	/// <summary>Still and at arm's length from a target it is hitting: it stays in its standing attack until it has to move.</summary>
	bool Brawl( CreatureNpc npc, GameObject target )
	{
		if ( _brawl is null || Burning || !target.IsValid() ) return false;
		var speed = npc.Animation?.MoveVelocity.WithZ( 0 ).Length ?? 0;
		var distance = WorldPosition.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) );
		return Brawling is null
			? speed < 10 && distance <= npc.AttackRange
			: speed < 60 && distance <= npc.AttackRange + 16;
	}

	/// <summary>Host: the climb clip for the link it is going up, kept for the whole crossing; null off a link or on a low step.</summary>
	string Climb()
	{
		if ( _climbs.Length == 0 || GetComponent<NavigationLayer>()?.LinkTraversal is not { } link ) return null;
		var rise = link.End.z - link.Start.z;
		// Plays at the clip's own rate, not fitted to the crossing's time
		return Climbing ?? (rise > 18 ? _climbs.MinBy( x => System.MathF.Abs( x.Height - rise ) ).Clip : null);
	}

	/// <summary>Host: at a closed door in its way it beats on it, z_door_pound_damage (60) a blow every z_attack_interval (1 s).</summary>
	bool Pound( CreatureNpc npc, GameObject target )
	{
		// Held up, it looks for a door between it and its target; held on to between re-paths, which forget the door
		if ( !_door.IsValid() && target.IsValid() && (npc.Animation?.MoveVelocity.WithZ( 0 ).Length ?? 0) < 20 )
		{
			var waist = WorldPosition + Vector3.Up * 40;
			_door = Scene.Trace.Ray( waist, waist + (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal * 48 ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "npc", "player", "ragdoll", "trigger" ).Run().GameObject?.GetComponentInParent<PropDoor>();
		}
		var door = _door;
		if ( _pound is null || Burning || !door.IsValid() || door.State != PropDoor.DoorState.Closed
			|| door.Renderer.Model.PhysicsBounds.Transform( door.WorldTransform ).ClosestPoint( WorldPosition ).WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > 48 )
		{
			_door = null;
			return false;
		}
		npc.Movement?.Stop();
		WorldRotation = Rotation.LookAt( (door.WorldPosition - WorldPosition).WithZ( 0 ) ).Angles().WithPitch( 0 ).WithRoll( 0 );
		if ( _nextPound > 0 ) return true;
		_nextPound = 1;
		var at = door.WorldPosition.WithZ( WorldPosition.z + 48 );
		foreach ( var damageable in door.GetComponents<Component.IDamageable>() )
			damageable.OnDamage( new DamageInfo( 60, GameObject, null ) { Position = at, Origin = WorldPosition } );
		return true;
	}
}
