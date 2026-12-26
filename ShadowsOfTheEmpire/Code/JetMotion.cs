using Sandbox;
using Sandbox.Movement;
using System;

namespace ShadowsOfTheEmpire;

// The owning controller solves contacts. Never add stock walking acceleration,
// jumping or gravity on top of the PC acceleration step.
public sealed class JetMotion : MoveMode
{
	internal Jetpack Pack;
	public override int Score( PlayerController controller ) =>
		Pack.IsValid() && Pack.Flying && !controller.IsSwimming ? 500 : -1;
	public override bool AllowGrounding => false;
	public override bool AllowFalling => false;
	public override void UpdateRigidBody( Rigidbody body )
	{
		body.Gravity = false;
		body.LinearDamping = 0;
		body.AngularDamping = 1;
	}

	public override void AddVelocity()
	{
		if ( !IsProxy && Pack.IsValid() && Pack.Flying ) Pack.Drive( Controller );
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input ) => Vector3.Zero;

	protected override void OnUpdateAnimatorState( SkinnedModelRenderer renderer )
	{
		renderer.Animation.Parameters.TrySet( "b_grounded", false );
		renderer.Animation.Parameters.TrySet( "duck", 0f );
	}
}

internal struct JetFlight
{
	internal float Fuel;
	internal int Seed;
	internal float Roll()
	{
		Seed = unchecked( Seed * 1103515245 + 12345 );
		return MathF.Abs( (float)Seed ) / 2147483648f;
	}

	// 4486F7, 449927..449D7A. Velocity is in PC units per second.
	internal Vector3 Step( Vector3 velocity, float height, bool thrust )
	{
		velocity *= .95f;
		velocity.z -= 15 * .02f;
		bool low = height < 4;
		Fuel = Math.Max( 0, Fuel - .02f );
		if ( low )
		{
			Fuel = Math.Max( 0, Fuel - .02f );
			velocity.z += (4-height) * .5f + Roll() * .2f;
		}
		if ( thrust )
		{
			Fuel = Math.Max( 0, Fuel - .2f );
			if ( velocity.z < 20 ) velocity.z += 2 + Roll() * .2f;
		}
		return velocity;
	}

	// 449927..449BD0. The wet branch retains powered movement, but skips
	// all three dry fuel charges. Thrust is tested before charging.
	internal Vector3 Swim( Vector3 velocity, float height, bool thrust, bool malfunction = false )
	{
		if ( height < 0 && velocity.z < 0 ) velocity.z = 0;
		velocity *= .95f;
		Fuel = Math.Min( 100, (float)(Fuel + (malfunction ? .00025 : 2.5) * .02) );
		velocity.z = (float)(velocity.z - 3.75 * .02);
		if ( height < .5f ) velocity.z += (.5f-height) * .5f + Roll() * .2f;
		if ( thrust && velocity.z < 20 ) velocity.z += 2 + Roll() * .2f;
		return velocity;
	}

	internal Vector3 Accelerate( Vector3 velocity, Vector3 input, Rotation yaw )
	{
		if ( velocity.x * velocity.x + velocity.y * velocity.y >= 225 ) return velocity;
		float Axis( float value, float roll ) => value * (1.2f + .2f * roll);
		float forward = input.x == 0 ? 0 : Axis( input.x, Roll() );
		float side = input.y == 0 ? 0 : Axis( input.y, Roll() );
		return velocity + yaw * new Vector3( forward, side, 0 );
	}
}

public sealed partial class Jetpack
{
	const float Unit = PcMeshes.Scale;
	JetFlight flight = new() { Fuel = 100 };
	NpcClock clock;
	bool latched, armed;
	float hoverUntil;
	float opacity = 1;
	internal bool InWater;
	internal float WaterPhase;
	[Sync] public bool Swimming { get; private set; }

	FootWeapon weapon;
	bool UsingSote()
	{
		if ( weapon.IsValid() && weapon.EquippedBy( attached ) ) return true;
		weapon = null;
		foreach ( var gun in attached.GetComponentsInChildren<FootWeapon>() )
			if ( gun.EquippedBy( attached ) ) { weapon = gun; return true; }
		return false;
	}

