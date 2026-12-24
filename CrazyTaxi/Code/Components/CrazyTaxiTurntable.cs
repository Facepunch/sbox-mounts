namespace CrazyTaxi;

/// <summary>
/// A cable-car turntable: every <see cref="Every"/> seconds a car is on it, and it turns with the car. Once the car is off
/// it counts as half a turn on (it looks the same either way) and turns the little that's left to be ready for the next
/// (FUN_00506B40).
/// </summary>
public sealed class CrazyTaxiTurntable : Component, Component.ExecuteInEditor
{
	/// <summary>24 of 65536 of a turn a tick.</summary>
	const float DegreesPerSecond = 24 * 60 * 360 / 65536f;

	[Property] public float Every { get; set; } = 1;
	[Property] public float Start { get; set; }
	[Property] public float Turn { get; set; } = 1;
	/// <summary>When, after it began to turn, it makes ready for the next.</summary>
	[Property] public float Back { get; set; } = 1;
	[Property] public Rotation From { get; set; }
	[Property] public Rotation To { get; set; }

	/// <summary>Heard while it turns.</summary>
	readonly Effects.Loop _motor = new( 0x0011A9 );

	protected override void OnDisabled() => _motor.Stop();

	protected override void OnUpdate()
	{
		var was = WorldRotation;
		Turned();
		_motor.From( Scene, WorldRotation.Distance( was ) > 1e-4f ? WorldPosition : null );
	}

	void Turned()
	{
		float t = ((Time.Now - Start) % Every + Every) % Every;
		if ( t < Turn ) { WorldRotation = Rotation.FromYaw( MathX.DeltaDegrees( From.Yaw(), To.Yaw() ) * t / Turn ) * From; return; }
		if ( t < Back ) { WorldRotation = To; return; }
		var half = Rotation.FromYaw( 180 ) * To;
		float left = MathX.DeltaDegrees( half.Yaw(), From.Yaw() );
		WorldRotation = Rotation.FromYaw( left * ((t - Back) * DegreesPerSecond / MathF.Max( MathF.Abs( left ), 0.01f )).Clamp( 0, 1 ) ) * half;
	}
}
