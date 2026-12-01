namespace Source1.JabroniBrawl;

public sealed class Ration : ThrowablePickupWeapon
{

	protected override string ThrowClip( bool charged, bool empty ) => charged ? "hack_throw" : "hack_toss";

	protected override void SpawnPickup( Vector3 origin, Vector3 velocity )
		=> Projectile.Spawn<ThrownRation>( Attacker, Mount.GameId, origin, velocity, 0, 0,
			ThrownRation.PackModel, weapon: this, rotation: Rotation.LookAt( velocity ) );
}
