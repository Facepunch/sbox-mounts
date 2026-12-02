namespace Source1.JabroniBrawl;

public sealed class Cash : ThrowablePickupWeapon
{
	protected override string WindupClip => "wind_up";

	protected override string ThrowClip( bool charged, bool empty )
		=> charged ? (empty ? "hurl_single_last" : "hurl_single") : (empty ? "throw_single_last" : "throw_single");

	protected override void PlayThrowVoice()
	{
		if ( Sounds.Sound( $"JBVoice.CashThrow{Game.Random.Int( 1, 4 )}", Mount.GameId ) is { } sound )
			Sounds.PlayWeaponSound( this, sound );
	}

	protected override void SpawnPickup( Vector3 origin, Vector3 velocity )
		=> Projectile.Spawn<ThrownCash>( Attacker, Mount.GameId, origin, velocity, 0, 0,
			ThrownCash.PackModel, weapon: this, rotation: Rotation.LookAt( velocity ) );
}
