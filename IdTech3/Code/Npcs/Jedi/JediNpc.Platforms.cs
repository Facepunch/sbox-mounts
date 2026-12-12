using Sandbox.Npcs.Layers;

namespace IdTech3.jedi;

public sealed partial class JediNpc
{
	private Mover ridePlatform;
	private bool rideUp;
	private float platformDeadline;
	private float nextPlatformPatrol;
	private Vector3? platformApproach;

	private static bool IsNpcPlatform( Mover platform ) =>
		platform.Kind == MoverKind.Plat && platform.CarryAcademyNpcs && platform.PlatformTravel.z <= -36;

	private static (float Bottom, float Top) PlatformStops( Mover platform, BBox deck )
	{
		float travel = platform.PlatformTravel.z;
		float top = deck.Maxs.z - travel * platform.Progress;
		return (top + travel, top);
	}

	private void StartPlatformRide( Mover platform, bool up, Vector3? approach = null )
	{
		ridePlatform = platform;
		rideUp = up;
		platformApproach = approach;
		platformDeadline = clock + 2 * platform.Move.Length / Math.Max( platform.Speed, 1 ) + 8;
	}

	private bool TryStartPlatformPatrol( out Vector3 goal )
	{
		goal = default;
		if ( clock < nextPlatformPatrol ) return false;
		nextPlatformPatrol = clock + 8;

		foreach ( var platform in Scene.GetAllComponents<Mover>().Where( IsNpcPlatform ).OrderBy( p => (p.WorldPosition - WorldPosition).WithZ( 0 ).LengthSquared ) )
		{
			if ( platform.GetComponent<ModelRenderer>()?.Model is not { } model ) continue;
			var deck = model.Bounds.Transform( platform.WorldTransform );
			if ( (deck.ClosestPoint( WorldPosition ) - WorldPosition).WithZ( 0 ).Length > 384 ) continue;
			var (bottom, top) = PlatformStops( platform, deck );
			bool up = Math.Abs( WorldPosition.z - bottom ) <= 24;
			if ( !up && Math.Abs( WorldPosition.z - top ) > 24 ) continue;

			float height = up ? bottom : top;
			foreach ( var entry in PlatformLandings( deck, height ).OrderBy( p => p.DistanceSquared( WorldPosition ) ) )
			{
				if ( !CanWalkToRoutePoint( WorldPosition, entry ) ) continue;
				var exit = PlatformLandings( deck, up ? top : bottom )
					.Where( HasPlatformLandingFloor )
					.OrderBy( p => p.WithZ( 0 ).DistanceSquared( entry.WithZ( 0 ) ) )
					.Select( p => (Vector3?)p ).FirstOrDefault();
				if ( exit is not { } landing ) continue;

				StartPlatformRide( platform, up, entry );
				nextPlatformPatrol = platformDeadline + 8;
				goal = landing;
				SetOriginalRoute( [], goal );
				directSearchGoal = true;
				return true;
			}
		}

		return false;
	}

	private static Vector3[] PlatformLandings( BBox deck, float height ) =>
	[
		new( deck.Mins.x - 24, deck.Center.y, height ),
		new( deck.Maxs.x + 24, deck.Center.y, height ),
		new( deck.Center.x, deck.Mins.y - 24, height ),
		new( deck.Center.x, deck.Maxs.y + 24, height )
	];

	private bool HasPlatformLandingFloor( Vector3 point )
	{
		var floor = MovementTrace( Scene.Trace.Ray( point + Vector3.Up * 18, point - Vector3.Up * 24 ) ).Run();
		return floor.Hit && !floor.StartedSolid && floor.Normal.z >= .7f;
	}

	internal bool IsStandingOnPlatform( Mover platform )
	{
		if ( Health <= 0 || PhysicsCarrier.IsValid() || IsAirborne || !IsOnGround )
			return false;

		var floor = MovementTrace( Scene.Trace.Ray( WorldPosition + Vector3.Up * 2, WorldPosition - Vector3.Up * 6 ) ).Run();
		return floor.Hit && floor.GameObject?.GetComponentInParent<Mover>() == platform;
	}

