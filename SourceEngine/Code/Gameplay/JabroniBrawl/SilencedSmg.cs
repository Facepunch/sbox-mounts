namespace Source1.JabroniBrawl;

public sealed class SilencedSmg : BulletWeapon
{
	const float SingleSpread = 0.03f;
	const float DualSpread = 0.0125f;

	[Sync, Change( nameof( OnModeChanged ) )] public bool DualWield { get; private set; }

	internal override bool UsesDeployedClips => DualWield;
	internal override string DeployedActivitySuffix => "_TWO";
	internal override string DeployActivity => "ACT_HANDGUN_TO_TWO";
	internal override string UndeployActivity => "ACT_HANDGUN_TO_ONE";

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( DualWield ? DualSpread : SingleSpread ) * SpreadScale;

	public override bool HasSecondaryAmmo() => true;
	public override bool CanSecondaryAttack() => !IsDeploying && !IsReloading && NextSecondaryFire <= 0;

	public override void SecondaryAttack()
	{
		DualWield = !DualWield;
		SetNextFire( Duration( DualWield ? DeployActivity : UndeployActivity ) );
	}

	void OnModeChanged( bool previous, bool dual )
	{
		if ( Setup.Data is WeaponData data ) data.RecoilForMode( dual )?.Apply( this );

		var reload = Duration( dual ? "ACT_VM_RELOAD_TWO" : "ACT_VM_RELOAD" );
		if ( reload > 0 ) ReloadTime = reload;
		(WeaponModel as SourceViewModel)?.OnDeployChanged( dual );
	}

	float Duration( string activity )
	{
		var model = Setup.ViewModel;
		return model.IsValid() ? WeaponClips.Duration( model, ModelSequences.Of( model ).FindActivity( activity ) ) : 0;
	}
}
