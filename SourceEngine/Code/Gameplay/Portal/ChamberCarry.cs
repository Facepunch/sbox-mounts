using System;

namespace Source1.Portals;

/// <summary>
/// Portal's use-to-carry puzzle objects. A world-space grab joint would pull the
/// cube back through the wall on the step when it crosses ahead of its holder.
/// </summary>
[Hide]
public sealed class ChamberCarry : Component, Component.IPressable, IMapOutputs
{
	[Property] public Doo OnPlayerPickup { get; set; }
	[Property] public Doo OnPhysGunPickup { get; set; }
	[Property] public Doo OnPhysGunDrop { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnPlayerPickup = output( "OnPlayerPickup", true );
		OnPhysGunPickup = output( "OnPhysGunPickup", true );
		OnPhysGunDrop = output( "OnPhysGunDrop", true );
	}

	[Sync( SyncFlags.FromHost )] public PlayerController Carrier { get; private set; }

	const float Clearance = 40;
	const float MaxSpeed = 1000;
	const float MaxSpin = 12;

	PhysicsOwnership _borrowed;
	Rigidbody _restoreImpact;
	PortalSurface _through;
	int _linkVersion;
	float _yaw, _error;
	Rotation _offset;
	float _distance;
	Vector3 _lastTarget;
	TimeSince _held;
	ulong _pressedFrame;

	bool CanLift( Rigidbody body ) => body.IsValid() && (body.MotionEnabled || GetComponent<ChamberCore>().IsValid());

	bool IPressable.CanPress( IPressable.Event e ) => Carrier.IsValid() ? Carrier == e.Source
		: CanLift( GetComponent<Rigidbody>() );

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		new( Carrier.IsValid() ? "Drop" : "Pick up", "pan_tool", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( e.Source is not PlayerController player ) return false;
		_pressedFrame = Application.FrameCount;
		Use( player );
		return true;
	}

	// Both the controller and the host trace the actual use ray. Its length
	// includes the distance to the first opening as well as the exit segment.
	internal static ChamberCarry FindThroughPortal( PlayerController player, out PortalSurface portal )
	{
		portal = null;
		if ( player.Scene.Get<PortalSurface>() is not { } path ) return null;
		var ray = player.EyeTransform.ForwardRay;
		var length = player.ReachLength * MathF.Abs( player.WorldTransform.UniformScale );
		var trace = player.Scene.Trace.Ray( ray.Position, ray.Position + ray.Forward * length )
			.IgnoreGameObjectHierarchy( player.GameObject )
			.WithoutTags( "trigger", PortalSurface.ShadowTag, PortalSurface.FrameTag );
		portal = path.TraceOpening( trace, ray, length, 0, out _, out var exit, out var travelled );
		if ( portal is null || travelled >= length ) return null;

		var hit = trace.FromTo( exit.Position, exit.Position + exit.Forward * (length - travelled) ).Run();
		if ( !hit.Hit || hit.StartedSolid ) return null;
		var carry = hit.GameObject?.GetComponentInParent<ChamberCarry>();
		return carry is { Active: true } && carry.CanLift( carry.GetComponent<Rigidbody>() ) ? carry : null;
	}

	[Rpc.Host]
	void Use( PlayerController player )
	{
		if ( !player.IsValid() ) return;
		if ( Rpc.Caller is { } caller && caller != (player.Network.Owner ?? Connection.Local) ) return;
		if ( Carrier.IsValid() )
		{
			if ( Carrier == player ) Drop();
			return;
		}

		var body = GetComponent<Rigidbody>();
		if ( !CanLift( body ) || !body.PhysicsBody.IsValid() || player.GroundObject == GameObject ) return;
		if ( Scene.GetAllComponents<ChamberCarry>().Any( c => c.Carrier == player ) ) return;
		var eye = player.EyeTransform;
		var rotation = body.WorldRotation;
		var center = body.PhysicsBody.MassCenter;
		var target = FindThroughPortal( player, out var portal );
		if ( portal is not null )
		{
			// Both ends can be in the same room. Never fall back to the direct
			// distance if the use ray went through the opening and missed.
			if ( target != this ) return;
			eye = portal.Through( eye );
			rotation = portal.Linked.Through( body.WorldTransform ).Rotation;
		}
		else
		{
			var hit = Scene.Trace.Ray( eye.Position, center ).IgnoreGameObjectHierarchy( player.GameObject )
				.WithoutTags( "trigger", PortalSurface.ShadowTag, PortalSurface.FrameTag ).Run();
			if ( hit.GameObject != GameObject ) return;
		}

		var reach = body.PhysicsBody.FindClosestPoint( eye.Position );
		if ( reach.Distance( eye.Position ) > player.ReachLength * MathF.Abs( player.WorldTransform.UniformScale ) ) return;
		if ( !PhysicsOwnership.TryBorrow( body, GameObject, out _borrowed ) ) return;

		GetComponent<ChamberCore>()?.PickedUp();
		Carrier = player;
		if ( portal is not null ) TrackOpening( portal );
		if ( body.EnableImpactDamage )
		{
			body.EnableImpactDamage = false;
			_restoreImpact = body;
		}
		_distance = Clearance + (center - reach).Dot( eye.Forward );
		_yaw = player.EyeAngles.yaw;
		_offset = AlignPickup( Rotation.FromYaw( -_yaw ) * rotation );
		_lastTarget = center;
		_held = 0;
		_error = 0;
		RunDoo( OnPlayerPickup, c => c.SetArgument( "user", player.GameObject ) );
		RunDoo( OnPhysGunPickup, c => c.SetArgument( "user", player.GameObject ) );
	}

