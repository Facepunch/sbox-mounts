namespace GoldSrc.HalfLife;

internal interface INonSolidBlastTarget : Component.IDamageable
{
	bool IsWithinBlastRadius( Vector3 origin, float radius );
}

[Library]
internal static partial class Blast
{
	internal static void DamageInRadius( GameObject inflictor, GameObject attacker, Vector3 origin, float damage, float radius, params System.ReadOnlySpan<string> tags )
		=> DamageInRadius( inflictor, attacker, origin, damage, radius, null, tags );

	internal static void DamageInRadius( GameObject inflictor, GameObject attacker, Vector3 origin, float damage, float radius,
		System.Func<Component, bool> canDamage, params System.ReadOnlySpan<string> tags )
	{
		inflictor.Scene.GetSystem<Sandbox.Npcs.NpcSystem>()?.EmitStimulus( "explosion", origin, inflictor, 1024, 1 );
		ApplyRadiusDamage( inflictor, attacker, origin, damage, radius, damage, false, canDamage, tags );
	}

	internal static void DamageInRadius( GameObject inflictor, GameObject attacker, Vector3 origin, float damage, float radius,
		float deathmatchDamage, params System.ReadOnlySpan<string> tags )
	{
		inflictor.Scene.GetSystem<Sandbox.Npcs.NpcSystem>()?.EmitStimulus( "explosion", origin, inflictor, 1024, 1 );
		ApplyRadiusDamage( inflictor, attacker, origin, damage, radius, deathmatchDamage, false, null, tags );
	}

	internal static void ApplyRadiusDamage( GameObject inflictor, GameObject attacker, Vector3 origin, float damage, float radius,
		bool ignoreAttacker, params System.ReadOnlySpan<string> tags )
		=> ApplyRadiusDamage( inflictor, attacker, origin, damage, radius, damage, ignoreAttacker, null, tags );

	static void ApplyRadiusDamage( GameObject inflictor, GameObject attacker, Vector3 origin, float damage, float radius,
		float deathmatchDamage, bool ignoreAttacker, System.Func<Component, bool> canDamage, System.ReadOnlySpan<string> tags )
	{
		var scene = inflictor.Scene;
		var submerged = WaterBody.Find( scene, origin ).IsValid();
		origin += Vector3.Up;
		var nonSolid = scene.GetAllComponents<INonSolidBlastTarget>()
			.Where( target => target.IsWithinBlastRadius( origin, radius ) ).OfType<Component>();
		var victims = scene.FindInPhysics( new Sphere( origin, radius ) )
			.Select( obj => obj.GetComponentInParent<Component.IDamageable>() ).OfType<Component>()
			.Concat( nonSolid ).Distinct().ToArray();
		foreach ( var victim in victims )
		{
			if ( !victim.IsValid() || (ignoreAttacker && victim.GameObject.Root == attacker?.Root) || canDamage?.Invoke( victim ) == false ||
				!Npc.SharesWaterLevel( victim.GameObject, submerged ) ) continue;
			var target = Npc.TargetBodyPosition( victim.GameObject );
			var hit = scene.Trace.Ray( origin, target ).IgnoreGameObjectHierarchy( inflictor ).WithoutTags( "debris" ).Run();
			if ( hit.Hit && hit.GameObject != victim.GameObject && hit.GameObject?.IsAncestor( victim.GameObject ) != true ) continue;
			var amount = WeaponDamage.ForTarget( attacker, victim.GameObject, damage, deathmatchDamage )
				* (1 - origin.Distance( hit.EndPosition ) / radius);
			if ( amount <= 0 ) continue;
			var info = new DamageInfo { Attacker = attacker, Weapon = inflictor, Damage = amount, Origin = origin, Position = hit.EndPosition };
			foreach ( var tag in tags ) info.Tags.Add( tag );
			((Component.IDamageable)victim).OnDamage( info );
		}
	}
}
