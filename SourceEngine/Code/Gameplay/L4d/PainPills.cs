using System;

namespace Source1.L4d;

public sealed class PainPills : Weapon
{
	TimeUntil? _finishUse;
	internal override bool UseDefaultMuzzleFlash => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => UsePills();
	public override void SecondaryAttack() => GivePills();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void GivePills()
	{
		var inventory = Inventory;
		if ( _finishUse.HasValue || !inventory.IsValid() || inventory.ActiveItem != this ) return;
		var aim = Owner.IsValid() ? Owner.EyeTransform.ForwardRay : AimRay;
		var hit = Scene.Trace.Ray( aim, Owner.IsValid() ? Owner.ReachLength : 75 )
			.IgnoreGameObjectHierarchy( inventory.GameObject ).WithoutTags( "trigger" ).Run();
		var recipient = hit.GameObject?.GetComponentInParent<BaseInventoryComponent>();
		if ( recipient.IsValid() && Npcs.HealthOf( recipient.GameObject ) is { Health: > 0 }
			&& recipient.GetComponent<Sandbox.Npcs.BaseNpc>()?.GetDisposition( inventory.GameObject ) != Sandbox.Npcs.Disposition.Hostile )
			inventory.Transfer( this, recipient );
		else
			GetComponent<SurvivorShove>().StartOnHost();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void UsePills()
	{
		var inventory = Inventory;
		if ( _finishUse.HasValue || !inventory.IsValid() || inventory.ActiveItem != this ) return;
		var health = Npcs.HealthOf( inventory.GameObject );
		if ( health is null || health.Health <= 0 || health.Health > 99 || health.Health >= health.MaxHealth ) return;
		_finishUse = 0.5f;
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
		if ( health is null || health.Health <= 0 || health.Health >= health.MaxHealth ) return;
		var buffer = inventory.GameObject.GetComponent<TemporaryHealth>();
		if ( !buffer.IsValid() )
		{
			buffer = inventory.GameObject.AddComponent<TemporaryHealth>();
			inventory.GameObject.Network.Refresh( buffer );
		}
		buffer.Add( health, 50 );
		inventory.Remove( this );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void UseEffects()
	{
		WeaponModel?.OnAttack();
		Sounds.PlayWeaponSound( this, "single_shot" );
		PostWeaponEvent( WeaponEvents.Attack );
	}
}

[Hide]
public sealed class TemporaryHealth : Component, Component.IDamageable.IEvents
{
	const float SecondsPerPoint = 1 / 0.27f;
	[Sync( SyncFlags.FromHost )] float Remaining { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil NextDecay { get; set; }

	internal float PermanentHealth( IDamageable health ) => Math.Max( 1, health.Health - Remaining );

	internal void Clear() => Remaining = 0;

	internal void Add( IDamageable health, float points )
	{
		var amount = Math.Min( points, health.MaxHealth - health.Health );
		Remaining = Math.Min( Remaining, Math.Max( 0, health.Health - 1 ) ) + amount;
		health.Health += amount;
		NextDecay = SecondsPerPoint;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Remaining <= 0 || NextDecay > 0 ) return;
		var health = Npcs.HealthOf( GameObject );
		if ( health is null ) return;
		// Incoming damage spends permanent health first. Decay may never take the final hit point.
		Remaining = Math.Min( Remaining, Math.Max( 0, health.Health - 1 ) );
		if ( Remaining <= 0 ) return;
		var points = 1 + MathF.Floor( -(float)NextDecay / SecondsPerPoint );
		var lost = Math.Min( Remaining, points );
		health.Health -= lost;
		Remaining -= lost;
		NextDecay = (float)NextDecay + points * SecondsPerPoint;
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( Networking.IsHost && Remaining > 0 && hit.Victim == GameObject && Npcs.HealthOf( GameObject ) is { } health )
			Remaining = Math.Min( Remaining, Math.Max( 0, health.Health - 1 ) );
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && death.Victim == GameObject ) Remaining = 0;
	}
}
