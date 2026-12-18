namespace Source1.Csgo;

public sealed class Healthshot : Weapon
{
	TimeUntil? _injectAt;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => BeginInjection();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginInjection()
	{
		if ( _injectAt.HasValue || IsDeploying || !Inventory.IsValid() || Inventory.ActiveItem != this ) return;
		var health = Npcs.HealthOf( Inventory.GameObject );
		if ( health is null || health.Health <= 0 || health.Health >= health.MaxHealth || !Setup.ViewModel.IsValid() ) return;
		var clip = ModelSequences.Of( Setup.ViewModel ).Get( "inject" );
		if ( clip?.Events.FirstOrDefault( e => e.Name == "AE_WPN_HEALTHSHOT_INJECT" ) is not { } inject ) return;
		_injectAt = WeaponClips.Duration( Setup.ViewModel, clip.Name ) * inject.Cycle;
		PlayInjection();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayInjection()
	{
		if ( WeaponModel is SourceViewModel view ) view.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || _injectAt is not { } inject || inject > 0 ) return;
		_injectAt = null;
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this || Npcs.HealthOf( Inventory.GameObject ) is not { Health: > 0 } health ) return;
		health.Health = System.Math.Min( health.Health + 50, health.MaxHealth );
		Inventory.Remove( this );
	}

	protected override void OnHolstered()
	{
		_injectAt = null;
		base.OnHolstered();
	}
}
