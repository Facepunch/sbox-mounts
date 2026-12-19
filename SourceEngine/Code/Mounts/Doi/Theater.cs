using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Source1.Doi;

/// <summary>
/// Day of Infamy keeps its weapons and ammo in <c>scripts/theaters/*.theater</c> rather than in per-weapon scripts.
/// A theater is a KeyValues file whose entries inherit from one another with <c>import</c>.
/// </summary>
public sealed partial class Mount
{
	private static readonly string[] WeaponTheaters = ["base_weapon", "default_weapon_american", "default_weapon_commonwealth", "default_weapon_german"];
	private static readonly string[] AmmoTheaters = ["base_common_ammo", "default_ammo"];
	private static readonly string[] UpgradeTheaters = ["base_weapon_upgrades", "default_weapon_upgrades"];
	private static readonly string[] GearTheaters = ["default_gear"];
	private static readonly string[] ExplosiveTheaters = ["base_explosives", "default_weapon_american", "default_weapon_commonwealth", "default_weapon_german"];

	// These entries' "clip_max_rounds" look copied from another gun: 32 for the Welrod, 7 for the Hi-Power, 20 for the Lewis. Their ammo
	// type's "magsize" and the game's own descriptions agree on 8, 13 and 47. Elsewhere the two differ, the entry is the right one.
	private static readonly HashSet<string> CapacityFromAmmo = new( StringComparer.OrdinalIgnoreCase ) { "weapon_welrod", "weapon_browninghp", "weapon_lewis" };

	// Every theater opens with "#base" lines that name the theaters it extends. They are read here by name instead.
	private static readonly Regex BaseDirective = new( @"^[ \t]*""#base""[^\r\n]*", RegexOptions.Multiline | RegexOptions.Compiled );

	// Listed by the theaters' precache, not by the sound manifest. The manifest also leaves out the American02 and Australian voices.
	private protected override IEnumerable<string> AdditionalSoundScripts =>
	[
		"scripts/ins_sounds_weapons.txt",
		"scripts/audio/doi_sounds_unit_responses_american_02.txt", "scripts/audio/doi_sounds_unit_radial_american_02.txt",
		"scripts/audio/doi_sounds_unit_responses_australian.txt", "scripts/audio/doi_sounds_unit_radial_australian.txt",
	];

	private IReadOnlyDictionary<string, VmtNode> weapons = new Dictionary<string, VmtNode>();
	private IReadOnlyDictionary<string, VmtNode> ammo = new Dictionary<string, VmtNode>();
	private IReadOnlyDictionary<string, VmtNode> explosives = new Dictionary<string, VmtNode>();
	private IReadOnlyDictionary<string, VmtNode> upgrades = new Dictionary<string, VmtNode>();
	private IReadOnlyDictionary<string, VmtNode> gear = new Dictionary<string, VmtNode>();

