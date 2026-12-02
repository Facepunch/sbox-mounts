namespace Source1.JabroniBrawl;

public sealed class Z89 : BulletWeapon
{
	const float SpreadCone = 0.025f;

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( SpreadCone ) * SpreadScale;
}
