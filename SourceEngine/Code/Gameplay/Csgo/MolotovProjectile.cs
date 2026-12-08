namespace Source1.Csgo;

[Hide]
public sealed class Inferno : GroundFire
{
	protected override int MaxFlames => 16;
	protected override float Spacing => 42;
	protected override float Lifetime => 7;
	protected override float MaxRange => 150;
	protected override float SpreadDuration => 3;
	protected override float BurnDamage( GameObject target ) => 10;
}

public abstract class FireGrenadeProjectile : Css.Grenade
{
	protected override float Lifetime => 2;

	const float FloorNormal = 0.8660254f; // cos(30 degrees)

	public override void OnCollisionStart( Collision collision )
	{
		var normal = collision.Contact.Normal;
		var point = collision.Contact.Point;
		if ( normal.Dot( WorldPosition - point ) < 0 ) normal = -normal;
		if ( normal.z < FloorNormal ) { base.OnCollisionStart( collision ); return; }
		if ( Networking.IsHost && !GameObject.IsDestroyed ) Ignite( point + normal );
	}

	protected override void Expire()
	{
		var floor = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 128 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" ).Run();
		if ( floor.Hit && floor.Normal.z >= FloorNormal ) Ignite( floor.EndPosition + Vector3.Up );
		else GameObject.Destroy();
	}

	void Ignite( Vector3 origin )
	{
		if ( !SourceWaterMap.IsUnderwater( Scene, origin ) ) GroundFire.Ignite<Inferno>( origin, Attacker, MountName );
		GameObject.Destroy();
	}
}

[WeaponProjectile( Projectile.Kinds.CsgoMolotov )]
public sealed class MolotovProjectile : FireGrenadeProjectile
{
	protected override string BounceSound => "Molotov.Bounce";
}

[WeaponProjectile( Projectile.Kinds.CsgoIncendiary )]
public sealed class IncendiaryProjectile : FireGrenadeProjectile
{
	protected override string BounceSound => "IncGrenade.Bounce";
	protected override void AttachTrail( Vector3 tail ) =>
		MountedEffects.Attach( "incgrenade_thrown_trail", Visual, MountName, new Transform( tail ) );
}
