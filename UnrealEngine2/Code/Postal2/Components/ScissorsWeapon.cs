using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ScissorsWeapon : ThrowableWeapon
{
	bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };

	public override void PrimaryAttack()
	{
		if ( Powered ) StartThrow( false, leftHand: true );
		else base.PrimaryAttack();
	}

	public override void SecondaryAttack()
	{
		if ( Powered ) StartThrow( false, leftHand: false );
		else base.SecondaryAttack();
	}

	protected override bool WantsSecondaryAttack() => Powered ? Input.Down( "attack2" ) : base.WantsSecondaryAttack();

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		UpdateLeftView( Powered );
	}

	protected override void LaunchProjectile( GameObject projectile, Vector3 direction, bool alternate )
	{
		var scissors = projectile.GetComponent<ThrownScissors>();
		if ( !Networking.IsActive && GameObject.PrefabInstanceSource is { Length: > 0 } source ) scissors.Pickup = GameObject.GetPrefab( source );
		scissors.Launch( Attacker, direction, Holder is PlayerController player ? player.Velocity : Sandbox.Npcs.BaseNpc.GetVelocity( Attacker ) );
	}
}
