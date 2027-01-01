using Sandbox.Npcs.Layers;

namespace IdTech3.jedi;

public sealed partial class JediNpc
{
	private Vector3 searchHome, searchGoal;
	private bool searchInitialized, hasSearchGoal, directSearchGoal;
	private readonly Queue<Vector3> recentPatrolGoals = new();
	private float nextSearchGoal, searchGoalExpires, searchProgressAt;
	private Vector3 searchProgressPosition;
	private Vector3 navProgressPosition;
	private float navProgressAt;
	private bool navAttempted;

	private void SearchForEnemies( float dt )
	{
		if ( Movement is not NavigationLayer navigation )
			return;
		if ( !SearchAndDestroy )
		{
			hasSearchGoal = false;
			StopCombatMovement( navigation );
			return;
		}
		if ( !searchInitialized )
		{
			searchInitialized = true;
			searchHome = WorldPosition;
		}
		if ( hasSearchGoal && WorldPosition.Distance( searchProgressPosition ) > 8 )
		{
			searchProgressPosition = WorldPosition;
			searchProgressAt = clock;
		}
		if ( hasSearchGoal && clock - searchProgressAt > 1.5f )
		{
			hasSearchGoal = false;
			routePath.Clear();
			routeRepath = 0;
			nextSearchGoal = clock;
			navigation.Stop();
		}
		if ( hasSearchGoal && !ridePlatform.IsValid() && (WorldPosition.Distance( searchGoal ) < 24 || clock >= searchGoalExpires) )
		{
			hasSearchGoal = false;
			navigation.Stop();
		}
		if ( !hasSearchGoal && clock >= nextSearchGoal )
		{
			nextSearchGoal = clock + 1;
			directSearchGoal = false;
			// A bounded local search; perception still decides whether an opponent exists.
			if ( TryStartPlatformPatrol( out var originalGoal ) || ChooseOriginalSearchGoal( out originalGoal ) )
			{
				searchGoal = originalGoal;
				hasSearchGoal = true;
			}
			// Outside imported routes, keep open-area patrols on the same grounded
			// movement path that combat uses. The NavMesh can still route around obstacles.
			else if ( TryChooseLocalPatrolGoal( out var groundGoal, 64 ) )
			{
				searchGoal = groundGoal;
				hasSearchGoal = directSearchGoal = true;
			}
			else if ( CanUseNavMesh && navigation.ProjectPoint( WorldPosition ) != null &&
				Scene.NavMesh.GetRandomPoint( WorldPosition, 512 ) is { } navGoal &&
				navGoal.Distance( WorldPosition ) > 64 && navGoal.Distance( searchHome ) <= 1024 )
			{
				searchGoal = navGoal;
				hasSearchGoal = true;
			}
			else
			{
				recentPatrolGoals.Clear();
			}
			if ( hasSearchGoal )
			{
				searchGoalExpires = clock + 20;
				recentPatrolGoals.Enqueue( searchGoal );
				if ( recentPatrolGoals.Count > 4 )
					recentPatrolGoals.Dequeue();
				navAttempted = false;
				searchProgressAt = clock;
				searchProgressPosition = WorldPosition;
			}
		}
		if ( !hasSearchGoal )
		{
			StopCombatMovement( navigation );
			yaw += 45 * dt;
		}
		else
		{
			var start = WorldPosition;
			if ( !(ridePlatform.IsValid() && FollowPlatform( navigation, searchGoal, searchGoal, PatrolSpeed, dt )) &&
				(directSearchGoal || (!FollowOriginalRoute( navigation, searchGoal, PatrolSpeed, dt ) && !TryNavigate( navigation, searchGoal, 16, PatrolSpeed ))) )
			{
				navigation.Stop();
				var offset = (searchGoal - start).WithZ( 0 );
				float step = Math.Min( PatrolSpeed * dt, offset.Length );
				if ( step > .01f && TryGroundMove( offset.Normal, step, out var next ) )
				{
					ApplyGroundMove( navigation, next, offset.Normal * (step / dt) );
				}
				else if ( !WaitForDoor( navigation, offset.Normal ) )
				{
					hasSearchGoal = false;
					routePath.Clear();
					routeRepath = 0;
					nextSearchGoal = clock + .25f;
					StopCombatMovement( navigation );
				}
			}
			var walked = (WorldPosition - start).WithZ( 0 );
			var direction = walked.Length > .01f ? walked : navAttempted ? BotVelocity.WithZ( 0 ) : Vector3.Zero;
			if ( direction.Length > .01f )
			{
				float goalYaw = Rotation.LookAt( direction.Normal ).Angles().yaw;
				yaw = JediBotCombat.TurnAxis( yaw, goalYaw, ref yawSpeed, Profile.TurnSpeed, Profile.MaxTurn, dt );
			}
		}
		pitch = 0;
		AimPitch = 0;
		WorldRotation = Rotation.FromYaw( yaw );
		Animation?.ClearLookTarget();
	}

	private bool TryChooseLocalPatrolGoal( out Vector3 goal, float minimumDistance = 160 )
	{
		goal = default;
		float bestScore = 0;
		float angle = Game.Random.Float( 0, 360 );
		for ( int i = 0; i < 12; i++ )
		{
			var direction = Rotation.FromYaw( angle + i * 30 ).Forward;
			foreach ( float distance in new[] { 384f, 256f, 160f, 96f, 64f } )
			{
				if ( distance < minimumDistance )
					break;
				var point = WorldPosition + direction * distance;
				if ( point.Distance( searchHome ) > 1024 || recentPatrolGoals.Any( p => p.Distance( point ) < 120 ) )
					continue;
				float score = distance + 48 * direction.Dot( WorldRotation.Forward );
				if ( score <= bestScore || !TryProbeGroundPath( WorldPosition, direction, distance, out var grounded ) )
					continue;
				bestScore = score;
				goal = grounded;
				break;
			}
		}
		return bestScore > 0;
	}

	private bool CanUseNavMesh => Scene.NavMesh.IsEnabled && !Scene.NavMesh.IsGenerating &&
		GetComponent<NavMeshAgent>() is { Enabled: true };

	private bool TryNavigate( NavigationLayer navigation, Vector3 goal, float stop, float speed, GameObject target = null )
	{
		if ( !CanUseNavMesh )
		{
			navAttempted = false;
			return false;
		}
		if ( navigation.ProjectPoint( WorldPosition ) == null || navigation.ProjectPoint( goal ) is not { } projected )
		{
			navAttempted = false;
			return false;
		}
		if ( !navAttempted || WorldPosition.Distance( navProgressPosition ) > 4 )
		{
			navAttempted = true;
			navProgressPosition = WorldPosition;
			navProgressAt = clock;
		}
		// A projected point alone does not guarantee a usable route. Fall back when the agent makes no progress.
		if ( clock - navProgressAt > 1 )
			return false;
		navigation.MoveTo( projected, stop, speed, target );
		return true;
	}
	private void ApplyGroundMove( NavigationLayer navigation, Vector3 next, Vector3 velocity )
	{
		WorldPosition = next;
		if ( GetComponent<NavMeshAgent>() is { } agent )
			agent.SetAgentPosition( next );
		Animation?.SetMove( velocity );
	}
}
