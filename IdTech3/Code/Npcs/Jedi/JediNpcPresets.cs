namespace IdTech3.jedi;

public sealed record JediNpcPreset( string Id, string Name, string Model, JediNpcDisposition Disposition, JediWeaponId Weapon, JediSaberColor Color )
{
	public string PrefabPath => $"npcs/{Id}.prefab";
	public JediBotProfile Profile( IReadOnlyCollection<JediBotProfile> profiles ) => profiles.First( p => p.Model == Model );
	public JediNpcTemplate Template( IReadOnlyCollection<JediBotProfile> profiles ) => new() { Name = Name, ProfileId = Profile( profiles ).Id, Skill = 5, Weapon = Weapon, Disposition = Disposition, SaberColor = Color };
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
}
