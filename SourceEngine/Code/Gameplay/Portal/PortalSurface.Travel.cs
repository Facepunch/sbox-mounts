using System;
using Sandbox.Npcs;

namespace Source1.Portals;

/// <summary>
/// When an object touches the portal with its centre in front of the plane,
/// it collides with the portal's environment instead of the world, so it can pass into the hole, and it's drawn and
/// physically cloned coming out of the linked portal. Once its centre is behind the portal plane and it's in the hole,
/// it's moved out of the linked portal, which simulates it from then on.
/// </summary>
public sealed partial class PortalSurface
{
	const float MinimumFloorExitSpeed = 50, MinimumFloorToFloorExitSpeed = 225, MinimumFloorExitSpeedPlayer = 300;
	const float MaximumExitSpeed = 1000;

	bool IsFloor => WorldRotation.Forward.z > 0.7071f;

	/// <summary>The portal's touch box, in front of the oval.</summary>
	internal BBox TouchBox => Size.Bounds( 0, Size.HalfWidth + 32 );

	/// <summary>Behind the plane, inside 98% of the portal.</summary>
	BBox HoleBox => new( new Vector3( -500, -Size.HalfWidth * 0.98f, -Size.HalfHeight * 0.98f ), new Vector3( 0, Size.HalfWidth * 0.98f, Size.HalfHeight * 0.98f ) );

	/// <summary>Which portal simulates each object.</summary>
	static readonly Dictionary<GameObject, PortalSurface> Owners = [];

	// A diagonal approach can reach the plane without first touching the
	// narrow box. Search the front of the simulated room on both sides.
	BBox ApproachBox
	{
		get
		{
			var y = Size.HalfWidth + (SimAcross / 2 - HalfWidth);
			var z = Size.HalfHeight + (SimUp / 2 - HalfHeight);
			return new BBox( new Vector3( 0, -y, -z ), new Vector3( TouchBox.Maxs.x + 16, y, z ) );
		}
	}
	BBox SimulationArea
	{
		get
		{
			var box = ApproachBox;
			return new BBox( box.Mins.WithX( -128 ), box.Maxs );
		}
	}

	// A door can seal both ends before the player's trailing half clears.
	// Keep the approach with the player until the entire hull is through.
	sealed class PlayerApproach( PortalSurface surface, Vector3 start )
	{
		public readonly PortalSurface Surface = surface;
		public readonly Transform Pose = surface.WorldTransform;
		// Sample the approach over the depth of the touch box. Bound both
		// storage and the number of traces even if the player stays nearby.
		const int Samples = 16;
		readonly float _spacing = surface.TouchBox.Size.x / Samples;
		public readonly List<Vector3> Steps = [start];
		public Vector3 Last { get; private set; } = start;

		public void Record( Vector3 feet )
		{
			Last = feet;
			if ( feet.DistanceSquared( Steps[^1] ) < _spacing * _spacing ) return;
			if ( Steps.Count == Samples ) Steps.RemoveAt( 1 );
			Steps.Add( feet );
		}
	}

	sealed class Traveller
	{
		public GameObject Root;
		public Rigidbody Body;
		public PlayerController Player;
		public TravelGroup Group;
		public bool AppliedExitVelocity;
		public bool Emerging;

		public float WalkSpeed;
		public TimeUntil WalkTimeout;
		public CreatureFlight Flight;
		public readonly List<(Rigidbody Body, CollisionClone Clone, bool RestoreCcd)> Shadows = [];
		public Vector3 PreviousCenter;
		public Transform? StepStart;
		public PlayerApproach Approach;

		public bool CanMove() => Group is not null ? Group.CanMove() : Teleportable( Body ) && !HasConstraint( Body );
	}

	readonly Dictionary<GameObject, Traveller> _owned = [];
	readonly Dictionary<Component, CollisionClone> _remoteClones = [];
	readonly HashSet<GameObject> _seen = [];
	readonly HashSet<Component> _near = [];
	readonly List<Component> _removed = [];
	readonly List<GameObject> _stale = [];
	readonly List<(Rigidbody Body, Vector3 PreviousCenter)> _regroup = [];

	/// <summary>A point through this portal and out of the linked one.</summary>
	public Vector3 ThroughPoint( Vector3 point ) => Through( new Transform( point ) ).Position;

