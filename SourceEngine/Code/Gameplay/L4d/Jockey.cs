using Sandbox.Npcs;

namespace Source1.L4d;

[Title( "L4D2 Jockey" ), Category( "Left 4 Dead" )]
public sealed class Jockey : SpecialInfected
{
	protected override void OnDamaging( Component.IDamageable.DamageEvent damage )
	{
		// During a ride the motionless hull is positioned above the player
		// by script. It never landed, even if the motor reported a fall.
		var hit = damage.DamageInfo;
		if ( hit.Tags.Contains( "fall" ) && !hit.Attacker.IsValid() && !hit.Weapon.IsValid() &&
			GetComponent<JockeyLeap>()?.Mounted == true )
		{
			damage.Cancelled = true;
			return;
		}
		base.OnDamaging( damage );
	}

	private protected override bool Shoved( Vector3 away, bool forward )
	{
		GetComponent<JockeyLeap>()?.Release();
		return false;
	}
}

public sealed class JockeyLeap : InfectedCapture
{
	enum Phase { None, Leap, Ride }
	[Sync( SyncFlags.FromHost )] Phase State { get; set; }
	internal bool Mounted => State == Phase.Ride && Holding;
	const float HullLift = 74;
	Vector3? _restPosition;
	Hl2.Leap.Flight? _flight;
	string _leap, _ride;
	TimeUntil _steer;
	SoundHandle _rideSound;
	// z_jockey_leap_again_timer after a miss, z_leap_interval_post_ride after a rescue.
	protected override float Cooldown => State == Phase.Ride ? 6 : 5;

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_leap = sequences.FindActivity( "ACT_JOCKEY_POUNCE" );
		_ride = sequences.FindActivity( "ACT_TERROR_JOCKEY_RIDE" );
	}

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices => [(_leap, false), (_ride, true)];
	public override string Animation => State == Phase.Leap ? _leap : State == Phase.Ride ? _ride : null;

	// The ride clip is authored relative to the survivor's feet. Only the
	// physics hull needs clearance. Apply the same correction on proxies.
	protected override void OnUpdate()
	{
		if ( State != Phase.Ride ) StopRideSound();
		else if ( !Application.IsHeadless && !_rideSound.IsValid() && Sounds.Sound( "JockeyZombie.Ride", MountContent.Of( GameObject ) ) is { } sound )
			_rideSound = GameObject.PlaySound( sound );

		if ( !Npc.IsValid() ) return;
		var renderer = Npc.Renderer;
		if ( !renderer.IsValid() || renderer.GameObject == GameObject ) return;
		if ( State == Phase.Ride )
		{
			_restPosition ??= renderer.LocalPosition;
			renderer.LocalPosition = _restPosition.Value + Vector3.Down * HullLift;
		}
		else RestorePose();
	}

	// Its waves loop, so the ride has to end them.
	void StopRideSound()
	{
		_rideSound?.Stop();
		_rideSound = null;
	}

	void RestorePose()
	{
		if ( _restPosition is not { } rest ) return;
		if ( Npc.IsValid() && Npc.Renderer.IsValid() ) Npc.Renderer.LocalPosition = rest;
		_restPosition = null;
	}

	protected override void OnDisabled()
	{
		StopRideSound();
		RestorePose();
		base.OnDisabled();
	}

	void Land()
	{
		if ( _flight is { } flight && Npc.IsValid() ) Hl2.Leap.Land( Npc, flight );
		_flight = null;
	}

	protected override void ResetAttack()
	{
		Land();
		RestorePose();
		State = Phase.None;
	}

	const float LeapSpeed = 400, LeapLift = 280;
	static readonly BBox LeapHull = new( new Vector3( -13, -13, 2 ), new Vector3( 13, 13, 72 ) );

	protected override bool PathClear( GameObject target )
	{
		// A ray to the player's chest can pass beneath a lintel that stops
		// the rising rider. Sweep the leap until first attachment range.
		var delta = (target.WorldPosition - WorldPosition).WithZ( 0 );
		var duration = System.MathF.Max( 0, delta.Length - 40 ) / LeapSpeed;
		var velocity = delta.Normal * LeapSpeed + Vector3.Up * LeapLift;
		var previous = WorldPosition;
		for ( var i = 1; i <= 4 && duration > 0; i++ )
		{
			var t = duration * i / 4;
			var point = WorldPosition + velocity * t + Scene.PhysicsWorld.Gravity * (0.5f * t * t);
			if ( Scene.Trace.Box( LeapHull, previous, point ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "playercontroller", "trigger", "ragdoll" ).Run().Hit ) return false;
			previous = point;
		}
		return true;
	}

	public override bool Think( GameObject target )
	{
		if ( State == Phase.Ride ) return Ride();
		if ( State == Phase.None )
		{
			if ( !CanLaunch( target, 200 ) ) return false;
			Npc.Movement?.Stop();
			State = Phase.Leap;
			PlaySound( "JockeyZombie.Pounce" );
			_flight = Hl2.Leap.TakeOff( Npc, Direction * LeapSpeed + Vector3.Up * LeapLift );
			return true;
		}

		foreach ( var p in ((Jockey)Npc).Survivors() )
		{
			if ( !CanTake( p.GameObject ) || SpecialInfected.Range( WorldPosition + Vector3.Up * 16, p.GameObject ) > (Started < 0.4f ? 40 : 60)
				|| !Visible( p.GameObject ) || !Take( p.GameObject, true ) ) continue;
			Land();
			State = Phase.Ride;
			_steer = 0;
			return Ride();
		}
		if ( Started > 2 || Started > 0.15f && Npc.IsOnGround ) Release();
		return State != Phase.None;
	}

	bool Ride()
	{
		if ( !Holding )
		{
			Release();
			return false;
		}
		var position = Victim.WorldPosition;
		if ( _steer <= 0 )
		{
			_steer = 0.4f;
			// Steer away from the closest rescuer. Turn aside if the chosen route runs into a wall.
			var other = ((Jockey)Npc).Survivors().Where( p => CanTake( p.GameObject ) && p.WorldPosition.Distance( position ) <= 800 )
				.MinBy( p => p.WorldPosition.DistanceSquared( position ) );
			if ( Direction == Vector3.Zero ) Direction = WorldRotation.Forward;
			if ( other.IsValid() ) Direction = (position - other.WorldPosition).WithZ( 0 ).Normal;
			var start = position + Vector3.Up * 32;
			var clear = false;
			for ( var i = 0; i < 4; i++ )
			{
				var ahead = start + Direction * 80;
				if ( !Scene.Trace.Box( 24, start, ahead ).WithTag( "world" ).Run().Hit &&
					Scene.Trace.Ray( ahead, ahead + Vector3.Down * 80 ).IgnoreGameObjectHierarchy( GameObject )
						.WithoutTags( "player", "playercontroller", "trigger", "npc" ).Run().Hit )
				{
					clear = true;
					break;
				}
				Direction = Rotation.FromYaw( 90 ) * Direction;
			}
			Victim.Goal = clear ? Direction * 250 : Vector3.Zero;
			WorldRotation = Rotation.LookAt( Direction );
		}
		// Keep the collision hull above the survivor while the model straddles their shoulders.
		WorldPosition = position + Vector3.Up * HullLift - WorldRotation.Forward * 8;
		if ( NextDamage <= 0 )
		{
			NextDamage = 1;
			Hurt( Victim.GameObject, 4 );
		}
		return true;
	}
}
