using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class BetaShotgun : Firearm
{
	[Property] public int AlternatePellets { get; set; }
	[Property] public int ShellsPerBurst { get; set; }
	[Property] public float DischargeTime { get; set; }
	[Property] public SoundEvent AlternateSound { get; set; }

	TimeUntil? discharge;

	protected override int AlternateCatShotCost => ShellsPerBurst;
	public override bool HasSecondaryAmmo() => Clip1 >= ShellsPerBurst;
	public override bool CanSecondaryAttack() => NextPrimaryFire <= 0 && base.CanSecondaryAttack();
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();

	public override void SecondaryAttack()
	{
		SetNextFire( SecondaryDelay );
		discharge = DischargeTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack2" );
	}

	protected override void OnHolstered()
	{
		discharge = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( discharge is not { } time || time > 0 ) return;
		discharge = null;
		if ( !IsHeld || !TakePrimaryAmmo( ShellsPerBurst ) ) return;

		FireVolley( AlternatePellets, true, ["bullet", "double_shell"] );
		if ( CatAttached ) FireCatShot( alternate: true );
		else PlayDischarge();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayDischarge()
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( WeaponModel is FirearmView view ) view.Flash( view.AlternateFlash );
		else WeaponModel?.OnAttack();
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( AlternateSound );
	}
}
