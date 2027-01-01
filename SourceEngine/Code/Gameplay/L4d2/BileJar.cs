namespace Source1.L4d2;

public sealed class BileJar : L4d.SurvivorGrenade
{
	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius ) =>
		Projectile.Spawn<BileJarProjectile>( attacker, MountContent.OfWeapon( this ), origin, velocity, 0, 0, ProjectileModel, weapon: this );
}

public sealed class BileJarProjectile : L4d.ThrownGrenade, Component.ICollisionListener
{
	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || collision.Other.GameObject.Root == LaunchIgnoreRoot?.Root ) return;
		var point = collision.Contact.Point;
		BileLure.Spill( Scene, point, Attacker, MountName );
		Shatter( point, MountName );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Shatter( Vector3 point, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "vomit_jar", new Transform( point ), mount );
		if ( Sounds.Sound( "CedaJar.Explode", mount ) is { } sound ) Sound.Play( sound, point );
	}
}

/// <summary>A broken jar draws commons to coated infected, or to the splash when it missed.</summary>
[Hide]
public sealed class BileLure : Component
{
	readonly List<GameObject> _coated = [];
	TimeSince _age;

	internal static void Spill( Scene scene, Vector3 point, GameObject thrower, string mount )
	{
		if ( !Networking.IsHost ) return;
		var go = new GameObject( true, "Bile scent" ) { WorldPosition = point, NetworkMode = NetworkMode.Never };
		var lure = go.AddComponent<BileLure>();
		lure._age = 0;
		// vomitjar_radius 110, vomitjar_radius_survivors 0.
		foreach ( var npc in scene.GetAllComponents<CreatureNpc>() )
		{
			if ( npc is not (L4d.SpecialInfected or L4d.CommonInfected) || npc.Health <= 0 ) continue;
			var body = CombatNpc.Body( npc.GameObject );
			if ( body.ClosestPoint( point ).Distance( point ) > 110 ) continue;
			var ray = scene.Trace.Ray( point, body.Center ).WithoutTags( "trigger", "projectile", "npc", "player", "playercontroller" )
				.IgnoreGameObjectHierarchy( npc.GameObject ).Run();
			if ( ray.Hit ) continue;
			lure._coated.Add( npc.GameObject );
			if ( npc is L4d.Witch && thrower.IsValid() )
				npc.GetComponent<L4d.WitchRage>()?.Provoke( thrower );
		}
		foreach ( var common in scene.GetAllComponents<L4d.InfectedState>() ) common.Alert();
		foreach ( var director in scene.GetAllComponents<L4d.HordeDirector>() )
			if ( director.MountName == mount && !director.Horde ) director.StartMob();
	}

	internal static GameObject Target( L4d.CommonInfected seeker )
	{
		var lure = seeker.Scene.GetAllComponents<BileLure>().Where( x => x._age < 20 )
			.MinBy( x => x.WorldPosition.DistanceSquared( seeker.WorldPosition ) );
		if ( !lure.IsValid() ) return null;
		return lure._coated.Where( victim => victim.IsValid() && victim != seeker.GameObject &&
			victim.GetComponent<CreatureNpc>() is { Health: > 0 } )
			.MinBy( victim => victim.WorldPosition.DistanceSquared( seeker.WorldPosition ) ) ?? lure.GameObject;
	}

	protected override void OnFixedUpdate()
	{
		if ( _age >= 20 ) GameObject.Destroy();
	}
}
