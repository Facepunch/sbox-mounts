namespace Source1.BlackMesa;

/// <summary>weapon_357: attack2 raises the sight for as long as it is held, rather than toggling it.</summary>
public sealed class Revolver : BulletWeapon
{
	public override bool CanSecondaryAttack() => false;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || !HasOwner || IsProxy ) return;
		var raised = Input.Down( "attack2" ) && !IsReloading && !IsDeploying;
		if ( raised != IsZoomed ) SetZoom( raised ? 1 : 0 );
	}
}
