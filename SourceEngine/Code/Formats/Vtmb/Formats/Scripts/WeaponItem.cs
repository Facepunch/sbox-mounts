using System;
using System.Globalization;

namespace Source1.Vtmb;

/// <summary>A Bloodlines firearm's settings beyond what SourceEngine's weapon data carries.</summary>
internal sealed class VtmbWeaponData : SourceModelWeaponData
{
	/// <summary>The item's <c>anim_prefix</c>, such as glock or m37.</summary>
	public string AnimPrefix { get; set; }
	/// <summary>The primary activation's <c>SpreadAngle</c>, in degrees.</summary>
	public float SpreadAngle { get; set; }
	/// <summary>The magazine's <c>ReloadTime</c>, in seconds.</summary>
	public float? ReloadTime { get; set; }
	/// <summary><c>reload_single</c>: shells go in one at a time.</summary>
	public bool ReloadSingle { get; set; }
	/// <summary>NPC_Attack_Rate_Min/Max: an NPC's pause between attacks.</summary>
	public float NpcRestMin { get; set; }
	public float NpcRestMax { get; set; }
	/// <summary>The primary activation's <c>BaseLethality</c>.</summary>
	public float Lethality { get; set; }
	/// <summary>The female holders' model (<c>wieldmodel_f</c>); <see cref="SourceModelWeaponData.WorldModel"/> is the male one.</summary>
	public string FemaleWorldModel { get; set; }
}

/// <summary>
/// Reads a Bloodlines weapon item, <c>vdata/items/item_w_*.txt</c>. Its <c>WeaponData</c> block names the models (the
/// first-person <c>viewmodel</c>, the <c>playermodel</c> lying on the ground, and the <c>wieldmodel_m</c>/<c>_f</c> that
/// characters hold on their own skeleton), a <c>Magazine</c> block the clip, ammo type and reload, and <c>Activation</c>
/// blocks the attacks. Only firearms (<c>item_type weapon_firearm</c>) are read.
/// </summary>
internal static class WeaponItem
{
	public static VtmbWeaponData Read( VmtNode root, string path )
	{
		if ( root is null )
			return null;
		var p = new VmtParameters( root.Values, path );
		if ( !string.Equals( p.String( "item_type" ), "weapon_firearm", StringComparison.OrdinalIgnoreCase ) )
			return null;

		var magazine = Block( root, "Magazine" );
		var attack = root.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "Activation", StringComparison.OrdinalIgnoreCase )
			&& string.Equals( x.Values.GetValueOrDefault( "Tag" ), "Primary", StringComparison.OrdinalIgnoreCase ) ) ?? Block( root, "Activation" );
		if ( magazine is null || attack is null )
			return null;
		var m = new VmtParameters( magazine.Values, path );
		var a = new VmtParameters( attack.Values, path );

		var pellets = Math.Max( 1, Number( a, "Ammo_Fired" ) is { } fired ? (int)fired : 1 );
		var lethality = Number( a, "BaseLethality" ) ?? 10;
		var rate = Number( a, "Attack_Rate" );
		var activation = p.String( "activation0", "" );
		var clip = Math.Max( 1, Number( m, "Size" ) is { } size ? (int)size : 1 );
		var loaded = Number( m, "Default_Size" ) is { } defaultSize ? (int)defaultSize : clip;
		var spare = Number( m, "Dropped_Ammo" ) is { } dropped ? (int)dropped : clip;
		// A shot's lethality is its whole load: a shotgun's pellets share it, at half again per pellet so a close blast lands hard.
		var damage = pellets > 1 ? lethality * 1.5f / pellets : lethality;

		var data = new VtmbWeaponData
		{
			ClassName = Path.GetFileNameWithoutExtension( path ),
			PrintName = p.String( "printname" ),
			ViewModel = Model( p, "viewmodel" ),
			WorldModel = Model( p, "wieldmodel_m" ),
			FemaleWorldModel = Model( p, "wieldmodel_f" ),
			DroppedModel = Model( p, "playermodel" ),
			AnimPrefix = p.String( "anim_prefix" )?.ToLowerInvariant(),
			PrimaryAmmo = m.String( "Type" ),
			ClipSize = clip,
			// The loaded magazine and the spare one a dropped gun carries.
			DefaultClip = loaded + spare,
			Bucket = p.Integer( "bucket", 1 ),
			BucketPosition = p.Integer( "bucket_position", -1 ) is var position and >= 0 ? position : null,
			CycleTime = rate,
			// Full Auto (the MAC-10), or a plain Attack activation that cycles fast (the AUG).
			FullAuto = activation.Contains( "Auto", StringComparison.OrdinalIgnoreCase )
				|| activation.Equals( "Attack", StringComparison.OrdinalIgnoreCase ) && rate is < 0.2f,
			Bullets = pellets,
			ScriptDamage = lethality,
			PlayerDamage = damage,
			NpcDamage = damage,
			Lethality = lethality,
			SpreadAngle = Number( a, "SpreadAngle" ) ?? 4,
			ReloadTime = Number( m, "ReloadTime" ),
			ReloadSingle = p.Integer( "reload_single", 0 ) != 0,
			NpcRestMin = Number( a, "NPC_Attack_Rate_Min" ) ?? 1,
			NpcRestMax = Math.Max( Number( a, "NPC_Attack_Rate_Min" ) ?? 1, Number( a, "NPC_Attack_Rate_Max" ) ?? 2 ),
		};

		// Attack sounds live on the activation, the reload on the magazine.
		Sound( data, attack, "attack", "single_shot" );
		Sound( data, attack, "attack_npc", "single_shot_npc" );
		Sound( data, attack, "empty", "empty" );
		Sound( data, attack, "deploy", "deploy" );
		Sound( data, magazine, "reload", "reload" );
		Sound( data, magazine, "reload_npc", "reload_npc" );
		return data;
	}

	static VmtNode Block( VmtNode parent, string name ) =>
		parent.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	static string Model( VmtParameters p, string key ) =>
		p.String( key ) is { } value && !string.IsNullOrWhiteSpace( value ) ? ScriptManifest.ContentPath( value ) : null;

	/// <summary>A number as the game reads it (atof): authored values such as ".9" and "0.10" parse, anything else is absent.</summary>
	static float? Number( VmtParameters p, string key ) =>
		p.String( key ) is { } text && float.TryParse( text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && float.IsFinite( value )
			? value : null;

	/// <summary>The first wave of a <c>SoundData</c> entry, under the role SourceEngine plays it for.</summary>
	static void Sound( VtmbWeaponData data, VmtNode owner, string name, string role )
	{
		var entry = Block( owner, "SoundData" )?.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
		var wave = entry?.Children.FirstOrDefault( x => !x.IsBlock && !string.IsNullOrWhiteSpace( x.Value ) )?.Value;
		if ( wave is not null )
			data.Sounds.TryAdd( role, wave.Replace( '\\', '/' ).Trim().ToLowerInvariant() );
	}
}
