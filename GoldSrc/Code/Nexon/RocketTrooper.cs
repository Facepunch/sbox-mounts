using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

[Title( "Counter-Strike Nexon Rocket Trooper" )]
public sealed class RocketTrooper : StudioMonster
{
	internal override void FireProjectile( GameObject target, Vector3 origin, Vector3 direction )
		=> NpcProjectile.Fire<StudioRocket>( GameObject, ProjectilePath, Definition.Damage, target, origin, direction, 800 );
}

[Hide]
public sealed class StudioRocket : NpcProjectile
{
	internal override float Lifetime => 10.1f;
	internal override string HitTag => "blast";
	bool _trailing;

	protected override void OnFixedUpdate()
	{
		if ( Age < 0.1f ) return;
		base.OnFixedUpdate();
	}

	protected override void OnUpdate()
	{
		if ( _trailing || Age < 0.1f || Sandbox.Mounting.Directory.Get( "csnz" ) is not NexonMount mount ) return;
		_trailing = true;
		ProjectileTrail.Attach( GameObject, mount, "Rocket smoke", "smoke", 0.5f, 1.5f, new Color32( 224, 224, 255, 255 ) );
	}

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
	{
		var origin = position + normal * 45;
		ShowExplosion( origin );
		const float radius = 157.48f;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var point = player.GameObject.GetBounds().Center;
			var distance = origin.Distance( point );
			if ( distance >= radius ) continue;
			var trace = Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().Run();
			if ( trace.Hit && trace.GameObject?.GetComponentInParent<PlayerController>() != player ) continue;
			DamageVictim( player.GameObject.GetComponentInParent<IDamageable>(), point, amount: Damage * (1 - distance / radius) );
		}
		if ( Sandbox.Mounting.Directory.Get( "csnz" ) is NexonMount mount )
			mount.NpcAudio.Emit( "studio/monster/a104rl_attack_exp.wav", origin, volume: 0.4f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowExplosion( Vector3 origin )
	{
		if ( Sandbox.Mounting.Directory.Get( "csnz" ) is not NexonMount mount ) return;
		Blast.SpriteEffect( mount, "Rocket fireball", "fexplo", origin + Vector3.Up * 20, 0.8f, 30 );
		var offset = new Vector3( Game.Random.Float( -10, 10 ), Game.Random.Float( -10, 10 ), Game.Random.Float( 5, 10 ) );
		Blast.SpriteEffect( mount, "Rocket explosion", "eexplo", origin + offset, 1, 30 );
	}
}
