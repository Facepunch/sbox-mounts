using System;
using Sandbox.Movement;
using Sandbox.Npcs;

namespace Source1;

[Hide]
public sealed class PushTrigger : PlayerTrigger, IScenePhysicsEvents
{
	[Property, Sync( SyncFlags.FromHost )] public Vector3 Direction { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public bool Once { get; set; }
	[Property] public bool UseMass { get; set; }
	[Property] public bool FallingOnly { get; set; }
	[Property] public float FallSpeedThreshold { get; set; }

	readonly List<(Rigidbody Body, Vector3 Velocity, float Speed)> _baseVelocities = [];
	protected override bool TrackClientTouches => !Once;

	internal override Doo.Block BuildInput( string input, string parameter )
	{
		if ( input.Equals( "SetPushDirection", StringComparison.OrdinalIgnoreCase ) && Vector3.TryParse( parameter, out var angles ) )
			return this.Call( nameof( SetPushDirection ), new Doo.LiteralExpression { LiteralValue = angles } );
		return base.BuildInput( input, parameter );
	}

	public void SetPushDirection( Vector3 angles ) =>
		Direction = WorldRotation.Inverse * Rotation.From( new Angles( angles.x, angles.y, angles.z ) ).Forward;

	protected override void ActivateActor( GameObject actor )
	{
		if ( !Once || GameObject.IsDestroyed || actor.GetComponent<Rigidbody>() is not { MotionEnabled: true } body ) return;
		var velocity = WorldRotation * Direction * Speed;
		if ( body.IsProxy && body.Network.Owner is { } owner )
		{
			using var recipient = Rpc.FilterInclude( owner );
			LaunchOwner( body, velocity );
		}
		else Launch( body, velocity );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void LaunchOwner( Rigidbody body, Vector3 velocity )
	{
		if ( body.IsValid() && !body.IsProxy ) Launch( body, velocity );
	}

	static void Launch( Rigidbody body, Vector3 velocity )
	{
		body.Velocity += velocity;
		if ( velocity.z > 0 ) body.GetComponent<PlayerController>()?.PreventGrounding( Time.Delta );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Once || Disabled || Occupants.Count == 0 ) return;
		var direction = WorldRotation * Direction;
		foreach ( var actor in Occupants )
		{
			if ( !actor.IsValid() || actor.GetComponent<Rigidbody>() is not { IsProxy: false, MotionEnabled: true } body ) continue;
			var player = actor.GetComponent<PlayerController>();
			if ( !player.IsValid() && !actor.GetComponent<BaseNpc>().IsValid() )
			{
				body.ApplyForce( direction * Speed * (UseMass ? body.Mass : 100f) );
				continue;
			}

			var velocity = direction * Speed;
			if ( FallingOnly && player.IsValid() )
			{
				if ( player.Mode is not MoveModeWalk || player.IsOnGround || body.Velocity.z > FallSpeedThreshold ) continue;
				velocity = direction * body.Velocity.Length;
			}
			if ( velocity.z > 0 && player is { IsOnGround: true } )
			{
				player.PreventGrounding( Time.Delta );
				player.WorldPosition += Vector3.Up;
			}
			// Apply base velocity before the walk step. Friction and acceleration
			// act on motion relative to the push. The controller refreshes ground
			// velocity from the supporting surface after each physics step.
			var horizontal = velocity.WithZ( 0 );
			if ( player is { IsOnGround: true } && !horizontal.IsNearZeroLength )
			{
				StepAlongPush( player, (body.Velocity - player.GroundVelocity + horizontal) * Time.Delta );
				player.GroundVelocity += horizontal;
			}
			_baseVelocities.Add( (body, horizontal, body.Velocity.Dot( horizontal.Normal )) );
			body.Velocity += velocity.WithZ( velocity.z * Time.Delta );
		}
	}

	// The walk controller steps only along ground-relative motion. Check the
	// path of the push too, leaving horizontal travel to the physics solver.
	static void StepAlongPush( PlayerController player, Vector3 displacement )
	{
		if ( player.Mode is not MoveModeWalk { StepUpHeight: > 0 } walk ) return;
		var from = player.WorldPosition;
		var to = from + displacement.WithZ( 0 );
		var obstruction = player.TraceBody( from, to );
		if ( !obstruction.Hit || obstruction.StartedSolid || obstruction.Normal.z > 0 ) return;

		var lift = Vector3.Up * walk.StepUpHeight;
		if ( player.TraceBody( from, from + lift ).Hit || player.TraceBody( from + lift, to + lift ).Hit ) return;
		var floor = player.TraceBody( to + lift, to );
		if ( !floor.Hit || floor.StartedSolid || Vector3.GetAngle( floor.Normal, Vector3.Up ) > walk.GroundAngle ) return;
		player.WorldPosition = from.WithZ( floor.EndPosition.z );
	}

	void IScenePhysicsEvents.PostPhysicsStep()
	{
		foreach ( var (body, velocity, speed) in _baseVelocities )
		{
			// Source carries base velocity into free movement when a player
			// leaves the trigger. Only subtract it while the push continues.
			if ( !body.IsValid() || velocity.IsNearZeroLength || !Occupants.Contains( body.GameObject ) ) continue;

			// A wall or a moving support may already have absorbed the push.
			// Removing it again would launch the rider in the opposite direction.
			var direction = velocity.Normal;
			var available = body.Velocity.Dot( direction ) - MathF.Min( 0, speed );
			body.Velocity -= direction * available.Clamp( 0, velocity.Length );
		}
		_baseVelocities.Clear();
	}
}