	// Source's use pickup squares nearby axes to the holder, starting with
	// the vertical axis. This keeps a cube face steady for pellet deflections.
	static Rotation AlignPickup( Rotation rotation )
	{
		Align( rotation.Up );
		Align( rotation.Left );
		Align( rotation.Forward );
		return rotation;

		void Align( Vector3 axis )
		{
			const float cos30 = 0.8660254f;
			for ( int i = 0; i < 3; i++ )
			{
				if ( MathF.Abs( axis[i] ) <= cos30 ) continue;
				var aligned = Vector3.Zero;
				aligned[i] = MathF.Sign( axis[i] );
				rotation = Rotation.FromToRotation( axis, aligned ) * rotation;
				return;
			}
		}
	}

	// Track which opening actually separated the pair. Choosing by distance
	// alone can switch the target to an unrelated portal around a corner.
	internal void Crossed( PortalSurface from )
	{
		if ( !Carrier.IsValid() ) return;
		_lastTarget = from.ThroughPoint( _lastTarget );
		TrackOpening( from );
	}

	void TrackOpening( PortalSurface from )
	{
		if ( _through is null )
		{
			_through = from;
			_linkVersion = from.LinkVersion;
		}
		else if ( _through == from.Linked && _through.LinkVersion == _linkVersion ) _through = null;
		else Drop();
	}

	internal void CarrierCrossed( PortalSurface from )
	{
		_yaw = Carrier.EyeAngles.yaw;
		TrackOpening( from.Linked );
	}

	protected override void OnUpdate()
	{
		// The other end may be outside the controller's use range.
		if ( !Carrier.IsValid() || Carrier.IsProxy || Carrier.Hovered == this || Application.FrameCount == _pressedFrame ) return;
		if ( !string.IsNullOrWhiteSpace( Carrier.UseButton ) && Input.Pressed( Carrier.UseButton ) ) Use( Carrier );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Carrier is null ) return;
		var body = GetComponent<Rigidbody>();
		if ( !Carrier.IsValid() || !Carrier.Active || !body.IsValid() || !body.MotionEnabled || !body.PhysicsBody.IsValid()
			|| Carrier.GroundObject == GameObject || Npcs.HealthOf( Carrier.GameObject ) is { Health: <= 0 } )
		{
			Drop();
			return;
		}

		// The same surface component can be reused when either end moves.
		if ( _through is not null && (!_through.IsValid() || !_through.IsLinked || _through.LinkVersion != _linkVersion) )
		{
			Drop();
			return;
		}

		// Sweep a sharp turn around the holder instead of pulling through their body.
		var angles = Carrier.EyeAngles;
		var turn = MaxSpin.RadianToDegree() * Time.Delta;
		_yaw = Angles.NormalizeAngle( _yaw + Math.Clamp( Angles.NormalizeAngle( angles.yaw - _yaw ), -turn, turn ) );
		var direction = new Angles( Math.Clamp( angles.pitch, -75, 75 ), _yaw, 0 ).Forward;
		var offset = direction * _distance;
		var radius = Carrier.BodyRadius * MathF.Sqrt( 2 ) + (_distance - Clearance);
		var horizontal = offset.WithZ( 0 );
		if ( horizontal.Length < radius ) offset = (horizontal.Normal * radius).WithZ( offset.z );
		// A teleport can happen earlier in this physics tick. The cached camera
		// eye still belongs to the previous room until the next view update.
		var eye = Carrier.Mode?.CalculateEyeTransform().Position ?? Carrier.EyeTransform.Position;
		var target = new Transform( eye + offset, Rotation.FromYaw( _yaw ) * _offset );
		if ( _through is not null ) target = _through.Through( target );

		// Source tests how closely the previous physics step reached its
		// target. Measuring against the new eye position counts the holder's
		// movement as error, so a fast fall can shake a free cube loose.
		var center = body.PhysicsBody.MassCenter;
		if ( _held > 1 )
		{
			var error = _lastTarget.Distance( center );
			if ( error > MaxSpeed * Time.Delta ) error *= 0.5f;
			_error = float.Lerp( _error, error, MathF.Min( Time.Delta, 1 ) );
		}

		_lastTarget = target.Position;
		var delta = target.Position - center;
		if ( _error > 12 || delta.Length > 2 * _distance )
		{
			Drop();
			return;
		}

		// A wall can stop the prop while the target continues around the
		// player. Keep the correction on the near side of the holder.
		if ( _through is null )
		{
			var away = (center - eye).WithZ( 0 );
			var normal = away.Normal;
			var inward = delta.Dot( normal );
			var limit = MathF.Min( 0, radius - away.Length );
			if ( inward < limit ) delta += normal * (limit - inward);
		}

		body.Velocity = ShadowController.Velocity( body.Velocity, delta, MaxSpeed, MaxSpeed * 2, 0.06f );
		var spin = ShadowController.AngularError( body.WorldRotation, target.Rotation );
		body.AngularVelocity = ShadowController.Velocity( body.AngularVelocity, spin, MaxSpin, MaxSpin * 2, 0.06f );
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost && Carrier is not null ) Drop();
	}

	void Drop()
	{
		var player = Carrier;
		Carrier = null;
		_through = null;
		if ( _restoreImpact.IsValid() ) _restoreImpact.EnableImpactDamage = true;
		_restoreImpact = null;
		_borrowed?.Release();
		_borrowed = null;
		if ( player.IsValid() ) RunDoo( OnPhysGunDrop, c => c.SetArgument( "user", player.GameObject ) );
	}
}