	private protected override IEnumerable<(string Path, VmtNode Root)> WeaponDefinitions()
	{
		ammo = ReadTheaters( AmmoTheaters, "ammo" );
		explosives = ReadTheaters( ExplosiveTheaters, "explosives" );
		upgrades = ReadTheaters( UpgradeTheaters, "weapon_upgrades" );
		gear = ReadTheaters( GearTheaters, "player_gear" );
		weapons = ReadTheaters( WeaponTheaters, "weapons" );
		foreach ( var (name, node) in weapons )
		{
			if ( name.EndsWith( "_base", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !node.Values.ContainsKey( "view_model" ) || !node.Values.ContainsKey( "world_model" ) ) continue;
			yield return ($"scripts/theaters/{name}", node);
		}
	}

	private IReadOnlyDictionary<string, VmtNode> ReadTheaters( string[] files, string section )
	{
		var definitions = new Dictionary<string, VmtNode>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in files )
		{
			var path = $"scripts/theaters/{file}.theater";
			if ( !TryOpenContentFile( path, out var stream ) ) continue;
			string text;
			using ( stream )
			using ( var reader = new StreamReader( stream ) )
				text = reader.ReadToEnd();

			var roots = VmtFile.ParseKeyValues( BaseDirective.Replace( text, "" ), path,
				diagnostic => Log.Trace( $"{diagnostic.Path}:{diagnostic.Line}: {diagnostic.Message}" ), escapeSequences: false );
			var block = roots.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "theater", StringComparison.OrdinalIgnoreCase ) )
				?.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( section, StringComparison.OrdinalIgnoreCase ) );
			if ( block is null ) continue;
			foreach ( var entry in block.Children.Where( x => x.IsBlock ) )
				definitions[entry.Name] = entry;
		}

		var resolved = new Dictionary<string, VmtNode>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in definitions.Keys )
			Resolve( name, definitions, resolved, [] );
		return resolved;
	}

	/// <summary>An entry with the entries it imports folded in. The importing entry's own keys win.</summary>
	private static VmtNode Resolve( string name, Dictionary<string, VmtNode> definitions, Dictionary<string, VmtNode> resolved, HashSet<string> chain )
	{
		if ( resolved.TryGetValue( name, out var done ) ) return done;
		if ( !definitions.TryGetValue( name, out var node ) || !chain.Add( name ) ) return null;

		var result = node;
		if ( node.Values.TryGetValue( "import", out var parentName ) && Resolve( parentName, definitions, resolved, chain ) is { } parent )
			result = Merge( parent, node );
		chain.Remove( name );
		return resolved[name] = result;
	}

	private static VmtNode Merge( VmtNode parent, VmtNode child )
	{
		// IsBase marks an entry that exists only to be imported, so it is not inherited.
		var children = parent.Children.Where( x => !x.Name.Equals( "IsBase", StringComparison.OrdinalIgnoreCase ) ).ToList();
		foreach ( var entry in child.Children )
		{
			if ( entry.Name.Equals( "import", StringComparison.OrdinalIgnoreCase ) ) continue;
			var existing = children.FindIndex( x => x.Name.Equals( entry.Name, StringComparison.OrdinalIgnoreCase ) );
			if ( existing < 0 ) children.Add( entry );
			else if ( entry.IsBlock && children[existing].IsBlock ) children[existing] = Merge( children[existing], entry );
			else children[existing] = entry;
		}
		return new( child.Name, null, children );
	}

	private static VmtNode Block( VmtNode node, string name ) =>
		node.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	private static VmtParameters Parameters( VmtNode node, string path ) => new( node?.Values ?? new Dictionary<string, string>(), path );

	private static string FirstWord( string value ) => value?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) is [var first, ..] ? first : null;

	// The roles the shared weapon code asks for: the silenced shot is "special1", so the theater's own special1 is kept under another name.
	private static readonly Dictionary<string, string> SoundRoles = new( StringComparer.OrdinalIgnoreCase )
	{
		["shot_single"] = "single_shot",
		["shot_silent"] = "special1",
		["special1"] = "ping",
	};

	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script, VmtNode root ) => new WeaponData();

	internal override void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel )
	{
		if ( setup.Data is not WeaponData data ) return;
		// Held automatic fire keeps its listed rate, rather than waiting for the next frame after each shot.
		if ( weapon is BulletWeapon gun && data.FullAuto == true ) gun.ContinuousFireRate = true;
		if ( weapon is ProjectileWeapon projectile && data.Payload?.Model is { } model ) projectile.ProjectileModel = model;
		if ( weapon is not MeleeWeapon melee ) return;
		if ( data.Range is { } reach ) melee.Range = reach;
		if ( data.SwingDuration > 0 ) melee.SwingDelay = melee.MissSwingDelay = data.SwingDuration;
	}

	/// <summary>
	/// The parts a weapon wears by default: those its own entry lists as the fallback for a slot, and those of the free upgrades named
	/// "default_" that name the weapon (the Browning's slide and the standard slings). Bayonets and grenade launchers are not worn.
	/// </summary>
	private IEnumerable<VmtNode> DefaultParts( VmtNode weapon, string section )
	{
		if ( Block( weapon, section ) is { } own )
			foreach ( var attachment in own.Children.Where( x => x.IsBlock ) ) yield return attachment;

		foreach ( var (name, upgrade) in upgrades )
		{
			if ( !name.StartsWith( "default_", StringComparison.OrdinalIgnoreCase ) || name.Contains( "bayonet" ) || name.Contains( "grenade" ) ) continue;
			if ( upgrade.Values.TryGetValue( "upgrade_cost", out var cost ) && cost != "0" ) continue;
			// "default_optics" are other sights that only some classes are issued; the weapon's own entry names the standard ones.
			if ( upgrade.Values.GetValueOrDefault( "upgrade_slot" ) == "optics" && upgrade.Values.GetValueOrDefault( "class_restricted" ) == "1" ) continue;
			if ( Block( upgrade, section ) is not { } attachments ) continue;
			foreach ( var attachment in attachments.Children.Where( x => x.IsBlock ) )
				if ( Block( attachment, "weapons" )?.Children.Any( x => !x.IsBlock && x.Name == "weapon" && x.Value.Equals( weapon.Name, StringComparison.OrdinalIgnoreCase ) ) == true )
					yield return attachment;
		}
	}

	private string[] DefaultAttachments( VmtNode weapon, string section ) =>
		[.. DefaultParts( weapon, section ).Select( x => x.Values.GetValueOrDefault( "model" ) )
			.Where( x => !string.IsNullOrWhiteSpace( x ) ).Select( ScriptManifest.ContentPath ).Distinct()];

	private Explosive ReadExplosive( VmtNode node, string path )
	{
		var p = Parameters( node, path );
		var particles = Parameters( Block( node, "Particles" ), path );
		var sounds = Parameters( Block( node, "Sounds" ), path );
		var model = p.String( "Model" );
		var start = p.Float( "RocketStartSpeed", 0 );
		return new( string.IsNullOrWhiteSpace( model ) ? null : ScriptManifest.ContentPath( model ), p.Float( "FuseTime", 0 ), p.Integer( "ImpactDetonation", 0 ) != 0,
			p.Float( "DetonateDamage", 0 ), p.Float( "DetonateDamageRadius", 0 ),
			particles.String( "DetonateParticle" ), sounds.String( "DetonateSound" ), sounds.String( "BounceSound" ),
			start, p.Float( "RocketTopSpeed", start ), p.Float( "RocketAcceleration", 0 ), particles.String( "TrailParticle" ),
			p.Float( "AreaDamageTime", 0 ), p.Float( "AreaDamageFrequency", 0.25f ), p.Float( "AreaDamageMinRadius", 0 ), p.Float( "AreaDamageAmount", 0 ) );
	}

	// The hands of each side's standard rifleman. Classes with other uniforms carry other hands, but a weapon on its own has none.
	private static readonly Dictionary<string, string> Hands = new( StringComparer.OrdinalIgnoreCase )
	{
		["americans"] = "models/weapons/v_hands_us.mdl",
		["commonwealth"] = "models/weapons/v_hands_short_brit.mdl",
		["axis"] = "models/weapons/v_hands_ger.mdl",
	};

	private protected override SourceModelWeaponData ReadWeaponScript( VmtNode root, string path, SkillConfig skill )
	{
		var p = Parameters( root, path );
		var data = CreateWeaponData( p, root );
		var clip = Parameters( Block( root, "ammo_clip" ), path );
		var ballistics = Parameters( Block( root, "ballistics" ), path );
		var fov = Parameters( Block( root, "fov" ), path );

		data.ClassName = root.Name;
		data.ViewModel = p.String( "view_model" ) is { Length: > 0 } view ? ScriptManifest.ContentPath( view ) : null;
		data.WorldModel = p.String( "world_model" ) is { Length: > 0 } world ? ScriptManifest.ContentPath( world ) : null;
		data.PrintName = p.String( "print_name" );
		data.WeaponType = p.String( "weapon_type" );
		((WeaponData)data).ActTable = p.String( "act_table" );
		data.Team = p.String( "team_access" );
		// A weapon's arms are not part of its viewmodel unless "use_hands" is off. It takes those of the first side that may use it.
		data.SeparateHandsModel = p.String( "use_hands" ) != "0" && FirstWord( data.Team?.Replace( ',', ' ' ) ) is { } side && Hands.TryGetValue( side, out var hands ) ? hands : null;
		data.Weight = p.Contains( "weapon_weight" ) ? p.Integer( "weapon_weight" ) : null;
		data.CycleTime = p.Float( "rounds_per_minute", 0 ) is > 0 and var rpm ? 60f / rpm : null;
		// There is no semi-automatic selector, so a weapon that can fire automatically does. "bolt" and "pump" are not automatic.
		var modes = ballistics.String( "FireModes" )?.Split( [',', ' '], StringSplitOptions.RemoveEmptyEntries );
		data.FullAuto = modes is null ? null : modes.Any( x => x.Equals( "full", StringComparison.OrdinalIgnoreCase ) || x.Equals( "rapid", StringComparison.OrdinalIgnoreCase ) );
		// A gun that lists semi and full has a selector. It starts on automatic, which players expect, whichever the entry lists first.
		((WeaponData)data).SelectsFire = modes is not null && modes.Any( x => x.Equals( "semi", StringComparison.OrdinalIgnoreCase ) ) && data.FullAuto == true;
		// "spread" is three equal values in degrees (0.05 for a bolt rifle, 0.8 for an SMG, 1.2 for a pistol, 2 for a shotgun). The shared
		// Accuracy is a Source cone, the sine of its half-angle, so the degrees are the half-angle of the cone shots land in.
		data.Accuracy = float.TryParse( FirstWord( ballistics.String( "spread" ) ), NumberStyles.Float, CultureInfo.InvariantCulture, out var spread )
			? MathF.Sin( spread * MathF.PI / 180 ) : null;
		data.Range = ballistics.Contains( "maxrange" ) ? ballistics.Float( "maxrange" ) : null;
		data.ViewModelFov = fov.Contains( "fov_wpn_default" ) ? fov.Float( "fov_wpn_default" ) : null;

		var ammoType = clip.String( "ammo_type" );
		data.PrimaryAmmo = ammoType is null or "" or "invalid" ? null : ammoType;
		VmtParameters? round = data.PrimaryAmmo is { } loaded && ammo.TryGetValue( loaded, out var definition ) ? Parameters( definition, loaded ) : default( VmtParameters? );
		// The Lee-Enfield's "dual_magazines" is its two five-round chargers: it holds twice "clip_max_rounds".
		var capacity = CapacityFromAmmo.Contains( root.Name ) && round?.Integer( "magsize", 0 ) is > 0 and var magazine
			? magazine : clip.Integer( "clip_max_rounds", -1 );
		data.ClipSize = ballistics.Integer( "dual_magazines", 0 ) != 0 ? capacity * 2 : capacity;
		// A pickup is loaded and carries the spare ammo a soldier would: "clip_default" and what a light kit adds for the weapon's slot,
		// no more than "carry". Both count magazines, or rounds for ammo without them, where the kit adds "clip_max_rounds" for each.
		// A weapon without clips, a grenade, starts with as many as it can carry.
		var magazines = UsesMagazines( round );
		var spare = clip.Integer( "clip_default", 0 ) + KitAmmo( p.String( "weapon_slot" ) ) * (magazines ? 1 : Math.Max( capacity, 0 ));
		if ( round?.Contains( "carry" ) == true ) spare = Math.Min( spare, round.Value.Integer( "carry" ) );
		data.DefaultClip = data.ClipSize > 0 ? data.ClipSize + spare * (magazines ? data.ClipSize : 1)
			: round?.Integer( "carry", 0 ) is > 0 and var carry ? carry : null;
		if ( data.PrimaryAmmo is { } type && AmmoDamage( type ) is { } damage )
			data.PlayerDamage = data.NpcDamage = damage;
		// A shotgun's pellets are a property of its shell, not of the gun.
		data.Bullets = ballistics.Contains( "bulletcount" ) ? ballistics.Integer( "bulletcount" )
			: round?.Contains( "bulletcount" ) == true ? round.Value.Integer( "bulletcount" ) : null;

		var weapon = (WeaponData)data;
		weapon.SlowCycleTime = p.Float( "rounds_per_minute_slow", 0 ) is > 0 and var slow ? 60f / slow : null;
		weapon.ShellModel = round?.String( "brass_model" ) is { Length: > 0 } casing ? ScriptManifest.ContentPath( casing ) : null;
		// A gun chambers a round unless its entry sets "closed_bolt" to 0, as open-bolt guns, revolvers, bolt rifles and the Welrod do.
		weapon.Chambers = data.WeaponType == "ballistic" && data.ClipSize > 1 && p.String( "closed_bolt" ) != "0";
		weapon.ChambersFromEmpty = weapon.Chambers && ballistics.Integer( "singleReload", 0 ) != 0;
		// Such a gun starts with its chamber loaded as well.
		if ( weapon.ChambersFromEmpty ) data.DefaultClip++;
		weapon.ViewAttachments = DefaultAttachments( root, "viewmodel_attachments" );
		weapon.WorldAttachments = DefaultAttachments( root, "world_attachments" );
		if ( p.String( "weapon_abilities" )?.Contains( "ironsight", StringComparison.OrdinalIgnoreCase ) == true )
		{
			var sights = Parameters( Block( root, "ironsights" ), path );
			// The sights a weapon wears by default may name their own aiming pose, as the Hi-Power's slide does.
			var pose = DefaultParts( root, "viewmodel_attachments" ).Select( x => x.Values.GetValueOrDefault( "Gesture" ) )
				.FirstOrDefault( x => x?.StartsWith( "delta_iron", StringComparison.OrdinalIgnoreCase ) == true ) ?? sights.String( "GestureIronsights" ) ?? "delta_iron";
			weapon.Aim = new( pose, sights.Float( "in_time", 0.25f ), sights.Float( "out_time", 0.2f ), fov.Float( "fov_plr_ironsight", 0 ),
				fov.Contains( "fov_wpn_ironsight" ) ? fov.Float( "fov_wpn_ironsight" ) : null );
		}
		if ( Block( root, "explosives" ) is { } thrown && thrown.Values.TryGetValue( "entity", out var entity ) && explosives.TryGetValue( entity, out var explosive ) )
		{
			weapon.Payload = ReadExplosive( explosive, entity );
			data.PlayerDamage = data.NpcDamage = weapon.Payload.Damage > 0 ? weapon.Payload.Damage : null;
			data.BlastRadius = weapon.Payload.Radius > 0 ? weapon.Payload.Radius : null;
		}
		if ( data.WeaponType == "flamethrower" && Block( root, "flamethrower" ) is { } stream )
		{
			var flame = Parameters( stream, path );
			var particles = Parameters( Block( root, "particles" ), path );
			weapon.Flame = new( flame.Float( "range", 700 ), flame.Float( "damage_close", 35 ), flame.Float( "damage_far", 10 ),
				particles.String( "particle_muzzleflash_1st" ), particles.String( "particle_muzzleflash_3rd" ) );
			data.PlayerDamage = data.NpcDamage = weapon.Flame.Close;
		}
		if ( data.WeaponType == "melee" && Block( root, "melee" ) is { } melee )
		{
			var swing = Parameters( melee, path );
			data.PlayerDamage = data.NpcDamage = swing.Float( "MeleeDamage", 0 ) is > 0 and var strike ? strike : null;
			data.Range = swing.Float( "MeleeRange", 0 ) is > 0 and var reach ? reach : null;
			var firstSwing = Block( melee, "SwingAttacks" )?.Children.FirstOrDefault( x => x.IsBlock );
			weapon.SwingDuration = Parameters( firstSwing, path ).Float( "Duration", 0 );
		}

		if ( Block( root, "sounds" ) is { } sounds )
		{
			foreach ( var sound in sounds.Children.Where( x => !x.IsBlock && !string.IsNullOrWhiteSpace( x.Value ) ) )
			{
				var role = sound.Name.ToLowerInvariant();
				// The prefix names a family of events, not an event.
				if ( role == "thirdperson_prefix" ) continue;
				data.Sounds.TryAdd( SoundRoles.GetValueOrDefault( role, role ), sound.Value );
			}
		}
		return data;
	}

	// What the vest every class starts with adds to a slot's spare ammo. The three armies' light kits are alike.
	private int KitAmmo( string slot ) =>
		slot is not null && gear.TryGetValue( "american_light_kit", out var kit ) && Block( kit, "extra_ammo" ) is { } extra
			&& extra.Values.TryGetValue( slot, out var count ) && int.TryParse( count, out var added ) ? added : 0;

	// Ammo comes in magazines unless its entry clears the flag, as buckshot and the rounds of bolt rifles and revolvers do.
	private static bool UsesMagazines( VmtParameters? round ) =>
		round?.String( "flags_clear" )?.Contains( "AMMO_USE_MAGAZINES", StringComparison.OrdinalIgnoreCase ) != true;

	/// <summary>Damage at the closest range of an ammo type's falloff curve.</summary>
	private float? AmmoDamage( string type )
	{
		if ( !ammo.TryGetValue( type, out var node ) || Block( node, "Damage" ) is not { } curve ) return null;
		var points = curve.Children.Where( x => !x.IsBlock
				&& float.TryParse( x.Name, NumberStyles.Float, CultureInfo.InvariantCulture, out _ )
				&& float.TryParse( FirstWord( x.Value ), NumberStyles.Float, CultureInfo.InvariantCulture, out _ ) )
			.OrderBy( x => float.Parse( x.Name, CultureInfo.InvariantCulture ) );
		return points.FirstOrDefault() is { } nearest ? float.Parse( FirstWord( nearest.Value ), CultureInfo.InvariantCulture ) : null;
	}

	private protected override (string Title, int? Capacity) AmmoDefaults( string name )
	{
		if ( !ammo.TryGetValue( name, out var node ) ) return base.AmmoDefaults( name );
		var p = Parameters( node, name );
		// "carry" counts magazines for ammo that comes in them, and rounds otherwise. Grenades list no magazine size.
		var capacity = p.Integer( "carry", 0 ) * (UsesMagazines( p ) ? Math.Max( p.Integer( "magsize", 1 ), 1 ) : 1);
		// A limit of 0, the Panzerfaust's "no_carry", is a limit: nothing is held in reserve. Only ammo without one has no cap.
		return (name.Replace( '_', ' ' ), p.Contains( "carry" ) ? capacity : null);
	}
}
