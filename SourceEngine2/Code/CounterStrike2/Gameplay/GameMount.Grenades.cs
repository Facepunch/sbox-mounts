using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2.CounterStrike2;

partial class GameMount
{
	private readonly HashSet<string> effects = [];

	private string Sound( string name ) => soundPaths.GetValueOrDefault( name );

	private void AddGrenades( MountContext context )
	{
		effects.Clear();
		AddGrenade( context, "hegrenade", "HE GRENADE", "hegrenade/weapon_hegrenade", "grenade_hegrenade", new( GrenadeKind.Explosive, 1.6f, 0, "BaseGrenade.Explode" ) );
		AddGrenade( context, "flashbang", "FLASHBANG", "flashbang/weapon_flashbang", "grenade_flashbang", new( GrenadeKind.Flash, 1.6f, 0, "Flashbang.Explode" ) );
		AddGrenade( context, "smokegrenade", "SMOKE GRENADE", "smokegrenade/weapon_smokegrenade", "grenade_smokegrenade", new( GrenadeKind.Smoke, 2, 18, "BaseSmokeEffect.Sound" ) );
		AddGrenade( context, "molotov", "MOLOTOV", "molotov/weapon_molotov", "grenade_molotov", new( GrenadeKind.Fire, 2, 7, "Inferno.Fire.Ignite" ) );
		AddGrenade( context, "incgrenade", "INCENDIARY GRENADE", "incendiary/weapon_incendiarygrenade", "grenade_incendiary", new( GrenadeKind.Fire, 2, 7, "Inferno.Fire.Ignite" ) );
		AddGrenade( context, "decoy", "DECOY GRENADE", "decoy/weapon_decoy", "_default_grenade", new( GrenadeKind.Decoy, 2, 15, "Weapon_AK47.Single" ) );
	}

	private void AddEquipment( MountContext context )
	{
		const string bomb = "weapons/models/c4/weapon_c4.vmdl";
		if ( Has( $"{bomb}_c" ) )
		{
			const string projectile = "entities/projectiles/c4.prefab";
			var grenade = new GrenadeDefinition( GrenadeKind.Bomb, 40, 0.5f, Sound( "c4.explode" ) )
			{
				Particles = Particles( context, "particles/explosions_fx/explosion_hegrenade.vpcf" ),
				Beep = Sound( "C4.LightFlash" )
			};
			context.Add( ResourceType.PrefabFile, projectile, new GrenadeLoader( this, grenade, bomb ) );
			AddWeapon( context, new WeaponDefinition( "c4", "CS2 C4", bomb, null, "bomb", null, 0, 1.2f, 0, 0, 0, 1, 0, 0, false )
			{
				Projectile = projectile,
				HeldOffset = new( 0.2f, 3, -2 ),
				ViewClips = EquipmentClips( "c4", "plant_" )
			}, null );
		}

		const string shot = "weapons/models/healthshot/weapon_healthshot.vmdl";
		if ( Has( $"{shot}_c" ) )
		{
			AddWeapon( context, new WeaponDefinition( "healthshot", "CS2 HEALTHSHOT", shot, null, "item", null, 0, 2, 0, 0, 0, 1, 0, 0, false )
			{
				Heals = true,
				ViewClips = EquipmentClips( "healthshot", "inject_" )
			}, null );
		}
	}

	private Dictionary<string, string> EquipmentClips( string name, string fire )
		=> Pick( FilesUnder( $"{ViewAnims}equipment/{name}/", ".vnmclip_c" ),
			("idle", ["idle_"]), ("draw", ["draw_"]), ("fire", [fire]), ("inspect", ["lookat01_"]) );

