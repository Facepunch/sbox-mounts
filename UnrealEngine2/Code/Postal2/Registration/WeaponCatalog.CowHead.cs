using Sandbox.Mounting;
using System;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	ThrowableSetup.CowHeadFlight RegisterCowHeadProjectile( MountContext context, string burst, string puffEffect, string restEffect, string cloudEffect, string idleSound, float variation )
	{
		const string cloud = "FX/AnthCloud", puff = "FX/AnthPuff", resting = "FX/AnthBall";
		const string cloudPrefab = "entities/projectiles/FX/AnthCloud.prefab", puffPrefab = "entities/projectiles/FX/AnthPuff.prefab";
		var unit = Units.InchesPerUnit;
		float Radius( string key ) => Inherited( key, e => e.CloudRadius ).Value * unit;
		float Damage( string key ) => Inherited( key, e => e.ProjectileDamage ).Value;

		context.Add( ResourceType.PrefabFile, cloudPrefab, new CowHeadCloudPrefab( cloudEffect, Radius( cloud ), Damage( cloud ),
			fullRadius: classes[cloud].ProjectileRadius.Value * (0.5f * unit) ) );
		context.Add( ResourceType.PrefabFile, puffPrefab, new CowHeadCloudPrefab( puffEffect, Radius( puff ), Damage( puff ), lifespan: classes[puff].LifeSpan.Value ) );

		var head = classes["Inventory/CowHeadProjectile"];
		context.Add( ResourceType.PrefabFile, "entities/projectiles/Inventory/CowHeadProjectile.prefab", new CowHeadPrefab( head.Model, head.Skins,
			head.ProjectileRadius.Value * unit, head.LifeSpan.Value, head.Mass.Value, head.ProjectileDamage.Value, head.MomentumTransfer.Value * unit,
			head.Rebound.Value, head.MinimumBounceSpeed.Value * unit, head.BounceSound, head.MinimumRepeatSoundSpeed.Value * unit,
			puffPrefab, restEffect, Radius( resting ), Damage( resting ), cloudPrefab, classes[puff].ProjectileHeight.Value * unit,
			head.ProjectileHealth.Value, head.MinimumSelfDamageSpeed.Value * unit, head.BurnSkin, burst, head.BlastAirSound ) );
		return new( head.ProjectileSpeed.Value * unit, head.Spin.Value * (MathF.Tau / 65536), variation, idleSound );
	}
}
