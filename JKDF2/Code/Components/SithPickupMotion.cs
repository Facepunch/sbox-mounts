using System;

namespace SithEngine;

/// <summary>
/// Shared JKDF2 pickup / dropped-weapon motion controller.
/// Handles JkPickup (upright 90°/s spin, noclip pass-through), Hover (spin + bob),
/// PhysicsProp (full Rigidbody), and kinematic gravity drop arcs (matching JKDF2 _droppowerup physflags=0x41).
/// </summary>
[Title( "Sith Pickup Motion" )]
[Category( "Sith Engine" )]
[Icon( "autorenew" )]
[Library( "sith_pickup_motion" )]
public sealed class SithPickupMotion : Component
{
	[Property, Sync, ClientEditable, Title( "Mode" ), Group( "Pickup" )]
	public SithPickupMode Mode { get; set; } = SithPickupMode.JkPickup;

	[Property] public float MassKg { get; set; } = 2f;
	[Property] public float SpinSpeed { get; set; } = 90f;
	[Property] public float BobAmplitude { get; set; } = 4f;
	[Property] public float BobFrequency { get; set; } = 2.5f;
	[Property] public float FloorClearance { get; set; } = 8f;
	[Property] public float DropGravity { get; set; } = 1000f;

	/// <summary>Set true while a weapon is carried in a player's inventory.</summary>
	public bool Suspended { get; set; }

	private Rigidbody _body;
	private Vector3 _anchorPosition;
	private float _lastBobOffset;
	private bool _liftedForHover;
	private SithPickupMode _appliedMode;
	private bool _initialized;

	private bool _falling;
	private Vector3 _dropVelocity;

	protected override void OnStart()
	{
		_body = Components.Get<Rigidbody>( FindMode.EverythingInSelf );
		if ( !Suspended )
			ApplyMode( Mode, isInitial: true );
	}

	/// <summary>
	/// Launches this pickup/weapon along a kinematic gravity arc that stays upright, spins at 90°/s,
	/// ignores players and bullets, and settles cleanly onto the floor in JkPickup mode.
	/// </summary>
	public void LaunchDropArc( Vector3 initialVelocity, float? floorClearance = null )
	{
		Suspended = false;
		if ( floorClearance.HasValue )
			FloorClearance = floorClearance.Value;

		_body ??= Components.Get<Rigidbody>( FindMode.EverythingInSelf );
		ApplyMode( Mode, isInitial: false );

		if ( Mode == SithPickupMode.PhysicsProp )
		{
			_falling = false;
			if ( _body.IsValid() )
			{
				_body.MotionEnabled = true;
				_body.Velocity = initialVelocity;
				_body.AngularVelocity = Vector3.Random * 8f;
			}
			return;
		}

		_falling = true;
		_dropVelocity = initialVelocity;
		_lastBobOffset = 0f;
		WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
	}

	protected override void OnFixedUpdate()
	{
		if ( Suspended || IsProxy || !_falling || Mode == SithPickupMode.PhysicsProp )
			return;

		float dt = Time.Delta;
		_dropVelocity += Vector3.Down * (DropGravity * dt);

		var from = WorldPosition;
		var step = _dropVelocity * dt;
		if ( step.LengthSquared <= 1e-6f )
			return;

		var to = from + step;
		var hit = Scene.Trace.Sphere( 6f, from, to )
			.WithoutTags( "playercontroller", "noclip", "npc" )
			.IgnoreGameObjectHierarchy( GameObject )
			.Run();

		if ( !hit.Hit )
		{
			WorldPosition = to;
			return;
		}

		var normal = hit.Normal.LengthSquared > 1e-4f ? hit.Normal.Normal : Vector3.Up;
		if ( normal.z > 0.6f )
		{
			WorldPosition = hit.EndPosition + Vector3.Up * MathF.Max( 2f, FloorClearance );
			_dropVelocity = Vector3.Zero;
			_falling = false;
			_anchorPosition = WorldPosition;
			_lastBobOffset = 0f;
			return;
		}

		// Deflect gently off walls while continuing to fall.
		WorldPosition = hit.EndPosition + normal * 1f;
		var horiz = _dropVelocity.WithZ( 0f );
		var reflected = Vector3.Reflect( horiz, normal.WithZ( 0f ).LengthSquared > 1e-4f ? normal.WithZ( 0f ).Normal : Vector3.Forward ) * 0.35f;
		_dropVelocity = new Vector3( reflected.x, reflected.y, _dropVelocity.z );
	}

	protected override void OnUpdate()
	{
		if ( Suspended )
		{
			_falling = false;
			return;
		}

		if ( !_initialized || Mode != _appliedMode )
			ApplyMode( Mode, isInitial: !_initialized );

		if ( IsProxy || Mode == SithPickupMode.PhysicsProp )
			return;

		if ( !_falling && Mode == SithPickupMode.Hover )
		{
			var expectedPos = _anchorPosition + Vector3.Up * _lastBobOffset;
			var externalDelta = WorldPosition - expectedPos;
			if ( externalDelta.LengthSquared > 1e-4f )
				_anchorPosition += externalDelta;

			_lastBobOffset = MathF.Sin( Time.Now * BobFrequency ) * BobAmplitude;
			WorldPosition = _anchorPosition + Vector3.Up * _lastBobOffset;
		}

		WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() + SpinSpeed * Time.Delta );
	}

	public void ApplyModeNow( bool isInitial = false )
	{
		_body ??= Components.Get<Rigidbody>( FindMode.EverythingInSelf );
		ApplyMode( Mode, isInitial );
	}

	private void ApplyMode( SithPickupMode mode, bool isInitial )
	{
		var previousMode = _appliedMode;
		_appliedMode = mode;
		_initialized = true;

		bool isPhysics = mode == SithPickupMode.PhysicsProp;
		float mass = MassKg > 0f ? MassKg : 2f;

		GameObject.Tags.Set( "noclip", mode == SithPickupMode.JkPickup );

		if ( _body.IsValid() )
		{
			_body.MassOverride = mass;
			_body.MotionEnabled = isPhysics;
			if ( !isPhysics )
			{
				_body.Velocity = Vector3.Zero;
				_body.AngularVelocity = Vector3.Zero;
			}
			else if ( _body.PhysicsBody.IsValid() )
			{
				_body.PhysicsBody.Sleeping = false;
			}
		}

		if ( IsProxy )
			return;

		if ( mode == SithPickupMode.Hover )
		{
			bool shouldLift = !isInitial && previousMode != SithPickupMode.Hover;
			_anchorPosition = shouldLift ? WorldPosition + Vector3.Up * 8f : WorldPosition;
			_liftedForHover = shouldLift;
			_lastBobOffset = 0f;
			WorldPosition = _anchorPosition;
			WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		}
		else if ( mode == SithPickupMode.JkPickup )
		{
			if ( !isInitial && previousMode == SithPickupMode.Hover )
				WorldPosition = _liftedForHover ? _anchorPosition - Vector3.Up * 8f : _anchorPosition;

			_liftedForHover = false;
			_lastBobOffset = 0f;
			_anchorPosition = WorldPosition;
			WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		}
		else
		{
			_falling = false;
			_liftedForHover = false;
			_lastBobOffset = 0f;
		}
	}
}
