using System;

namespace Source1.BlackMesa;

/// <summary>
/// Black Mesa keeps its weapon scripts as DMX files in <c>scripts/gameplay/weapons</c> rather than as <c>scripts/weapon_*.txt</c>.
/// Projectile and explosive balance lives in its <c>skill.cfg</c> as <c>sk_detenator_*</c> and <c>sk_weapon_*</c> convars.
/// </summary>
public sealed partial class Mount
{
	// The viewmodel bodygroup that shows the round in the weapon, by weapon name.
	static readonly Dictionary<string, string> LoadedBodyGroups = new( StringComparer.OrdinalIgnoreCase )
	{
		["rpg"] = "rocket",
		["crossbow"] = "dart_live"
	};

	const string WeaponScriptFolder = "scripts/gameplay/weapons/weapon_";

	private protected override bool AdditionalWeaponScript( string path ) =>
		path.StartsWith( WeaponScriptFolder, StringComparison.OrdinalIgnoreCase )
		&& path.EndsWith( ".dmx", StringComparison.OrdinalIgnoreCase )
		&& path.IndexOf( '/', WeaponScriptFolder.Length ) < 0;

	private protected override VmtNode ParseWeaponScript( string text, string path ) => KeyValues2.ParseRoot( text, path );

	private protected override SourceModelWeaponData ReadWeaponScript( VmtNode root, string path, SkillConfig skill )
	{
		if ( root is null ) return null;

		var p = new VmtParameters( root.Values, path );
		var primary = root.GetBlock( "primary_attack" );
		var secondary = root.GetBlock( "secondary_attack" );
		var bullet = primary?.GetBlock( "bullet" );
		var melee = primary?.GetBlock( "melee" );
		var weaponClass = Path.GetFileNameWithoutExtension( path );
		var name = weaponClass["weapon_".Length..];
		var clip = p.Integer( "clip_size", -1 );
		var clip2 = p.Integer( "clip2_size", -1 );
		var primaryAmmo = AmmoName( p.String( "primary_ammo" ) );
		var secondaryAmmo = AmmoName( p.String( "secondary_ammo" ) );
		// Some weapons are pickups on the ground (a box, a nest) and a different model once carried.
		var carried = p.String( "playermodel_carried" ) ?? p.String( "playermodel_carried_multiplayer" );

		var data = new SourceModelWeaponData
		{
			ClassName = weaponClass,
			ViewModel = ModelPath( p.String( "viewmodel" ) ),
			WorldModel = ModelPath( carried ?? p.String( "playermodel" ) ),
			DroppedModel = carried is null ? null : ModelPath( p.String( "playermodel" ) ),
			PrimaryAmmo = primaryAmmo,
			SecondaryAmmo = secondaryAmmo,
			PrintName = p.String( "printname" ),
			ClipSize = clip,
			DefaultClip = p.Contains( "default_clip" ) ? p.Integer( "default_clip" ) : clip,
			SecondaryClipSize = clip2,
			SecondaryDefaultClip = clip2,
			Bucket = p.Integer( "bucket" ),
			BucketPosition = p.Contains( "bucket_position" ) ? p.Integer( "bucket_position" ) : null,
			Weight = p.Contains( "weight" ) ? p.Integer( "weight" ) : null,
			ViewModelFov = p.Contains( "fov_viewmodel" ) ? p.Float( "fov_viewmodel" ) : null,
			// The viewmodels carry no arms; the game draws this one on every viewmodel.
			SeparateHandsModel = "models/weapons/v_hands.mdl"
		};

		var damage = Number( bullet, "damage", path ) ?? Number( melee, "damage", path );
		data.ScriptDamage = damage;
		data.PlayerDamage = damage ?? Detonator( skill, name, "plr_dmg" ) ?? Detonator( skill, primaryAmmo, "plr_dmg" );
		data.NpcDamage = Number( root.GetBlock( "npc_attack" )?.GetBlock( "bullet" ), "damage", path )
			?? Detonator( skill, name, "npc_dmg" ) ?? Detonator( skill, primaryAmmo, "npc_dmg" ) ?? data.PlayerDamage;
		data.SecondaryPlayerDamage = Number( secondary?.GetBlock( "bullet" ), "damage", path );
		data.BlastRadius = Detonator( skill, name, "plr_dmg_radius" );
		// The MP5's grenade is its secondary attack and has no script block of its own.
		data.SecondaryBlastRadius = name == "mp5" ? Detonator( skill, "mp5", "plr_dmg_radius" ) : null;
		data.CycleTime = Number( primary, "cycle", path ) ?? Number( melee, "cycle_miss", path );
		data.SecondaryCycleTime = Number( secondary, "cycle", path );
		data.Bullets = Number( bullet, "shot_count", path ) is { } pellets ? (int)pellets : null;
		data.Range = Number( bullet, "range", path ) ?? Number( melee, "range", path );
		data.RangeModifier = Number( bullet, "range_modifier", path );

		// Their viewmodels show these only while loaded; draw and reload clips switch them on and off from there.
		if ( LoadedBodyGroups.TryGetValue( name, out var loaded ) ) data.BodyGroups[loaded] = 1;

		if ( root.GetBlock( "sounds" ) is { } sounds )
		{
			foreach ( var sound in sounds.Children )
			{
				if ( !sound.IsBlock && !string.IsNullOrWhiteSpace( sound.Value ) )
					data.Sounds.TryAdd( sound.Name.ToLowerInvariant(), sound.Value );
			}
		}
		return data;
	}

