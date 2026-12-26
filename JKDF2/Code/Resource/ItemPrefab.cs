using System;

namespace SithEngine;

public enum SithItemKind
{
	Powerup,
	ExplosiveCrate,
	Spinner
}

public sealed record SithItemDef(
	string Id,
	string Title,
	string Model3do,
	SithItemKind Kind = SithItemKind.Powerup,
	float Value = 0f,
	float SecondaryValue = 0f,
	float Health = 40f,
	float Radius = 128f,
	string SoundWav = "powerpu1.wav",
	string AmmoPath = null,
	int AmmoAmount = 0,
	float MassKg = 2f,
	string WeaponPrefabPath = null );

public sealed class SithItemPrefabLoader( SithItemDef def ) : ResourceLoader<SithMount>
{
	public static IReadOnlyList<SithItemDef> DefaultCatalog =>
	[
		// Health & Bacta Pickups
		new( "health_pack", "Health Pack", "hepk.3do", SithItemKind.Powerup, Value: 25f, SoundWav: "helthpu1.wav", MassKg: 2f ),
		new( "bacta_tank", "Bacta Tank", "bact.3do", SithItemKind.Powerup, Value: 50f, SoundWav: "bactapu1.wav", MassKg: 3f ),
		new( "revive_pack", "Revive Pack", "packrev.3do", SithItemKind.Powerup, Value: 100f, SecondaryValue: 50f, SoundWav: "helthpu1.wav", MassKg: 4f ),

		// Shields & Armor
		new( "shield_recharge", "Shield Recharge", "shld.3do", SithItemKind.Powerup, SecondaryValue: 20f, SoundWav: "helthpu1.wav", MassKg: 2f ),
		new( "full_shield_vest", "Full Shield Vest", "vest.3do", SithItemKind.Powerup, SecondaryValue: 100f, SoundWav: "helthpu1.wav", MassKg: 8f ),
		new( "super_shield_vest", "Super Shield Vest", "vestl.3do", SithItemKind.Powerup, SecondaryValue: 200f, SoundWav: "helthpu1.wav", MassKg: 12f ),

		// Energy, Ammo & Boosts (retail pow_energy=20, pow_power=25, pow_railcharges=3)
		new( "battery", "Battery", "battery.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 1f ),
		new( "energy_cell", "Energy Cell", "ecel.3do", SithItemKind.Powerup, SoundWav: "nrgpu1.wav", AmmoPath: "mount://jkdf2/ammo/energy.ammo", AmmoAmount: 20, MassKg: 2f ),
		new( "power_cell", "Power Cell", "pcel.3do", SithItemKind.Powerup, SoundWav: "powerpu1.wav", AmmoPath: "mount://jkdf2/ammo/power.ammo", AmmoAmount: 25, MassKg: 2f ),
		new( "rail_charges", "Rail Charges", "rcrg.3do", SithItemKind.Powerup, SoundWav: "helthpu1.wav", AmmoPath: "mount://jkdf2/ammo/railcharges.ammo", AmmoAmount: 3, MassKg: 4f ),
		new( "power_boost", "Power Boost", "boost.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 2f ),
		new( "mana_boost", "Force Mana Boost", "dark.3do", SithItemKind.Powerup, SoundWav: "nrgpu1.wav", MassKg: 2f ),
		new( "light_side_orb", "Light Side Force Orb", "lite.3do", SithItemKind.Powerup, SoundWav: "helthpu1.wav", MassKg: 2f ),
		new( "dark_side_orb", "Dark Side Force Orb", "mana1.3do", SithItemKind.Powerup, SoundWav: "helthpu1.wav", MassKg: 2f ),
		new( "ir_goggles", "IR Goggles", "gogl.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 1f ),
		new( "field_backpack", "Field Backpack", "bpck.3do", SithItemKind.Powerup, Value: 15f, SecondaryValue: 15f, SoundWav: "bactapu1.wav", MassKg: 6f ),
		new( "stormtrooper_pack", "Stormtrooper Backpack", "stpack.3do", SithItemKind.Powerup, SecondaryValue: 25f, SoundWav: "bactapu1.wav", MassKg: 7f ),

		// Keys, Disks & CTF Flags
		new( "data_disk", "Data Disk", "disc.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 0.5f ),
		new( "control_room_key", "Control Room Key", "dkey.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 0.5f ),
		new( "key_blue", "Blue Keycard", "b-key.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 0.5f ),
		new( "key_green", "Green Keycard", "g-key.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 0.5f ),
		new( "ctf_red_key", "CTF Red Key", "r-key.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 0.5f ),
		new( "ctf_gold_key", "CTF Gold Key", "y-key.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 0.5f ),
		new( "blue_wrench_key", "Blue Security Wrench", "keyblu.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 2f ),
		new( "yellow_wrench_key", "Yellow Security Wrench", "keyyel.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 2f ),
		new( "wrench_key", "Security Wrench", "t-key.3do", SithItemKind.Powerup, SoundWav: "bactapu1.wav", MassKg: 2f ),
		new( "ctf_red_flag", "CTF Red Flag", "flgr.3do", SithItemKind.Powerup, SoundWav: "i00an08z.wav", MassKg: 2f ),
		new( "ctf_gold_flag", "CTF Gold Flag", "flgy.3do", SithItemKind.Powerup, SoundWav: "i00an01z.wav", MassKg: 2f ),

		// Weapon Pickups (retail pow_*.cog full powerup ammo + weapon grant)
		new( "bryar_pistol_pickup", "Bryar Pistol Pickup", "bryp.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/energy.ammo", AmmoAmount: 10, MassKg: 2f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/bryar_pistol.prefab" ),
		new( "stormtrooper_rifle_pickup", "Stormtrooper Rifle Pickup", "strp.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/energy.ammo", AmmoAmount: 24, MassKg: 4.5f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/stormtrooper_rifle.prefab" ),
		new( "thermal_detonator_box", "Thermal Detonators", "detp.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/thermaldetonators.ammo", AmmoAmount: 3, MassKg: 3f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/thermal_detonator.prefab" ),
		new( "thermal_detonator_single", "Thermal Detonator (Single)", "detp_1.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/thermaldetonators.ammo", AmmoAmount: 1, MassKg: 1f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/thermal_detonator.prefab" ),
		new( "bowcaster_pickup", "Wookiee Bowcaster Pickup", "bowp.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/power.ammo", AmmoAmount: 16, MassKg: 5.5f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/bowcaster.prefab" ),
		new( "imperial_repeater_pickup", "Imperial Repeater Pickup", "rptp.3do", SithItemKind.Powerup, SoundWav: "powerpu1.wav", AmmoPath: "mount://jkdf2/ammo/power.ammo", AmmoAmount: 24, MassKg: 6f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/imperial_repeater.prefab" ),
		new( "rail_detonator_pickup", "Rail Detonator Pickup", "rldp.3do", SithItemKind.Powerup, SoundWav: "powerpu1.wav", AmmoPath: "mount://jkdf2/ammo/railcharges.ammo", AmmoAmount: 6, MassKg: 8f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/rail_detonator.prefab" ),
		new( "sequencer_box", "Sequencer Charges", "seqp.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/sequencercharges.ammo", AmmoAmount: 5, MassKg: 3f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/sequencer_charge.prefab" ),
		new( "sequencer_single", "Sequencer Charge (Single)", "seqp_1.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/sequencercharges.ammo", AmmoAmount: 1, MassKg: 1f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/sequencer_charge.prefab" ),
		new( "concussion_rifle_pickup", "Concussion Rifle Pickup", "conp.3do", SithItemKind.Powerup, SoundWav: "crpickup01.wav", AmmoPath: "mount://jkdf2/ammo/power.ammo", AmmoAmount: 32, MassKg: 9f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/concussion_rifle.prefab" ),
		new( "repeater_pickup_alt", "Repeater Alt Pickup", "repp.3do", SithItemKind.Powerup, SoundWav: "powerpu1.wav", AmmoPath: "mount://jkdf2/ammo/power.ammo", AmmoAmount: 24, MassKg: 6f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/imperial_repeater.prefab" ),
		new( "lightsaber_pickup", "Lightsaber Pickup", "sabp.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", MassKg: 1f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/lightsaber.prefab" ),
		new( "greedo_blaster_pickup", "Greedo Blaster Pickup", "ggun.3do", SithItemKind.Powerup, SoundWav: "thrmlpu2.wav", AmmoPath: "mount://jkdf2/ammo/energy.ammo", AmmoAmount: 10, MassKg: 2f, WeaponPrefabPath: "mount://jkdf2/entities/weapons/bryar_pistol.prefab" ),

		// Explosive & Destructible Crates
		new( "crate_imperial_medium", "Imperial Crate (Explosive)", "crt6-2.3do", SithItemKind.ExplosiveCrate, Value: 30f, SecondaryValue: 260f, Health: 40f, Radius: 128f, SoundWav: "expl_01.wav", MassKg: 40f ),
		new( "crate_imperial_small", "Small Imperial Crate (Explosive)", "crt6-1.3do", SithItemKind.ExplosiveCrate, Value: 15f, SecondaryValue: 180f, Health: 25f, Radius: 96f, SoundWav: "expl_02.wav", MassKg: 25f ),
		new( "crate_wood_1", "Wooden Crate 1 (Explosive)", "wcrt6-0.3do", SithItemKind.ExplosiveCrate, Value: 30f, SecondaryValue: 260f, Health: 40f, Radius: 128f, SoundWav: "expl_01.wav", MassKg: 40f ),
		new( "crate_wood_2", "Wooden Crate 2 (Explosive)", "wcrt6-1.3do", SithItemKind.ExplosiveCrate, Value: 30f, SecondaryValue: 260f, Health: 40f, Radius: 128f, SoundWav: "expl_01.wav", MassKg: 40f ),
		new( "crate_cargo_1", "Cargo Crate 1 (Explosive)", "02crate1.3do", SithItemKind.ExplosiveCrate, Value: 30f, SecondaryValue: 260f, Health: 40f, Radius: 128f, SoundWav: "expl_03.wav", MassKg: 40f ),
		new( "crate_cargo_2", "Cargo Crate 2 (Explosive)", "02crate2.3do", SithItemKind.ExplosiveCrate, Value: 30f, SecondaryValue: 260f, Health: 40f, Radius: 128f, SoundWav: "expl_03.wav", MassKg: 40f ),
		new( "crate_cargo_3", "Cargo Crate 3 (Explosive)", "02crate3.3do", SithItemKind.ExplosiveCrate, Value: 30f, SecondaryValue: 260f, Health: 40f, Radius: 128f, SoundWav: "expl_03.wav", MassKg: 40f ),

		// Fun Animated Props
		new( "ceiling_fan", "Spinning Ceiling Fan", "fan1.3do", SithItemKind.Spinner, Value: 90f ),
	];

	private PrefabFile _prefab;

	/// <summary>Finds the catalog powerup whose pickup model matches a .JKL item thing's model3d.</summary>
	public static SithItemDef FindPowerupDefForModel( string model3do )
	{
		if ( string.IsNullOrWhiteSpace( model3do ) )
			return null;

		foreach ( var d in DefaultCatalog )
		{
			if ( d.Kind == SithItemKind.Powerup && d.Model3do.Equals( model3do, StringComparison.OrdinalIgnoreCase ) )
				return d;
		}

		return null;
	}

	/// <summary>
	/// Adds the renderer, collider, body and behaviour components of a catalog item to a game object.
	/// Shared by the spawnable prefabs and by .JKL map loading so placed pickups never drift from the prefabs.
	/// </summary>
	internal static void BuildItemIntoGameObject( SithMount host, GameObject go, SithItemDef def, Model model, float respawnSeconds = 0f )
	{
		var sndUrl = string.IsNullOrWhiteSpace( def.SoundWav ) ? null : host.FindSoundUrl( def.SoundWav );

		go.Tags.Add( "prop" );
		go.Tags.Add( "removable" );

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;

		var col = go.AddComponent<ModelCollider>();
		col.Model = model;

		var rb = go.AddComponent<Rigidbody>();
		rb.MotionEnabled = def.Kind == SithItemKind.ExplosiveCrate;
		if ( def.MassKg > 0f )
			rb.MassOverride = def.MassKg;

		go.AddComponent<SithMagsealProp>();

		switch ( def.Kind )
		{
			case SithItemKind.Powerup:
				go.Tags.Add( "noclip" );
				var motion = go.AddComponent<SithPickupMotion>();
				motion.Mode = SithPickupMode.JkPickup;
				motion.MassKg = def.MassKg;
				motion.FloorClearance = MathF.Max( 4f, -model.Bounds.Mins.z );

				var pow = go.AddComponent<SithPowerup>();
				pow.ItemId = def.Id;
				pow.DisplayName = def.Title;
				pow.HealAmount = def.Value;
				pow.ShieldAmount = def.SecondaryValue;
				pow.AmmoPath = def.AmmoPath;
				pow.AmmoAmount = def.AmmoAmount;
				pow.WeaponPrefabPath = def.WeaponPrefabPath;
				pow.PickupSoundUrl = sndUrl;
				pow.MassKg = def.MassKg;
				pow.RespawnSeconds = respawnSeconds;
				break;

			case SithItemKind.ExplosiveCrate:
				var brk = go.AddComponent<SithBreakable>();
				brk.Health = def.Health;
				brk.BreakSoundUrl = sndUrl;
				brk.Explodes = true;
				brk.ExplosionDamage = def.Value;
				brk.ExplosionForce = def.SecondaryValue;
				brk.ExplosionRadius = def.Radius;
				brk.ExplosionMaterialUrl = host.FindMaterialUrl( "00explosion.mat" );
				break;

			case SithItemKind.Spinner:
				var spin = go.AddComponent<SithSpinner>();
				spin.AngularVelocity = new Angles( 0f, def.Value > 0f ? def.Value : 90f, 0f );
				break;
		}
	}

	protected override async Task<object> LoadAsync()
	{
		var modelUrl = Host?.FindModelUrl( def.Model3do );
		if ( string.IsNullOrWhiteSpace( modelUrl ) )
			return null;

		var model = Model.Load( modelUrl );
		if ( model is null || model.IsError )
			return null;

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", def.Title )
			.WithMetadata( "Group", def.Kind == SithItemKind.Powerup ? $"{Host.Title}/Pickups" : Host.Title )
			.WithMetadata( "PreviewModel", modelUrl );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, def.Title ) { NetworkMode = NetworkMode.Object };
			BuildItemIntoGameObject( Host, go, def, model );
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( _prefab is not null )
			PrefabBuilder.Destroy( _prefab );
		_prefab = null;
	}
}