	void Control()
	{
		if ( !attached.UseInputControls || attached.IsSwimming ||
			attached.GetComponentInParent<BaseChair>().IsValid() ||
			attached.Mode is {} mode && mode != motion && mode.Score( attached ) >= 500 )
		{
			Swimming = Flying = Thrust = latched = armed = false;
			hoverUntil = 0;
			return;
		}
		ApplyWaterInput( InWater, Input.Down( "Jump" ), Input.Pressed( "Jump" ),
			Input.Pressed( "attack2" ), attached.IsOnGround, Time.Now, Time.Delta );
	}

	internal void LeaveWaterScene()
	{
		InWater = false;
		if ( !Swimming ) return;
		Swimming = Flying = Thrust = latched = armed = false;
		hoverUntil = 0;
	}

	void ApplyWaterInput( bool wet, bool jump, bool pressed, bool toggle, bool grounded, float now, float dt )
	{
		if ( wet )
		{
			Swimming = Flying = true;
			Thrust = jump && flight.Fuel >= 5.99f;
			armed = false;
			hoverUntil = 0;
			opacity = 1;
			return;
		}
		// 446448 clears wet (400h) independently of power (200h).
		// 444417 keeps power with fuel. Do not require another press.
		Swimming = false;
		ApplyInput( jump, pressed, toggle, grounded, now, dt );
	}

	void ApplyInput( bool jump, bool pressed, bool toggle, bool grounded, float now, float dt )
	{
		if ( !jump && !grounded ) armed = true;
		if ( grounded ) armed = false;
		if ( toggle && UsingSote() )
		{
			latched = !Flying && flight.Fuel > 0;
			Flying = latched;
		}
		else if ( latched && !UsingSote() ) Flying = latched = false;
		else if ( !latched )
		{
			// Double-jump controls keep the motor armed briefly after thrust ends.
			// An ordinary ground jump never starts this timer.
			if ( Flying && !jump )
			{
				if ( hoverUntil == 0 ) hoverUntil = now + .75f;
				if ( now >= hoverUntil ) Flying = false;
			}
			else if ( armed && pressed && flight.Fuel > 0 )
			{
				Flying = true;
				armed = false;
			}
		}
		if ( flight.Fuel <= 0 ) Flying = latched = false;
		if ( !Flying || jump || latched ) hoverUntil = 0;
		Thrust = Flying && jump && flight.Fuel >= 5.99f;
		// 44C798..44C838 bypasses recharge while airborne (Humn flag 08000000).
		if ( !Flying && grounded ) flight.Fuel = Math.Min( 100, flight.Fuel + (Malfunction ? .001f : 10) * dt );
		opacity = Flying || flight.Fuel < 100 ? 1 : Math.Max( 0, opacity - .1f * dt );
	}

	internal void Drive( PlayerController player )
	{
		int steps = clock.Steps( Time.Delta );
		if ( steps == 0 ) return;
		var start = player.WorldPosition;
		var floor = Scene.Trace.Ray( start, Swimming ? start.WithZ( -200 * Unit ) : start - Vector3.Up * (4 * Unit) )
			.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		if ( Swimming && (!floor.Hit || floor.EndPosition.z <= -200 * Unit) ) return;
		float height = floor.Hit ? Math.Max( 0, start.z-floor.EndPosition.z ) / Unit : 4;
		var velocity = player.Body.Velocity / Unit;
		var yaw = Rotation.FromYaw( player.EyeAngles.yaw );
		for ( int i = 0; i < steps; i++ )
		{
			velocity = Swimming ? flight.Swim( velocity, height, Thrust && flight.Fuel >= 5.99f, Malfunction )
				: flight.Step( velocity, height, Thrust && flight.Fuel >= 5.99f );
			velocity = flight.Accelerate( velocity, Input.AnalogMove, yaw );
		}
		player.Body.Velocity = velocity * Unit;
	}
}
