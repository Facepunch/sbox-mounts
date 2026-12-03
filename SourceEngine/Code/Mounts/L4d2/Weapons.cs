namespace Source1.Valve;

public sealed partial class Left4Dead2
{
	private protected override bool AdditionalWeaponScript( string path ) => path.StartsWith( "scripts/melee/" ) && path.EndsWith( ".txt" );
	private protected override string WeaponScriptBlock( string path ) => AdditionalWeaponScript( path ) ? "MeleeWeaponData" : "WeaponData";

	private protected override IEnumerable<EntityDefinition> WeaponDefinitions( IEnumerable<SourceModelWeaponData> scripts ) =>
		scripts.SelectMany( L4d2.Prefabs.Weapons.For );

	private protected override IEnumerable<(string Path, string Hud, SourceModelWeaponData Data)> WeaponDefinitions( VmtNode root, string path, SkillConfig skill )
	{
		foreach ( var entry in base.WeaponDefinitions( root, path, skill ) )
		{
			if ( AdditionalWeaponScript( path ) )
				entry.Data.CycleTime = new VmtParameters( root.Values, path ).Float( "refire_delay" );
			yield return entry;
		}
		if ( root?.Values.GetValueOrDefault( "viewmodel_dual" ) is not { } view
			|| root.Values.GetValueOrDefault( "playermodel_dual" ) is not { } world ) yield break;

		var dualPath = Path.ChangeExtension( path, null ) + "_dual.txt";
		var pair = ReadWeaponScript( root, dualPath, skill );
		pair.ViewModel = ScriptManifest.ContentPath( view );
		world = ScriptManifest.ContentPath( world );
		if ( GetContentPath( world ) is not null ) pair.WorldModel = world;
		pair.ClipSize *= 2;
		pair.DefaultClip *= 2;
		yield return (dualPath, "weapon_dual", pair);
	}

	internal override ViewModel AddWeaponViewModel( GameObject root )
	{
		var view = root.AddComponent<L4d2.WeaponViewModel>();
		view.AdditionalActivityPrefix = "ACT_VM_MELEE";
		return view;
	}

	internal override void ConfigureSequenceEvents( SourceModelSequenceData[] sequences ) =>
		Left4Dead.CopyActionEvents( sequences, L4d2.WeaponViewModel.ActionLayer );

	protected internal override bool UseDrawSequenceDuration => true;

	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script, VmtNode root ) =>
		new L4d.WeaponData( script, root.GetBlock( "CharacterViewmodelAddon" )?.Values, "Coach" )
		{
			CasingEffect = script.String( "EjectBrassEffect" ),
			FirstPersonFlash = script.String( "MuzzleFlashEffect_1stPerson" ),
			WorldMuzzleParticle = script.String( "MuzzleFlashEffect_3rdPerson" )
		};

	internal override void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel )
	{
		if ( weapon is L4d.Firearm gun && setup.Data is L4d.WeaponData data )
			gun.MuzzleFlashParticle = data.FirstPersonFlash;
	}

	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) => ammo.ToUpperInvariant() switch
	{
		"AMMO_TYPE_SMG" => ("Submachine Gun Ammo", 650),
		"AMMO_TYPE_ASSAULTRIFLE" => ("Assault Rifle Ammo", 360),
		"AMMO_TYPE_SHOTGUN" => ("Pump Shotgun Shells", 72),
		"AMMO_TYPE_AUTOSHOTGUN" => ("Automatic Shotgun Shells", 90),
		"AMMO_TYPE_HUNTINGRIFLE" => ("Hunting Rifle Ammo", 150),
		"AMMO_TYPE_SNIPERRIFLE" => ("Sniper Rifle Ammo", 180),
		"AMMO_TYPE_GRENADELAUNCHER" => ("Grenade Launcher Ammo", 30),
		"AMMO_TYPE_M60" => ("M60 Ammo", 0),
		"AMMO_TYPE_MOLOTOV" => ("Molotov", 1),
		"AMMO_TYPE_PIPEBOMB" => ("Pipe Bomb", 1),
		_ => base.AmmoDefaults( ammo )
	};

	internal override string WeaponHoldName( string name, SourceModelWeaponData script ) => name switch
	{
		// The retail MP5 uses the rifle stance despite its SMG animation extension.
		"rifle" or "rifle_ak47" or "smg_mp5" => "rifle",
		"smg" or "smg_silenced" => "smg",
		_ => null
	};
}
