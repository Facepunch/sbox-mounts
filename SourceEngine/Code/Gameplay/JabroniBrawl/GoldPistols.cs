namespace Source1.JabroniBrawl;

public sealed class GoldPistols : BulletWeapon
{
	const float SpreadCone = 0.06f;

	bool _secondPistol;

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( SpreadCone ) * SpreadScale;

	internal override string WorldMuzzleAttachment => _secondPistol ? "muzzle" : "muzzle2";
	internal override string SelectAttackClip( WeaponClips clips ) => _secondPistol ? clips.SecondaryFire : clips.Fire;

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) _secondPistol = !_secondPistol;
	}
}
