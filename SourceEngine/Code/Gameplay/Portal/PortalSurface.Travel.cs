using System;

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
	static readonly BBox TouchBox = new( new Vector3( 0, -HalfWidth, -HalfHeight ), new Vector3( 64, HalfWidth, HalfHeight ) );

	/// <summary>Behind the plane, inside 98% of the portal.</summary>
	static readonly BBox HoleBox = new( new Vector3( -500, -HalfWidth * 0.98f, -HalfHeight * 0.98f ), new Vector3( -0.5f, HalfWidth * 0.98f, HalfHeight * 0.98f ) );

	/// <summary>Which portal simulates each object.</summary>
	static readonly Dictionary<GameObject, PortalSurface> Owners = [];

	sealed class Traveller
	{
		public GameObject Root;
		public Rigidbody Body;
		public PlayerController Player;
		public ModelRenderer Source;
		public ModelRenderer Ghost;
		public GameObject Shadow;
	}

	readonly Dictionary<GameObject, Traveller> _owned = [];
	readonly Dictionary<Rigidbody, GameObject> _remoteClones = [];
	readonly HashSet<GameObject> _seen = [];
	readonly HashSet<Rigidbody> _near = [];
	readonly List<GameObject> _stale = [];

	/// <summary>A point through this portal and out of the linked one.</summary>
	public Vector3 ThroughPoint( Vector3 point ) => Through( new Transform( point ) ).Position;

	protected override void OnFixedUpdate()
	{
		if ( !IsLinked )
		{
			ReleaseTravellers();
			ClearRemoteClones();
			return;
		}

		_seen.Clear();
		var touch = TouchBox.Transform( WorldTransform );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || !player.Body.IsValid() || !player.Body.MotionEnabled ) continue;
			if ( !_owned.ContainsKey( player.GameObject ) && !touch.Overlaps( Bounds( null, player ) ) ) continue;
			_seen.Add( player.GameObject );
			Simulate( player.GameObject, null, player );
		}

		var area = new BBox( HoleBox.Mins.WithX( -128 ), TouchBox.Maxs + 16 ).Transform( WorldTransform );
		foreach ( var found in Scene.FindInPhysics( area ) )
		{
			var body = found.GetComponentInParent<Rigidbody>();
			if ( !Teleportable( body ) || !_seen.Add( body.GameObject ) ) continue;
			Simulate( body.GameObject, body, null );
		}

		// Owned objects that went out of reach entirely.
		_stale.Clear();
		foreach ( var go in _owned.Keys )
			if ( !_seen.Contains( go ) ) _stale.Add( go );
		foreach ( var go in _stale )
		{
			if ( go.IsValid() && _owned[go] is { } t && t.Body.IsValid() ) Simulate( go, t.Body, null );
			else Release( go );
		}

		if ( _owned.Count > 0 ) EnsureRemoteEnvironment();
		SetEnvironmentsActive( _owned.Count > 0 );
		UpdateShadows();
		UpdateRemoteClones();
	}

	/// <summary>Only single-body physics props can travel.</summary>
	static bool Teleportable( Rigidbody body ) => body.IsValid() && !body.IsProxy && body.MotionEnabled
		&& !body.Tags.Has( ShadowTag ) && !body.Tags.Has( FrameTag )
		&& !body.GetComponentInParent<PlayerController>().IsValid()
		&& body.GetComponentInParent<ModelPhysics>() is not { Bodies.Count: > 1 };

	static BBox Bounds( Rigidbody body, PlayerController player )
	{
		if ( player.IsValid() ) return player.BodyBox().Translate( player.WorldPosition );
		return body.PhysicsBody is { IsValid: true } physics ? physics.GetBounds() : body.GameObject.GetBounds();
	}

	void Simulate( GameObject go, Rigidbody body, PlayerController player )
	{
		var bounds = Bounds( body, player );
		var local = bounds.Transform( WorldTransform.ToLocal( global::Transform.Zero ) );
		var center = local.Center;
		var centerInFront = center.x >= 0;
		var touching = local.Overlaps( TouchBox );
		Owners.TryGetValue( go, out var owner );

		// Take over anything touching with its centre in front.
		if ( touching && centerInFront && owner != this )
		{
			if ( owner.IsValid() && owner.IsLinked && owner.WorldPosition.DistanceSquared( bounds.Center ) <= center.LengthSquared ) return;
			if ( owner.IsValid() ) owner.Release( go );
			Take( go, body, player );
			owner = this;
		}
		if ( owner != this ) return;

		// Cross when the centre is behind the plane, and in the hole.
		if ( !centerInFront && local.Overlaps( HoleBox ) && (!player.IsValid() || InHoleOutline( bounds.Center )) )
		{
			Teleport( go, body, player, bounds.Center );
			return;
		}

		if ( !touching && !local.Overlaps( HoleBox ) ) Release( go );
	}

	void Take( GameObject go, Rigidbody body, PlayerController player )
	{
		if ( _owned.ContainsKey( go ) || !IsLinked ) return;
		Owners[go] = this;
		go.Tags.Add( TravellerTag );
		EnsureLocalEnvironment();
		EnsureRemoteEnvironment();
		SetEnvironmentsActive( true );
		var traveller = new Traveller { Root = go, Body = body, Player = player };
		_owned[go] = traveller;
		if ( body.IsValid() ) traveller.Shadow = MakeClone( body.GameObject, ShadowTag, Through( body.WorldTransform ) );
		if ( !Application.IsDedicatedServer ) MakeGhost( traveller );
	}

	void Release( GameObject go )
	{
		if ( !_owned.Remove( go, out var traveller ) ) return;
		if ( Owners.TryGetValue( go, out var owner ) && owner == this ) Owners.Remove( go );
		if ( go.IsValid() && !Owners.ContainsKey( go ) ) go.Tags.Remove( TravellerTag );
		if ( traveller.Ghost.IsValid() ) traveller.Ghost.GameObject.Destroy();
		if ( traveller.Shadow.IsValid() ) traveller.Shadow.Destroy();
	}

	void ReleaseTravellers()
	{
		foreach ( var go in _owned.Keys.ToArray() ) Release( go );
	}

	void Teleport( GameObject go, Rigidbody body, PlayerController player, Vector3 center )
	{
		var exit = Linked;
		Release( go );

		if ( player.IsValid() )
		{
			var velocity = ThroughDirection( player.Body.IsValid() ? player.Body.Velocity : player.Velocity );
			var look = Through( new Transform( center, player.EyeAngles.ToRotation() ) ).Rotation;
			var angles = look.Angles();
			var roll = angles.roll;
			angles.pitch = Math.Clamp( angles.pitch, -89, 89 );
			angles.roll = 0;
			// Players keep an upright box: the centre goes through and the feet stay below it.
			if ( ForcesDuck( WorldRotation.Forward, exit.WorldRotation.Forward ) && !player.IsDucking )
			{
				center -= Vector3.Up * MathF.Sign( WorldRotation.Forward.z ) * ((player.CurrentHeight - player.DuckedHeight) * 0.5f);
				player.IsDucking = true;
				player.PreventGrounding( 0.1f );
			}
			if ( !player.ThirdPerson && !Application.IsDedicatedServer )
				TransferView( player, center, roll );
			var feet = ThroughPoint( center ) - player.BodyBox().Center;
			player.EyeAngles = angles;
			player.WorldPosition = feet;
			if ( player.Body.IsValid() ) player.Body.Velocity = ExitVelocity( velocity, exit, true );
			player.Transform.ClearInterpolation();
		}
		else if ( body.IsValid() )
		{
			var velocity = ThroughDirection( body.Velocity );
			if ( body.Gravity && IsFloor && exit.IsFloor && velocity.z > MinimumFloorToFloorExitSpeed )
			{
				// The centre has already fallen past the entrance this tick. Mirroring it above
				// the exit costs potential energy on both sides of the crossing.
				var depth = Vector3.Dot( WorldPosition - center, WorldRotation.Forward );
				var rise = depth * (WorldRotation.Forward.z + exit.WorldRotation.Forward.z);
				var gravity = Scene.PhysicsWorld.Gravity.z * body.GravityScale;
				velocity.z = MathF.Sqrt( MathF.Max( 0, velocity.z * velocity.z + 2 * gravity * rise ) );
			}
			var spin = ThroughDirection( body.AngularVelocity );
			go.WorldTransform = Through( go.WorldTransform );
			body.Velocity = ExitVelocity( velocity, exit, false );
			body.AngularVelocity = spin;
			go.GetComponent<EnergyPellet>()?.Crossed();
			go.Transform.ClearInterpolation();
		}

		exit.Take( go, body, player );
	}

	/// <summary>Portal curls the player up leaving a floor or ceiling for a wall.</summary>
	static bool ForcesDuck( Vector3 entry, Vector3 exit ) =>
		MathF.Abs( entry.z ) > 0.01f && !(MathF.Abs( entry.z ) > 0.99f && MathF.Abs( exit.z ) > 0.99f);

	/// <summary>Whether a point lines up with the hole, within the 98% Portal tests against.</summary>
	bool InHoleOutline( Vector3 point )
	{
		var local = WorldTransform.PointToLocal( point );
		return MathF.Abs( local.y ) <= HoleBox.Maxs.y && MathF.Abs( local.z ) <= HoleBox.Maxs.z;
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

	/// <summary>
	/// A physics stand-in for <paramref name="source"/> placed at <paramref name="at"/>, keyframed to follow it:
	/// a shadow clone, in Portal's terms.
	/// </summary>
	GameObject MakeClone( GameObject source, string tag, Transform at )
	{
		var colliders = source.GetComponents<Collider>().Where( c => c.Enabled && !c.IsTrigger ).ToArray();
		if ( colliders.Length == 0 ) return null;
		var go = new GameObject( false, $"{source.Name} (portal clone)" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.NetworkMode = NetworkMode.Never;
		go.Tags.Add( tag );
		go.Tags.Add( Tag );
		go.WorldTransform = at;
		var body = go.AddComponent<Rigidbody>();
		body.MotionEnabled = false;
		foreach ( var collider in colliders )
		{
			switch ( collider )
			{
				case ModelCollider model:
					go.AddComponent<ModelCollider>().Model = model.Model;
					break;
				case BoxCollider box:
					var b = go.AddComponent<BoxCollider>();
					b.Center = box.Center;
					b.Scale = box.Scale;
					break;
				case SphereCollider sphere:
					var s = go.AddComponent<SphereCollider>();
					s.Center = sphere.Center;
					s.Radius = sphere.Radius;
					break;
				case CapsuleCollider capsule:
					var c = go.AddComponent<CapsuleCollider>();
					c.Start = capsule.Start;
					c.End = capsule.End;
					c.Radius = capsule.Radius;
					break;
			}
		}
		go.Enabled = true;
		return go;
	}

	/// <summary>Keeps each simulated prop's clone out of the linked portal where the prop would be.</summary>
	void UpdateShadows()
	{
		foreach ( var traveller in _owned.Values )
		{
			if ( !traveller.Shadow.IsValid() || !traveller.Body.IsValid() ) continue;
			MoveClone( traveller.Shadow, Through( traveller.Body.WorldTransform ) );
		}
	}

	static void MoveClone( GameObject clone, Transform to )
	{
		if ( clone.GetComponent<Rigidbody>() is { PhysicsBody: { IsValid: true } physics } )
			physics.Move( to.WithScale( 1 ), Time.Delta );
		else clone.WorldTransform = to;
	}

	/// <summary>
	/// While this portal simulates something, the props in front of the linked portal are cloned in behind this one
	/// so objects extending through the opening collide with them.
	/// </summary>
	void UpdateRemoteClones()
	{
		_near.Clear();
		if ( _owned.Count > 0 )
		{
			foreach ( var found in Scene.FindInPhysics( Linked.SimulationBounds() ) )
			{
				var body = found.GetComponentInParent<Rigidbody>();
				if ( !body.IsValid() || !body.MotionEnabled || body.Tags.Has( ShadowTag ) || body.Tags.Has( FrameTag ) ) continue;
				if ( _owned.ContainsKey( body.GameObject ) || body.GetComponentInParent<PlayerController>().IsValid() ) continue;
				_near.Add( body );
			}
		}

		foreach ( var body in _remoteClones.Keys.Where( b => !_near.Contains( b ) || !b.IsValid() ).ToArray() )
		{
			if ( _remoteClones.Remove( body, out var clone ) && clone.IsValid() ) clone.Destroy();
		}
		foreach ( var body in _near )
		{
			var at = Linked.Through( body.WorldTransform );
			if ( !_remoteClones.TryGetValue( body, out var clone ) )
			{
				_remoteClones[body] = MakeClone( body.GameObject, FrameTag, at );
				continue;
			}
			if ( clone.IsValid() ) MoveClone( clone, at );
		}
	}

	void ClearRemoteClones()
	{
		foreach ( var clone in _remoteClones.Values ) if ( clone.IsValid() ) clone.Destroy();
		_remoteClones.Clear();
	}

	/// <summary>Draws a simulated object again where it comes out of the linked portal.</summary>
	void MakeGhost( Traveller traveller )
	{
		var source = traveller.Player.IsValid()
			? traveller.Player.Renderer
			: traveller.Root.GetComponentsInChildren<ModelRenderer>().FirstOrDefault( x => x.Enabled && x.Model.IsValid() );
		if ( !source.IsValid() ) return;
		var go = new GameObject( false, $"{traveller.Root.Name} (through portal)" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.NetworkMode = NetworkMode.Never;
		if ( source is SkinnedModelRenderer skinned )
		{
			var ghost = go.AddComponent<SkinnedModelRenderer>();
			ghost.Model = skinned.Model;
			ghost.MaterialGroup = skinned.MaterialGroup;
			traveller.Ghost = ghost;
		}
		else
		{
			var ghost = go.AddComponent<ModelRenderer>();
			ghost.CopyFrom( source );
			traveller.Ghost = ghost;
		}
		traveller.Source = source;
		traveller.Ghost.RenderOptions.Game = false;
		traveller.Ghost.RenderType = ModelRenderer.ShadowRenderType.Off;
		go.WorldTransform = Through( source.WorldTransform );
		go.Enabled = true;
	}

	/// <summary>Moves the ghosts with what they copy, at render time so they don't lag.</summary>
	void UpdateClones()
	{
		if ( !IsLinked ) return;
		foreach ( var traveller in _owned.Values )
		{
			var ghost = traveller.Ghost;
			var source = traveller.Source;
			if ( !ghost.IsValid() || !source.IsValid() ) continue;
			var bounds = source.Bounds.Transform( WorldTransform.ToLocal( global::Transform.Zero ) );
			// The portal camera sees the real player. Its eye is inside the exit copy in first person.
			ghost.RenderOptions.Game = !source.Tags.Has( "viewer" ) && bounds.Overlaps( HoleBox );
			if ( !ghost.RenderOptions.Game ) continue;

			var root = source.WorldTransform;
			ghost.WorldTransform = Through( root );
			ghost.Tint = source.Tint;
			// Bone merging pins the ghost to the original skeleton in world space.
			// Copy the pose relative to its root so the exit transform moves it too.
			if ( ghost is SkinnedModelRenderer copy && source is SkinnedModelRenderer skinned )
			{
				var pose = skinned.BoneWorldTransforms;
				var bones = copy.Model.Bones.AllBones;
				for ( int i = 0; i < pose.Length && i < bones.Count; ++i )
					copy.SetBoneTransform( bones[i], root.ToLocal( pose[i] ) );
			}
		}
	}
}
