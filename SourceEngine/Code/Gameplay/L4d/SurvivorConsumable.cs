namespace Source1.L4d;

public abstract class SurvivorConsumable : Weapon
{
	protected abstract float UseDuration { get; }
	protected abstract float TemporaryHealthPoints { get; }
	protected virtual bool NeedsHealing => true;
	protected virtual void OnConsumed( GameObject holder ) { }
	protected virtual void PlayUseSound() { }

	TimeUntil? _finishUse;
	internal override bool UseDefaultMuzzleFlash => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => BeginUse();
	public override void SecondaryAttack() => GiveToTarget();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void GiveToTarget()
	{
		var inventory = Inventory;
		if ( _finishUse.HasValue || !inventory.IsValid() || inventory.ActiveItem != this ) return;
		var aim = Owner.IsValid() ? Owner.EyeTransform.ForwardRay : AimRay;
		var hit = Scene.Trace.Ray( aim, Owner.IsValid() ? Owner.ReachLength : 75 )
			.IgnoreGameObjectHierarchy( inventory.GameObject ).WithoutTags( "trigger" ).Run();
		var recipient = hit.GameObject?.GetComponentInParent<BaseInventoryComponent>();
		if ( recipient.IsValid() && Npcs.HealthOf( recipient.GameObject ) is { Health: > 0 }
			&& recipient.GetComponent<Sandbox.Npcs.BaseNpc>()?.GetDisposition( inventory.GameObject ) != Sandbox.Npcs.Disposition.Hostile )
		{
			// Pills and adrenaline share the survivor's temporary-health slot.
			if ( !recipient.Items.OfType<SurvivorConsumable>().Any() )
				inventory.Transfer( this, recipient );
		}
		else
			GetComponent<SurvivorShove>().StartOnHost();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginUse()
	{
		var inventory = Inventory;
		if ( _finishUse.HasValue || !inventory.IsValid() || inventory.ActiveItem != this ) return;
		var health = Npcs.HealthOf( inventory.GameObject );
		if ( health is null || health.Health <= 0 || NeedsHealing && (health.Health > 99 || health.Health >= health.MaxHealth) ) return;
		_finishUse = UseDuration;
		UseEffects();
	}

	protected override void OnHolstered()
	{
		_finishUse = null;
		base.OnHolstered();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || _finishUse is not { } finish || finish > 0 ) return;
		_finishUse = null;
		var inventory = Inventory;
		if ( !inventory.IsValid() || inventory.ActiveItem != this ) return;
		var health = Npcs.HealthOf( inventory.GameObject );
		if ( health is null || health.Health <= 0 || NeedsHealing && health.Health >= health.MaxHealth ) return;
		if ( health.Health < health.MaxHealth )
		{
			var buffer = inventory.GameObject.GetComponent<TemporaryHealth>();
			if ( !buffer.IsValid() )
			{
				buffer = inventory.GameObject.AddComponent<TemporaryHealth>();
				inventory.GameObject.Network.Refresh( buffer );
			}
			buffer.Add( health, TemporaryHealthPoints );
		}
		OnConsumed( inventory.GameObject );
		inventory.Remove( this );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void UseEffects()
	{
		WeaponModel?.OnAttack();
		PlayUseSound();
		PostWeaponEvent( WeaponEvents.Attack );
	}
}
