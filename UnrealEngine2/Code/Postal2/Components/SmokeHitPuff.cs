using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SmokeHitPuff : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public BBox Spread { get; set; }
	[Property] public float NormalSpeed { get; set; }
	[Property] public float LifeVariation { get; set; }
	[Property] public float MinLifeRatio { get; set; }

	protected override void OnEnabled()
	{
		float life = 1 + Game.Random.Float( LifeVariation );
		Effect.Lifetime = new( life * MinLifeRatio, life );
		var kick = WorldRotation.Forward * NormalSpeed;
		// The puff shifts only the upper Unreal velocity bound. Mirroring Y made it the lower bound here.
		Effect.InitialVelocity = new()
		{
			X = new( Spread.Mins.x, Spread.Maxs.x + kick.x ),
			Y = new( Spread.Mins.y + kick.y, Spread.Maxs.y ),
			Z = new( Spread.Mins.z, Spread.Maxs.z + kick.z )
		};
	}
}
