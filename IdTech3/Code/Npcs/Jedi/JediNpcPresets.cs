namespace IdTech3.jedi;

public sealed record JediNpcPreset( string Id, string Name, string Model, JediNpcDisposition Disposition, JediWeaponId? Weapon, JediSaberColor? Color, JediNpcAttack Attack = JediNpcAttack.None, bool RandomSaber = false, bool AttacksOtherSpecies = false )
{
	public string PrefabPath => $"npcs/{Id}.prefab";
	public JediBotProfile Profile( IReadOnlyCollection<JediBotProfile> profiles ) => profiles.FirstOrDefault( p => p.Model == Model ) ?? FallbackProfile( $"preset_{Id}", Name, Model );
		internal static JediBotProfile FallbackProfile( string id, string name, string model ) =>
		new( id, name, model, "", 1000, 40, false, new Dictionary<string, float>() );

	public JediNpcTemplate Template( IReadOnlyCollection<JediBotProfile> profiles ) => new()
	{
		Name = Name, ProfileId = Profile( profiles ).Id, Skill = 5,
		Weapon = Weapon ?? JediWeaponId.Blaster, Disposition = Disposition, SaberColor = Color
	};
}

public static class JediNpcPresets
{
	[SkipHotload]
	public static readonly JediNpcPreset[] All = [
		new("luke_skywalker", "Luke Skywalker (Friendly)", "luke", JediNpcDisposition.Friendly, JediWeaponId.Saber, JediSaberColor.Green),
		new("kyle_katarn", "Kyle Katarn (Friendly)", "kyle", JediNpcDisposition.Friendly, JediWeaponId.Saber, JediSaberColor.Blue),
		new("stormtrooper", "Stormtrooper (Enemy)", "stormtrooper", JediNpcDisposition.Hostile, JediWeaponId.Blaster, JediSaberColor.Red),
		new("imperial_officer", "Imperial Officer (Enemy)", "imperial", JediNpcDisposition.Hostile, JediWeaponId.BlasterPistol, JediSaberColor.Red),
		new("rebel", "Rebel (Friendly)", "rebel", JediNpcDisposition.Friendly, JediWeaponId.Blaster, JediSaberColor.Blue),
		new("reborn", "Reborn (Enemy)", "reborn", JediNpcDisposition.Hostile, JediWeaponId.Saber, JediSaberColor.Red),
		new("desann", "Desann (Enemy)", "desann", JediNpcDisposition.Hostile, JediWeaponId.Saber, JediSaberColor.Red),
		new("jedi_trainer", "Jedi Trainer (Neutral)", "jeditrainer", JediNpcDisposition.Neutral, JediWeaponId.Saber, JediSaberColor.Green)
	];

	public static IEnumerable<JediNpcPreset> Academy => All.Concat( AcademyAdditional );

	public static IEnumerable<JediNpcPreset> Outcast => Academy.Concat( OutcastAdditional );

	[SkipHotload]
	private static readonly JediNpcPreset[] OutcastAdditional = [
		Enemy( "galak_mech", "Galak Mech", JediWeaponId.Repeater ),
		Neutral( "glider", "Glider" ),
		Enemy( "mark1", "Mark I Droid", null, JediNpcAttack.Bolt ),
		Enemy( "mark2", "Mark II Droid", null, JediNpcAttack.Bolt ),
		Enemy( "minemonster", "Mine Monster", null, JediNpcAttack.Melee )
	];

