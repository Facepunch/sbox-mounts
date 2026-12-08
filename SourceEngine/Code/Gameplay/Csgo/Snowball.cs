namespace Source1.Csgo;

[WeaponProjectile( Projectile.Kinds.CsgoSnowball )]
public sealed class Snowball : Projectile
{
	protected override float Gravity => 320;

	protected override void Hit( SceneTraceResult contact )
	{
		if ( !contact.HasTag( "source1_sky" ) )
		{
			DamageVictim( contact, ["impact"] );
			Splat( contact.HitPosition, contact.Normal, MountName );
		}
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Splat( Vector3 position, Vector3 normal, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "weapon_snowball_impact", new Transform( position, Rotation.LookAt( normal ) ), mount );
		if ( Sounds.Sound( "Player.SnowballHit", mount ) is { } sound ) Sound.Play( sound, position );
	}
}
