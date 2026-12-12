using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine2.KillingFloor.Loaders;
using UnrealEngine2.KillingFloor.Npcs;
using UnrealEngine2.KillingFloor.Prefabs;
using UnrealEngine2.KillingFloor.Weapons;

namespace UnrealEngine2.KillingFloor;

/// <summary>
/// Registers the NPCs: <c>entities/npcs/zeds/&lt;Edition&gt;/&lt;Class&gt;.prefab</c> for every Zed edition, each with
/// a generated animation graph under <c>animations/npcs/</c>.
/// </summary>
public sealed partial class GameMount
{
	partial void RegisterNpcs( MountContext context )
	{
		var sounds = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		// The Bloat's vomit globs (KFBloatVomit, hard-coded in ZombieBloat), tagged so other Bloats ignore them.
		string vomit = null;
		if ( WeaponCatalog.ZedProjectile( Scripts, "KFBloatVomit" ) is { } glob )
		{
			vomit = $"entities/projectiles/{glob.ClassName}.prefab";
			if ( glob.ExplosionSound is { } splash && sounds.Add( splash ) ) context.Add( ResourceType.GameResource, KfSound.EventPath( splash ), new KfSound( splash ) );
			context.Add( ResourceType.PrefabFile, vomit, new KfProjectilePrefab( glob, false ) { ImpactEffect = RegisterEffect( glob.ImpactEffect, loop: false ), DamageTag = "vomit" } );
		}
		foreach ( var zed in NpcCatalog.Zeds( Scripts ) )
		{
			var graph = $"animations/npcs/{zed.ClassName}.ag";
			context.Add( ResourceType.AnimationGraph, graph, new KfNpcGraph( zed.Mesh, zed.Animations ) );
			foreach ( var sample in new[] { zed.MoanSound, zed.MeleeHitSound, zed.PainSound, zed.DeathSound, zed.ChallengeSound } )
				if ( sample is not null && sounds.Add( sample ) ) context.Add( ResourceType.GameResource, KfSound.EventPath( sample ), new KfSound( sample ) );
			// Ranged specials reuse the players' projectiles: the Husk gun fireball and the L.A.W. rocket.
			string ranged = zed.Special switch
			{
				ZedSpecial.Fireball => "entities/projectiles/HuskGunProjectile.prefab",
				ZedSpecial.Patriarch => "entities/projectiles/LAWProj.prefab",
				ZedSpecial.Bile => vomit,
				_ => null,
			};
			// The Sandbox spawn menu lists mounted prefabs by loader tag: "npc" puts it on the NPCs tab.
			var prefab = new KfNpcPrefab( zed.Title, zed.Mesh, zed.Skins, graph, zed.Health, zed.Speed * Units.InchesPerUnit ) { Zed = zed, RangedProjectile = ranged, DrawScale = zed.DrawScale, CollisionHeight = zed.CollisionHeight, CollisionRadius = zed.CollisionRadius, PivotZ = zed.PivotZ, BurnEffect = RegisterEffect( zed.BurnEffect, loop: true ), DeathEffect = RegisterEffect( zed.DeathEffect, loop: false ) };
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/zeds/{zed.Edition.ToLowerInvariant()}/{zed.ClassName}.prefab", prefab );
		}
	}
}
