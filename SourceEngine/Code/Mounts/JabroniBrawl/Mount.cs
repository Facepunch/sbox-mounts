namespace Source1.JabroniBrawl;

public sealed class Mount : SourceGameMount
{
	internal const string GameId = "jbep3";
	const string Directory = "jbep3";

	[ConVar( "jbep3_sfw_models", ConVarFlags.Saved, Help = "Use Jabroni Brawl's SFW weapon models." )]
	public static bool UseSfwModels { get; set; }

	internal static void UpdateWeaponModel( GameObject model, string path )
	{
		var mounted = model?.GetComponentInChildren<MountedModel>( true );
		if ( mounted.IsValid() && mounted.ModelPath != path ) mounted.ChangeModel( path );
	}

	public override string Ident => GameId;
	public override string Title => "Jabroni Brawl: Episode 3";
	public override long AppId => 869480;
	protected override string ContentDirectory => Directory;
	internal override bool HasMixedVtxLayouts => true;
	internal override System.Func<string, string> WeaponIconLookup( IReadOnlyDictionary<string, SourceFile> files )
		=> weaponClass => $"materials/panorama/weapons/{weaponClass["jb_weapon_".Length..]}.png";
	protected override string WeaponScriptPrefix => "scripts/weapons/jb_weapon_";
	protected internal override bool UseDrawSequenceDuration => true;
	protected internal override string FallbackCubemap => "materials/engine/defaultcubemap.vtf";
	internal override IEnumerable<string> PlayerStartClasses => ["jb_spawn_all"];

