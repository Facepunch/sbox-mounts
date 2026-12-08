using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MolotovFireColumn : Component
{
	[Property] public GameObject Glass { get; set; }
	[Property] public GameObject Pillar { get; set; }
	[Property] public GameObject Ball { get; set; }
	[Property] public float BallHeight { get; set; }
	[Property] public GameObject GroundFire { get; set; }

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		var normal = WorldRotation.Up;
		if ( Glass.IsValid() )
		{
			// The impact normal shifts the center of the world-space shard velocity range.
			const float spread = 300 * Units.InchesPerUnit;
			var center = normal * spread;
			var shards = Glass.Clone( WorldPosition ).GetComponent<ParticleEffect>();
			shards.InitialVelocity = new()
			{
				X = new( center.x - spread, center.x + spread ),
				Y = new( center.y - spread, center.y + spread ),
				Z = new( center.z - spread, center.z + spread )
			};
		}
		var origin = WorldPosition + normal * (2 * Units.InchesPerUnit);
		var pillar = Pillar.Clone( origin );
		const float radius = 100 * Units.InchesPerUnit;
		var ceiling = Scene.Trace.Ray( origin, origin + Vector3.Up * (BallHeight + radius) ).WithoutTags( "trigger" ).Run();
		float height = BallHeight;
		if ( ceiling.Hit )
		{
			height = System.MathF.Max( radius, ceiling.EndPosition.z - origin.z - radius );
			var particles = pillar.GetComponent<ParticleEffect>();
			var velocity = particles.InitialVelocity;
			var vertical = velocity.Z;
			vertical.Constants *= height / BallHeight;
			velocity.Z = vertical;
			particles.InitialVelocity = velocity;
		}
		Ball.Clone( origin + Vector3.Up * height );
	}

	internal void IgniteGround( GameObject attacker )
	{
		var fire = GroundFire.Clone( WorldPosition + WorldRotation.Up * (2 * Units.InchesPerUnit) );
		fire.GetComponent<GroundFire>().Ignite( attacker );
		fire.NetworkSpawn();
	}
}
