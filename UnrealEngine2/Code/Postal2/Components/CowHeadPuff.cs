using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class CowHeadPuff : CowHeadCloud
{
	[Property] public GameObject Particles { get; set; }

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		var particles = Particles.Clone( new Transform( Vector3.Zero, WorldRotation.Inverse ), GameObject );
		var smoke = particles.GetComponentInChildren<ParticleEffect>();
		var speed = 120 * Units.InchesPerUnit;
		var center = WorldRotation.Forward * speed;
		smoke.InitialVelocity = new()
		{
			X = new( center.x - speed, center.x + speed ),
			Y = new( center.y - speed, center.y + speed ),
			Z = new( center.z - speed, center.z + speed )
		};
	}
}
