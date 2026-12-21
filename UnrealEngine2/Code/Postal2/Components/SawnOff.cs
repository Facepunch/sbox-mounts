using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SawnOff : DualFirearm
{
	[Property] public float StandardPelletDamage { get; set; }
	[Property] public int ShellsPerShot { get; set; }
	[Property] public float SilencedSpread { get; set; }
	[Property] public float DualReloadTime { get; set; }
	internal override bool Powered => DualReloadTime > 0 && base.Powered;
	protected override int LeftShotCost => ShellsPerShot;
	bool needsReload, leftNeedsReload;

	public override Vector2 CurrentSpread => CatAttached ? Vector2.One * SilencedSpread * SpreadScale : base.CurrentSpread;
	public override bool HasPrimaryAmmo() => Ammo1 >= ShellsPerShot;
	public override bool CanPrimaryAttack() => !needsReload && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !leftNeedsReload && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		if ( !Powered || !HasPrimaryAmmo() ) return;
		base.SecondaryAttack();
		leftNeedsReload = HasPrimaryAmmo();
	}

	public override void PrimaryAttack()
	{
		if ( !TakePrimaryAmmo( ShellsPerShot ) ) return;
		SetFireAnimationSpeed();
		FireVolley( Ballistics.Pellets, CatAttached );
		if ( CatAttached ) FireCatShot();
		needsReload = HasPrimaryAmmo();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( needsReload && NextPrimaryFire <= 0 )
		{
			needsReload = false;
			SetNextPrimaryFire( Powered ? DualReloadTime : ReloadTime );
			PlayReload( false, Powered );
		}
		if ( leftNeedsReload && NextSecondaryFire <= 0 )
		{
			leftNeedsReload = false;
			if ( !Powered ) return;
			SetNextSecondaryFire( DualReloadTime );
			PlayReload( true, true );
		}
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayReload( bool left, bool dual )
	{
		if ( !dual ) { OnReloadStarted(); return; }
		var model = left ? LeftView : WeaponModel;
		model?.Renderer?.Animation.Parameters.TryTrigger( "dual_reload" );
	}

	protected override void OnHolstered()
	{
		leftNeedsReload = needsReload = false;
		base.OnHolstered();
	}
}
