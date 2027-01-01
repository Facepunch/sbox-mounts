namespace IdTech3.jedi;

public sealed partial class JediSaberWeapon
{
	private PlayerController cameraOwner;
	private bool previousThirdPerson;
	private void UpdateCameraMode()
	{
		var player = Owner;
		if ( !IsHeld || !IsActive || !player.IsValid() || player.IsProxy )
		{
			RestoreCameraMode();
			return;
		}
		if ( cameraOwner != player )
		{
			RestoreCameraMode();
			cameraOwner = player;
			previousThirdPerson = player.ThirdPerson;
		}
		player.ThirdPerson = true;
	}
	private void RestoreCameraMode()
	{
		if ( cameraOwner.IsValid() )
			cameraOwner.ThirdPerson = previousThirdPerson;
		cameraOwner = null;
	}
	protected override void OnHolstered()
	{
		RestorePlayerMode();
		RestoreCameraMode();
		base.OnHolstered();
	}
}
