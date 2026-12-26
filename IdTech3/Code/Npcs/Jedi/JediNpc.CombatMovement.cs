using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace IdTech3.jedi;

public sealed partial class JediNpc
{
	private Vector3 lastKnownPosition;
	internal const float ThermalThrowDuration = 1.6f;
	private float thermalThrowUntil;
	private float nextStrafe, nextBackoff, backoffUntil, nextDefense, nextPower, chargeDuration;
	private int strafeSide = 1;
	private SaberThreat observedSaberThreat;
	private float saberThreatSince;
	private bool pressingSaberOpening;

	private enum SaberThreat { None, Windup, Active, Recovery }
	private bool defending, strongPower, chargingSecondary;
	private JediWeaponId chargingWeapon;
	[Sync( SyncFlags.FromHost )] internal bool Charging { get; private set; }
	public bool Defending => defending;

	private void AcquireEnemy( GameObject target )
	{
		if ( target == enemy )
			return;
		hasSearchGoal = false;
		navAttempted = false;
		enemy = target;
		acquired = clock;
		lastSeen = clock;
		lastKnownPoint = JediAimPoint( target );
		lastKnownPosition = target.WorldPosition;
		nextOffset = 0;
		Charging = false;
		chargeUntil = 0;
		backoffUntil = nextBackoff = nextDefense = nextStrafe = 0;
		observedSaberThreat = SaberThreat.None;
		saberThreatSince = clock;
		pressingSaberOpening = false;
		defending = false;
	}

	private JediWeapon EnemyJediWeapon => enemy?.GetComponent<JediNpc>()?.Weapon as JediWeapon
		?? enemy?.GetComponent<BaseInventoryComponent>()?.ActiveItem as JediWeapon;
	private JediWeaponId EnemyWeapon => EnemyJediWeapon?.WeaponId ?? JediWeaponId.Blaster;
	private void UpdateSaberTactics( float distance )
	{
		if ( Weapon is not JediSaberWeapon saber )
		{
			defending = false;
			return;
		}
		if ( clock >= nextStrafe )
		{
			strafeSide = -strafeSide;
			nextStrafe = clock + Game.Random.Float( .5f, 1.8f );
		}
		if ( clock >= nextPower )
		{
			strongPower = Game.Random.Int( 1, 10 ) <= 5;
			nextPower = clock + Game.Random.Float( 3, 15 );
		}
		float health = TargetHealth( enemy );
		if ( !saber.SwingBusy && !saber.IsRecovering )
			saber.Style = JediBotCombat.SaberStyle( health, Skill, strongPower );
		if ( distance > 128 )
		{
			defending = false;
			nextDefense = clock + Game.Random.Float( 1, 2 );
		}
		else if ( clock >= nextDefense )
		{
			defending = !defending;
			nextDefense = clock + Game.Random.Float( .5f, 2 );
		}
		if ( !IsDroid && ReactToSaberPhase( EnemyJediWeapon as JediSaberWeapon, distance ) )
			return;
		if ( !IsDroid && EnemyWeapon == JediWeaponId.Saber && distance < 80 && clock >= nextBackoff )
		{
			if ( Game.Random.Int( 1, 10 ) < 8 )
				backoffUntil = clock + Game.Random.Float( .3f, .7f );
			nextBackoff = clock + Game.Random.Float( .9f, 1.3f );
		}
	}
	private bool ReactToSaberPhase( JediSaberWeapon opponent, float distance )
	{
		pressingSaberOpening = false;
		var threat = SaberThreat.None;
		if ( opponent.IsValid() && distance < 80 && !IsAirborne && MathF.Abs( enemy.WorldPosition.z - WorldPosition.z ) <= 24 )
		{
			if ( opponent.IsRecovering || (opponent.SwingBusy && opponent.SwingAge >= opponent.SwingDuration) || opponent.SaberInFlight )
				threat = SaberThreat.Recovery;
			else if ( opponent.Attacking )
				threat = SaberThreat.Active;
			else if ( opponent.SwingBusy )
				threat = SaberThreat.Windup;
		}

		// Finishing the windup does not reset the bot's reaction delay for that strike.
		if ( threat != observedSaberThreat && !(observedSaberThreat == SaberThreat.Windup && threat == SaberThreat.Active) )
			saberThreatSince = clock;
		observedSaberThreat = threat;
		if ( threat == SaberThreat.None )
			return false;
		if ( clock - saberThreatSince < Profile.ReactionMilliseconds( Skill ) / 1000f )
			return true;

		if ( threat == SaberThreat.Recovery )
		{
			defending = false;
			pressingSaberOpening = true;
			backoffUntil = 0;
		}
		else
		{
			defending = true;
			if ( distance < 64 )
				backoffUntil = clock + .2f;
		}
		return true;
	}

