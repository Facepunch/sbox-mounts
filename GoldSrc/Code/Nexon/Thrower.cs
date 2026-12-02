using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

[Title( "Counter-Strike Nexon Thrower" )]
public sealed class Thrower : StudioMonster
{
	internal override void FireProjectile( GameObject target, Vector3 origin, Vector3 direction )
		=> NpcProjectile.Fire<ThrownProjectile>( this, target, origin, direction );
}

[Hide]
public sealed class ThrownProjectile : NpcProjectile
{
	string _impactSound;

	internal override void PrepareLaunch() => _impactSound = Shooter.GetComponent<Thrower>().Sounds.Hit;

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
	{
		base.OnImpact( victim, position, normal );
		if ( Sandbox.Mounting.Directory.Get( "csnz" ) is NexonMount mount )
			mount.NpcAudio.Emit( _impactSound, position );
	}
}
