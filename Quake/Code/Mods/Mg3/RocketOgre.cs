namespace Quake.Mods.Mg3;

internal sealed class RocketOgrePrefab( string game ) : OgrePrefab( game, "progs/ogre_rocket.mdl", "Rocket Ogre" )
{
	protected override OgreWeapon CreateWeapon( GameObject go ) => new GameObject( go, true, "Rocket launcher" ).AddComponent<RocketOgreWeapon>();

	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		base.Configure( go, renderer, path, game );
		var ogre = go.GetComponent<Ogre>( true );
		ogre.VolleySize = 2;
		ogre.PainSound = Host.AssetPath( game, "sound/armagon/pain.wav", "vsnd" );
		ogre.DeathSound = Host.AssetPath( game, "sound/armagon/sight2.wav", "vsnd" );
		ogre.FireSound = Host.AssetPath( game, "sound/weapons/sgun1.wav", "vsnd" );
		var gun = (RocketOgreWeapon)ogre.Weapon;
		gun.Grenade = false;
		gun.Missile = Host.AssetPath( game, "progs/missile.mdl", "vmdl" ) is { } missile ? Model.Load( missile ) : null;
	}
}

public sealed class RocketOgreWeapon : OgreWeapon
{
	internal override void Fire( GameObject owner, GameObject target, int shot )
	{
		if ( Missile is not { IsError: false } ) return;
		var lead = target.GetComponent<Rigidbody>()?.Velocity.WithZ( 0 ) ?? Vector3.Zero;
		var offset = owner.WorldRotation.Right * (shot * 64 * (Game.Random.Float() > 0.5f ? -1 : 1));
		var aim = target.WorldPosition - owner.WorldPosition;
		var direction = (aim + lead * (aim.Length / 1200) + offset + Vector3.Down * 24).Normal;
		var origin = owner.WorldPosition + Vector3.Up * 40 + owner.WorldRotation.Forward * 8;
		SpawnProjectile( owner, origin, Rotation.LookAt( direction ), direction * 600, 40 );
	}

	protected override LauncherProjectile CreateProjectile( GameObject go )
	{
		var rocket = go.AddComponent<OgreRocket>();
		rocket.Speed = 600;
		return rocket;
	}
}

[Hide]
public sealed class OgreRocket : LauncherProjectile
{
	private TimeSince flight = 0;
	protected override float DirectDamage( Component actor ) => flight < 0.2f ? 20 : Blast.ScaleDamage( actor, actor is Zombie ? 60 : 40 );
	protected override void OnRocketImpact( Vector3 position, IDamageable target )
	{
		if ( flight < 0.2f ) GameObject.Destroy();
		else base.OnRocketImpact( position, target );
	}
}