	private void MoveForCombat( Vector3 point, float distance, bool visible, float dt )
	{
		if ( Movement is not NavigationLayer navigation )
			return;
		if ( visible )
			UpdateSaberTactics( distance );
		else
		{
			observedSaberThreat = SaberThreat.None;
			pressingSaberOpening = false;
		}
		if ( !SearchAndDestroy )
		{
			StopCombatMovement( navigation );
			return;
		}
		var id = Weapon is JediWeapon gun ? gun.WeaponId : JediWeaponId.Blaster;
		Vector3 goal = visible ? enemy.WorldPosition : lastKnownPosition;
		float stop = visible ? (IsDroid && InnateAttack == JediNpcAttack.Bolt ? 256 : 54) : 16;
		bool tactical = false;
		if ( visible && Weapon.IsValid() )
		{
			var toward = (goal - WorldPosition).WithZ( 0 ).Normal;
			if ( toward.IsNearlyZero() )
				toward = WorldRotation.Forward;
			if ( id == JediWeaponId.Saber )
			{
				float forward = clock < backoffUntil ? -1 : distance > 54 ? 1 : 0;
				var wish = toward * forward;
				if ( distance < 80 && !HasBipedDroidRig && !pressingSaberOpening )
					wish += Vector3.Cross( Vector3.Up, toward ) * strafeSide;
				if ( !wish.IsNearlyZero() )
				{
					goal = WorldPosition + wish.Normal * 64;
					stop = 0;
					tactical = true;
				}
				else
				{
					StopCombatMovement( navigation );
					return;
				}
			}
			else
			{
				float spacing = JediBotCombat.PreferredDistance( id );
				// JA escapes low health and retreats from opponents inside the weapon's range band.
				if ( !IsDroid && (distance < spacing || (Health < 40 && distance < 400)) )
				{
					goal = WorldPosition - toward * 128;
					stop = 0;
					tactical = true;
				}
				else if ( distance <= spacing + 32 )
				{
					if ( id != JediWeaponId.Thermal || (!Charging && clock >= thermalThrowUntil) )
					{
						StopCombatMovement( navigation );
						return;
					}
					if ( clock >= nextStrafe )
					{
						strafeSide = -strafeSide;
						nextStrafe = clock + Game.Random.Float( .6f, 1.2f );
					}
					goal = WorldPosition + Vector3.Cross( Vector3.Up, toward ) * (64 * strafeSide);
					stop = 0;
					tactical = true;
				}
				else
					stop = spacing;
			}
		}
		// A tactical goal is relative to the bot and moves every update. Follow the
		// ground directly here so the nav agent does not keep braking for a nearby goal.
		if ( tactical )
		{
			var offset = (goal - WorldPosition).WithZ( 0 );
			var wish = offset.Normal;
			float distanceThisTick = Math.Min( CombatSpeed * dt, offset.Length );
			navigation.Stop();
			navAttempted = false;
			if ( id == JediWeaponId.Saber && !HasBipedDroidRig )
			{
				if ( TrySaberCombatStep( wish, distanceThisTick, out var stepPosition ) )
					ApplyGroundMove( navigation, stepPosition, (stepPosition - WorldPosition).WithZ( 0 ) / dt );
				else
					Animation?.SetMove( Vector3.Zero );
			}
			else if ( TryGroundMove( wish, Math.Max( 16, distanceThisTick ), out _ ) &&
				TryGroundMove( wish, distanceThisTick, out var stepPosition ) )
				ApplyGroundMove( navigation, stepPosition, wish * (distanceThisTick / dt) );
			else
				Animation?.SetMove( Vector3.Zero );
			return;
		}
		if ( FollowOriginalRoute( navigation, goal, CombatSpeed, dt ) )
			return;
		var chaseOffset = (goal - WorldPosition).WithZ( 0 );
		float remaining = chaseOffset.Length - stop;
		if ( remaining <= 0 )
		{
			StopCombatMovement( navigation );
			return;
		}

		var direction = chaseOffset.Normal;
		float step = Math.Min( CombatSpeed * dt, remaining );
		// In open combat, keep the same grounded controller used for strafing.
		// Ask the navmesh for a detour only when the direct approach is blocked.
		if ( !OriginalNavigation().IsValid() && visible &&
			TryProbeGroundPath( WorldPosition, direction, Math.Min( 48, remaining ), out _ ) &&
			TryGroundMove( direction, step, out var direct ) )
		{
			navigation.Stop();
			navAttempted = false;
			ApplyGroundMove( navigation, direct, direction * (step / dt) );
			return;
		}
		if ( TryNavigate( navigation, goal, stop, CombatSpeed, visible ? enemy : null ) )
			return;
		navigation.Stop();
		if ( !TryGroundMove( direction, step, out var next ) )
		{
			if ( WaitForDoor( navigation, direction ) ) return;
			// BotTrace_Strafe: try the right, then left side of a blocked route.
			var right = Vector3.Cross( direction, Vector3.Up );
			if ( TryGroundMove( right, step, out next ) )
				direction = right;
			else if ( TryGroundMove( -right, step, out next ) )
				direction = -right;
			else
			{
				StopCombatMovement( navigation );
				return;
			}
		}
		ApplyGroundMove( navigation, next, direction * CombatSpeed );
	}
	private bool TrySaberCombatStep( Vector3 direction, float step, out Vector3 destination )
	{
		if ( IsSafeSaberStep( direction, step, out destination ) )
			return true;

		var toward = (enemy.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		var side = Vector3.Cross( Vector3.Up, toward ) * strafeSide;
		if ( !pressingSaberOpening && !side.IsNearlyZero() &&
			IsSafeSaberStep( -side, step, out destination ) )
		{
			strafeSide = -strafeSide;
			return true;
		}
		return false;
	}

	private bool IsSafeSaberStep( Vector3 direction, float step, out Vector3 destination )
	{
		destination = WorldPosition;
		const float maxDrop = 18;
		return TryProbeGroundPath( WorldPosition, direction, Math.Max( 32, step ), out var ground ) &&
			ground.z >= WorldPosition.z - maxDrop &&
			TryGroundMove( direction, step, out destination ) && destination.z >= WorldPosition.z - maxDrop;
	}

	private void FleeFromHit( NavigationLayer navigation, float dt )
	{
		navigation.Stop();
		var away = (WorldPosition - droidFleeFrom).WithZ( 0 ).Normal;
		if ( away.IsNearlyZero() )
			away = -WorldRotation.Forward;
		float distance = CombatSpeed * dt;
		var side = Vector3.Cross( Vector3.Up, away );
		foreach ( var direction in new[] { away, (away + side).Normal, (away - side).Normal } )
		{
			if ( !TryGroundMove( direction, Math.Max( distance, 16 ), out _ ) ||
				!TryGroundMove( direction, distance, out var next ) )
				continue;
			yaw = Rotation.LookAt( direction ).Angles().yaw;
			WorldRotation = Rotation.FromYaw( yaw );
			ApplyGroundMove( navigation, next, direction * CombatSpeed );
			return;
		}
		Animation?.SetMove( Vector3.Zero );
	}

	private void StopCombatMovement( NavigationLayer navigation )
	{
		navigation.Stop();
		Animation?.SetMove( Vector3.Zero );
	}
	private SceneTrace MovementTrace( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "jedi_projectile" );

	private void CorrectGroundPenetration()
	{
		if ( !IsOnGround || Movement is not NavigationLayer navigation )
			return;
		var overlap = MovementTrace( Scene.Trace.Box( MovementHull, WorldPosition, WorldPosition ) ).Run();
		if ( !overlap.StartedSolid )
			return;
		// Only resolve shallow floor penetration, never escape a wall or teleport out of a deep overlap.
		var floor = MovementTrace( Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition - Vector3.Up ) ).Run();
		float rise = floor.EndPosition.z - WorldPosition.z;
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .7f || IsActorSupport( floor.GameObject ) || rise < 0 || rise > 4 )
			return;
		var corrected = WorldPosition.WithZ( floor.EndPosition.z + .5f );
		var fit = MovementTrace( Scene.Trace.Box( MovementHull, corrected, corrected ) ).Run();
		if ( !fit.StartedSolid )
			ApplyGroundMove( navigation, corrected, Vector3.Zero );
	}
	private bool WaitForDoor( NavigationLayer navigation, Vector3 direction )
	{
		if ( direction.LengthSquared < .01f ) return false;
		var start = WorldPosition + Vector3.Up;
		var trace = MovementTrace( Scene.Trace.Box( MovementHull, start, start + direction * 24 ) ).Run();
		var door = trace.GameObject?.GetComponentInParent<Mover>();
		if ( !trace.Hit || !door.IsValid() || !door.OpenForAcademyNpc( this ) )
			return false;

		StopCombatMovement( navigation );
		searchProgressAt = clock;
		searchGoalExpires = Math.Max( searchGoalExpires, clock + 1 );
		return true;
	}

	private bool TryGroundMove( Vector3 direction, float distance, out Vector3 destination ) => TryGroundMoveFrom( WorldPosition, direction, distance, out destination );

	private bool TryGroundMoveFrom( Vector3 position, Vector3 direction, float distance, out Vector3 destination )
	{
		destination = position;
		const float stepHeight = 18;
		var start = position + Vector3.Up;
		var next = position + direction * distance;
		var sweep = MovementTrace( Scene.Trace.Box( MovementHull, start, next + Vector3.Up ) ).Run();
		if ( sweep.StartedSolid )
			return false;
		var landingStart = sweep.EndPosition;
		if ( sweep.Hit )
		{
			// A horizontal box cannot climb risers: sweep up, across, then down onto support.
			var lift = MovementTrace( Scene.Trace.Box( MovementHull, start, start + Vector3.Up * stepHeight ) ).Run();
			if ( lift.Hit || lift.StartedSolid || IsActorSupport( sweep.GameObject ) )
				return false;
			var across = MovementTrace( Scene.Trace.Box( MovementHull, lift.EndPosition, next + Vector3.Up * (stepHeight + 1) ) ).Run();
			if ( across.Hit || across.StartedSolid )
				return false;
			landingStart = across.EndPosition;
		}
		// The body may overhang a ledge while its center is already unsupported.
		var support = MovementTrace( Scene.Trace.Ray( landingStart, next - Vector3.Up * 36 ) ).Run();
		if ( !support.Hit || support.StartedSolid || support.Normal.z < .7f || IsActorSupport( support.GameObject ) )
			return false;
		var ground = MovementTrace( Scene.Trace.Box( MovementHull, landingStart, next - Vector3.Up * 36 ) ).Run();
		if ( !ground.Hit || ground.StartedSolid || ground.Normal.z < .7f || IsActorSupport( ground.GameObject ) || ground.EndPosition.z - position.z > stepHeight )
			return false;
		destination = ground.EndPosition + Vector3.Up * .1f;
		return true;
	}

	private static bool IsActorSupport( GameObject hit ) =>
		hit?.GetComponentInParent<BaseNpc>() is not null || hit?.GetComponentInParent<PlayerController>() is not null;
}
