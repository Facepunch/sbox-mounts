namespace Source1.JabroniBrawl;

public sealed class Disc : Weapon
{
	const string Windup = "wind_up";
	const string Toss = "toss";
	const string PowerThrow = "power_throw";
	const float TossDelay = 0.45f;
	const float RicochetTossDelay = 0.5f;
	const float WindupReleaseOffset = 0.2f;

	[Property] public bool RicochetRules { get; set; }
	[Sync( SyncFlags.FromHost )] public bool WindingUp { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeUntil ReleaseAt { get; set; }

	readonly List<ThrownDisc> _thrown = [];
	TimeUntil _nextAttack;
	bool _retireWhenEmpty;
	int ChargedCost => RicochetRules ? 3 : 1;
	float TossCycle => RicochetRules ? RicochetTossDelay : TossDelay;

	internal override bool ShouldPlayIdle => !WindingUp;
	internal override float ScriptCycleTime( float cycle ) => TossCycle;

	public override bool HasSecondaryAmmo() => Ammo1 >= ChargedCost;
	public override bool CanPrimaryAttack() => !IsDeploying && !WindingUp && _nextAttack <= 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && !WindingUp && _nextAttack <= 0 && base.CanSecondaryAttack();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => BeginAttack( charged: false );
	public override void SecondaryAttack() => BeginAttack( charged: true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginAttack( bool charged )
	{
		if ( !IsActive || !HasOwner || IsDeploying || WindingUp || _nextAttack > 0 || Ammo1 < (charged ? ChargedCost : 1) ) return;
		if ( !charged || RicochetRules )
		{
			Throw( charged );
			return;
		}

		WindingUp = true;
		ReleaseAt = Duration( Windup, 1.4f ) - WindupReleaseOffset;
		PresentWindup();
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( Input.Pressed( "reload" ) ) RecallDiscs();
		if ( WindingUp && ReleaseAt <= 0 && !Input.Down( "attack1" ) && !Input.Down( "attack2" ) ) ReleaseCharged();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !_retireWhenEmpty ) return;
		_thrown.RemoveAll( projectile => !projectile.IsValid() );
		if ( _thrown.Count > 0 || _nextAttack > 0 || !Inventory.IsValid() || HasPrimaryAmmo() ) return;
		_retireWhenEmpty = false;
		Inventory.Remove( this );
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) WindingUp = false;
		base.OnHolstered();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ReleaseCharged()
	{
		if ( !IsActive || !HasOwner || !WindingUp || ReleaseAt > 0 ) return;
		WindingUp = false;
		Throw( charged: true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RecallDiscs()
	{
		if ( !IsActive || !HasOwner ) return;
		foreach ( var disc in Scene.GetAllComponents<ThrownDisc>() )
			if ( disc.Attacker == Attacker && !disc.Charged ) disc.Recall();
	}

	void Throw( bool charged )
	{
		if ( !TakePrimaryAmmo( charged ? ChargedCost : 1 ) ) return;

		var aim = AimRay;
		var direction = aim.Forward;
		Vector3 origin;
		if ( RicochetRules )
		{
			direction = Rotation.FromYaw( Rotation.LookAt( direction ).Yaw() ).Forward;
			origin = Owner.WorldPosition + Vector3.Up * 32;
		}
		else
		{
			var orientation = Rotation.LookAt( direction );
			var target = aim.Project( 18 ) + orientation.Right * 12 - orientation.Up * 5;
			var clear = Scene.Trace.Ray( aim.Position, target ).Size( ThrownDisc.Hull( false ) )
				.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "projectile", "trigger" ).Run();
			origin = clear.StartedSolid ? aim.Position : clear.EndPosition + clear.Normal * 0.03125f;
		}
		var velocity = direction * ThrownDisc.Speed( RicochetRules );
		var disc = Projectile.Spawn<ThrownDisc>( Attacker, Mount.GameId, origin, velocity, charged && !RicochetRules ? 130 : 28,
			charged && !RicochetRules ? 400 : 0, ThrownDisc.FlightModel, weapon: this );
		if ( disc.IsValid() )
		{
			disc.Charged = charged;
			disc.RicochetRules = RicochetRules;
			_thrown.Add( disc );
		}
		_retireWhenEmpty = true;

		var delay = charged && !RicochetRules ? Duration( PowerThrow, 0.433f ) : TossCycle;
		PresentThrow( charged, delay );
	}

	float Duration( string clip, float fallback ) => Setup.ViewModel is { } model && WeaponClips.Duration( model, clip ) is > 0 and var duration
		? duration : fallback;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentWindup() => (WeaponModel as SourceViewModel)?.OnThrow( Windup );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentThrow( bool charged, float delay )
	{
		_nextAttack = delay;
		SetNextFire( delay );
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( charged ? PowerThrow : Toss );
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		TimeSinceShoot = 0;
		PostWeaponEvent( WeaponEvents.Attack );
		Sounds.PlayWeaponSound( this, charged ? "special1" : "single_shot" );
		if ( !IsProxy ) KickView();
	}
}
