namespace Source1.Tf2;

public sealed class Mount : SourceGameMount
{
	protected override string ContentDirectory => "tf";
	public override string Ident => "tf2";
	public override string Title => "Team Fortress 2";
	public override long AppId => 440;
	// MvM robot voices live in separate sound banks outside the base game manifest.
	private protected override IEnumerable<string> AdditionalSoundScripts => ["scripts/game_sounds_vo_mvm.txt", "scripts/game_sounds_vo_mvm_mighty.txt"];

	protected override string WeaponScriptPrefix => "scripts/tf_weapon_";
	protected override string WeaponScriptKey => "E2NcUkG2";
	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) =>
		ammo switch
		{
			"TF_AMMO_PRIMARY" => ("Primary Ammo", 200),
			"TF_AMMO_SECONDARY" => ("Secondary Ammo", 200),
			_ => base.AmmoDefaults( ammo )
		};

	/// <summary>
	/// Each TF2 weapon carries its own spare ammo, as the TF2 wiki lists it, instead of sharing one pool per ammo type.
	/// Keyed by weapon script.
	/// </summary>
	static int? MaxReserve( string weapon ) => weapon?.ToLowerInvariant() switch
	{
		"tf_weapon_scattergun" => 32,
		"tf_weapon_pistol_scout" => 36,
		"tf_weapon_rocketlauncher" or "tf_weapon_rocketlauncher_directhit" => 20,
		"tf_weapon_shotgun_soldier" or "tf_weapon_shotgun_pyro" or "tf_weapon_shotgun_hwg" or "tf_weapon_shotgun_primary" => 32,
		"tf_weapon_flamethrower" => 200,
		"tf_weapon_grenadelauncher" => 16,
		"tf_weapon_pipebomblauncher" => 24,
		"tf_weapon_minigun" => 200,
		"tf_weapon_pistol" => 200,
		"tf_weapon_syringegun_medic" => 150,
		"tf_weapon_sniperrifle" => 25,
		"tf_weapon_compound_bow" => 12,
		"tf_weapon_smg" => 75,
		"tf_weapon_revolver" => 24,
		_ => null
	};

	private protected override SourceModelWeaponData ReadWeaponScript( VmtNode root, string path, SkillConfig skill )
	{
		var data = base.ReadWeaponScript( root, path, skill );
		if ( data is not null && MaxReserve( data.ClassName ) is { } max ) data.PrimaryReserveMax = max;
		return data;
	}

	/// <summary>
	/// Unlocks share their class's arms, so the script the mount matches them to is another weapon's (the SMG's for the
	/// Sniper's rifles). Those that name their own shot sound keep it.
	/// </summary>
	internal override void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel )
	{
		if ( weapon is Source1.Tf2.ITf2ShotSound { ShotSoundName: { } name } && Sounds.Sound( name, Ident, false ) is { } sound )
			weapon.AttackSound = sound;
	}

	internal override void PlayNpcEvent( Sandbox.Npcs.BaseNpc npc, SourceModelSequenceData sequence, SourceModelSequenceData.Event evt, AnimationPlayer player )
	{
		if ( evt.Id == 7001 && npc is Character actor ) actor.PlayFootstep( evt.Options == "left" );
	}
}
