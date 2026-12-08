using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	bool IsExplosiveDamage( string effect )
	{
		var type = Inherited( effect, e => e.DamageType );
		return type == "BaseFX/ExplodedDamage" || (type is not null && DerivesFrom( type, "BaseFX/ExplodedDamage" ));
	}

	sealed class WeaponAssets( WeaponCatalog catalog, BaseFileSystem files )
	{
		readonly HashSet<string> weaponSounds = new( StringComparer.OrdinalIgnoreCase );
		readonly HashSet<string> bulletHoles = new( StringComparer.OrdinalIgnoreCase );
		readonly HashSet<string> lineMaterials = new( StringComparer.OrdinalIgnoreCase );
		readonly HashSet<string> spriteEffects = new( StringComparer.OrdinalIgnoreCase );
		readonly HashSet<string> sprites = new( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, UnrealParticleEmitter[]> emitters = new( StringComparer.OrdinalIgnoreCase );

		readonly Dictionary<string, SplatSetup> splats = new( StringComparer.OrdinalIgnoreCase );

		public SplatSetup RegisterSplat( MountContext context, string key )
		{
			if ( string.IsNullOrEmpty( key ) ) return null;
			if ( splats.TryGetValue( key, out var existing ) ) return existing;
			var mark = catalog.classes[key];
			var sprites = catalog.Inherited( key, e => e.BloodSprites );
			var marks = new string[sprites.Length];
			for ( int i = 0; i < marks.Length; i++ )
			{
				marks[i] = $"decals/{key}/{i}.decal";
				context.Add( ResourceType.GameResource, marks[i], new BulletHole( sprites[i], Units.InchesPerUnit ) );
			}
			return splats[key] = new( marks, new( mark.SplatSizeStart, mark.SplatSizeStart + mark.SplatSizeRange ),
				catalog.Inherited( key, e => e.Scale ).Value, catalog.Inherited( key, e => e.Lifetime ).Value, catalog.Inherited( key, e => e.ProjectorDepth ).Value * Units.InchesPerUnit );
		}

		public Ammo.Hits RegisterBulletHits( MountContext context, string pack, string ammo )
		{
			var splat = catalog.Inherited( pack, e => e.SplatClass );
			var decal = $"decals/{splat}.decal";
			if ( bulletHoles.Add( splat ) )
				context.Add( ResourceType.GameResource, decal, new BulletHole( catalog.Inherited( splat, e => e.ProjectedMaterial ),
					catalog.Inherited( splat, e => e.Scale ).Value * Units.InchesPerUnit ) );
			// The shared 9 mm round uses its wall impact on movable props too.
			var propSparks = ammo == "EDStuff/NineAmmoInv" ? null : catalog.classes["FX/BulletSparkPack"].SparkClass;
			return new( RegisterSpriteEffect( context, propSparks ), RegisterSpriteEffect( context, catalog.Inherited( pack, e => e.SmokeClass ) ),
				RegisterSpriteEffect( context, catalog.Inherited( pack, e => e.DirtClass ) ), RegisterSpriteEffect( context, catalog.Inherited( pack, e => e.SparkClass ) ),
				catalog.Inherited( pack, e => e.WallSounds ), catalog.Inherited( pack, e => e.Ricochets ), catalog.Inherited( ammo, e => e.BodySounds ),
				new( catalog.Inherited( pack, e => e.DirtChance ).Value, catalog.Inherited( pack, e => e.SparkChance ).Value,
					catalog.Inherited( pack, e => e.WallSoundChance ).Value, catalog.Inherited( pack, e => e.RicochetChance ).Value ),
				decal, 2 + 4 * catalog.Inherited( splat, e => e.Lifetime ).Value, catalog.Inherited( splat, e => e.ProjectorDepth ).Value * Units.InchesPerUnit );
		}
		public void RegisterSprite( MountContext context, string texture, string path )
		{
			if ( texture is not null && sprites.Add( texture ) )
				context.Add( ResourceType.GameResource, path, new Base.TextureSprite( texture ) );
		}

		readonly HashSet<string> explosions = new();

		public string RegisterExplosion( MountContext context, string effect, int? common, int ground, Entry hud = null, int? pawnLayers = null, bool delayedAlert = false, bool spit = false )
		{
			string path = $"effects/{effect}.prefab";
			if ( !explosions.Add( path ) ) return path;
			var layers = catalog.ReadEmitters( effect, files );
			var paths = new string[layers.Length];
			for ( int i = 0; i < paths.Length; i++ ) paths[i] = RegisterLayer( context, $"{effect}/{i}", layers[i], false );
			int groundStart = common ?? paths.Length;
			int groundEnd = groundStart + ground;
			int pawnEnd = pawnLayers.HasValue ? groundEnd + pawnLayers.Value : paths.Length;
			context.Add( ResourceType.PrefabFile, path, new ExplosionPrefab(
				catalog.Inherited( effect, e => e.BlastDelay ).Value, catalog.Inherited( effect, e => e.BlastDamage ).Value,
				catalog.Inherited( effect, e => e.BlastRadius ).Value * Units.InchesPerUnit, catalog.Inherited( effect, e => e.BlastForce ).Value * Units.InchesPerUnit,
				[.. paths[..groundStart], .. paths[pawnEnd..]], paths[groundStart..groundEnd], paths[groundEnd..pawnEnd],
				catalog.Inherited( effect, e => e.BlastAirSound ), catalog.Inherited( effect, e => e.BlastGroundSound ) )
			{
				ExplosiveDamage = catalog.IsExplosiveDamage( effect ), Spit = spit, HearingRange = catalog.ExplosionHearingRange( effect ),
				NotifyDelay = delayedAlert ? catalog.Inherited( effect, e => e.BlastNotifyDelay ) ?? 0 : 0,
				FlashFill = hud?.FlashFill, FlashOverlay = hud?.FlashOverlay, FlashRing = hud?.FlashRing
			} );
			return path;
		}

		public string RegisterLineEffect( MountContext context, string effect, string type, bool sprites )
		{
			var lines = catalog.ReadEmitters( effect, files, type );
			var layers = new List<Base.ParticleEmitterPrefab.Layer>();
			foreach ( var line in lines )
			{
				if ( type == "BeamEmitter" && line.BeamEndMode != 1 ) throw new System.IO.InvalidDataException( $"Expected a distance beam in {effect}." );
				string material = $"materials/particles/{line.Texture}_{line.DrawStyle}.vmat";
				if ( lineMaterials.Add( material ) ) context.Add( ResourceType.Material, material, new Base.StripMaterial( line.Texture, line.DrawStyle ) );
				layers.Add( new( line, null, material ) );
			}
			if ( sprites )
				foreach ( var sprite in catalog.ReadEmitters( effect, files ) ) layers.Add( SpriteLayer( context, sprite ) );
			string path = $"effects/{effect}.prefab";
			context.Add( ResourceType.PrefabFile, path, new Base.ParticleEmitterPrefab( layers.ToArray(), Units.InchesPerUnit, true ) );
			return path;
		}

		public string RegisterWeaponSound( MountContext context, string sample, bool loop = false )
		{
			if ( string.IsNullOrEmpty( sample ) ) return null;
			string path = loop ? $"sounds/weapons/loops/{sample}.sound" : $"sounds/weapons/{sample}.sound";
			if ( weaponSounds.Add( path ) ) context.Add( ResourceType.GameResource, path, loop ? new WeaponSound( $"sounds/{sample}.vsnd/loop.vsnd", pitch: 1 ) : new WeaponSound( $"sounds/{sample}.vsnd" ) );
			return path;
		}

		public void RegisterFlash( MountContext context, FirearmData data, string key, string emitter )
		{
			if ( !emitters.TryGetValue( emitter, out var layers ) ) emitters[emitter] = layers = catalog.ReadEmitters( emitter, files );
			data.AdditionalFlashes = new FirearmData.Flash[layers.Length - 1];
			for ( int i = 0; i < layers.Length; i++ )
			{
				var source = layers[i];
				var flash = i == 0 ? data.Flashes[0] : data.AdditionalFlashes[i - 1] = new();
				flash.Source = source;
				var bitmap = flash.Texture ?? $"textures/{source.Texture}.vtex";
				flash.Texture = RegisterSheet( context, bitmap, source );
				flash.Count = source.Count;
				flash.Rate = source.Rate;
				flash.Size = (i == 0 ? catalog.Inherited( key, e => e.FlashSize ) : null) ?? source.Size;
				flash.Scale = i == 0 ? catalog.Inherited( key, e => e.FlashScale ) : null;
				flash.Life = (i == 0 ? catalog.Inherited( key, e => e.FlashLife ) : null) ?? source.Life;
				flash.Spin = source.Spin;
				flash.SpinRate = source.SpinRate;
			}
		}

		public string RegisterParticleEffect( MountContext context, string effect )
		{
			string path = $"effects/{effect}.prefab";
			if ( !spriteEffects.Add( effect ) ) return path;
			var emitters = catalog.ReadEmitters( effect, files, "ParticleEmitter" );
			var layers = new Base.ParticleEmitterPrefab.Layer[emitters.Length];
			for ( int i = 0; i < layers.Length; i++ )
			{
				var layer = emitters[i];
				layers[i] = layer.Mesh is null ? SpriteLayer( context, layer ) : new( layer, null );
			}
			context.Add( ResourceType.PrefabFile, path, new Base.ParticleEmitterPrefab( layers, Units.InchesPerUnit, false ) );
			return path;
		}

		public string RegisterChemicalPillar( MountContext context, string ball )
		{
			const string effect = "FX/ChemPillar";
			var path = $"effects/{effect}.prefab";
			var layers = ReadSpriteLayers( context, effect );
			context.Add( ResourceType.PrefabFile, path, new ChemicalPillarPrefab( layers, catalog.Inherited( effect, e => e.Velocity ).Value,
				RegisterSpriteEffect( context, ball ) ) );
			return path;
		}

		Base.ParticleEmitterPrefab.Layer[] ReadSpriteLayers( MountContext context, string effect )
		{
			var emitters = catalog.ReadEmitters( effect, files );
			var layers = new Base.ParticleEmitterPrefab.Layer[emitters.Length];
			for ( int i = 0; i < layers.Length; i++ ) layers[i] = SpriteLayer( context, emitters[i] );
			return layers;
		}

		public Dictionary<string, string> RegisterNotifyEffects( MountContext context, bool loop, params string[] effects )
		{
			var prefabs = new Dictionary<string, string>( effects.Length );
			foreach ( var effect in effects ) prefabs.Add( effect, RegisterViewEffect( context, effect, loop ) );
			return prefabs;
		}

		public string RegisterViewEffect( MountContext context, string effect, bool loop = false )
		{
			if ( string.IsNullOrEmpty( effect ) ) return null;
			string path = $"effects/view/{effect}.prefab";
			if ( spriteEffects.Add( path ) )
				context.Add( ResourceType.PrefabFile, path, new Base.ParticleEmitterPrefab( ReadSpriteLayers( context, effect ), Units.InchesPerUnit, loop ) { Overlay = true } );
			return path;
		}

		public string RegisterSpriteEffect( MountContext context, string effect, bool loop = false )
		{
			if ( string.IsNullOrEmpty( effect ) ) return null;
			string path = $"effects/{effect}.prefab";
			if ( spriteEffects.Add( effect ) )
			{
				var layers = ReadSpriteLayers( context, effect );
				var speed = catalog.Inherited( effect, e => e.ImpactSpeed ) ?? 0;
				if ( catalog.DerivesFrom( effect, "FX/SmokeHitPuff" ) )
					context.Add( ResourceType.PrefabFile, path, new SmokeHitPrefab( layers, speed,
						catalog.Inherited( effect, e => e.PuffTimeMax ).Value / catalog.Inherited( effect, e => e.PuffTimeDivisor ).Value,
						catalog.Inherited( effect, e => e.PuffMinLifeRatio ).Value ) );
				else
				{
					layers[0] = layers[0] with { ForwardSpeed = effect == "FX/DirtClodsMachineGun" ? 280 : speed };
					context.Add( ResourceType.PrefabFile, path, new Base.ParticleEmitterPrefab( layers, Units.InchesPerUnit, loop ) );
				}
			}
			return path;
		}

		Base.ParticleEmitterPrefab.Layer SpriteLayer( MountContext context, UnrealParticleEmitter layer )
		{
			var sheet = RegisterSheet( context, $"textures/{layer.Texture}.vtex", layer );
			return new( layer, System.IO.Path.ChangeExtension( sheet, "sprite" ) );
		}

		public string RegisterGroundLayer( MountContext context, string effect, bool loop )
		{
			if ( spriteEffects.Add( effect ) )
				return RegisterLayer( context, effect, catalog.ReadEmitters( effect, files )[0], loop, ring: true );
			return $"effects/{effect}.prefab";
		}

		public string RegisterLayer( MountContext context, string effect, UnrealParticleEmitter layer, bool loop, bool ring = false )
		{
			string path = $"effects/{effect}.prefab";
			context.Add( ResourceType.PrefabFile, path, new Base.ParticleEmitterPrefab( [SpriteLayer( context, layer ) with { Ring = ring }], Units.InchesPerUnit, loop ) );
			return path;
		}

		string RegisterSheet( MountContext context, string bitmap, UnrealParticleEmitter source )
		{
			var sheet = $"textures/particles/{System.IO.Path.ChangeExtension( bitmap["textures/".Length..], null )}_{source.Columns}x{source.Rows}.vtex";
			if ( sprites.Add( sheet ) )
			{
				context.Add( ResourceType.Texture, sheet, new Base.GameMount.SheetTexture( bitmap, source.Columns, source.Rows ) );
				context.Add( ResourceType.GameResource, System.IO.Path.ChangeExtension( sheet, "sprite" ), new Base.TextureSprite( sheet ) );
			}
			return sheet;
		}
	}
}
