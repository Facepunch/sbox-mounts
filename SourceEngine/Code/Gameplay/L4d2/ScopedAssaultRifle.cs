namespace Source1.L4d2;

public sealed class ScopedAssaultRifle : MagazineFirearm, PlayerController.IEvents
{
	[Property, InputAction] public string ZoomButton { get; set; } = "ToolMenu";

	public ScopedAssaultRifle() => ZoomLevels = [55];

	// Retail schedules the SG 552's scoped shots 135 ms apart.
	protected override float ShotInterval => IsZoomed ? 0.135f : base.ShotInterval;

	protected override void Think()
	{
		base.Think();
		if ( !HasOwner || IsDeploying || IsReloading || !Input.Pressed( ZoomButton ) ) return;
		SetZoom( IsZoomed ? 0 : 1 );
		Sounds.PlayWeaponSound( this, "special3" );
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles input )
	{
		if ( IsActive && IsZoomed && ZoomLevels is { Count: > 0 } ) input *= ZoomLevels[0] / 90;
	}
}