	private void AddGrenade( MountContext context, string name, string title, string file, string folder, GrenadeDefinition grenade )
	{
		var model = $"weapons/models/grenade/{file}.vmdl";
		if ( !Has( $"{model}_c" ) )
			return;

		var fire = grenade.Kind == GrenadeKind.Fire;
		var bounce = name switch
		{
			"smokegrenade" => "SmokeGrenade.Bounce",
			"incgrenade" => "IncGrenade.Bounce",
			"molotov" => "Molotov.Bounce",
			"flashbang" => "Flashbang.Bounce",
			_ => "HEGrenade.Bounce"
		};
		var particles = grenade.Kind switch
		{
			GrenadeKind.Explosive => Particles( context, "particles/explosions_fx/explosion_hegrenade.vpcf" ),
			GrenadeKind.Fire => [.. Flames( context, name, "01a" ), .. Flames( context, name, "03a" ), .. GroundFire( context, name )],
			_ => null
		};
		var burst = fire
			? Particles( context, $"particles/inferno_fx/explosion_{(name == "molotov" ? "molotov" : "incend")}_air.vpcf" ).Where( x => !x.Texture.Contains( "blood" ) ).ToArray()
			: null;
		var wick = name == "molotov" ? Wick( context ) : null;

		var projectile = $"entities/projectiles/{name}.prefab";
		context.Add( ResourceType.PrefabFile, projectile, new GrenadeLoader( this, grenade with
		{
			Burst = burst,
			Shards = name == "molotov" ? Shards() : null,
			Loop = Sound( "Inferno.Loop" ),
			FadeOut = Sound( "Inferno.FadeOut" ),
			Wick = wick,
			Sound = Sound( grenade.Sound ),
			Particles = particles,
			Soot = name == "molotov" ? 0.75f : 0.4f,
			Bounce = Sound( bounce )
		}, model ) );

		AddWeapon( context, new WeaponDefinition( name, $"CS2 {title}", model, null, "throwable", null, 0, 1.2f, 0, 0, 0, 1, 0, 0, false )
		{
			Projectile = projectile,
			Wick = wick,
			ViewClips = Pick( FilesUnder( $"{ViewAnims}grenade/{folder}/", ".vnmclip_c" ),
				("idle", ["idle_"]),
				("draw", ["draw_"]),
				("fire", ["throw_overhand_"]),
				("fire_under", ["throw_underhand_"]),
				("pullpin", ["pullpin_"]),
				("charge_high", ["throwcharge_high_"]),
				("charge_low", ["throwcharge_low_"]),
				("inspect", ["lookat01_"]) )
		}, null );
	}

	private ParticleLayer[] Particles( MountContext context, string path )
	{
		var layers = CompiledParticle.Read( x => ReadData( x ), path ).ToArray();
		for ( var i = 0; i < layers.Length; i++ )
			layers[i] = layers[i] with { Frames = Sheet( context, layers[i].Texture, layers[i].Sequence, layers[i].Gradient, layers[i].GradientBlend ) };
		return layers.Where( x => x.Frames.Length > 0 ).ToArray();
	}

	private ParticleLayer[] Flames( MountContext context, string grenade, string variant )
		=> Particles( context, $"particles/inferno_fx/{(grenade == "molotov" ? "molotov" : "incendiary")}_child_flame{variant}.vpcf" );

	private IEnumerable<ParticleLayer> GroundFire( MountContext context, string grenade )
		=> Particles( context, $"particles/inferno_fx/{(grenade == "molotov" ? "molotov" : "incendiary")}_groundfire_filltest.vpcf" )
			.Where( x => !x.Texture.Contains( "fire_onsurface" ) && !x.Texture.Contains( "water" ) )
			.Select( x => x with { Spread = 36, Rate = x.Rate * 0.4f, Ground = x.Ground ?? 8 } );

	private string[] Shards()
		=> FilesUnder( "weapons/models/grenade/molotov/weapon_molotov_broken_glass/", ".vmdl_c" ).Select( x => x[..^2] ).ToArray();

	private string Wick( MountContext context )
	{
		const string path = "entities/effects/molotov_wick.prefab";
		var layers = Particles( context, "particles/weapons/cs_weapon_fx/weapon_molotov_held.vpcf" );
		if ( layers.Length == 0 )
			return null;

		if ( effects.Add( path ) )
			context.Add( ResourceType.PrefabFile, path, new GrenadeLoader( this, new GrenadeDefinition( GrenadeKind.Wick, 0, 600, null, layers ) ) );
		return path;
	}

	private string[] Sheet( MountContext context, string texture, int sequence, (float At, Color Color)[] gradient, float blend )
	{
		if ( Assets.Read( $"{texture}_c" ) is not { } bytes
			|| CompiledTexture.Read( bytes ).Format is not { } format || SheetLoader.BlockSize( format ) is null )
			return [];

		var sheet = TextureSheet.Read( CompiledResource.Read( bytes ).GetBlock( "DATA" ) );
		if ( sheet.Length == 0 )
			return [texture];

		sequence = Math.Min( sequence, sheet.Length - 1 );
		var tint = gradient is null ? "" : $"_tint{gradient.Aggregate( (int)(blend * 100), ( hash, x ) => hash * 31 + (int)(x.At * 1000 + x.Color.r * 255 + x.Color.g * 65280) ):x}";
		var folder = $"sheets/{System.IO.Path.GetFileNameWithoutExtension( texture )}{(sequence > 0 ? $"_{sequence}" : "")}{tint}";
		var paths = Enumerable.Range( 0, sheet[sequence].Frames.Length ).Select( x => $"{folder}/{x}.vtex" ).ToArray();
		if ( effects.Add( folder ) )
		{
			for ( var i = 0; i < paths.Length; i++ )
				context.Add( ResourceType.Texture, paths[i], new SheetLoader( Assets, $"{texture}_c", sequence, i, gradient, blend ) );
		}
		return paths;
	}
}