	[SkipHotload]
	private static readonly JediNpcPreset[] AcademyAdditional = [
		Friendly( "chewbacca", "Chewbacca", JediWeaponId.Bowcaster ),
		Friendly( "bespin_cop", "Bespin Cop", JediWeaponId.BlasterPistol ),
		Friendly( "jan", "Jan Ors", JediWeaponId.Blaster ),
		Friendly( "lando", "Lando Calrissian", JediWeaponId.Blaster ),
		Friendly( "rebel_pilot", "Rebel Pilot", JediWeaponId.Blaster ),
		Jedi( "jedi", "Jedi" ),
		Jedi( "jedi_hf", "Human Jedi (Female)" ),
		Jedi( "jedi_hm", "Human Jedi (Male)" ),
		Jedi( "jedi_kdm", "Kel Dor Jedi" ),
		Jedi( "jedi_rm", "Rodian Jedi" ),
		Jedi( "jedi_tf", "Twi'lek Jedi" ),
		Jedi( "jedi_zf", "Zabrak Jedi" ),
		new( "rosh_penin", "Rosh Penin (Friendly)", "rosh_penin", JediNpcDisposition.Friendly, JediWeaponId.Saber, JediSaberColor.Blue ),
		Friendly( "monmothma", "Mon Mothma", null ),
		Friendly( "prisoner", "Prisoner", null ),
		Enemy( "alora", "Alora", JediWeaponId.Saber ),
		Enemy( "alora2", "Alora (Later Outfit)", JediWeaponId.Saber ),
		Enemy( "tavion", "Tavion", JediWeaponId.Saber ),
		Enemy( "tavion_new", "Tavion (Academy)", JediWeaponId.Saber ),
		Enemy( "dark_rosh", "Dark Rosh", JediWeaponId.Saber, model: "rosh_penin" ),
		Enemy( "shadowtrooper", "Shadowtrooper", JediWeaponId.Saber ),
		Enemy( "reborn_new", "Reborn New", JediWeaponId.Saber ),
		Enemy( "reborn_twin", "Reborn Master", JediWeaponId.Saber ),
		Enemy( "reborn_chiss", "Reborn Chiss", JediWeaponId.Saber, model: "chiss" ),
		Enemy( "reborn_rodian", "Reborn Rodian", JediWeaponId.Saber, model: "rodian" ),
		Enemy( "reborn_trandoshan", "Reborn Trandoshan", JediWeaponId.Saber, model: "trandoshan" ),
		Enemy( "reborn_weequay", "Reborn Weequay", JediWeaponId.Saber, model: "weequay" ),
		Enemy( "cultist", "Cultist", JediWeaponId.Blaster ),
		Enemy( "cultist_saber", "Cultist (Lightsaber)", JediWeaponId.Saber, model: "cultist" ),
		Enemy( "boba_fett", "Boba Fett", JediWeaponId.Disruptor ),
		Enemy( "galak", "Galak Fyyar", JediWeaponId.Blaster ),
		Enemy( "human_merc", "Human Mercenary", JediWeaponId.Blaster ),
		Enemy( "reelo", "Reelo Baruk", JediWeaponId.Blaster ),
		Enemy( "snowtrooper", "Snowtrooper", JediWeaponId.Blaster ),
		Enemy( "saboteur", "Saboteur", JediWeaponId.Blaster ),
		Enemy( "imperial_worker", "Imperial Worker", JediWeaponId.BlasterPistol ),
		Enemy( "stormpilot", "Storm Pilot", JediWeaponId.BlasterPistol ),
		Enemy( "hazardtrooper", "Hazard Trooper", JediWeaponId.Repeater ),
		Enemy( "trandoshan", "Trandoshan", JediWeaponId.Repeater ),
		Enemy( "swamptrooper", "Swamptrooper", JediWeaponId.Flechette ),
		Enemy( "rodian", "Rodian Sniper", JediWeaponId.Disruptor ),
		Enemy( "rockettrooper", "Rocket Trooper", JediWeaponId.RocketLauncher ),
		Enemy( "rax_joris", "Rax Joris", JediWeaponId.Concussion ),
		Enemy( "gran", "Gran", JediWeaponId.Thermal ),
		Enemy( "weequay", "Weequay", JediWeaponId.Bowcaster ),
		Enemy( "tusken", "Tusken Raider", null, JediNpcAttack.Melee ),
		Enemy( "tuskensniper", "Tusken Sniper", null, JediNpcAttack.Bolt, "tusken" ),
		Enemy( "noghri", "Noghri", null, JediNpcAttack.Melee ),
		Enemy( "noghri_free", "Noghri (Free-for-All)", null, JediNpcAttack.Melee, "noghri" ) with { AttacksOtherSpecies = true },
		Enemy( "tusken_free", "Tusken Raider (Free-for-All)", null, JediNpcAttack.Melee, "tusken" ) with { AttacksOtherSpecies = true },
		Enemy( "assassin_droid", "Assassin Droid", JediWeaponId.Blaster ),
		Enemy( "probe", "Probe Droid", null, JediNpcAttack.Bolt ),
		Enemy( "saber_droid", "Saber Droid", JediWeaponId.Saber ),
		Enemy( "interrogator", "Interrogator Droid", null, JediNpcAttack.Melee ),
		Enemy( "sentry", "Sentry Droid", null, JediNpcAttack.Bolt ),
		Enemy( "howler", "Howler", null, JediNpcAttack.Melee ) with { AttacksOtherSpecies = true },
		Enemy( "rancor", "Rancor", null, JediNpcAttack.Melee ) with { AttacksOtherSpecies = true },
		Enemy( "mutant_rancor", "Mutant Rancor", null, JediNpcAttack.Melee ) with { AttacksOtherSpecies = true },
		Enemy( "sand_creature", "Sand Creature", null, JediNpcAttack.Melee ) with { AttacksOtherSpecies = true },
		Enemy( "wampa", "Wampa", null, JediNpcAttack.Melee ) with { AttacksOtherSpecies = true },
		Enemy( "marka_ragnos", "Marka Ragnos", null ),
		Neutral( "gonk", "Gonk Droid" ),
		Neutral( "mouse", "Mouse Droid" ),
		Neutral( "protocol", "Protocol Droid" ),
		Neutral( "r2d2", "R2-D2" ),
		Neutral( "r5d2", "R5-D2" ),
		Neutral( "jawa", "Jawa" ),
		Neutral( "ugnaught", "Ugnaught" ),
		Neutral( "chiss_bartender", "Chiss Bartender", "chiss" ),
		Neutral( "morgan", "Morgan Katarn" )
	];

	private static JediNpcPreset Friendly( string model, string name, JediWeaponId? weapon ) =>
		new( model, name, model, JediNpcDisposition.Friendly, weapon, null );

	private static JediNpcPreset Jedi( string model, string name ) =>
		new( model, name, model, JediNpcDisposition.Friendly, JediWeaponId.Saber, null, RandomSaber: true );

	private static JediNpcPreset Enemy( string id, string name, JediWeaponId? weapon, JediNpcAttack attack = JediNpcAttack.None, string model = null ) =>
		new( id, name, model ?? id, JediNpcDisposition.Hostile, weapon, weapon == JediWeaponId.Saber ? JediSaberColor.Red : null, attack );

	private static JediNpcPreset Neutral( string id, string name, string model = null ) =>
		new( id, name, model ?? id, JediNpcDisposition.Neutral, null, null );
}
