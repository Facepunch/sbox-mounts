using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class BeanBagLauncher : Firearm
{
	[Property] public Model BagModel { get; set; }
	[Property] public float BagScale { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float TossZ { get; set; }
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float ImpactDamage { get; set; }
	[Property] public float MultiplayerDamage { get; set; }
	[Property] public float ImpactForce { get; set; }
	[Property] public string BodySoundPath { get; set; }
	[Property] public string WallSoundPath { get; set; }
	[Property] public GameObject ImpactPuff { get; set; }
	[Property] public float ReleaseTime { get; set; }

	TimeUntil? release;
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		release = ReleaseTime / SetFireAnimationSpeed();
		TimeSinceShoot = 0;
		ShootEffects();
	}

	protected override void OnHolstered()
	{
		release = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( release is not { } time || time > 0 ) return;
		release = null;
		var direction = AimRay.Forward;
		if ( IsHeld && direction.LengthSquared is > 0.99f and < 1.01f && TakePrimaryAmmo() ) Launch( direction );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 direction )
	{
		if ( !IsHeld || !IsActive || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		var player = Holder as PlayerController;
		float moving = player.IsValid() ? Vector3.Dot( player.Velocity, direction ) : 0;
		var bag = new GameObject( true, "Bean bag" ) { WorldPosition = ProjectileOrigin( Rotation.LookAt( direction ) ), WorldRotation = Rotation.LookAt( -direction ) };
		var visual = new GameObject( bag, true, "Model" ) { LocalScale = BagScale };
		visual.AddComponent<ModelRenderer>().Model = BagModel;
		bag.AddComponent<BeanBag>().Launch( this, Attacker, direction * (Speed + 0.4f * System.MathF.Max( moving, 0 )) + Vector3.Up * TossZ );
		bag.NetworkSpawn();
	}
}
