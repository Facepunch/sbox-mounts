namespace IdTech3.jedi;

/// <summary>Client presentation state shared by a player's Jedi weapons.</summary>
[Hide]
public sealed class JediWeaponMotion : Component
{
	public PlayerController Controller
	{
		get; set;
	}
	public float Speed
	{
		get; private set;
	}
	public int BobCycle => (int)cycle & 255;
	public float LandingChange
	{
		get; private set;
	}
	public float LandingAge => landingAge;
	private float cycle;
	private float previousFallSpeed;
	private bool grounded, initialized;
	private TimeSince landingAge = 10;
	private TimeSince pickupAge = 10;
	public float PickupScale => pickupAge > 0 && pickupAge < .2f ? 1 + pickupAge / .2f : 1;
	public void NotifyPickup() => pickupAge = 0;

	protected override void OnFixedUpdate()
	{
		if ( !Controller.IsValid() || !Controller.Body.IsValid() )
			return;
		var velocity = Controller.Velocity;
		bool onGround = Controller.IsOnGround;
		if ( initialized && onGround && !grounded && Controller.Mode?.AllowFalling == true && !Controller.IsSwimming )
		{
			float impact = previousFallSpeed * previousFallSpeed * .0001f * (Controller.IsDucking ? 2 : 1);
			if ( previousFallSpeed > 0 && impact > 7 )
			{
				LandingChange = -Math.Clamp( (int)impact, 0, 32 );
				landingAge = 0;
			}
		}
		Speed = Math.Min( velocity.WithZ( 0 ).Length, 270 );
		if ( onGround && !Controller.IsSwimming )
		{
			if ( Speed < 5 && Controller.WishVelocity.WithZ( 0 ).Length < 1 )
				cycle = 0;
			else
			{
				bool running = Controller.WishVelocity.WithZ( 0 ).Length > Controller.WalkSpeed + 1;
				float rate = Controller.IsDucking ? .5f : running ? .4f : .2f;
				cycle = (cycle + rate * Time.Delta * 1000) % 256;
			}
		}
		previousFallSpeed = -velocity.z;
		grounded = onGround;
		initialized = true;
	}

	/// <summary>codemp/cgame/cg_weapons.c: CG_CalculateWeaponPosition.</summary>
	public static Angles SwayAngles( float seconds, float speed, int bobCycle )
	{
		speed = Math.Clamp( speed, 0, 270 );
		float bob = MathF.Abs( MathF.Sin( (bobCycle & 127) / 127f * MathF.PI ) );
		float signed = (bobCycle & 128) != 0 ? -speed : speed;
		float idle = (speed + 40) * MathF.Sin( seconds ) * .01f;
		return new Angles( speed * bob * .005f + idle, signed * bob * .01f + idle, signed * bob * .005f + idle );
	}

	public static float LandingOffset( float seconds, float change )
	{
		if ( seconds < 0 || seconds >= .45f )
			return 0;
		return change * .25f * (seconds < .15f ? seconds / .15f : (.45f - seconds) / .3f);
	}

	public static float FovOffset( float fov ) => -.2f * Math.Max( (fov > 0 ? fov : 90) - 90, 0 );
}
