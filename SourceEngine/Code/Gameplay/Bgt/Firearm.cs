namespace Source1.Bgt;

public class Firearm : BulletWeapon
{
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	protected override bool UseSpreadDisk => true;
}
