namespace Source1.JabroniBrawl;

public sealed class ThrownMolotov : ThrownGrenade
{
	const float ActorBurnTime = 10;
	const float PropBurnTime = 24;
	protected override string ExplosionSound => "JB.Projectile.Grenade_Fire.Explode";

	protected override void AttachTrail( Vector3 tail )
		=> MountedEffects.Attach( "jb_molotov_trail", Visual, MountName, new Transform( tail ) );

	protected override void OnContact( SceneTraceResult contact )
	{
		WorldPosition = contact.EndPosition + contact.Normal * 0.6f;
		BreakBottle( Rotation.LookAt( contact.Normal ) );
	}

	protected override void Expire() => BreakBottle( Rotation.Identity );

	void BreakBottle( Rotation rotation )
	{
		var origin = WorldPosition;
		var targets = new HashSet<GameObject>();
		foreach ( var collider in Scene.FindInPhysics( new Sphere( origin, Radius ) ) )
		{
			if ( collider.GetComponentInParent<IDamageable>() is not Component { IsValid: true } victim
				|| !targets.Add( victim.GameObject ) ) continue;
			if ( victim is Prop prop )
			{
				if ( prop.Health > 0 && prop.Model?.GetData<PropDamageModifiers>()?.FireResistant != true )
					PropFire.Ignite( prop, PropBurnTime );
				continue;
			}

			var bound = victim.GameObject.GetBounds().Center;
			var direction = (bound - origin).Normal;
			var hit = Scene.Trace.Ray( origin + direction * 6, bound ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "projectile" ).Run();
			if ( hit.Hit && !victim.GameObject.IsDescendant( hit.GameObject ) ) continue;
			IncendiaryBurn.Ignite( victim.GameObject, Attacker, Weapon?.GameObject, ActorBurnTime );
		}
		Explode( particle: "jb_incendiary_grenade", rotation: rotation, sound: ExplosionSound );
	}
}