	internal override Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot )
	{
		if ( bsp.IsSkyboxPosition( entity.Vector( "origin" ) ) ) return null;
		var classname = entity.Get( "classname" );
		if ( classname == "prop_hallucination" ) return HallucinationProp.Create( entity, world );
		if ( classname != "info_displacer_target" ) return null;
		var target = new GameObject( world, true, entity.Get( "targetname", "info_displacer_target" ) )
		{
			LocalPosition = entity.Vector( "origin" ),
			LocalRotation = Rotation.From( entity.Angles )
		};
		var destination = target.AddComponent<DisplacerDestination>();
		destination.Disabled = entity.Integer( "StartDisabled" ) != 0;
		return destination;
	}

	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script, VmtNode root ) => new WeaponData( root.GetBlock( "Recoil" ) )
	{
		ViewModelFov = SourceViewModel.DefaultFieldOfView + script.Float( "fovadd" ),
		WorldMuzzleParticle = script.String( "muzzle_effect" ),
		SeparateHandsModel = script.Boolean( "has_viewmodel_hands" ) ? "models/weapons/arms/default.mdl" : null,
		MagazineModel = script.String( "magazine_model" ) is { Length: > 0 } path ? ScriptManifest.ContentPath( path ) : null,
		MagazineEjectForce = new( script.Float( "magazine_force_forward" ),
			script.Float( "magazine_force_right" ), script.Float( "magazine_force_up" ) )
	};

	internal override ShellEjection ReadBrassEvent( SourceModelSequenceData.Event e )
	{
		if ( e.Name != "AE_WPN_EJECTBRASS" ) return null;
		var args = e.Options?.Split( ' ', System.StringSplitOptions.RemoveEmptyEntries );
		return args is [var type, var attachment] && int.TryParse( type, out var shell ) && shell is >= 0 and <= 2
			? new ShellEjection( WeaponEffects.ShellModel( shell ), attachment )
			: null;
	}

	internal override void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel )
	{
		if ( weapon is BulletWeapon gun && gun.PunchPitch == Vector2.Zero && gun.PunchYaw == Vector2.Zero
			&& setup.Data is WeaponData { Kick: { } recoil } )
		{
			recoil.Apply( gun );
			gun.RecoilPitch = gun.RecoilYaw = Vector2.Zero;
		}

		if ( weapon is SilverPistols ) weapon.SecondaryDelay = weapon.PrimaryDelay;
		if ( weapon is MelonBlunderbuss && setup.Data is { } data )
			data.WorldMuzzleParticle = "jb_muzzleflash_worldmodel_melongun";
	}

	// The shipped gameinfo puts these archives in this order, including the HL1 overrides of HL2 textures and DoD sounds.
	static readonly string[] Archives =
	[
		"jbep3/jbep3_misc", "jbep3/jbep3_sound_misc", "jbep3/jbep3_textures",
		"sourceengine/hl1_misc", "sourceengine/ep2_misc", "sourceengine/ep1_misc", "sourceengine/hl2_misc",
		"sourceengine/cstrike_misc", "sourceengine/cstrike15_misc", "sourceengine/dod_misc", "sourceengine/tf_misc",
		"sourceengine/cstrike_sound_vo_english", "sourceengine/cstrike_sound_misc", "sourceengine/cstrike15_sound_misc",
		"sourceengine/ep2_sound_vo_english", "sourceengine/ep2_sound_misc",
		"sourceengine/ep1_sound_vo_english", "sourceengine/ep1_sound_misc",
		"sourceengine/hl2_sound_vo_english", "sourceengine/hl2_sound_misc",
		"sourceengine/hl1_sound_misc", "sourceengine/dod_sound_misc", "sourceengine/tf_sound_misc",
		"sourceengine/hl1_textures", "sourceengine/ep2_textures", "sourceengine/ep1_textures", "sourceengine/hl2_textures",
		"sourceengine/cstrike_textures", "sourceengine/cstrike15_textures", "sourceengine/dod_textures", "sourceengine/tf_textures",
		"platform/platform_misc", "platform/platform_textures"
	];

	private protected override IEnumerable<ContentSource> FindContent( InitializeContext context )
	{
		var fs = context.GetFileSystem( AppId );
		if ( fs is null || !fs.FileExists( $"{Directory}/jbep3_misc_dir.vpk" ) ) return null;

		var sources = new List<ContentSource>
		{
			new( fs, Directory, false, Include: path => !path.StartsWith( "custom/", System.StringComparison.OrdinalIgnoreCase )
				&& !path.StartsWith( "download/", System.StringComparison.OrdinalIgnoreCase ) )
		};
		foreach ( var archive in Archives )
		{
			var path = $"{archive}_dir.vpk";
			if ( fs.FileExists( path ) ) sources.Add( new( fs, path, true ) );
		}
		return sources;
	}

	// The game registers reserve limits from jb_wep_*_maxammo, separate from the scripts' pickup quantities.
	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) => ammo.ToLowerInvariant() switch
	{
		"9x19mmfmj" => ("9×19 mm FMJ", 80),
		"9x19mm" => ("9×19 mm", 300),
		"9x19mmhp" => ("9×19 mm HP", 90),
		"65x25mmcbj" => ("6.5×25 mm CBJ", 150),
		"545x39mm" => ("5.45×39 mm", 200),
		"9x39mm" => ("9×39 mm", 200),
		"762x54mmr" => ("7.62×54 mm R", 200),
		"93x64mm" => ("9.3×64 mm", 200),
		"22long" => (".22 Long", 200),
		"22lr" => (".22 LR", 200),
		"000buckshot" => ("000 Buckshot", 200),
		"00buckshot" => ("00 Buckshot", 200),
		"scientist" => ("Scientists", 24),
		"scisnark" => ("Scientist Snarks", 15),
		"1buckshot" => ("1 Buckshot", 200),
		"45acpball" => (".45 ACP Ball", 300),
		"45colt" => (".45 Colt", 200),
		"grenadefrag" => ("Frag grenades", 4),
		"grenadebouncy" => ("Bouncy grenades", 4),
		"grenadeimpact" => ("Impact grenades", 4),
		"grenadesmoke" => ("Smoke grenades", 4),
		"grenadefricion" => ("Friction grenades", 10),
		"grenadeincendiary" => ("Molotovs", 3),
		"grenadeflash" => ("Flashbangs", 4),
		"grenadefart" => ("Rear Gas Grenades", 6),
		"grenadegas" => ("Hallucination Grenades", 4),
		"grenadechaff" => ("Chaff Grenades", 4),
		"tripmineexplosive" => ("Explosive Tripmines", 4),
		"tripminegravity" => ("Gravity Tripmines", 4),
		"radarsensor" => ("Radar Sensors", 3),
		"jammer" => ("Jammers", 2),
		"sonarcharge" => ("Sonar Charges", 20),
		"cat" => ("Cats", 4),
		"displacer" => ("Displacer charge", 100),
		"kabang" => ("Kabang", 200),
		"disc" => ("Discs", 5),
		"ricochetdisc" => ("Ricochet Discs", 3),
		"boomerang" => ("BOOMerangs", 3),
		"landmine" => ("Land Mines", 6),
		"satchelcharge" => ("Satchel Charges", 4),
		"snowball" => ("Snowballs", 100),
		"shuriken" => ("Shurikens", 60),
		"pg7vl" => ("PG-7VL rockets", 3),
		"40mm" => ("40 mm shells", 25),
		"chm65" => ("CHM65 rockets", 50),
		"cashpack" => ("Cash packs", 16000),
		"ration" => ("Rations", 5),
		"melonseed" => ("Melon seeds", 10),
		"hornet" => ("Hornets", 16),
		"nail" => ("Nails", 200),
		"supernail" => ("Super nails", 400),
		"energycell" => ("Energy cells", 100),
		"chargeshot" => ("Charge Rifle rounds", 200),
		"plasmashell" => ("Plasma shells", 1000),
		"laserbeam" => ("Railgun charge", 100),
		"shockshell" => ("Shock shells", 50),
		"fn57x28mm" => ("5.7×28 mm FN", 200),
		_ => base.AmmoDefaults( ammo )
	};
}
