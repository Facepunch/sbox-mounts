namespace Source1.L4d;

public class CarriedItem : Weapon
{
	[Property] public float ThrowForce { get; set; } = 2000;
	[Property] public bool ThrowFromHullCenter { get; set; }
	[Property] public bool UseLevelCarryPose { get; set; }
	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<SurvivorShove>().Swing();

	Vector3? _throwDirection;
	internal override bool UseDefaultMuzzleFlash => false;

	public override void PrimaryAttack() => Throw();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw()
	{
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this ) return;
		_throwDirection = AimRay.Forward;
		Inventory.Drop( this );
		_throwDirection = null;
	}

	protected override bool OnHolstering( BaseInventoryItem next )
	{
		if ( !base.OnHolstering( next ) ) return false;
		if ( Networking.IsHost && Inventory.IsValid() ) Inventory.Drop( this );
		return true;
	}

	protected override bool OnDrop()
	{
		var aim = AimRay;
		var levelCarry = UseLevelCarryPose && _throwDirection.HasValue;
		if ( levelCarry )
		{
			// Gas cans and cola stay near eye level on release, even when thrown steeply.
			aim = new Ray( aim.Position, aim.Forward.WithZ( aim.Forward.z * 0.1f ).Normal );
		}
		var trace = Scene.Trace.Ray( aim, 20 ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger" ).Run();
		if ( !base.OnDrop() ) return false;
		var position = trace.Hit ? trace.EndPosition - aim.Forward * 2 : aim.Project( 20 );
		if ( ThrowFromHullCenter && _throwDirection.HasValue && GetComponent<ModelCollider>( true )?.Model is { } model )
		{
			var hull = model.GetData<EntityHull>()?.Bounds ?? model.Bounds;
			var facing = levelCarry ? WorldRotation : Rotation.Identity;
			position -= facing * (hull.Center * WorldScale);
			WorldRotation = Rotation.Identity;
		}
		WorldPosition = position;
		return true;
	}

	protected override void StartDrop( Vector3 velocity )
	{
		base.StartDrop( velocity );
		if ( GetComponent<Rigidbody>( true ) is not { } body ) return;
		body.Velocity = body.AngularVelocity = Vector3.Zero;
		if ( _throwDirection is not { } direction ) return;
		// Stock scales the throw impulse with mass between 0.5 and 15 kg.
		var mass = body.Mass.Clamp( 0.5f, 15 );
		var scale = 0.5f + (mass - 0.5f) * (3.5f / 14.5f);
		body.ApplyImpulse( direction * (ThrowForce * scale) );
		body.AngularVelocity = Vector3.Random * (10 * scale).DegreeToRadian();
	}
}
