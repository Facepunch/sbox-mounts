using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class ScissorsProjectilePrefab( string model, ThrownScissors.FlightSettings flight, float damage, float multiplayerDamage,
	float momentum, string wallSound, string bodySound, string bounceSound, (string Bounce, string Stick, string Smoke) effects, string[] wake, float pickupRadius, int pickupAmount ) : Base.WorldModelPrefab( $"models/{model}.vmdl", null )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		var target = root.AddComponent<ManualHitbox>();
		target.Shape = ManualHitbox.HitboxShape.Cylinder;
		target.CenterA = Vector3.Down * flight.Radius;
		target.CenterB = Vector3.Up * flight.Radius;
		target.Radius = flight.Radius;
		foreach ( var layer in wake )
			GameObject.GetPrefab( $"mount://{Host.Ident}/{layer}" ).Clone( Transform.Zero, root ).NetworkMode = NetworkMode.Snapshot;
		var scissors = root.AddComponent<ThrownScissors>();
		scissors.Flight = flight;
		scissors.PickupRadius = pickupRadius;
		scissors.PickupAmount = pickupAmount;
		scissors.Damage = damage;
		scissors.MultiplayerDamage = multiplayerDamage;
		scissors.Momentum = momentum;
		scissors.WallSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{wallSound}.vsnd" );
		scissors.BounceEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{effects.Bounce}" );
		scissors.StickEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{effects.Stick}" );
		scissors.SmokeEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{effects.Smoke}" );
		scissors.BounceSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{bounceSound}.vsnd" );
		scissors.BodySound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{bodySound}.vsnd" );
	}
}
