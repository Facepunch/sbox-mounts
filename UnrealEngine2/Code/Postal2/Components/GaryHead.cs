using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GaryHead : VomitProjectile
{
	public record struct Guidance( float StartDelay, float Interval, Vector3 Adjust, float Speed, float Thrust, float RandomChance, float RandomThrust, float Rebound, float SpinDamping );
	[Property] public Guidance Seeking { get; set; }
	[Property] public GameObject FlightAudio { get; set; }
	[Property] public float Speed { get; set; }
	GameObject target;
	[Sync( SyncFlags.FromHost )] TimeSince launched { get; set; }
	TimeUntil nextTurn;

	internal void Launch( GameObject owner )
	{
		var direction = WorldRotation.Forward;
		Launch( owner, direction * Speed );
		launched = 0;
		if ( Seeking.Interval <= 0 ) return;
		const float range = 1500 * Units.InchesPerUnit;
		var trace = Scene.Trace.Ray( WorldPosition + direction * (2 * Radius), WorldPosition + direction * range )
			.IgnoreGameObjectHierarchy( owner ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		target = SeekingRocket.FindTarget( GameObject, owner, trace.GameObject, trace.EndPosition, range );
		nextTurn = Seeking.StartDelay + Seeking.Interval;
	}

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer && !FlightAudio.Enabled && launched >= Seeking.StartDelay ) FlightAudio.Enabled = true;
	}

	protected override bool Bounces( Vector3 normal ) => target.IsValid() || Seeking.Interval <= 0 && base.Bounces( normal );

	protected override void Bounce( Vector3 normal )
	{
		base.Bounce( normal );
		if ( Seeking.Interval <= 0 ) return;
		velocity *= Seeking.Rebound;
		SetSpin( spinRate * Seeking.SpinDamping );
	}

	protected override void UpdateFlight()
	{
		if ( target.IsValid() && nextTurn <= 0 )
		{
			nextTurn = Seeking.Interval;
			var aim = (target.WorldPosition - WorldPosition).Normal;
			velocity = ((Vector3.One - Seeking.Adjust) * velocity.Normal + Seeking.Adjust * aim) * Seeking.Speed;
			acceleration = Seeking.Adjust * aim * Seeking.Thrust;
			if ( Game.Random.Float() < Seeking.RandomChance ) acceleration.z += Seeking.RandomThrust * (Game.Random.Float() - 0.5f);
		}
	}

	protected override bool Deflects( in DamageInfo damage )
	{
		if ( damage.Tags.Has( "blunt" ) && (Seeking.Interval <= 0 || target.IsValid()) )
		{
			var origin = damage.Attacker.IsValid() ? damage.Attacker.WorldPosition : damage.Position;
			Bounce( (origin - WorldPosition).Normal );
			return true;
		}
		return false;
	}
}
