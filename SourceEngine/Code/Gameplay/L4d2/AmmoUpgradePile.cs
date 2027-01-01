using System;

namespace Source1.L4d2;

[Alias( "Source1.L4d2.ExplosiveAmmoPile" )]
public sealed class AmmoUpgradePile : Component, Component.IPressable
{
	[Property] public bool Incendiary { get; set; }
	readonly HashSet<Guid> _collected = [];

	bool IPressable.Press( IPressable.Event e )
	{
		Collect( e.Source?.GetComponentInParent<PlayerController>( true ) );
		return true;
	}

	[Rpc.Host]
	void Collect( PlayerController player )
	{
		if ( !player.IsValid() || Rpc.Caller is { } caller && caller != (player.Network.Owner ?? Connection.Local) ) return;
		var survivor = player.Network.Owner?.Id ?? player.GameObject.Id;
		if ( _collected.Contains( survivor ) ) return;
		var ray = player.EyeTransform.ForwardRay;
		var hit = Scene.Trace.Ray( ray, player.ReachLength ).IgnoreGameObjectHierarchy( player.GameObject ).HitTriggers().Run();
		if ( hit.GameObject?.GetComponentInParent<AmmoUpgradePile>() != this ) return;
		var inventory = player.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return;
		var weapon = inventory.ActiveItem as Weapon;
		if ( weapon?.GetComponent<UpgradedRounds>( true ) is null )
			weapon = inventory.Items.OfType<Weapon>().FirstOrDefault( w => w.GetComponent<UpgradedRounds>( true ) is not null );
		if ( !weapon.IsValid() || weapon.ClipMaxSize <= 0 || weapon.IsReloading ) return;

		weapon.GetComponent<UpgradedRounds>( true ).Fill( weapon, Incendiary );
		_collected.Add( survivor );
	}
}

[Alias( "Source1.L4d2.ExplosiveRounds" )]
public sealed class UpgradedRounds : Component, L4d.ISlugAmmo
{
	[Sync( SyncFlags.FromHost )] public bool Incendiary { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Remaining { get; private set; }
	float? L4d.ISlugAmmo.SlugDamage => Remaining > 0 && !Incendiary ? 175f : null;

	internal void Fill( Weapon weapon, bool incendiary )
	{
		var ordinary = Math.Max( 0, weapon.Clip1 - Remaining );
		if ( ordinary > 0 && weapon.Ammo1 != int.MaxValue )
			weapon.Inventory.SetAmmo( weapon.PrimaryAmmoType, weapon.Ammo1 + ordinary );
		Remaining = weapon.Clip1 = weapon.ClipMaxSize;
		Incendiary = incendiary;
	}

	protected override void OnStart() => GetComponent<Weapon>().ShotFired += Spend;

	protected override void OnDestroy()
	{
		if ( GetComponent<Weapon>( true ) is { } weapon ) weapon.ShotFired -= Spend;
	}

	void Spend( BaseCombatWeapon.ShotEffect shot )
	{
		if ( !Networking.IsHost || Remaining <= 0 ) return;
		Remaining--;
		if ( !shot.Hit ) return;
		if ( !Incendiary && GetComponent<Weapon>() is { Ballistics.Pellets: > 1 } shotgun )
			ShellBlast( shotgun, shot );
		var actor = shot.HitObject?.GetComponentInParent<PlayerController>()?.GameObject
			?? shot.HitObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
		if ( actor.IsValid() )
		{
			if ( !Incendiary ) return;
			IncendiaryFire.Ignite( actor, GetComponent<Weapon>().AttackInstigator, GameObject, ammunition: true );
		}
		Impact( shot.HitPosition, shot.Normal, Incendiary );
	}

	void ShellBlast( Weapon weapon, BaseCombatWeapon.ShotEffect shot )
	{
		// Retail's slug splash passes bullet damage filters, including on neighboring props.
		const float radius = 150;
		var origin = shot.HitPosition + shot.Normal;
		var seen = new HashSet<GameObject>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, radius ) ) )
		{
			var victim = obj.GetComponentInParent<IDamageable>();
			if ( victim is not Component target || !seen.Add( target.GameObject ) ) continue;
			var bounds = target.GameObject.GetBounds();
			var point = bounds.ClosestPoint( origin );
			var peak = target.GetComponentInParent<PlayerController>() is null ? 350f : 8f;
			var damage = peak * (1 - origin.Distance( bounds.Center ) / radius);
			if ( damage <= 0 ) continue;
			var hit = Scene.Trace.Ray( origin, point ).WithoutTags( "trigger", "debris" ).Run();
			if ( hit.Hit && hit.GameObject?.GetComponentInParent<IDamageable>() != victim ) continue;
			if ( target is Prop { IsProxy: true } && target.Network.Owner is { } owner )
			{
				using var recipient = Rpc.FilterInclude( owner );
				PropDamage.ApplyHit( target.GameObject, weapon.AttackInstigator, GameObject, origin, point, Vector3.Zero, damage, [DamageTags.Bullet] );
			}
			else victim.OnDamage( new DamageInfo( damage, weapon.AttackInstigator, GameObject ) { Origin = origin, Position = point, Tags = { DamageTags.Bullet } } );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Impact( Vector3 position, Vector3 normal, bool incendiary )
	{
		if ( Application.IsDedicatedServer ) return;
		var particle = incendiary ? "impact_incendiary_generic" : "impact_explosive_ammo_world";
		MountedEffects.Spawn( particle, new Transform( position, Rotation.LookAt( normal ) ), "l4d2" );
	}
}
