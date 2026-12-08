namespace Source1;

/// <summary>Global env_wind velocity shared by the map's client-side ropes.</summary>
[Hide]
public sealed class SourceMapWind : Component, Component.ExecuteInEditor
{
	[Property] public RangedFloat BreezeSpeed { get; set; }
	[Property] public RangedFloat GustSpeed { get; set; }
	[Property] public float GustDelay { get; set; }
	[Property] public float ExtraGustDelay { get; set; }
	[Property] public float GustDuration { get; set; }
	[Property] public int DirectionChange { get; set; }
	[Property] public float InitialYaw { get; set; }
	public Vector3 Velocity { get; private set; }

	bool gusting;
	float yaw, speed, target;
	Vector3 direction;
	float nextSwitch, nextVariation;

	protected override void OnEnabled()
	{
		if ( Application.IsDedicatedServer ) return;
		yaw = InitialYaw;
		speed = nextVariation = nextSwitch = 0;
		gusting = true;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		float now = Time.Now;
		if ( now >= nextSwitch )
		{
			gusting = !gusting;
			var range = gusting ? GustSpeed : BreezeSpeed;
			target = Game.Random.Int( (int)range.Min, (int)range.Max );
			if ( gusting ) yaw += Game.Random.Int( -DirectionChange, DirectionChange );
			nextSwitch = now + (gusting ? GustDuration : GustDelay + Game.Random.Float( 0, ExtraGustDelay ));
		}
		if ( now >= nextVariation )
		{
			nextVariation = now + 0.1f;
			direction = Rotation.FromYaw( yaw + Game.Random.Float( -10, 10 ) ).Forward * Game.Random.Float( 0.8f, 1.2f );
		}
		speed = speed.Approach( target, Time.Delta * (speed < target ? 150 : 15) );
		Velocity = direction * speed;
	}
}
