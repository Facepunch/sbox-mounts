namespace Source1.JabroniBrawl;

public sealed class CardboardBox : Weapon
{
	const float ConcealSpeed = 5;
	const float ExposedAfterAction = 0.8f;
	const float DecoyDelay = 2;
	const float TauntDelay = 4.5f;

	[Sync( SyncFlags.FromHost )] public bool Concealed { get; private set; }
	readonly Dictionary<Renderer, bool> _hidden = new();
	TimeUntil _exposed;
	TimeUntil _nextDecoy;
	TimeUntil _nextTaunt;

	public override bool HasSecondaryAmmo() => true;
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && base.CanSecondaryAttack();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( DecoyDelay );
		DeployDecoy();
	}

	public override void SecondaryAttack()
	{
		SetNextSecondaryFire( TauntDelay );
		Taunt();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void DeployDecoy()
	{
		if ( !IsActive || _nextDecoy > 0 || Owner is not { IsValid: true } player || HolderRenderer is not { IsValid: true } body ) return;
		_nextDecoy = DecoyDelay;
		Reveal();
		CardboardDecoy.Spawn( player, body );
		PresentDecoy();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Taunt()
	{
		if ( !IsActive || _nextTaunt > 0 || Owner is not { IsValid: true } player ) return;
		_nextTaunt = TauntDelay;
		Reveal();
		PlayTaunt( player.GameObject, Game.Random.Int( 1, 8 ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentDecoy() => (WeaponModel as SourceViewModel)?.OnAttack();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayTaunt( GameObject player, int variant )
	{
		if ( player.IsValid() && Sounds.Sound( $"JBVoice.BoxTaunt{variant}", Mount.GameId ) is { } sound )
			player.PlaySound( sound );
	}

	void Reveal()
	{
		_exposed = ExposedAfterAction;
		Concealed = false;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost )
			Concealed = IsActive && !IsDeploying && _exposed <= 0 && Owner is { IsDucking: true } player
				&& player.Velocity.Length <= ConcealSpeed;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || !Concealed )
		{
			RestoreRenderers();
			return;
		}

		HideRenderers( HolderRenderer?.GameObject );
		HideRenderers( WorldModel );
	}

	void HideRenderers( GameObject root )
	{
		if ( !root.IsValid() ) return;
		foreach ( var renderer in root.GetComponentsInChildren<Renderer>() )
		{
			if ( !_hidden.TryAdd( renderer, renderer.RenderOptions.Game ) ) continue;
			renderer.RenderOptions.Game = false;
		}
	}

	void RestoreRenderers()
	{
		foreach ( var (renderer, visible) in _hidden )
			if ( renderer.IsValid() ) renderer.RenderOptions.Game = visible;
		_hidden.Clear();
	}

	protected override void OnHolstered()
	{
		RestoreRenderers();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		RestoreRenderers();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		RestoreRenderers();
		base.OnDestroy();
	}
}
