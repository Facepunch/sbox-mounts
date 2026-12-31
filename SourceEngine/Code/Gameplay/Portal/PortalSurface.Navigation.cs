using System;
using Sandbox.Engine.Resources;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	// Navigation can permit a wide route while excluding a narrower pair.
	static readonly NavMeshLinkType[] WalkLinkTypes = new NavMeshLinkType[PortalSize.MaxScale];
	NavMeshLinkType WalkLinkType => WalkLinkTypes[Size.Scale - 1] ??= new();
	NavMeshLink _walkLink;
	TimeUntil _nextWalkCheck;
	const float WalkSkin = 0.125f;
	Vector3 WalkPoint => WorldPosition - Vector3.Up * Size.HalfHeight + WorldRotation.Forward * Size.HalfWidth;

	// Connect walkable floors at the feet of upright wall portals. The link
	// ends on the mesh, outside the inset that keeps agents away from walls.
	void UpdateWalkLink()
	{
		if ( !Networking.IsHost || !Scene.NavMesh.IsEnabled || Scene.NavMesh.IsGenerating
			|| GameObject.Id.CompareTo( Linked.GameObject.Id ) > 0 ) return;
		if ( !_nextWalkCheck ) return;
		_nextWalkCheck = 0.2f;
		if ( !WalkClear() || !Linked.WalkClear() )
		{
			if ( _walkLink.IsValid() ) _walkLink.Enabled = false;
			return;
		}

		if ( !_walkLink.IsValid() ) CreateWalkLink( WalkPoint, Linked.WalkPoint );
		_walkLink.Enabled = true;

		// Only walkers with a fitting hull can plan a route across the link.
		foreach ( var agent in Scene.GetAllComponents<NavMeshAgent>() )
		{
			if ( agent.IsProxy || agent.AllowAllLinkTypes || agent.AllowedLinkTypes is not { } types ) continue;
			if ( !FitsWalkLink( agent ) )
			{
				types.Remove( WalkLinkType );
				continue;
			}
			if ( types.Contains( WalkLinkType ) ) continue;
			if ( Owners.TryGetValue( agent.GameObject, out var owner )
				&& owner._owned.TryGetValue( agent.GameObject, out var traveller ) && traveller.WalkSpeed > 0 ) continue;
			if ( agent.GetComponent<BaseNpc>()?.Movement is not NavigationLayer walker
				|| walker.MovementMode != NavigationLayer.MovementModes.Physics ) continue;
			types.Add( WalkLinkType );
		}
	}

	bool FitsWalkLink( NavMeshAgent agent )
	{
		var scale = agent.WorldScale.Abs();
		return agent.Radius * MathF.Max( scale.x, scale.y ) <= Size.HalfWidth && agent.Height * scale.z <= Size.HalfHeight * 2;
	}

	void CreateWalkLink( Vector3 start, Vector3 end )
	{
		var go = new GameObject( GameObject, false, "Portal crossing" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var link = go.AddComponent<NavMeshLink>();
		link.Type = WalkLinkType;
		link.WorldStartPosition = start;
		link.WorldEndPosition = end;
		link.LinkEntered = StartWalk;
		link.Enabled = false;
		go.Enabled = true;
		_walkLink = link;
	}

	// A moving platform can arrive or leave after placement. Check the
	// landing both when advertising the route and when a walker crosses.
	bool WalkClear()
	{
		if ( WorldRotation.Up.z < 0.999f || MathF.Abs( WorldRotation.Forward.z ) > 0.001f ) return false;
		var point = WalkPoint;
		var floor = Scene.Trace.Ray( point + Vector3.Up, point - Vector3.Up ).WithTag( "world" )
			.WithoutTags( FrameTag, ShadowTag, "trigger" ).Run();
		if ( !floor.Hit || floor.Normal.z <= 0.99f ) return false;

		var mesh = Scene.NavMesh;
		var height = mesh.AgentHeight;
		var width = mesh.AgentRadius * 2;
		var start = WorldPosition + Vector3.Up * ((height - Size.HalfHeight * 2) * 0.5f + 0.5f);
		var forward = WorldRotation.Forward;
		var hit = Scene.Trace.Box( new Vector3( width, width, height ),
			start + forward * (width * 0.5f + 0.5f), start + forward * Size.HalfWidth )
			.IgnoreDynamic().WithoutTags( FrameTag, ShadowTag, "trigger", "water" ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	void RemoveWalkLink()
	{
		if ( _walkLink.IsValid() )
		{
			_walkLink.Enabled = false;
			_walkLink.GameObject.Destroy();
			if ( !Scene.GetAllComponents<NavMeshLink>().Any( link => link != _walkLink && link.Type == WalkLinkType ) )
				foreach ( var agent in Scene.GetAllComponents<NavMeshAgent>() )
					agent.AllowedLinkTypes?.Remove( WalkLinkType );
		}
		_walkLink = null;
		_nextWalkCheck = 0;
		foreach ( var traveller in _owned.Values ) traveller.WalkSpeed = 0;
	}

	void StartWalk( NavMeshAgent agent )
	{
		if ( !IsLinked || agent.CurrentLinkTraversal is not { } link ) return;
		var entry = link.LinkEnterPosition.DistanceSquared( WorldPosition ) < link.LinkEnterPosition.DistanceSquared( Linked.WorldPosition )
			? this : Linked;
		var actor = agent.GetComponent<BaseNpc>();
		if ( !actor.IsValid() || actor.Movement is not NavigationLayer movement || !movement.MoveTarget.HasValue
			|| !entry._owned.TryGetValue( agent.GameObject, out var traveller ) || !traveller.Body.IsValid()
			|| movement.MovementMode != NavigationLayer.MovementModes.Physics || !FitsWalkLink( agent ) || agent.MaxSpeed <= 0 )
		{
			agent.CompleteLinkTraversal();
			agent.Stop();
			return;
		}

		// The default link mover interpolates between endpoints. Give the actual
		// hull to physics so contacts, the rim and moving exit doors still apply.
		// Don't re-enter the link each time the walker finds the ground.
		agent.AllowedLinkTypes?.Remove( WalkLinkType );
		traveller.WalkSpeed = agent.MaxSpeed;
		traveller.WalkTimeout = 2 * Size.HalfWidth / MathF.Max( agent.MaxSpeed, 1 ) + 0.5f;
		actor.Launch( entry.WalkVelocity( traveller ) );
	}

	Vector3 WalkVelocity( Traveller traveller )
	{
		// Align before reaching the rim. A wide hull can have less than
		// two units to spare, even with a perfectly connected navmesh.
		var speed = traveller.WalkSpeed;
		if ( traveller.Emerging ) return WorldRotation.Forward * speed;
		var left = WorldRotation.Left;
		var distance = left.Dot( WorldPosition - traveller.Root.WorldPosition );
		var normal = WorldRotation.Forward;
		var along = normal.Dot( traveller.Root.WorldPosition - WorldPosition );
		var depth = MathF.Max( along - Size.HalfWidth, speed * Time.Delta );
		return (left * distance - normal * depth).Normal * speed;
	}

	void WalkThrough()
	{
		foreach ( var traveller in _owned.Values )
		{
			if ( traveller.WalkSpeed <= 0 ) continue;
			var body = traveller.Body;
			if ( !body.IsValid() || !body.MotionEnabled || body.GetComponent<BaseNpc>() is not { } npc
				|| npc.PhysicsCarrier.IsValid() || traveller.WalkTimeout || body.PhysicsBody is not { IsValid: true } physics
				|| (traveller.Emerging ? WorldRotation.Forward.Dot( body.WorldPosition - WorldPosition ) >= Size.HalfWidth
					: npc.Movement?.MoveTarget is null) )
			{
				traveller.WalkSpeed = 0;
				continue;
			}

			// The crowd may already be steering toward the next waypoint.
			// Turn the hull along its actual path until it clears the rim.
			var forward = WorldRotation.Forward * (traveller.Emerging ? 1 : -1);
			var distance = WorldRotation.Forward.Dot( physics.Position - WorldPosition );
			var step = traveller.WalkSpeed * Time.Delta;
			var turn = step / MathF.Max( MathF.Max( step, 0.001f ), distance - Size.HalfWidth );
			physics.Rotation = Rotation.Slerp( physics.Rotation, Rotation.LookAt( forward ), turn );
			// A platform can leave between the route check and the first step.
			// Stop driving the walker before its hull is inside the opening.
			if ( !traveller.Emerging && !Linked.WalkClear() )
			{
				StopInward( body, WorldRotation.Forward );
				traveller.WalkSpeed = 0;
				continue;
			}

			// The crowd's step solver isn't steering during a link. A slow
			// walker pressed against a floor seam may need to step up by the
			// same unit of clearance allowed by the landing check.
			var vertical = body.Velocity.z;
			var rise = WalkPoint.z + 1 - physics.Position.z;
			if ( npc.IsOnGround && rise > 0 && rise <= 2 && body.Velocity.Dot( forward ) < traveller.WalkSpeed * 0.25f )
				vertical = MathF.Max( vertical, MathF.Sqrt( 2 * rise * Scene.PhysicsWorld.Gravity.Length * body.GravityScale ) );
			body.Velocity = WalkVelocity( traveller ).WithZ( vertical );
		}
	}
}
