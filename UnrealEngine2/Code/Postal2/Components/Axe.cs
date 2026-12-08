using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Axe : BloodMeleeWeapon
{
	[Property] public float ChargedDamage { get; set; }
	[Property] public float WindupSpeed { get; set; }
	[Property] public float WaitTime { get; set; }
	[Property] public float ReleaseVariation { get; set; }
	TimeUntil? windup;
	bool charged;

	public override bool CanPrimaryAttack() => windup is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => windup is null && base.CanSecondaryAttack();
	public override void PrimaryAttack()
	{
		charged = false;
		base.PrimaryAttack();
	}

	public override void SecondaryAttack()
	{
		AlertWindup( true );
		float extra = Game.Random.Float( 0, 0.01f ) / WindupSpeed;
		windup = WaitTime / (WindupSpeed * (1 + extra));
		charged = false;
		if ( WeaponModel?.Renderer is not { } renderer ) return;
		renderer.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		renderer.Animation.Parameters.TryTrigger( "wind_up" );
	}

	protected override void Think()
	{
		base.Think();
		if ( windup is not { } remaining || remaining > 0 ) return;
		if ( Holder is PlayerController && Input.Down( "attack2" ) ) { charged = true; return; }
		windup = null;
		StartSwing( "b_attack2", SecondaryDelay, SecondaryContact, Game.Random.Float( 0, ReleaseVariation ) );
	}

	protected override void OnHolstered()
	{
		windup = null;
		charged = false;
		base.OnHolstered();
	}

	protected override string GetDamageTag( SceneTraceResult hit ) => charged
		&& (hit.GameObject.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not null || hit.GameObject.GetComponentInParent<PlayerController>() is not null)
		? AlternateDamageTag : PrimaryDamageTag;

	protected override void ApplyHit( SceneTraceResult hit )
	{
		ApplyMeleeHit( hit, "slash", charged ? ChargedDamage : Damage );
		charged = false;
	}
}
