namespace Source1.Doi;

/// <summary>A Day of Infamy gun. Fire rate, clip, damage and range come from its theater entry; the spread is its cone from the hip, narrowed by aiming.</summary>
public partial class Firearm : BulletWeapon
{
	protected override bool UseSpreadDisk => true;

	public override Vector2 CurrentSpread => Setup.Data?.Accuracy is { } cone ? SpreadDegrees( cone ) * SpreadScale * SpreadShare : base.CurrentSpread;
}
