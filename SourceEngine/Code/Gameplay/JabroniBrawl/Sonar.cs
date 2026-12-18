namespace Source1.JabroniBrawl;

public sealed class Sonar : Weapon
{
	const float CycleTime = 3;
	[Property] public bool Pro { get; set; }
	TimeUntil _nextPulse;

	public Sonar() => PrimaryDelay = CycleTime;

	public override bool CanPrimaryAttack() => !IsDeploying && _nextPulse <= 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack() => Pulse();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Pulse()
	{
		if ( !IsActive || !HasOwner || IsDeploying || _nextPulse > 0 || !TakePrimaryAmmo() ) return;
		_nextPulse = CycleTime;
		SonarPulse.Send( Attacker, AimRay.Position, Pro ? 3600 : 1800, Pro ? 720 : 360 );
		PresentPulse();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentPulse()
	{
		SetNextFire( CycleTime );
		TimeSinceShoot = 0;
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( "pulse" );
		else WeaponModel?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}
}
