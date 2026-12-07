using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine2.KillingFloor.Loaders;
using UnrealEngine2.KillingFloor.Prefabs;
using UnrealEngine2.KillingFloor.Script;
using UnrealEngine2.KillingFloor.Weapons;

namespace UnrealEngine2.KillingFloor;

/// <summary>
/// Registers the gameplay resources built from KF's UnrealScript defaults:
/// <list type="bullet">
/// <item><c>entities/weapons/&lt;Class&gt;.prefab</c> — one per weapon (Gold/Camo/Neon editions included)</item>
/// <item><c>weapons/&lt;Class&gt;/view.prefab</c>, <c>world.prefab</c> and <c>animations/weapons/&lt;Class&gt;.ag</c></item>
/// <item><c>entities/projectiles/&lt;Class&gt;.prefab</c>, <c>ammo/&lt;Class&gt;.ammo</c> and <c>.sound</c> events next to their samples</item>
/// </list>
/// NPCs are registered by <see cref="RegisterNpcs"/>.
/// </summary>
public sealed partial class GameMount
{
	internal ScriptClasses Scripts { get; private set; }

	/// <summary>
	/// Every weapon the mount registers (the muzzle tuning scene builds its gallery from these). Read again from the
	/// scripts if a hotload dropped the list (a hotloaded mount keeps its files but not what it read from them).
	/// </summary>
	internal IReadOnlyList<WeaponInfo> Weapons
	{
		get
		{
			if ( _weapons is not { Count: > 0 } && GameFiles is not null )
				_weapons = WeaponCatalog.Build( Scripts ??= new ScriptClasses( GameFiles ) );
			return _weapons ?? [];
		}
	}
	List<WeaponInfo> _weapons;

	partial void RegisterGameplay( MountContext context )
	{
		if ( GameFiles is null ) return;
		Scripts = new ScriptClasses( GameFiles );
		var weapons = _weapons = new List<WeaponInfo>();
		var sounds = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var registered = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		// MountContext is a ref struct, so the local helpers queue their resources and they're added below.
		var pending = new List<(ResourceType Type, string Path, ResourceLoader Loader)>();
		void Sound( string sample )
		{
			if ( sample is not null && sounds.Add( sample ) )
				pending.Add( (ResourceType.GameResource, KfSound.EventPath( sample ), new KfSound( sample )) );
		}

		foreach ( var weapon in WeaponCatalog.Build( Scripts ) )
		{
			weapons.Add( weapon );
			var id = weapon.ClassName;
			var graph = $"animations/weapons/{id}.ag";
			var view = $"weapons/{id}/view.prefab";
			context.Add( ResourceType.AnimationGraph, graph, new KfWeaponViewGraph( weapon ) );
			context.Add( ResourceType.PrefabFile, view, new KfViewModelPrefab( weapon, graph ) );
			string world = null;
			if ( weapon.WorldMesh is not null )
			{
				world = $"weapons/{id}/world.prefab";
				context.Add( ResourceType.PrefabFile, world, new KfWorldModelPrefab( weapon, HoldPlacement.For( weapon ) ) );
			}

			string Ammo( string ammoClass, int max, string title )
			{
				if ( ammoClass is null ) return null;
				var path = $"ammo/{ammoClass}.ammo";
				if ( registered.Add( path ) ) pending.Add( (ResourceType.GameResource, path, new KfAmmo( title ?? ammoClass, max )) );
				return path;
			}
			string Projectile( FireInfo fire )
			{
				if ( fire?.Projectile is null ) return null;
				// The Husk gun's weak and strong shots, picked by how long it was charged (KfWeapon.FireCharged).
				RegisterProjectile( fire.WeakProjectile, fire.Kind );
				RegisterProjectile( fire.StrongProjectile, fire.Kind );
				return RegisterProjectile( fire.Projectile, fire.Kind );
			}
			string RegisterProjectile( ProjectileInfo p, FireKind kind )
			{
				if ( p is null ) return null;
				var path = ProjectilePath( p );
				if ( registered.Add( path ) )
				{
					Sound( p.ExplosionSound );
					Sound( p.BeepSound );
					pending.Add( (ResourceType.PrefabFile, path, new KfProjectilePrefab( p, kind == FireKind.Flame )
					{
						TrailEffect = RegisterEffect( p.TrailEffect, loop: true ),
						ImpactEffect = RegisterEffect( p.ImpactEffect, loop: false ),
						// The BlowerThrower sprays Bloat bile, which Bloats shrug off as they do their own.
						DamageTag = p.ClassName.Contains( "Bile", StringComparison.OrdinalIgnoreCase ) ? "vomit" : null,
					}) );
				}
				return path;
			}

			Sound( weapon.SelectSound );
			Sound( weapon.Primary?.Sound );
			Sound( weapon.Primary?.DrySound );
			Sound( weapon.Secondary?.Sound );
			Sound( weapon.IdleSound );
			foreach ( var fire in new[] { weapon.Primary, weapon.Secondary } )
			{
				Sound( fire?.StartSound );
				Sound( fire?.ChargeSound );
				Sound( fire?.ChargedSound );
				Sound( fire?.LoopSound );
				Sound( fire?.EndSound );
			}
			var prefab = new KfWeaponPrefab( weapon, view, world,
				Ammo( weapon.AmmoClass, weapon.MaxAmmo, weapon.AmmoTitle ), Ammo( weapon.AltAmmoClass, weapon.AltMaxAmmo, null ),
				Projectile( weapon.Primary ), Projectile( weapon.Secondary ) );
			// The Sandbox spawn menu lists mounted prefabs by loader tag: "weapon" puts it on the Weapons tab.
			prefab.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, $"entities/weapons/{id}.prefab", prefab );
		}

		foreach ( var (type, path, loader) in pending ) context.Add( type, path, loader );
		RegisterNpcs( context );
		AddEffects( context );
	}

	partial void RegisterNpcs( MountContext context );

	/// <summary>Where a KF projectile class's prefab is registered.</summary>
	internal static string ProjectilePath( ProjectileInfo projectile ) => $"entities/projectiles/{projectile.ClassName}.prefab";
}