	protected override void OnFixedUpdate()
	{
		// A portal stays at its impact point. A moving or disabled panel
		// must restore its collision and release travellers immediately.
		if ( LostSupport() )
		{
			Unlink();
			if ( Networking.IsHost ) Fizzle?.Invoke();
			return;
		}

		if ( !IsLinked )
		{
			ReleaseTravellers();
			ClearRemoteClones();
			return;
		}

		UpdateWalkLink();
		_seen.Clear();
		var area = ApproachBox.Transform( Aperture );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy )
			{
				if ( _owned.ContainsKey( player.GameObject ) ) Release( player.GameObject );
				Observe( player.GameObject, null, player, null );
				continue;
			}
			if ( !player.Body.IsValid() || !player.Body.MotionEnabled ) continue;
			Funnel( player );
			if ( !_owned.ContainsKey( player.GameObject ) && !area.Overlaps( Bounds( null, player ) ) ) continue;
			_seen.Add( player.GameObject );
			Simulate( player.GameObject, null, player );
		}

		// Keep tracking trailing limbs outside the query. If links have
		// changed, drop the old ownership before gathering the new assembly.
		_stale.Clear();
		_stale.AddRange( _owned.Keys );
		foreach ( var go in _stale )
		{
			if ( _seen.Contains( go ) ) continue;
			var t = _owned[go];
			if ( !go.IsValid() || !t.CanMove() )
			{
				// A joint can break with one end already through the wall.
				// That end is outside the front-side physics query. Revisit
				// every part once all the old assemblies have been released.
				if ( t.Group is not null )
					foreach ( var part in t.Group.Bodies ) _regroup.Add( (part, t.PreviousCenter) );
				Release( go );
				continue;
			}

			_seen.Add( go );
			if ( t.Group is { } group )
				foreach ( var part in group.Bodies ) _seen.Add( part.GameObject );
			Simulate( go, t.Body, null, t.Group );
		}

		foreach ( var (part, previousCenter) in _regroup )
			SimulateBody( part, previousCenter );
		_regroup.Clear();
		foreach ( var found in Scene.FindInPhysics( area ) )
			SimulateBody( found.GetComponentInParent<Rigidbody>() );
		_candidate.Clear();
		PruneImages();

		if ( _owned.Count > 0 ) EnsureEnvironment();
		SetEnvironmentActive( _owned.Count > 0 );
		UpdateShadows();
		UpdateRemoteClones();
	}

	static bool Teleportable( Rigidbody body ) => body.IsValid() && !body.IsProxy && Eligible( body );

	static bool Eligible( Rigidbody body ) =>
		// A knocked-down NPC's disabled hull follows its pelvis. Only the
		// ragdoll can travel until the standing hull is solid again.
		(body.MotionEnabled || (body.GetComponent<BaseNpc>() is { Active: true }
			&& body.PhysicsBody is { IsValid: true } physics && physics.Shapes.Any( shape => shape.EnableSolidCollisions )))
		&& !body.Tags.Has( ShadowTag ) && !body.Tags.Has( FrameTag )
		&& !body.GetComponentInParent<PlayerController>().IsValid();

	static BBox Bounds( Rigidbody body, PlayerController player, TravelGroup group = null )
	{
		if ( player.IsValid() ) return player.BodyBox().Translate( player.WorldPosition );
		if ( group is not null )
		{
			var bounds = Bounds( group.Bodies[0], null );
			for ( int i = 1; i < group.Bodies.Count; ++i )
				bounds = bounds.AddBBox( Bounds( group.Bodies[i], null ) );
			return bounds;
		}
		return body.PhysicsBody is { IsValid: true } physics ? physics.GetBounds() : body.GameObject.GetBounds();
	}

	void Simulate( GameObject go, Rigidbody body, PlayerController player, TravelGroup group = null, Vector3? previousCenter = null )
	{
		var bounds = Bounds( body, player, group );
		var local = bounds.Transform( Aperture.ToLocal( global::Transform.Zero ) );
		var point = group is not null ? group.MassCenter : bounds.Center;
		var center = Aperture.PointToLocal( point );
		var centerInFront = center.x >= 0;
		// The rectangular cut gives an upright hull room for its feet. Keep the
		// real floor under players whose centre misses the oval at a corner.
		var touching = local.Overlaps( TouchBox ) && (!player.IsValid() || InsideOpening( center ));
		// Admit a fast approach before the uncut wall can stop it for part
		// of a physics step. Cross still checks the actual swept intersection.
		if ( !touching && local.Mins.x > 0 )
		{
			var velocity = player.IsValid() ? player.Body.Velocity : body.Velocity;
			var step = WorldRotation.Inverse * velocity * Time.Delta;
			if ( -step.x >= local.Mins.x )
				touching = InsideOpening( center + step * MathF.Min( 1, center.x / -step.x ) );
		}
		Owners.TryGetValue( go, out var owner );

		// A detached part inherits the assembly's sweep. Let Cross check
		// the opening and the exit before handing it to the other room.
		var detached = previousCenter.HasValue && !centerInFront && !owner.IsValid() && local.Overlaps( SimulationArea );
		if ( (detached || (touching && centerInFront)) && owner != this )
		{
			if ( owner.IsValid() && owner.IsLinked && owner.WorldPosition.DistanceSquared( bounds.Center ) <= center.LengthSquared ) return;
			if ( owner.IsValid() ) owner.Release( go );
			IncludeHull( local.Size );
			Take( go, body, player, group, previousCenter ?? point );
			owner = this;
		}
		else if ( owner == this )
		{
			IncludeHull( local.Size );
		}
		if ( owner != this ) return;

		// Physics crossings were already swept in FinishCrossings. A map input or
		// respawn can move the whole object elsewhere between physics steps.
		if ( !local.Overlaps( SimulationArea ) )
		{
			Release( go );
			return;
		}

		var traveller = _owned[go];
		// A limb resting on the rim can delay the transfer for several steps.
		// Keep the original sweep for collision, but render from the latest pose.
		if ( !Application.IsHeadless )
		{
			traveller.StepStart = go.WorldTransform;
			if ( group is not null )
				foreach ( var part in group.Bodies ) group.StepPoses[part] = part.WorldTransform;
		}

		// Test the sweep at the plane. A fast crossing can end well past the thin lip,
		// and a box that merely brushes the rim must never get behind the wall.
		if ( !centerInFront )
		{
			Cross( traveller, point, center );
			return;
		}

		// A kinematic flyer sweeps the original wall. Use its physical
		// hull for the opening and hand back control as soon as it clears.
		if ( body.IsValid() && group is null && go.GetComponent<CreatureFlight>() is { Active: true } flight )
		{
			var motion = body.MotionEnabled ? body.Velocity : flight.Velocity;
			var approaching = motion.Dot( WorldRotation.Forward ) < 0;
			if ( traveller.Flight is null && touching && approaching && flight.BeginPhysics( body, motion ) )
			{
				traveller.Flight = flight;
			}
			else if ( traveller.Flight.IsValid() && !approaching && local.Mins.x >= 0 )
			{
				flight.EndPhysics( body );
				traveller.Flight = null;
			}
		}

		traveller.AppliedExitVelocity = false;
		traveller.PreviousCenter = point;
		if ( player.IsValid() && local.Mins.x > 0 )
		{
			// Save feet so a change of posture does not move the landing.
			if ( traveller.Approach?.Surface == this ) traveller.Approach.Record( player.WorldPosition );
			else traveller.Approach = new PlayerApproach( this, player.WorldPosition );
		}
		if ( !touching ) Release( go, eject: local.Mins.x < 0 );
	}

	// Physics can carry the whole hull through a thin wall in one tick.
	// Resolve the sweep before the camera and interpolated models see it.
	void FinishCrossings()
	{
		if ( _owned.Count == 0 || !IsLinked ) return;
		_stale.Clear();
		_stale.AddRange( _owned.Keys );
		foreach ( var go in _stale )
		{
			if ( !go.IsValid() || !_owned.TryGetValue( go, out var traveller ) ) continue;
			var group = traveller.Group;
			if ( !traveller.Player.IsValid() && !traveller.CanMove() ) continue;
			var point = group is not null ? group.MassCenter : Bounds( traveller.Body, traveller.Player ).Center;
			var center = Aperture.PointToLocal( point );
			if ( center.x < 0 ) Cross( traveller, point, center, traveller.StepStart );
		}
	}

	void Cross( Traveller traveller, Vector3 point, Vector3 center, Transform? stepStart = null )
	{
		var player = traveller.Player;
		var group = traveller.Group;
		var previous = Aperture.PointToLocal( traveller.PreviousCenter );
		var fraction = previous.x / MathF.Max( previous.x - center.x, 0.0001f );
		var hit = Vector3.Lerp( previous, center, fraction );
		if ( previous.x >= 0 && InsideOpening( hit ) && (!player.IsValid() || HasPlayerExit( player, point )) )
		{
			if ( group is not null )
			{
				// The centre crosses before the last limb. Apply the exit impulse
				// here so the joints can pull that limb clear of the entry rim.
				if ( !traveller.AppliedExitVelocity )
				{
					ApplyGroupExitVelocity( group, point );
					traveller.AppliedExitVelocity = true;
				}
				if ( !ClearsRim( group ) ) return;
			}
			Teleport( traveller, point, stepStart: stepStart );
		}
		else Release( traveller.Root, eject: true );
	}

	void Take( GameObject go, Rigidbody body, PlayerController player, TravelGroup group, Vector3 point, CreatureFlight flight = null, bool emerging = false )
	{
		if ( _owned.ContainsKey( go ) || !IsLinked ) return;
		if ( group == _candidate ) _candidate = new();
		Owners[go] = this;
		if ( (player.IsValid() || go.GetComponent<BaseNpc>().IsValid()) && Scene.PhysicsWorld.CollisionRules is Rules rules )
			rules.IncludeController( go );
		go.Tags.Add( TravellerTag );
		go.Tags.Add( _layer.Traveller );
		EnsureEnvironment();
		SetEnvironmentActive( true );
		var traveller = new Traveller { Root = go, Body = body, Player = player, Group = group, Flight = flight, PreviousCenter = point, Emerging = emerging };
		_owned[go] = traveller;
		if ( group is not null )
		{
			foreach ( var part in group.Bodies ) AddShadow( part );
		}
		else if ( body.IsValid() ) AddShadow( body );
		if ( !Application.IsHeadless )
		{
			if ( !emerging ) ReleaseImage( go );
			var image = TrackImage( go, body, player, group );
			// A crossing can complete before the first render. Capture the
			// renderers now so each part gets its interpolation endpoints.
			if ( emerging ) UpdateGhosts( go, image );
		}

		void AddShadow( Rigidbody source )
		{
			source.Tags.Add( TravellerTag );
			source.Tags.Add( _layer.Traveller );
			// A new opening can remove the floor under a sleeping prop.
			if ( source.MotionEnabled && source.Sleeping ) source.Sleeping = false;
			var clone = MakeClone( source, ShadowTag, Through( source.WorldTransform ) );
			// Props and individual limbs can reach a thin door on the step
			// after the transfer. Keep continuous contacts until they clear.
			var restoreCcd = source.MotionEnabled && !source.EnhancedCcd;
			if ( restoreCcd ) source.EnhancedCcd = true;
			traveller.Shadows.Add( (source, clone, restoreCcd) );
		}
	}

	void Release( GameObject go, bool eject = false, PortalSurface destination = null )
	{
		if ( !_owned.Remove( go, out var traveller ) ) return;
		if ( eject && go.IsValid() ) Eject( traveller );
		if ( traveller.Flight.IsValid() && traveller.Body.IsValid() ) traveller.Flight.EndPhysics( traveller.Body );
		if ( Owners.TryGetValue( go, out var owner ) && owner == this ) Owners.Remove( go );
		if ( go.IsValid() && !Owners.ContainsKey( go ) )
		{
			go.Tags.Remove( TravellerTag );
			go.Tags.Remove( _layer.Traveller );
		}
		ReleaseImage( go, destination );
		foreach ( var (body, clone, restoreCcd) in traveller.Shadows )
		{
			if ( body.IsValid() )
			{
				if ( restoreCcd ) body.EnhancedCcd = false;
				body.Tags.Remove( TravellerTag );
				body.Tags.Remove( _layer.Traveller );
			}
			clone.Destroy();
		}
	}

	void ReleaseTravellers()
	{
		if ( _images.Count > 0 )
			foreach ( var root in _images.Keys.ToArray() ) ReleaseImage( root, closing: true );
		if ( _owned.Count == 0 ) return;
		foreach ( var go in _owned.Keys.ToArray() )
		{
			if ( _owned.TryGetValue( go, out var t ) && FinishOnClose( t ) ) continue;
			Release( go, eject: true );
		}
	}

	// A walker turning upright at a wall needs space for its feet and head.
	Vector3 WalkerArrival( Vector3 center, float height )
	{
		var arrival = ThroughPoint( center );
		if ( MathF.Abs( WorldRotation.Forward.z ) > 0.01f && MathF.Abs( Linked.WorldRotation.Forward.z ) < 0.01f )
		{
			var room = MathF.Max( 0, Size.HalfHeight - height * 0.5f );
			arrival.z = Math.Clamp( arrival.z, Linked.WorldPosition.z - room, Linked.WorldPosition.z + room );
		}
		return arrival;
	}

	void Teleport( Traveller traveller, Vector3 center, Vector3? closingOffset = null, Transform? stepStart = null )
	{
		var go = traveller.Root;
		var player = traveller.Player;
		var body = traveller.Body;
		var exit = Linked;
		var clearance = closingOffset ?? Vector3.Zero;
		var arrival = ThroughPoint( center ) + clearance;
		var pose = closingOffset.HasValue && traveller.Group is null && body.IsValid() && body.PhysicsBody is { IsValid: true } physics
			? physics.Transform.WithScale( go.WorldScale ) : go.WorldTransform;
		var target = player.IsValid() ? default : Through( pose );
		target.Position += clearance;
		NavMeshAgent agent = null;
		if ( body.IsValid() && traveller.Group is null )
		{
			// Physics temporarily disables the navigation agent while the NPC is airborne.
			agent = go.GetComponent<NavMeshAgent>( true );
			if ( agent.IsValid() )
			{
				// Walking NPCs keep their feet under them, including floor-to-wall flings.
				// Use both horizontal axes to find the closest upright rotation.
				// Projecting only forward loses the heading when facing straight up.
				var forward = target.Rotation.Forward.WithZ( 0 );
				var facing = forward + target.Rotation.Left.Cross( Vector3.Up );
				if ( facing.IsNearZeroLength ) facing = forward;
				arrival = WalkerArrival( center, Bounds( body, null ).Size.z ) + clearance;
				target = new Transform( arrival - (center - go.WorldPosition), Rotation.LookAt( facing ), go.WorldScale );
			}
			// A door may have closed since the walker chose this route. Even
			// a small hull needs room to clear the threshold on the other side.
			if ( !closingOffset.HasValue && ((traveller.WalkSpeed > 0 && !exit.WalkClear())
				|| !HasBodyExit( traveller, target, center, agent.IsValid() )) )
			{
				Release( go, eject: true );
				return;
			}
		}

		var flight = traveller.Flight;
		traveller.Flight = null;
		Release( go, destination: closingOffset.HasValue ? null : exit );

		if ( player.IsValid() )
		{
			var velocity = ThroughDirection( player.Body.IsValid() ? player.Body.Velocity : player.Velocity );
			var eye = player.Mode?.CalculateEyeTransform().Position ?? player.WorldPosition;
			var look = Through( new Transform( center, player.EyeAngles.ToRotation() ) ).Rotation;
			var angles = look.Angles();
			var roll = angles.roll;
			angles.pitch = Math.Clamp( angles.pitch, -89, 89 );
			angles.roll = 0;
			// Players keep an upright box: the centre goes through and the feet stay below it.
			if ( ForcesDuck( WorldRotation.Forward, exit.WorldRotation.Forward ) && !player.IsDucking )
			{
				center -= Vector3.Up * MathF.Sign( WorldRotation.Forward.z ) * ((player.CurrentHeight - player.DuckedHeight) * 0.5f);
				arrival = ThroughPoint( center ) + clearance;
				player.IsDucking = true;
				player.PreventGrounding( 0.1f );
			}
			var feet = arrival - player.BodyBox().Center;
			if ( !player.ThirdPerson && !Application.IsDedicatedServer )
				player.GetOrAddComponent<PortalView>().Transfer( player, ThroughRotation, eye - center, roll,
					stepStart is { } start ? ThroughDirection( pose.Position - start.Position ) : default );
			// A second physics step can run before input is sampled again.
			var turn = Rotation.FromYaw( angles.yaw - player.EyeAngles.yaw );
			player.WishVelocity = player.Mode is Sandbox.Movement.MoveModeWalk
				? turn * player.WishVelocity : ThroughDirection( player.WishVelocity );

			// The animation controller turns the body toward the eyes over time.
			// Carry their relative yaw through the turn so it sees no new look input.
			if ( player.Renderer.IsValid() && player.Renderer.GameObject != player.GameObject )
			{
				player.Renderer.WorldRotation = turn * player.Renderer.WorldRotation;
				player.Renderer.Transform.ClearInterpolation();
			}
			player.EyeAngles = angles;
			player.WorldPosition = feet;
			// Walking into a wall portal can leave the player grounded on the
			// entry floor. Ground friction would discard the vertical velocity.
			if ( player.IsOnGround && MathF.Abs( exit.WorldRotation.Forward.z ) > 0.01f ) player.PreventGrounding( 0.1f );
			if ( player.Body.IsValid() ) player.Body.Velocity = ExitVelocity( velocity, exit, true );
			player.Transform.ClearInterpolation();
			foreach ( var carry in Scene.GetAllComponents<ChamberCarry>() )
				if ( carry.Carrier == player ) carry.CarrierCrossed( this );
		}
		else if ( traveller.Group is not null )
		{
			MoveGroup( traveller.Group, target, ThroughRotation );
		}
		else if ( body.IsValid() )
		{
			var npc = go.GetComponent<BaseNpc>();
			var velocity = ThroughDirection( !body.MotionEnabled && agent is { Active: true } ? agent.Velocity : body.Velocity );
			var spin = ThroughDirection( body.AngularVelocity );
			go.WorldTransform = target;
			velocity = PhysicsExitVelocity( velocity, center, body.Gravity ? body.GravityScale : 0 );
			// A portal can turn a running NPC's velocity through 180 degrees in
			// one step. Hand the new direction to its mover as deliberate motion
			// so it doesn't mistake the change for an impact and ragdoll.
			if ( flight is null && npc.IsValid() && (exit.IsFloor || !body.MotionEnabled || IsFloor
				|| (agent.IsValid() && !npc.PhysicsCarrier.IsValid())) ) npc.Launch( velocity );
			else body.Velocity = velocity;
			body.AngularVelocity = spin;
			if ( agent is { Active: true } )
			{
				agent.Stop();
				agent.SetAgentPosition( target.Position );
				agent.Velocity = body.Velocity;
			}
			go.GetComponent<EnergyPellet>()?.Crossed();
			go.GetComponent<ChamberCarry>()?.Crossed( this );
			go.Transform.ClearInterpolation();
		}

		if ( closingOffset.HasValue )
		{
			if ( flight.IsValid() && body.IsValid() ) flight.EndPhysics( body );
			return;
		}
		exit.IncludeHull( Bounds( body, player, traveller.Group ).Transform( exit.Aperture.ToLocal( global::Transform.Zero ) ).Size );
		exit.Take( go, body, player, traveller.Group, arrival, flight, emerging: true );
		if ( traveller.Approach is not null && exit._owned.TryGetValue( go, out var emerging ) )
			emerging.Approach = traveller.Approach;
		if ( stepStart is { } previous && !player.IsValid() && exit._images.TryGetValue( go, out var image ) )
		{
			if ( traveller.Group is not null ) InterpolateGroup( image, traveller.Group );
			else
			{
				var start = Through( previous );
				var end = target;
				if ( agent.IsValid() )
				{
					// Walkers stand upright at the exit. Rotate the rendered pose about
					// the hull center so the feet don't pull the body off its path.
					start.Position = ThroughPoint( traveller.PreviousCenter );
					end.Position = arrival;
				}
				var motion = new CrossingMotion( start, end );
				foreach ( var visual in image.Visuals ) visual.Motion = motion;
			}
		}
		if ( traveller.WalkSpeed > 0 && exit._owned.TryGetValue( go, out var walker ) )
		{
			walker.WalkSpeed = traveller.WalkSpeed;
			walker.WalkTimeout = Size.HalfWidth / walker.WalkSpeed + 0.5f;
		}
	}

	/// <summary>Portal curls the player up leaving a floor or ceiling for a wall.</summary>
	static bool ForcesDuck( Vector3 entry, Vector3 exit ) =>
		MathF.Abs( entry.z ) > 0.01f && !(MathF.Abs( entry.z ) > 0.99f && MathF.Abs( exit.z ) > 0.99f);

	/// <summary>Whether a point lines up with the hole, within the 98% Portal tests against.</summary>
	bool InsideOpening( Vector3 local ) =>
		new Vector2( local.y / HoleBox.Maxs.y, local.z / HoleBox.Maxs.z ).LengthSquared <= 1;

	void ApplyGroupExitVelocity( TravelGroup group, Vector3 center )
	{
		var momentum = Vector3.Zero;
		var mass = 0f;
		var weight = 0f;
		foreach ( var rb in group.Bodies )
		{
			mass += rb.Mass;
			momentum += rb.Mass * rb.Velocity;
			if ( rb.Gravity ) weight += rb.Mass * rb.GravityScale;
		}
		if ( mass <= 0 ) return;

		// Apply the same change to every bone to preserve relative motion.
		var velocity = ThroughDirection( momentum / mass );
		var adjustment = Linked.ThroughDirection( PhysicsExitVelocity( velocity, center, weight / mass ) - velocity );
		if ( adjustment.IsNearZeroLength ) return;
		foreach ( var part in group.Bodies )
			part.Velocity += adjustment;
	}

	Vector3 PhysicsExitVelocity( Vector3 velocity, Vector3 center, float gravityScale )
	{
		if ( gravityScale != 0 && IsFloor && Linked.IsFloor && velocity.z > MinimumFloorToFloorExitSpeed )
		{
			// The centre has already fallen past the entrance this tick. Mirroring it above
			// the exit costs potential energy on both sides of the crossing.
			var depth = Vector3.Dot( Aperture.Position - center, WorldRotation.Forward );
			var rise = depth * (WorldRotation.Forward.z + Linked.WorldRotation.Forward.z);
			var gravity = Scene.PhysicsWorld.Gravity.z * gravityScale;
			velocity.z = MathF.Sqrt( MathF.Max( 0, velocity.z * velocity.z + 2 * gravity * rise ) );
		}
		return ExitVelocity( velocity, Linked, false );
	}

	/// <summary>Enforce a minimum speed out of floor portals and cap the overall exit speed.</summary>
	Vector3 ExitVelocity( Vector3 velocity, PortalSurface exit, bool player )
	{
		if ( exit.IsFloor )
		{
			var minimum = player ? MinimumFloorExitSpeedPlayer
				: IsFloor ? MinimumFloorToFloorExitSpeed : MinimumFloorExitSpeed;
			if ( velocity.z < minimum ) velocity.z = minimum;
		}
		if ( velocity.LengthSquared > MaximumExitSpeed * MaximumExitSpeed ) velocity = velocity.Normal * MaximumExitSpeed;
		return velocity;
	}

	// A brush can change shape without moving its parent. Keep the collider
	// pairs so ordinary movement never needs another hierarchy search.
	sealed class CollisionClone
	{
		public GameObject Root;
		public int ShapeCount;
		public (Collider Source, Collider Copy, bool Trigger)[] Parts;

		public void Destroy()
		{
			if ( !Root.IsValid() ) return;
			// Destruction is deferred. The owner may occupy this space now.
			Root.Enabled = false;
			Root.Destroy();
		}
	}

	static int ShapeCount( Component source ) =>
		source is Rigidbody { PhysicsBody: { IsValid: true } body } ? body.ShapeCount : 0;

	// Only rebuild the set when colliders are added, removed or change
	// solidity. Resizing a primitive updates its existing physics shape.
	static bool SyncParts( Component source, CollisionClone clone, PortalSurface front )
	{
		if ( ShapeCount( source ) != clone.ShapeCount ) return false;
		foreach ( var (collider, copy, trigger) in clone.Parts )
		{
			if ( !collider.IsValid() || !collider.Active || (collider != source && collider.Rigidbody != source) ) return false;
			if ( collider.IsTrigger != trigger ) return false;
			if ( copy is null ) continue;
			if ( !copy.IsValid() ) return false;
			if ( collider.GameObject != source.GameObject )
			{
				var local = source.WorldTransform.ToLocal( collider.WorldTransform );
				if ( copy.LocalTransform != local ) copy.LocalTransform = local;
			}
			SyncShape( collider, copy.GameObject, copy, front );
		}
		return true;
	}

	CollisionClone MakeClone( Component source, string tag, Transform at )
	{
		Collider[] colliders = source is Collider single ? [single] : source.GetComponentsInChildren<Collider>()
			.Where( c => c.Active && c.Rigidbody == source ).ToArray();
		var clone = new CollisionClone { ShapeCount = ShapeCount( source ), Parts = new (Collider, Collider, bool)[colliders.Length] };
		for ( int i = 0; i < colliders.Length; i++ ) clone.Parts[i] = (colliders[i], null, colliders[i].IsTrigger);
		if ( !colliders.Any( c => !c.IsTrigger ) ) return clone;

		var go = new GameObject( false, $"{source.GameObject.Name} (portal clone)" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.NetworkMode = NetworkMode.Never;
		go.Tags.Add( tag );
		go.Tags.Add( PlayerTrigger.IgnoreTag );
		if ( tag == FrameTag )
		{
			go.Tags.Add( _layer.Frame );
			if ( source.Tags.Has( "playerclip" ) ) go.Tags.Add( "playerclip" );
		}
		go.Tags.Add( Tag );
		go.WorldTransform = at;
		var body = go.AddComponent<Rigidbody>();
		body.MotionEnabled = false;
		for ( int i = 0; i < colliders.Length; i++ )
		{
			var collider = colliders[i];
			if ( collider.IsTrigger ) continue;
			var part = go;
			if ( collider.GameObject != source.GameObject )
			{
				part = new GameObject( go, true, "Collider" );
				part.LocalTransform = source.WorldTransform.ToLocal( collider.WorldTransform );
				part.Tags.Add( tag );
				part.Tags.Add( PlayerTrigger.IgnoreTag );
				if ( tag == FrameTag ) part.Tags.Add( _layer.Frame );
				part.Tags.Add( Tag );
			}
			var copy = SyncShape( collider, part, null, tag == FrameTag ? Linked : null );
			if ( copy is null ) continue;
			clone.Parts[i].Copy = copy;
			copy.Friction = collider.Friction;
			copy.Elasticity = collider.Elasticity;
			copy.RollingResistance = collider.RollingResistance;
			copy.Surface = collider.Surface;
			copy.SurfaceVelocity = collider.SurfaceVelocity;
		}
		go.Enabled = true;
		clone.Root = go;
		return clone;
	}

	// A compound body can straddle the exit wall. Only the parts in front
	// of it belong in the entrance room. Shadow copies keep their full shape.
	static Collider SyncShape( Collider collider, GameObject part, Collider copy, PortalSurface front )
	{
		if ( collider is BoxCollider box )
		{
			var b = copy as BoxCollider ?? part.AddComponent<BoxCollider>();
			var center = box.Center;
			var size = box.Scale;
			var solid = front is null || front.ClipBox( box.WorldTransform, ref center, ref size );
			if ( solid )
			{
				if ( b.Center != center ) b.Center = center;
				if ( b.Scale != size ) b.Scale = size;
			}
			b.Enabled = solid;
			return b;
		}

		var shape = CopyShape( collider, part, copy );
		if ( front is not null && shape is not null )
		{
			var bounds = collider.GetWorldBounds();
			var normal = front.WorldRotation.Forward;
			shape.Enabled = normal.Dot( bounds.Center - front.WorldPosition ) + normal.Abs().Dot( bounds.Size ) * 0.5f > 0;
		}
		return shape;
	}

	// Bound the kept part in the box's own axes. From the furthest corner
	// we can travel at most 'reach' along the normal before hitting the wall.
	// This is exact for aligned panels and conservative for oblique ones.
	bool ClipBox( Transform pose, ref Vector3 center, ref Vector3 size )
	{
		var normal = WorldRotation.Forward;
		var local = (pose.Rotation.Inverse * normal) * pose.Scale;
		var radius = local.Abs().Dot( size ) * 0.5f;
		var distance = normal.Dot( pose.PointToWorld( center ) - WorldPosition );
		if ( distance >= radius ) return true;
		var reach = distance + radius;
		if ( reach <= 0 ) return false;
		for ( int i = 0; i < 3; i++ )
		{
			var slope = MathF.Abs( local[i] );
			if ( size[i] * slope <= reach ) continue;
			var span = reach / slope;
			center[i] += MathF.Sign( local[i] ) * (size[i] - span) * 0.5f;
			size[i] = span;
		}
		return true;
	}

	static Collider CopyShape( Collider collider, GameObject part, Collider copy )
	{
		switch ( collider )
		{
			case ModelCollider model:
				var m = copy as ModelCollider ?? part.AddComponent<ModelCollider>();
				if ( m.Model != model.Model ) m.Model = model.Model;
				return m;
			case PhysicsCollider brush:
				var p = copy as PhysicsCollider ?? part.AddComponent<PhysicsCollider>();
				if ( p.Physics != brush.Physics ) p.Physics = brush.Physics;
				return p;
			case PlaneCollider plane:
				var flat = copy as PlaneCollider ?? part.AddComponent<PlaneCollider>();
				if ( flat.Center != plane.Center ) flat.Center = plane.Center;
				if ( flat.Scale != plane.Scale ) flat.Scale = plane.Scale;
				if ( flat.Normal != plane.Normal ) flat.Normal = plane.Normal;
				return flat;
			case HullCollider hull:
				var h = copy as HullCollider ?? part.AddComponent<HullCollider>();
				if ( h.Type != hull.Type ) h.Type = hull.Type;
				if ( h.Center != hull.Center ) h.Center = hull.Center;
				if ( h.BoxSize != hull.BoxSize ) h.BoxSize = hull.BoxSize;
				if ( h.Height != hull.Height ) h.Height = hull.Height;
				if ( h.Radius != hull.Radius ) h.Radius = hull.Radius;
				if ( h.Radius2 != hull.Radius2 ) h.Radius2 = hull.Radius2;
				if ( h.Slices != hull.Slices ) h.Slices = hull.Slices;
				if ( !h.Points.SequenceEqual( hull.Points ) ) h.Points = [.. hull.Points];
				return h;
			case SphereCollider sphere:
				var s = copy as SphereCollider ?? part.AddComponent<SphereCollider>();
				if ( s.Center != sphere.Center ) s.Center = sphere.Center;
				if ( s.Radius != sphere.Radius ) s.Radius = sphere.Radius;
				return s;
			case CapsuleCollider capsule:
				var c = copy as CapsuleCollider ?? part.AddComponent<CapsuleCollider>();
				if ( c.Start != capsule.Start ) c.Start = capsule.Start;
				if ( c.End != capsule.End ) c.End = capsule.End;
				if ( c.Radius != capsule.Radius ) c.Radius = capsule.Radius;
				return c;
			default:
				return null;
		}
	}

	/// <summary>Keeps each simulated prop's clone out of the linked portal where the prop would be.</summary>
	void UpdateShadows()
	{
		foreach ( var traveller in _owned.Values )
		{
			for ( int i = 0; i < traveller.Shadows.Count; i++ )
			{
				var (body, clone, restoreCcd) = traveller.Shadows[i];
				if ( !body.IsValid() ) continue;
				var updated = MoveClone( body, clone, ShadowTag, Through( body.WorldTransform ) );
				if ( updated != clone ) traveller.Shadows[i] = (body, updated, restoreCcd);
			}
		}
	}

	CollisionClone MoveClone( Component source, CollisionClone clone, string tag, Transform to )
	{
		if ( clone is null || !SyncParts( source, clone, tag == FrameTag ? Linked : null ) )
		{
			clone?.Destroy();
			return MakeClone( source, tag, to );
		}

		var root = clone.Root;
		if ( !root.IsValid() ) return clone;
		// A manually positioned, pinned body changes pose immediately. Moving
		// the copy over a tick would sweep its new shape from the old pose.
		if ( tag == FrameTag && source is Rigidbody { MotionEnabled: false, IsProxy: false } )
		{
			if ( root.WorldTransform != to ) root.WorldTransform = to;
			return clone;
		}
		if ( root.WorldScale != to.Scale ) root.WorldScale = to.Scale;
		if ( root.GetComponent<Rigidbody>() is { PhysicsBody: { IsValid: true } physics } )
			physics.Move( to.WithScale( 1 ), Time.Delta );
		else root.WorldTransform = to;
		return clone;
	}

	/// <summary>
	/// While this portal simulates something, the props in front of the linked portal are cloned in behind this one
	/// so objects extending through the opening collide with them.
	/// </summary>
	void UpdateRemoteClones()
	{
		if ( _owned.Count == 0 )
		{
			ClearRemoteClones();
			return;
		}

		_near.Clear();
		var geometry = PortalWorldGeometry.Of( Scene );
		var bounds = Linked.SimulationBounds( _simulationExtent );
		// The physics index still has last step's bounds for a keyframed
		// door. Include the back of the opening, then test its new pose.
		var search = bounds.AddBBox( Linked.SimulationArea.Transform( Linked.WorldTransform ) );
		foreach ( var found in Scene.FindInPhysics( search ) )
		{
			if ( found.Tags.Has( ShadowTag ) || found.Tags.Has( FrameTag ) || found.Tags.Has( TravellerTag ) ) continue;
			if ( found.GetComponentInParent<PlayerController>().IsValid() ) continue;

			// A frozen prop still blocks the far side. Brush doors can also move
			// without a Rigidbody, with each collider owning a keyframed body.
			if ( found.GetComponent<Rigidbody>() is { } body )
			{
				if ( body.PhysicsBody is { IsValid: true } physics && physics.GetBounds().Overlaps( bounds ) )
					_near.Add( body );
				continue;
			}

			foreach ( var collider in found.GetComponents<Collider>() )
			{
				// Static props added after placement and primitives absent from the
				// cut world must still block the step that crosses the plane.
				if ( collider.IsTrigger || collider.Rigidbody.IsValid() || geometry.Contains( collider ) ) continue;
				var shape = collider is BoxCollider box
					? BBox.FromPositionAndSize( box.Center, box.Scale ).Transform( box.WorldTransform )
					: collider.GetWorldBounds();
				if ( !shape.Overlaps( bounds ) ) continue;
				_near.Add( collider );
			}
		}

		_removed.Clear();
		foreach ( var body in _remoteClones.Keys )
			if ( !_near.Contains( body ) || !body.IsValid() ) _removed.Add( body );
		foreach ( var body in _removed )
		{
			if ( _remoteClones.Remove( body, out var clone ) ) clone.Destroy();
		}
		foreach ( var body in _near )
		{
			var at = Linked.Through( body.WorldTransform );
			_remoteClones.TryGetValue( body, out var clone );
			var updated = MoveClone( body, clone, FrameTag, at );
			if ( updated != clone ) _remoteClones[body] = updated;
		}
	}

	void ClearRemoteClones()
	{
		foreach ( var clone in _remoteClones.Values ) clone.Destroy();
		_remoteClones.Clear();
	}
}