	protected internal override bool UsesZoomClips => true;
	protected internal override bool PlaysPickupClip => true;
	protected internal override bool GrenadeFuseGlow => false;
	protected internal override bool PinPullSound => true;
	protected internal override string RocketLoopSound => "grenade_rpg.TrailLoop";

	// An unnamed event (3110) marks where each reload clip puts the ammo in, short of its end.
	protected internal override bool IsReloadFillEvent( SourceModelSequenceData.Event e ) => e.Id == ReloadFillEventId;
	const int ReloadFillEventId = 3110;

	internal override Func<string, string> WeaponIconLookup( IReadOnlyDictionary<string, SourceFile> files ) =>
		weaponClass => $"materials/vgui/hud/{weaponClass}.vtf";

	internal override void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel )
	{
		// The MP5's grenade ammo is not Half-Life 2's SMG1_Grenade, so the script's ammo name finds no projectile.
		if ( weapon is BulletWeapon gun && setup.Data?.SecondaryAmmo == "grenade_mp5" )
			gun.AlternateProjectile = Projectile.Kinds.ContactGrenade;
	}

	static string AmmoName( string name ) => string.IsNullOrWhiteSpace( name ) || name == "None" ? null : name;

	static string ModelPath( string path ) => string.IsNullOrWhiteSpace( path ) ? null : ScriptManifest.ContentPath( path );

	static float? Number( VmtNode block, string key, string path ) =>
		block is not null && block.Values.ContainsKey( key ) ? new VmtParameters( block.Values, path ).Float( key ) : null;

	/// <summary>A <c>sk_detenator_{name}_{suffix}</c> convar, such as the RPG's player damage or blast radius.</summary>
	static float? Detonator( SkillConfig skill, string name, string suffix ) =>
		name is not null && skill.Values.TryGetValue( $"sk_detenator_{name}_{suffix}", out var value ) && value >= 0 ? value : null;

	// The reserve limits come from skill.cfg's sk_ammo_{ammo}_max.
	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) => ammo.ToLowerInvariant() switch
	{
		"9mm" => ("9mm Ammo", null),
		"357" => (".357 Magnum Ammo", null),
		"buckshot" => ("Buckshot", null),
		"bolt" => ("Crossbow Bolts", null),
		"grenade_mp5" => ("MP5 Grenades", null),
		"grenade_rpg" => ("RPG Rockets", null),
		"grenade_frag" => ("Grenades", null),
		"grenade_satchel" => ("Satchel Charges", null),
		"grenade_tripmine" => ("Tripmines", null),
		"grenade_hornet" => ("Hornets", null),
		"snark" => ("Snarks", null),
		"energy" => ("Uranium", null),
		_ => base.AmmoDefaults( ammo )
	};
}
