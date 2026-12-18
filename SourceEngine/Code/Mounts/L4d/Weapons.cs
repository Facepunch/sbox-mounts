namespace Source1.Valve;

public sealed partial class Left4Dead
{
	internal override Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot )
	{
		var name = entity.Get( "classname" ) == "prop_minigun" ? "minigun" : null;
		return name is null || bsp.IsSkyboxPosition( entity.Vector( "origin" ) ) ? null : MapLoader.CreateMountedGun( entity, world, Ident, name );
	}

	internal override SourceViewModel AddWeaponViewModel( GameObject root )
	{
		var view = root.AddComponent<L4d.WeaponViewModel>();
		view.AdditionalActivityPrefix = "ACT_VM_MELEE";
		return view;
	}

	internal override string WeaponHoldName( string name, SourceModelWeaponData script ) => L4d.HumanWeaponPose.HoldName( name );

	private protected override SourceModelWeaponData ReadWeaponScript( VmtNode root, string path, SkillConfig skill )
	{
		var data = base.ReadWeaponScript( root, path, skill );
		if ( data is null ) return null;
		var muzzle = data.ClassName switch
		{
			"weapon_pistol" or "weapon_pistol_dual" => "pistol",
			"weapon_smg" => "smg",
			"weapon_rifle" => "assaultrifle",
			"weapon_hunting_rifle" => "huntingrifle",
			"weapon_pumpshotgun" => "shotgun",
			"weapon_autoshotgun" => "autoshotgun",
			_ => null
		};
		if ( muzzle is not null ) data.WorldMuzzleParticle = $"weapon_muzzle_flash_{muzzle}";
		data.ViewModelFov ??= data.ClassName.EndsWith( "_claw", System.StringComparison.OrdinalIgnoreCase ) ? 50 : 51;
		ConfigureClawScript( data );
		// The thrown projectile sets its blast damage separately from the inventory script.
		if ( data.ClassName == "weapon_pipe_bomb" ) data.PlayerDamage = data.NpcDamage = 25;
		return data;
	}

	internal static void ConfigureClawScript( SourceModelWeaponData data )
	{
		// The claw scripts share placeholder firearm stats. Playable infected take damage from their Versus settings.
		var damage = data.ClassName switch
		{
			"weapon_boomer_claw" or "weapon_smoker_claw" or "weapon_spitter_claw" or "weapon_jockey_claw" => 4,
			"weapon_hunter_claw" => 6,
			"weapon_charger_claw" => 10,
			"weapon_tank_claw" => 24,
			_ => 0
		};
		if ( damage > 0 )
		{
			data.PlayerDamage = data.NpcDamage = damage;
			data.Sounds["melee_miss"] = "PlayerZombie.AttackMiss";
			data.Sounds["melee_hit"] = data.ClassName == "weapon_tank_claw" ? "HulkZombie.Punch" : "PlayerZombie.AttackHit";
		}
	}

	internal override void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel )
	{
		if ( weapon is L4d.Firearm gun && setup.Data?.WorldMuzzleParticle is { } flash )
			gun.MuzzleFlashParticle = flash + "_fp";
	}

	private protected override IEnumerable<(string Path, string Hud, SourceModelWeaponData Data)> WeaponDefinitions( VmtNode root, string path, SkillConfig skill )
	{
		foreach ( var weapon in base.WeaponDefinitions( root, path, skill ) ) yield return weapon;
		if ( root?.GetBlock( "DualCharacterViewmodel" )?.Values.GetValueOrDefault( "NamVet" ) is not { } view
			|| root.Values.GetValueOrDefault( "playermodel_dual" ) is not { } world ) yield break;

		var dualPath = Path.ChangeExtension( path, null ) + "_dual.txt";
		var pair = ReadWeaponScript( root, dualPath, skill );
		pair.ViewModel = ScriptManifest.ContentPath( view );
		pair.WorldModel = ScriptManifest.ContentPath( world );
		ConfigurePairedPistols( pair );
		yield return (dualPath, "weapon_dual", pair);
	}

	internal static void ConfigurePairedPistols( SourceModelWeaponData pair )
	{
		pair.ClipSize *= 2;
		pair.DefaultClip *= 2;
		pair.CycleTime = 0.075f;
	}
}
