using Sandbox;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	void RegisterFireExplosions( MountContext context, WeaponAssets assets, BaseFileSystem files )
	{
		const string starter = "FX/DynamicFireStarterRing";
		var molotov = classes["FX/MolotovExplosion"];
		var ball = ReadEmitters( molotov.FireballEffect, files ).Single();
		var delayedBall = assets.RegisterLayer( context, $"{molotov.FireballEffect}/molotov", ball with { Delay = ball.Delay + Vector2.One * 0.4f }, false );
		var pillar = assets.RegisterSpriteEffect( context, molotov.PillarEffect );
		var height = classes[molotov.PillarEffect].BallHeight.Value * Units.InchesPerUnit;
		Register( context, "FX/MolotovExplosion", "effects/molotov_ground_fire.prefab" );
		Register( context, "FX/NapalmExplosion", "effects/napalm_ground_fire.prefab" );

		void Register( MountContext context, string effect, string ground )
		{
			var impact = classes[effect];
			RegisterGroundFire( context, assets, ground, starter, impact.PuddleEffect );
			var glass = string.IsNullOrEmpty( impact.BreakEffect ) ? null : assets.RegisterSpriteEffect( context, impact.BreakEffect );
			context.Add( ResourceType.PrefabFile, $"effects/{effect}.prefab", new MolotovExplosionPrefab(
				Inherited( effect, e => e.BlastDamage ).Value, impact.BlastRadius.Value * Units.InchesPerUnit, impact.BlastAirSound,
				glass, pillar, delayedBall, height, ground ) { ExplosiveDamage = IsExplosiveDamage( effect ), HearingRange = ExplosionHearingRange( effect ), Burns = Inherited( effect, e => e.DamageType ) == "BaseFX/NapalmDamage" } );
		}
	}

	string RegisterGroundFire( MountContext context, WeaponAssets assets, string path, string starter, string puddle )
	{
		var ring = assets.RegisterGroundLayer( context, starter, false );
		var fire = assets.RegisterGroundLayer( context, puddle, true );
		context.Add( ResourceType.PrefabFile, path, new GroundFirePrefab( ring, fire, Inherited( starter, e => e.UseRadius ).Value * Units.InchesPerUnit,
			Inherited( starter, e => e.GrowTime ).Value, Inherited( starter, e => e.CheckTime ).Value, Inherited( starter, e => e.PuddleTime ).Value,
			Inherited( puddle, e => e.FadeTime ).Value, Inherited( puddle, e => e.WaitAfterFadeTime ).Value,
			assets.RegisterWeaponSound( context, Inherited( puddle, e => e.LoopSound ), true ), Inherited( puddle, e => e.ProjectileDamage ).Value ) );
		return path;
	}
}
