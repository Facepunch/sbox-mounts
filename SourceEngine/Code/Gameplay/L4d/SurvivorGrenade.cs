using System;

namespace Source1.L4d;

public abstract class SurvivorGrenade : ProjectileWeapon
{
	public override bool CanSecondaryAttack() => !IsDeploying && !ThrowInProgress && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<SurvivorShove>().Swing();

	BaseWeaponModel _heldModel;
	GameObject _particle, _extra;
	SoundHandle _loop;

	protected abstract (string Attachment, string Particle, string Extra, string Loop) HeldEffects( bool firstPerson );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !IsActive ) return;
		var model = WeaponModel;
		if ( ReferenceEquals( model, _heldModel ) ) return;
		StopHeldEffects();
		if ( !model.IsValid() || !model.Renderer.IsValid() ) return;
		var view = model as ViewModel;
		var effects = HeldEffects( view.IsValid() );
		if ( model.Renderer.GetAttachmentObject( effects.Attachment ) is not { } anchor ) return;
		if ( view.IsValid() ) anchor = view.EffectAnchor( anchor );
		_heldModel = model;
		var mount = MountContent.OfWeapon( this );
		_particle = MountedEffects.Attach( effects.Particle, anchor, mount );
		if ( effects.Extra is not null ) _extra = MountedEffects.Attach( effects.Extra, anchor, mount );
		if ( effects.Loop is not null && Sounds.Sound( effects.Loop, mount ) is { } sound ) _loop = GameObject.PlaySound( sound );
	}

	void StopHeldEffects()
	{
		_particle?.Destroy();
		_extra?.Destroy();
		_loop?.Stop();
		_heldModel = null;
	}

	protected override void OnHolstered()
	{
		StopHeldEffects();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		StopHeldEffects();
		base.OnDisabled();
	}

	protected override bool UsesThrowEffects => true;

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style ) =>
		(CheckThrowPosition( eye, eye + forward * 16, 4 ), inherited + forward * 750);

	protected override void OnRedraw()
	{
		if ( Inventory.IsValid() && !HasPrimaryAmmo() ) Inventory.Remove( this );
	}
}

public abstract class ThrownGrenade : Projectile
{
	protected override float? Physical => 2;
	protected override Vector3 Spin => new Vector3( 600, Game.Random.Float( -1200, 1200 ), 0 ) * (MathF.PI / 180);

	protected override void OnStart()
	{
		base.OnStart();
		if ( Renderer.IsValid() ) Renderer.CreateAttachments = true;
		if ( Networking.IsHost && GetComponent<Rigidbody>() is { } body ) body.GravityScale = 0.4f;
	}
}
