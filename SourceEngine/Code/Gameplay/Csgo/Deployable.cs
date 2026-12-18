namespace Source1.Csgo;

public sealed class Deployable : Weapon
{
	[Property] public bool Remote { get; set; }
	[Property] public string PlacedModel { get; set; }
	[Property] public float ThrowSpeed { get; set; }
	[Property] public float BlastDamage { get; set; }
	[Property] public float BlastRadius { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Armed { get; private set; }
	readonly List<BreachCharge> _charges = new();
	TimeUntil _ready;

	public override bool CanSecondaryAttack() => Armed && !IsDeploying && _ready <= 0;
	public override bool HasPrimaryAmmo() => Armed || base.HasPrimaryAmmo();
	public override void SecondaryAttack() => UseDevice( true );
	public override void PrimaryAttack() => UseDevice( Armed && Clip1 == 0 );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void UseDevice( bool trigger )
	{
		if ( !HasOwner || !Inventory.IsValid() || Inventory.ActiveItem != this || IsDeploying || _ready > 0 ) return;
		if ( trigger )
		{
			if ( !Armed ) return;
			foreach ( var charge in _charges )
				if ( charge.IsValid() ) charge.Trigger();
			_charges.Clear();
			Armed = false;
			Present( Clip1 == 0 ? "detonate_empty" : "detonate" );
			return;
		}
		if ( !TakePrimaryAmmo() ) return;
		var aim = Owner.EyeTransform.ForwardRay;
		var velocity = aim.Forward * ThrowSpeed + Owner.Velocity;
		if ( Remote )
		{
			_charges.Add( Projectile.Spawn<BreachCharge>( Owner.GameObject, "csgo", aim.Position, velocity, BlastDamage, BlastRadius, PlacedModel, weapon: this ) );
			Armed = true;
		}
		else
			Projectile.Spawn<BumpMine>( Owner.GameObject, "csgo", aim.Position, velocity, 0, 0, PlacedModel, weapon: this );
		Present( Remote && Clip1 == 0 ? "fire_to_empty" : "fire" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Present( string clip )
	{
		_ready = Setup.ViewModel.IsValid() ? WeaponClips.Duration( Setup.ViewModel, clip ) : 0.5f;
		if ( WeaponModel is SourceViewModel view )
		{
			if ( Remote && Clip1 == 0 ) { view.Idle = "idle_empty"; view.Draw = "deploy_empty"; }
			view.OnThrow( clip );
		}
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !Inventory.IsValid() ) return;
		if ( Armed && _charges.RemoveAll( x => !x.IsValid() ) > 0 ) Armed = _charges.Count > 0;
		if ( !Armed && Clip1 == 0 && _ready <= 0 ) Inventory.Remove( this );
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost && !Scene.IsDestroyed )
			foreach ( var charge in _charges )
				if ( charge.IsValid() ) charge.GameObject.Destroy();
		base.OnDestroy();
	}
}

public sealed class BreachCharge : Projectile
{
	bool _attached;
	protected override float Gravity => 800;
	protected override float Lifetime => float.PositiveInfinity;
	protected override bool Simulate() => !_attached;
	protected override void Hit( SceneTraceResult hit )
	{
		if ( hit.HasTag( "source1_sky" ) ) { Expire(); return; }
		SnapToContact( hit, 1 );
		_attached = true;
	}

	internal void Trigger() => Explode();
}

public sealed class BumpMine : Projectile
{
	TimeUntil? _arm;
	protected override float Gravity => 800;

	protected override void Hit( SceneTraceResult hit )
	{
		if ( hit.HasTag( "source1_sky" ) ) { Expire(); return; }
		SnapToContact( hit, 1 );
		_arm = 0.5f;
	}

	protected override void OnFixedUpdate()
	{
		if ( !_arm.HasValue ) { base.OnFixedUpdate(); return; }
		if ( !Networking.IsHost || _arm.Value > 0 ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.Body.IsValid() || !player.ColliderObject.IsValid() || player.ColliderObject.GetBounds().ClosestPoint( WorldPosition ).DistanceSquared( WorldPosition ) > 32 * 32 ) continue;
			LaunchPlayer( player, WorldRotation.Up * 1000 );
			Expire();
			return;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void LaunchPlayer( PlayerController player, Vector3 velocity )
	{
		if ( player.IsValid() && !player.IsProxy && player.Body.IsValid() ) player.Jump( velocity );
	}
}