	internal void MoveWithPlatform( Mover platform, Vector3 displacement )
	{
		if ( Movement is not NavigationLayer navigation )
			return;

		var sweep = MovementTrace( Scene.Trace.Box( MovementHull, WorldPosition + Vector3.Up, WorldPosition + Vector3.Up + displacement ) )
			.IgnoreGameObjectHierarchy( platform.GameObject ).Run();
		if ( !sweep.StartedSolid && !sweep.Hit )
			ApplyGroundMove( navigation, WorldPosition + displacement, Vector3.Zero );
	}

	private bool FollowPlatform( NavigationLayer navigation, Vector3 approach, Vector3 goal, float speed, float dt )
	{
		var platform = ridePlatform;
		if ( !platform.IsValid() )
		{
			var offset = (approach - WorldPosition).WithZ( 0 );
			var probe = WorldPosition + offset.Normal * Math.Min( 40, offset.Length );
			foreach ( var candidate in Scene.GetAllComponents<Mover>() )
			{
				if ( !IsNpcPlatform( candidate )
					|| candidate.GetComponent<ModelRenderer>()?.Model is not { } model )
					continue;

				var bounds = model.Bounds.Transform( candidate.WorldTransform );
				if ( (bounds.ClosestPoint( probe ) - probe).WithZ( 0 ).Length > 4 )
					continue;
				var (bottom, top) = PlatformStops( candidate, bounds );
				bool fromBottom = Math.Abs( WorldPosition.z - bottom ) <= 24;
				bool fromTop = Math.Abs( WorldPosition.z - top ) <= 24;
				if ( !fromBottom && !fromTop && Math.Abs( WorldPosition.z - bounds.Maxs.z ) <= 8 && IsStandingOnPlatform( candidate ) )
				{
					fromBottom = goal.z >= top - 48;
					fromTop = goal.z <= bottom + 48;
				}
				if ( (!fromBottom && !fromTop) || (fromBottom ? goal.z < top - 48 : goal.z > bottom + 48) )
					continue;

				StartPlatformRide( candidate, fromBottom );
				platform = candidate;
				break;
			}
		}

		if ( !platform.IsValid() || clock >= platformDeadline
			|| platform.GetComponent<ModelRenderer>()?.Model is not { } platformModel )
		{
			ridePlatform = null;
			return false;
		}

		bool boarded = IsStandingOnPlatform( platform );
		bool arrived = rideUp ? platform.Progress <= 0 : platform.Progress >= 1;
		if ( boarded && arrived )
		{
			ridePlatform = null;
			routePath.Clear();
			routeRepath = 0;
			return false;
		}

		StopCombatMovement( navigation );
		searchProgressAt = clock;
		searchGoalExpires = Math.Max( searchGoalExpires, clock + 1 );
		if ( boarded )
		{
			platformApproach = null;
			if ( rideUp )
				platform.Touched( GameObject );
			return true;
		}

		if ( platformApproach is { } entry )
		{
			var approachOffset = (entry - WorldPosition).WithZ( 0 );
			if ( approachOffset.Length > 8 )
			{
				float step = Math.Min( speed * dt, approachOffset.Length );
				if ( TryGroundMove( approachOffset.Normal, step, out var next ) )
					ApplyGroundMove( navigation, next, approachOffset.Normal * (step / dt) );
				else
				{
					ridePlatform = null;
					return false;
				}
				return true;
			}
			platformApproach = null;
		}

		var deck = platformModel.Bounds.Transform( platform.WorldTransform );
		if ( !rideUp && platform.Progress >= 1 && Math.Abs( deck.Maxs.z - WorldPosition.z ) > 18 )
			platform.Touched( GameObject );
		if ( Math.Abs( deck.Maxs.z - WorldPosition.z ) <= 18 )
		{
			var offset = (deck.Center - WorldPosition).WithZ( 0 );
			float step = Math.Min( speed * dt, offset.Length );
			if ( step > .01f && TryGroundMove( offset.Normal, step, out var next ) )
				ApplyGroundMove( navigation, next, offset.Normal * (step / dt) );
		}
		return true;
	}
}
