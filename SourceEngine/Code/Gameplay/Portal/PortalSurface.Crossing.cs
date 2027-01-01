using System;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	[ConVar( "portal_funnel", ConVarFlags.Saved, Help = "Guide a falling player looking down into a floor portal." )]
	public static bool FunnelEnabled { get; set; } = true;

	void Funnel( PlayerController player )
	{
		if ( !FunnelEnabled || WorldRotation.Forward.z < 0.8f || !player.IsAirborne || player.IsSwimming || player.IsClimbing ) return;
		var velocity = player.Body.Velocity;
		if ( velocity.z > -165 || player.EyeAngles.ToRotation().Forward.z > -0.1f ) return;
		var wish = player.WishVelocity;
		if ( MathF.Abs( wish.x ) > 64 || MathF.Abs( wish.y ) > 64 ) return;

		var delta = WorldPosition - player.WorldPosition;
		if ( delta.z < -512 || delta.z > 0 ) return;
		var right = WorldRotation.Right.WithZ( 0 ).Normal;
		var up = WorldRotation.Up.WithZ( 0 ).Normal;
		if ( MathF.Abs( delta.Dot( right ) ) > Size.HalfWidth * 1.5f || MathF.Abs( delta.Dot( up ) ) > Size.HalfHeight * 1.5f ) return;
		if ( Scene.Trace.Ray( player.WorldPosition, WorldPosition + WorldRotation.Forward ).WithAnyTags( "world", "playerclip" ).Run().Hit ) return;

		// Portal applies this correction to air acceleration. Limit it per physics
		// step and leave the vertical speed (and therefore the fling) untouched.
		var change = (delta * 6 - velocity).WithZ( 0 );
		// A fast fall can skip the final eight units in a single physics step.
		// Brake before the feet cross the plane so a vertical fling stays centred.
		var entering = delta.z > -8 || velocity.z * Time.Delta <= delta.z;
		player.Body.Velocity = entering ? Vector3.Up * velocity.z : velocity + change.ClampLength( 600 * Time.Delta );
	}

	(Vector3 Center, BBox Hull) PlayerExitHull( PlayerController player, Vector3 center )
	{
		var hull = player.BodyBox();
		if ( ForcesDuck( WorldRotation.Forward, Linked.WorldRotation.Forward ) && !player.IsDucking )
		{
			center -= Vector3.Up * MathF.Sign( WorldRotation.Forward.z ) * ((player.CurrentHeight - player.DuckedHeight) * 0.5f);
			hull = player.BodyBox( heightScale: player.DuckedHeight / player.CurrentHeight );
		}
		return (ThroughPoint( center ), hull);
	}

	// A change of up axis can put the upright hull somewhere its incoming
	// shape never swept. Test the entire emerging hull against the real map.
	bool HasPlayerExit( PlayerController player, Vector3 center )
	{
		var normal = Linked.WorldRotation.Forward;
		var (end, hull) = PlayerExitHull( player, center );
		var size = hull.Size;
		var distance = normal.Dot( end - Linked.WorldPosition );
		var clear = normal.Abs().Dot( size ) * 0.5f + 0.125f;
		var start = end + normal * (clear - distance);
		// A frozen prop has no world tag but can still pin the player inside
		// the backing wall. Leave movable props to the contact solver.
		var trace = Scene.Trace.Box( size - 0.25f, start, distance > clear ? end : start )
			.IgnoreGameObjectHierarchy( player.GameObject ).IgnoreDynamic().WithCollisionRules( "player" )
			.WithoutTags( FrameTag, ShadowTag, "trigger", "water" ).Run();
		return !trace.StartedSolid && !trace.Hit;
	}

	// A walking hull turns upright at the exit and can overlap geometry that
	// its incoming pose missed. Sweep the exit pose through this portal's
	// copy of the far side, including any doors that moved during the step.
	bool HasBodyExit( Traveller traveller, Transform target, Vector3 center, bool upright )
	{
		var changedUp = upright && ThroughRotation.Up.z < 0.999f;
		if ( !changedUp && _remoteClones.Count == 0 ) return true;

		var end = Linked.Through( target );
		var start = end.WithPosition( end.Position + (traveller.PreviousCenter - center) );
		// Walking hulls rest in contact with the floor. Leave the same skin
		// as the player trace so a level moving platform doesn't count as
		// a closed door. Still sweep the whole hull against its obstacles.
		var skin = traveller.WalkSpeed > 0 && !changedUp ? Vector3.Up * WalkSkin : Vector3.Zero;
		start.Position += skin;
		var sweep = Scene.Trace.Body( traveller.Body.PhysicsBody, start, end.Position + skin ).WithTag( _layer.Frame );

		// Physics already resolved contacts with the cut floor and walls unless
		// the hull turned upright. Only the keyframed obstacles need rechecking.
		if ( !changedUp ) sweep = sweep.IgnoreStatic();
		var hit = sweep.Run();
		return !hit.StartedSolid && !hit.Hit;
	}

	// Bodies on opposite sides are in different parts of the map. Check their
	// relative sweep in one room, once both portals have admitted this step's
	// travellers. Solve only the normal speed that would cause penetration.
	void ResolveContacts()
	{
		if ( !IsLinked || _owned.Count == 0 ) return;
		WalkThrough();
		if ( Linked._owned.Count > 0 && GameObject.Id.CompareTo( Linked.GameObject.Id ) < 0 )
			Linked.CheckApproaches( this, Through( global::Transform.Zero ) );

		// One body can emerge a step before the other would enter. Keep the
		// relative sweep until they are both clear of the opening.
		if ( _owned.Count > 1 ) CheckApproaches( this, global::Transform.Zero );
	}

	void CheckApproaches( PortalSurface source, Transform mapping )
	{
		foreach ( var local in source._owned.Values )
		{
			if ( source == this && !local.Emerging ) continue;
			foreach ( var (a, _, _) in local.Shadows )
			{
				if ( !a.IsValid() || !a.MotionEnabled || a.PhysicsBody is not { IsValid: true } body ) continue;
				var pose = mapping.ToWorld( body.Transform );
				var bounds = body.GetBounds().Transform( mapping );
				foreach ( var remote in _owned.Values )
				{
					if ( source == this && remote.Emerging ) continue;
					foreach ( var (b, _, _) in remote.Shadows )
						ResolveContact( a, b, mapping, pose, bounds );
				}
			}
		}
	}

	void ResolveContact( Rigidbody a, Rigidbody b, Transform mapping, Transform pose, BBox bounds )
	{
		if ( !b.IsValid() || !b.MotionEnabled || b.PhysicsBody is not { IsValid: true } other ) return;
		var relative = mapping.Rotation * a.Velocity - b.Velocity;
		var step = relative * Time.Delta;
		if ( step.IsNearZeroLength || !bounds.AddBBox( bounds.Translate( step ) ).Overlaps( other.GetBounds() ) ) return;

		var hit = Scene.Trace.Body( a.PhysicsBody, pose, pose.Position + step )
			.IgnoreGameObject( a.GameObject ).WithTag( _layer.Traveller ).Run();
		if ( !hit.Hit || hit.Body != other ) return;
		// An initial overlap can report the inverse sweep direction even
		// when the bodies are separating. Don't pull them back together.
		var normal = hit.StartedSolid ? (mapping.PointToWorld( a.PhysicsBody.MassCenter ) - other.MassCenter).Normal : hit.Normal;
		var closing = -relative.Dot( normal );
		if ( closing <= 0 ) return;
		// Let the bodies reach contact, sharing the remaining normal impulse by mass.
		var change = normal * (closing * (1 - hit.Fraction));
		var share = b.Mass / (a.Mass + b.Mass);
		a.Velocity += mapping.Rotation.Inverse * change * share;
		b.Velocity -= change * (1 - share);
	}

	// Project the collision shapes directly onto the opening. Rotating a
	// world AABB into an angled wall can put a clear prop through that wall.
	BBox ReleaseBounds( Traveller t, BBox bounds )
	{
		var fallback = bounds.Transform( Aperture.ToLocal( global::Transform.Zero ) );
		if ( t.Player.IsValid() ) return fallback;

		// Aligned bounds already include the physics world's contact margin.
		if ( Cardinal( WorldRotation.Forward ) && Cardinal( WorldRotation.Up ) ) return fallback;

		static bool Cardinal( Vector3 axis ) => axis.Abs().Dot( Vector3.One ) < 1.00001f;

		if ( t.Group is null ) return ProjectBody( t.Body.PhysicsBody ) ?? fallback;

		// Combine the parts after projection. The corners of their combined
		// world box can extend well beyond every bone or welded prop.
		BBox? group = null;
		foreach ( var part in t.Group.Bodies )
		{
			if ( ProjectBody( part.PhysicsBody ) is not { } box ) return fallback;
			group = group?.AddBBox( box ) ?? box;
		}
		return group ?? fallback;
	}

	BBox? ProjectBody( PhysicsBody body )
	{
		if ( !body.IsValid() ) return null;
		var pose = Aperture.ToLocal( body.Transform );
		BBox? hull = null;
		foreach ( var shape in body.Shapes )
		{
			if ( shape.IsTrigger || !shape.EnableSolidCollisions ) continue;
			if ( shape.IsSphereShape )
			{
				var sphere = shape.Sphere;
				Include( sphere.Center, sphere.Radius );
			}
			else if ( shape.IsCapsuleShape )
			{
				var capsule = shape.Capsule;
				Include( capsule.CenterA, capsule.Radius );
				Include( capsule.CenterB, capsule.Radius );
			}
			else if ( shape.IsHullShape )
			{
				shape.Triangulate( out var points, out _ );
				foreach ( var point in points ) Include( point, 0 );
			}
			else return null;
		}
		return hull;

		void Include( Vector3 point, float radius )
		{
			var center = pose.PointToWorld( point );
			var box = new BBox( center - Vector3.One * radius, center + Vector3.One * radius );
			hull = hull?.AddBBox( box ) ?? box;
		}
	}

	// A closing door can trap a traveller between the door and the restored
	// wall. Prefer the original side, then a clear exit through the opening.
	bool FinishOnClose( Traveller t )
	{
		if ( !Linked.IsValid() || !t.Root.IsValid() ) return false;
		var player = t.Player;
		if ( !player.IsValid() && !t.CanMove() ) return false;

		var bounds = Bounds( t.Body, player, t.Group );
		var local = ReleaseBounds( t, bounds );
		if ( local.Mins.x >= 0 || local.Maxs.x <= 0 ) return false;
		var normal = WorldRotation.Forward;
		var push = normal * EjectionDepth( local );
		var near = bounds.Translate( push );
		var obstruction = Trace( near, Vector3.Zero, true );
		if ( !player.IsValid() && (obstruction.StartedSolid || obstruction.Hit) )
			obstruction = TraceBodies( push, exiting: false );
		if ( !obstruction.StartedSolid && !obstruction.Hit ) return false;

		var exitSlide = Vector3.Zero;
		var exitOffset = Vector3.Zero;
		var fits = local.Mins.y >= -HoleHalfWidth && local.Maxs.y <= HoleHalfWidth
			&& local.Mins.z >= -HoleHalfHeight && local.Maxs.z <= HoleHalfHeight;
		if ( fits )
		{
			var far = ExitBounds( t, bounds );
			var forward = Linked.WorldRotation.Forward;
			var depth = forward.Abs().Dot( far.Size ) * 0.5f;
			var offset = forward * (depth + 0.25f - forward.Dot( far.Center - Linked.WorldPosition ));
			SceneTraceResult hit;
			if ( !player.IsValid() && (t.Group is not null || !t.Root.GetComponent<NavMeshAgent>( true ).IsValid()) )
			{
				offset = forward * (local.Maxs.x + 0.25f - SurfaceOffset);
				hit = TraceBodies( offset, exiting: true );
			}
			else hit = Trace( far.Translate( offset ), Vector3.Zero );
			if ( !hit.StartedSolid && !hit.Hit )
			{
				Teleport( t, t.Group is not null ? t.Group.MassCenter : bounds.Center, offset );
				return true;
			}

			exitOffset = offset;
			if ( player.IsValid() ) exitSlide = FindSlide( Linked, hit, far, far.Translate( offset ) );
		}

		// A partially closed door can still leave enough room to crouch.
		// Test both destinations before committing the change in posture.
		if ( player.IsValid() && !player.IsDucking && player.DuckedHeight < player.CurrentHeight )
		{
			var duck = player.BodyBox( heightScale: player.DuckedHeight / player.CurrentHeight ).Translate( player.WorldPosition );
			if ( CanCrouch( this, duck, out var step ) )
			{
				player.UpdateDucking( true );
				player.WorldPosition = duck.Center - player.BodyBox().Center + step;
				player.Transform.ClearInterpolation();
				StopInward( player.Body, normal );
				Release( t.Root );
				return true;
			}
			if ( fits && CanCrouch( Linked, duck.Translate( ThroughPoint( duck.Center ) - duck.Center ), out step ) )
			{
				player.UpdateDucking( true );
				Teleport( t, duck.Center, step );
				return true;
			}
		}

		// Prefer the entry side when the two clear paths are equally short.
		var slide = FindSlide( this, obstruction, bounds, near );
		if ( slide != Vector3.Zero && (exitSlide == Vector3.Zero || slide.LengthSquared <= exitSlide.LengthSquared) )
		{
			Eject( t, slide );
			Release( t.Root );
			return true;
		}
		if ( exitSlide != Vector3.Zero )
		{
			Teleport( t, bounds.Center, exitOffset + exitSlide );
			return true;
		}

		// The centre may have just crossed. Undo that transfer through the
		// same pair so the player's view, controls and carried object follow.
		if ( !player.IsValid() || t.Approach?.Surface != Linked ) return false;
		if ( !Linked.FindApproach( t, out var feet ) ) return false;
		var center = Bounds( null, player ).Center;
		var (arrival, hull) = PlayerExitHull( player, center );
		Teleport( t, center, feet + hull.Center - arrival );
		StopInward( player.Body, Linked.WorldRotation.Forward );
		return true;

		bool CanCrouch( PortalSurface side, BBox box, out Vector3 step )
		{
			var direction = side.WorldRotation.Forward;
			var distance = direction.Dot( box.Center - side.WorldPosition );
			var depth = direction.Abs().Dot( box.Size ) * 0.5f;
			step = direction * MathF.Max( 0, depth + 0.25f - distance );
			var hit = Trace( box.Translate( step ), Vector3.Zero );
			return !hit.StartedSolid && !hit.Hit;
		}

		Vector3 FindSlide( PortalSurface side, SceneTraceResult hit, BBox initial, BBox released )
		{
			if ( hit.Body is not { IsValid: true } door ) return Vector3.Zero;
			var blocker = door.GetBounds();
			var exposed = new BBox( Vector3.Max( initial.Mins, released.Mins ), Vector3.Min( initial.Maxs, released.Maxs ) );
			if ( exposed.Size.x <= 0.25f || exposed.Size.y <= 0.25f || exposed.Size.z <= 0.25f ) return Vector3.Zero;
			var best = Vector3.Zero;
			var limit = player.IsValid() ? side.ApproachBox.Size : side.TouchBox.Size;
			TryEdge( side.WorldRotation.Right, limit.y );
			TryEdge( -side.WorldRotation.Right, limit.y );
			TryEdge( side.WorldRotation.Up, limit.z );
			TryEdge( -side.WorldRotation.Up, limit.z );
			return best;

			void TryEdge( Vector3 tangent, float limit )
			{
				var distance = tangent.Dot( blocker.Center - released.Center ) + tangent.Abs().Dot( blocker.Size + released.Size ) * 0.5f + 0.25f;
				if ( distance <= 0 || distance > limit || (best != Vector3.Zero && distance >= best.Length) ) return;
				var shift = tangent * distance;
				// Sweep the portion already in this room along the wall. A clear
				// endpoint alone must not let the player skip a side wall.
				var path = Trace( exposed, shift );
				if ( path.StartedSolid || path.Hit ) return;
				var end = Trace( released.Translate( shift ), Vector3.Zero );
				if ( end.StartedSolid || end.Hit ) return;
				best = shift;
			}
		}

		SceneTraceResult TraceBodies( Vector3 shift, bool exiting )
		{
			if ( t.Group is null ) return Test( t.Body.PhysicsBody );
			foreach ( var part in t.Group.Bodies )
			{
				var hit = Test( part.PhysicsBody );
				if ( hit.StartedSolid || hit.Hit ) return hit;
			}
			return default;

			SceneTraceResult Test( PhysicsBody body )
			{
				var pose = exiting ? Through( body.Transform ) : body.Transform;
				pose.Position += shift;
				var trace = Scene.Trace.Body( body, pose, pose.Position ).WithoutTags( FrameTag, ShadowTag, "trigger", "water" );
				if ( !exiting ) trace = trace.IgnoreDynamic();
				if ( t.Group is null ) trace = trace.IgnoreGameObjectHierarchy( t.Root );
				else foreach ( var root in t.Group.Roots ) trace = trace.IgnoreGameObjectHierarchy( root );
				return trace.Run();
			}
		}

		SceneTraceResult Trace( BBox box, Vector3 movement, bool ignoreDynamic = false )
			=> TraceRelease( t, box, movement, ignoreDynamic );
	}

	SceneTraceResult TraceRelease( Traveller t, BBox box, Vector3 movement, bool ignoreDynamic = false, float inset = 0.125f )
	{
		var trace = Scene.Trace.Box( box.Size - 2 * inset, box.Center, box.Center + movement )
			.IgnoreGameObjectHierarchy( t.Root ).WithoutTags( FrameTag, ShadowTag, "trigger", "water" );
		if ( ignoreDynamic ) trace = trace.IgnoreDynamic();
		if ( t.Player.IsValid() ) trace = trace.WithCollisionRules( "player" );
		return trace.Run();
	}

	BBox ExitBounds( Traveller t, BBox bounds )
	{
		if ( t.Player.IsValid() )
		{
			var (center, hull) = PlayerExitHull( t.Player, bounds.Center );
			return hull.Translate( center - hull.Center );
		}
		if ( t.Group is null && t.Root.GetComponent<NavMeshAgent>( true ).IsValid() )
			return bounds.Translate( WalkerArrival( bounds.Center, bounds.Size.z ) - bounds.Center );
		return bounds.Transform( Through( global::Transform.Zero ) );
	}

	bool FindApproach( Traveller t, out Vector3 feet )
	{
		feet = default;
		// Re-shooting the other portal keeps this traveller but changes
		// where the link leads. Never return to a previous placement.
		if ( t.Approach is not { } path || path.Surface != this || path.Pose != WorldTransform ) return false;
		var player = t.Player;
		if ( Search( player.BodyBox(), out feet ) ) return true;
		if ( player.IsDucking || player.DuckedHeight >= player.CurrentHeight ) return false;
		var duck = player.BodyBox( heightScale: player.DuckedHeight / player.CurrentHeight );
		if ( !Search( duck, out feet ) ) return false;
		player.UpdateDucking( true );
		return true;

		bool Search( BBox hull, out Vector3 position )
		{
			position = path.Last;
			if ( Clear( hull.Translate( position ) ) ) return true;
			for ( int i = path.Steps.Count - 1; i >= 0; --i )
			{
				position = path.Steps[i];
				if ( position != path.Last && Clear( hull.Translate( position ) ) ) return true;
			}
			return false;
		}

		bool Clear( BBox box )
		{
			// A saved position can now be right on a moving door's edge.
			// Test the full hull before placing the player there.
			var hit = TraceRelease( t, box, Vector3.Zero, inset: 0 );
			return !hit.StartedSolid && !hit.Hit;
		}
	}

	static float EjectionDepth( BBox local ) => 0.25f - SurfaceOffset - local.Mins.x;

	// When the link closes, the original wall will be solid again this tick.
	// Put intersecting hulls fully back on the side they were travelling from.
	void Eject( Traveller t, Vector3 slide = default )
	{
		// A prop or one of its bones can be pinned between physics ticks and
		// the portal closing. Respect that constraint even on immediate removal.
		if ( !t.Player.IsValid() && !t.CanMove() ) return;
		var bounds = Bounds( t.Body, t.Player, t.Group );
		var normal = WorldRotation.Forward;
		var local = ReleaseBounds( t, bounds );
		if ( local.Mins.x > -SurfaceOffset ) return;
		var offset = normal * EjectionDepth( local ) + slide;
		var body = t.Body;
		if ( t.Player.IsValid() )
		{
			body = t.Player.Body;
			if ( slide == Vector3.Zero && t.Approach?.Surface == this )
			{
				var hit = TraceRelease( t, bounds.Translate( offset ), Vector3.Zero, ignoreDynamic: true );
				if ( (hit.StartedSolid || hit.Hit) && FindApproach( t, out var feet ) )
					offset = feet - t.Player.WorldPosition;
			}
		}
		if ( t.Group is not null )
		{
			MoveGroup( t.Group, t.Root.WorldTransform.WithPosition( t.Root.WorldPosition + offset ), Rotation.Identity );
			foreach ( var part in t.Group.Bodies ) StopInward( part, normal );
			return;
		}
		// The displayed pose may be a frame behind the body we measured.
		if ( !t.Player.IsValid() && body.PhysicsBody is { IsValid: true } physics )
		{
			var pose = physics.Transform;
			t.Root.WorldTransform = pose.WithPosition( pose.Position + offset ).WithScale( t.Root.WorldScale );
		}
		else t.Root.WorldPosition += offset;
		t.Root.Transform.ClearInterpolation();
		StopInward( body, normal );
	}

	static void StopInward( Rigidbody rb, Vector3 normal )
	{
		if ( rb.IsValid() ) rb.Velocity -= normal * MathF.Min( 0, normal.Dot( rb.Velocity ) );
	}

	// A jointed body can fold through an opening. Keep the entry floor
	// under a trailing hand or foot until it clears the rim, otherwise
	// transferring the pose embeds that limb in the exit wall.
	bool ClearsRim( TravelGroup group )
	{
		var aperture = Aperture;
		foreach ( var part in group.Bodies )
		{
			var center = aperture.PointToLocal( part.PhysicsBody.MassCenter );
			if ( center.x <= 0 ) continue;
			if ( MathF.Abs( center.y ) > HoleHalfWidth || MathF.Abs( center.z ) > HoleHalfHeight ) return false;
		}
		return true;
	}

	// Physics bones use absolute transforms. Snapshot the entire pose before
	// moving its root so a joint never gets the portal transform twice.
	static void MoveGroup( TravelGroup group, Transform target, Rotation rotation )
	{
		var root = group.Root.WorldTransform;
		var parts = new (Transform Pose, Vector3 Velocity, Vector3 Spin)[group.Bodies.Count];
		for ( int i = 0; i < parts.Length; i++ )
		{
			var rb = group.Bodies[i];
			if ( !rb.IsValid() ) continue;
			var pose = rb.PhysicsBody is { IsValid: true } body ? body.Transform.WithScale( rb.WorldScale ) : rb.WorldTransform;
			parts[i] = (target.ToWorld( root.ToLocal( pose ) ), rotation * rb.Velocity, rotation * rb.AngularVelocity);
		}
		// Bones use absolute poses, so their model roots move separately.
		// Standalone props are themselves bodies and move in the loop below.
		foreach ( var obj in group.Roots )
		{
			if ( !obj.GetComponent<ModelPhysics>().IsValid() ) continue;
			obj.WorldTransform = target.ToWorld( root.ToLocal( obj.WorldTransform ) );
			obj.Transform.ClearInterpolation();
		}
		for ( int i = 0; i < parts.Length; i++ )
		{
			var rb = group.Bodies[i];
			if ( !rb.IsValid() ) continue;
			rb.WorldTransform = parts[i].Pose;
			rb.Transform.ClearInterpolation();
			rb.Velocity = parts[i].Velocity;
			rb.AngularVelocity = parts[i].Spin;
		}
	}
}
