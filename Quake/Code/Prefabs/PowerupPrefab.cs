namespace Quake;

internal sealed record ArtifactItem( Artifact Kind, System.Func<PlayerController, Powerup> EquipEffect, string Title, string Model, string Item, string Pickup, string Warning, string Hit = null )
{
	internal static readonly Dictionary<string, ArtifactItem> Types = new()
	{
		["item_artifact_invisibility"] = new( Artifact.Ring, player => player.GetOrAddComponent<RingOfShadows>(), "Ring of Shadows", "progs/invisibl.mdl", "items/ring.prefab", "items/inv1", "items/inv2", "items/inv3" ),
		["item_artifact_envirosuit"] = new( Artifact.Biosuit, player => player.GetOrAddComponent<Biosuit>(), "Biosuit", "progs/suit.mdl", "items/biosuit.prefab", "items/suit", "items/suit2" ),
		["item_artifact_super_damage"] = new( Artifact.QuadDamage, player => player.GetOrAddComponent<QuadDamage>(), "Quad Damage", "progs/quaddama.mdl", "items/quad_damage.prefab", "items/damage", "items/damage2", "items/damage3" ),
		["item_artifact_invulnerability"] = new( Artifact.Pentagram, player => player.GetOrAddComponent<Pentagram>(), "Pentagram of Protection", "progs/invulner.mdl", "items/pentagram.prefab", "items/protect", "items/protect2", "items/protect3" ),
		["item_artifact_lavasuit"] = Mods.Mg3.LavaSuit.Item,
		["item_artifact_wetsuit"] = Mods.Hipnotic.Wetsuit.Item,
		["item_artifact_empathy_shields"] = Mods.Hipnotic.EmpathyShield.Item,
		["item_powerup_shield"] = Mods.Rogue.PowerShield.Item,
		["item_powerup_belt"] = Mods.Rogue.AntiGravBelt.Item
	};

	internal static readonly Dictionary<Artifact, ArtifactItem> ByKind = Types.Values.ToDictionary( item => item.Kind );
}

internal sealed class PowerupPrefab( string game, ArtifactItem item ) : BoxPickupPrefab( game, item.Model, item.Title, Vector3.Up * 4 )
{
	protected override bool Configure( GameObject go, string directory )
	{
		var pickup = go.AddComponent<PowerupPickup>();
		pickup.Kind = item.Kind;
		pickup.DisplayName = go.Name;
		string Sound( string path ) => Host.AssetPath( directory, $"sound/{path}.wav", "vsnd" );
		pickup.PickupSound = Sound( item.Pickup );
		pickup.WarningSound = Sound( item.Warning );
		if ( item.Hit is not null ) pickup.HitSound = Sound( item.Hit );
		if ( item.Kind == Artifact.Ring ) pickup.EyesPath = Host.AssetPath( directory, "progs/eyes.mdl", "vmdl" );
		if ( item.Kind == Artifact.PowerShield ) pickup.ShieldPath = Host.AssetPath( directory, "progs/p_shield.mdl", "vmdl" );
		return true;
	}
}
