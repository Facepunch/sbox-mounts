using System;
using System.Buffers.Binary;
using System.Globalization;

namespace Source1;

// WEPN v1 stores the parsed WeaponData tree. Offsets below are page pointers,
// so no game code or client scripts are executed by the mount.
internal sealed class ApexWeaponData
{
	public readonly record struct UiEntry( int Slot, string Ui, string Mesh, Dictionary<string, string> Args );

	public Dictionary<string, string> Values { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, ApexWeaponData> Mods { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<UiEntry> UiEntries { get; } = [];

	/// <summary>Returns all enabled <c>UiData*</c> screens for this weapon with the given optic attachment active.</summary>
	internal IEnumerable<UiEntry> GetActiveUiEntries( R5.ApexAttachmentDef optic )
	{
		var mod = Mod( optic );
		foreach ( var entry in UiEntries )
		{
			var key = $"ui{entry.Slot}_enable";
			var enabled = mod is not null && mod.Values.ContainsKey( key )
				? mod.Number( key, 0f ) > 0.5f
				: Number( key, 0f ) > 0.5f;
			if ( enabled )
				yield return entry;
		}
	}
	public string Text( string key, string fallback = null ) =>
		Values.TryGetValue( key, out var value ) && !string.IsNullOrWhiteSpace( value ) ? value : fallback;
	public float Number( string key, float fallback ) =>
		float.TryParse( Text( key ), NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && float.IsFinite( value ) ? value : fallback;

	public Vector3? Vector( string key )
	{
		if ( Text( key ) is not { } raw ) return null;
		var parts = raw.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length < 3 ) return null;
		if ( float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x )
			&& float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y )
			&& float.TryParse( parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z )
			&& float.IsFinite( x ) && float.IsFinite( y ) && float.IsFinite( z ) )
			return new Vector3( x, y, z );
		return null;
	}

	internal ApexWeaponData Mod( R5.ApexAttachmentDef def )
	{
		if ( def == null ) return null;
		var key = def.Id switch
		{
			"optic_1x_hcog" => "optic_cq_hcog_classic",
			"optic_2x_hcog" => "optic_cq_hcog_bruiser",
			"optic_1x_holo" => "optic_cq_holosight",
			"optic_1x2x_holo" => "optic_cq_holosight_variable",
			"optic_1x_threat" => "optic_cq_threat",
			"optic_3x_hcog" => "optic_ranged_hcog",
			"optic_2x4x_aog" => "optic_ranged_aog_variable",
			"optic_6x_sniper" => "optic_sniper",
			"optic_4x8x_sniper" => "optic_sniper_variable",
			"optic_4x10x_threat" => "optic_sniper_threat",
			"mag_light_lv1" => "bullets_mag_l1",
			"mag_light_lv2" => "bullets_mag_l2",
			"mag_light_lv3" => "bullets_mag_l3",
			"mag_light_lv4" => "bullets_mag_l4",
			"mag_heavy_lv1" => "highcal_mag_l1",
			"mag_heavy_lv2" => "highcal_mag_l2",
			"mag_heavy_lv3" => "highcal_mag_l3",
			"mag_heavy_lv4" => "highcal_mag_l4",
			"mag_energy_lv1" => "energy_mag_l1",
			"mag_energy_lv2" => "energy_mag_l2",
			"mag_energy_lv3" => "energy_mag_l3",
			"mag_energy_lv4" => "energy_mag_l4",
			"mag_sniper_lv1" => "sniper_mag_l1",
			"mag_sniper_lv2" => "sniper_mag_l2",
			"mag_sniper_lv3" => "sniper_mag_l3",
			"mag_sniper_lv4" => "sniper_mag_l4",
			"bolt_lv1" => "shotgun_bolt_l1",
			"bolt_lv2" => "shotgun_bolt_l2",
			"bolt_lv3" => "shotgun_bolt_l3",
			"bolt_lv4" => "shotgun_bolt_l4",
			"stock_std_lv1" => "stock_tactical_l1",
			"stock_std_lv2" => "stock_tactical_l2",
			"stock_std_lv3" => "stock_tactical_l3",
			"stock_sniper_lv1" => "stock_sniper_l1",
			"stock_sniper_lv2" => "stock_sniper_l2",
			"stock_sniper_lv3" => "stock_sniper_l3",
			"hopup_skullpiercer" => "hopup_headshot_dmg",
			"hopup_hammerpoint" => "hopup_unshielded_dmg",
			"hopup_disruptor" => "hopup_shield_breaker",
			"hopup_selectfire" => "hopup_selectfire",
			"hopup_anvil" => "hopup_highcal_rounds",
			"hopup_doubletap" => "hopup_double_tap",
			_ => def.Id.Replace( "barrel_lv", "barrel_stabilizer_l" ).Replace( "laser_lv", "laser_sight_l" )
		};
		return Mods.GetValueOrDefault( key );
	}

	internal void ApplyGroups( ModelRenderer renderer, params R5.ApexAttachmentDef[] attachments )
	{
		var mods = attachments.Select( Mod ).Where( x => x != null ).ToArray();
		var hasOptic = attachments.Any( a => a?.Slot == R5.ApexAttachmentSlot.Optic );
		var finalValues = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var modExplicit = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		// Pass 0: zero out every optional attachment bodygroup present on the model so switching optics
		// or equipping skins with extra ranked/optic parts never leaves stale competing sights visible.
		foreach ( var part in renderer.Model.Parts.All )
		{
			var g = part.Name;
			if ( string.IsNullOrEmpty( g ) ) continue;
			if ( g.Equals( "ads_scopes", StringComparison.OrdinalIgnoreCase )
				|| g.StartsWith( "sight_", StringComparison.OrdinalIgnoreCase )
				|| g.StartsWith( "optic_", StringComparison.OrdinalIgnoreCase )
				|| g.StartsWith( "scope_", StringComparison.OrdinalIgnoreCase )
				|| g.StartsWith( "suppressor_", StringComparison.OrdinalIgnoreCase )
				|| g.StartsWith( "lasersight_", StringComparison.OrdinalIgnoreCase )
				|| g.StartsWith( "barrel_", StringComparison.OrdinalIgnoreCase )
				|| g.Contains( "ranked", StringComparison.OrdinalIgnoreCase )
				|| g.Contains( "trophy", StringComparison.OrdinalIgnoreCase ) )
			{
				finalValues[g] = 0;
			}
		}

		// Pass 1: apply base weapon bodygroup defaults.
		foreach ( var (key, group) in Values )
		{
			if ( !key.StartsWith( "bodygroup" ) || !key.EndsWith( "_name" ) || renderer.Model.Parts.Get( group ) == null ) continue;
			var setting = key[..^4] + "set";
			var index = Number( setting, -1 );
			if ( index >= 0 ) finalValues[group] = (int)index;
		}

		// Pass 2: apply mod overrides AFTER defaults so duplicate bodygroup*_name entries
		// (e.g. G7 Scout defining both bodygroup1_name & bodygroup2_name as sight_rear) never
		// overwrite an optic mod's bodygroup1_set = 0 back to 1!
		foreach ( var (key, group) in Values )
		{
			if ( !key.StartsWith( "bodygroup" ) || !key.EndsWith( "_name" ) || renderer.Model.Parts.Get( group ) == null ) continue;
			var setting = key[..^4] + "set";
			foreach ( var mod in mods )
			{
				if ( mod.Values.ContainsKey( setting ) )
				{
					var idx = (int)mod.Number( setting, -1 );
					if ( idx >= 0 )
					{
						finalValues[group] = idx;
						modExplicit.Add( group );
					}
				}
			}
		}

		// Pass 3: when an optic is equipped, always fold/hide iron sight bodygroups unless explicitly kept by the mod,
		// and ensure the equipped optic's own bodygroup is active ONLY if the mod did not already activate one.
		if ( hasOptic )
		{
			foreach ( var part in renderer.Model.Parts.All )
			{
				var g = part.Name;
				if ( string.IsNullOrEmpty( g ) || modExplicit.Contains( g ) ) continue;
				if ( g.Equals( "sight_rear", StringComparison.OrdinalIgnoreCase )
					|| g.Equals( "sight_rear_on", StringComparison.OrdinalIgnoreCase )
					|| g.Equals( "sight_front", StringComparison.OrdinalIgnoreCase )
					|| g.Equals( "iron_sights", StringComparison.OrdinalIgnoreCase )
					|| g.Equals( "sight_on", StringComparison.OrdinalIgnoreCase )
					|| g.Contains( "ironsight", StringComparison.OrdinalIgnoreCase ) )
				{
					finalValues[g] = 0;
				}
			}
			var modActivatedOptic = modExplicit.Any( g =>
				(g.StartsWith( "sight_", StringComparison.OrdinalIgnoreCase )
					|| g.StartsWith( "scope_", StringComparison.OrdinalIgnoreCase )
					|| g.StartsWith( "optic_", StringComparison.OrdinalIgnoreCase ))
				&& finalValues.TryGetValue( g, out var v ) && v > 0 );
			var optic = attachments.FirstOrDefault( a => a?.Slot == R5.ApexAttachmentSlot.Optic );
			if ( !modActivatedOptic && optic?.BodyGroups is { Length: > 0 } bgs && !bgs.Any( g => finalValues.TryGetValue( g, out var v ) && v > 0 ) )
			{
				foreach ( var bg in bgs )
				{
					if ( renderer.Model.Parts.Get( bg ) != null )
					{
						finalValues[bg] = 1;
						break;
					}
				}
			}
		}

		// Never turn on the full-screen 3D ads_scopes lens ring at hipfire; sniper ADS uses the scoped overlay cleanly.
		if ( renderer.Model.Parts.Get( "ads_scopes" ) != null )
			finalValues["ads_scopes"] = 0;

		foreach ( var (group, val) in finalValues )
			renderer.SetBodyGroup( group, val );
	}

	public static ApexWeaponData Read( RPakFile pak, RPakFile.PagePtr root )
	{
		var data = ReadValues( pak, root );
		foreach ( var (key, child) in Children( pak, root ) )
		{
			if ( key == "Mods" )
			{
				foreach ( var (name, mod) in Children( pak, child ) )
					if ( !string.IsNullOrEmpty( name ) ) data.Mods[name] = ReadValues( pak, mod );
			}
			else if ( key.StartsWith( "UiData", StringComparison.OrdinalIgnoreCase ) && int.TryParse( key[6..], out var slot ) )
			{
				var uiVals = ReadValues( pak, child );
				var uiName = uiVals.Text( "ui" );
				var meshName = uiVals.Text( "mesh" );
				if ( !string.IsNullOrEmpty( uiName ) && !string.IsNullOrEmpty( meshName ) )
				{
					var args = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
					foreach ( var (ck, cnode) in Children( pak, child ) )
					{
						if ( !ck.Equals( "Args", StringComparison.OrdinalIgnoreCase ) ) continue;
						foreach ( var kv in ReadValues( pak, cnode ).Values )
							args[kv.Key] = kv.Value;
					}
					data.UiEntries.Add( new( slot, uiName, meshName, args ) );
				}
			}
		}
		return data;
	}

	private static List<(string, RPakFile.PagePtr)> Children( RPakFile pak, RPakFile.PagePtr node )
	{
		var result = new List<(string, RPakFile.PagePtr)>();
		int count = BinaryPrimitives.ReadUInt16LittleEndian( pak.Read( node, 16 )[14..] );
		if ( count == 0 ) return result;
		var start = pak.ReadPointer( node, 24 );
		if ( count > 1024 || pak.ReadPageRemaining( start ).Length / 48 < count ) throw new InvalidDataException();
		for ( int i = 0; i < count; i++ )
		{
			var child = start with { Offset = start.Offset + 48 * i };
			result.Add( (pak.ReadString( pak.ReadPointer( child, 0 ) ), child) );
		}
		return result;
	}

	private static ApexWeaponData ReadValues( RPakFile pak, RPakFile.PagePtr node )
	{
		var result = new ApexWeaponData();
		int count = BinaryPrimitives.ReadUInt16LittleEndian( pak.Read( node, 16 )[12..] );
		if ( count == 0 ) return result;
		var start = pak.ReadPointer( node, 16 );
		if ( count > 4096 || pak.ReadPageRemaining( start ).Length / 24 < count ) throw new InvalidDataException();
		for ( int i = 0; i < count; i++ )
		{
			var pair = start with { Offset = start.Offset + 24 * i };
			var bytes = pak.Read( pair, 24 );
			var key = pak.ReadString( pak.ReadPointer( pair, 0 ) );
			if ( string.IsNullOrEmpty( key ) ) continue;
			var value = bytes[12] switch
			{
				0 => BinaryPrimitives.ReadInt32LittleEndian( bytes[16..] ).ToString( CultureInfo.InvariantCulture ),
				1 => BinaryPrimitives.ReadSingleLittleEndian( bytes[16..] ).ToString( CultureInfo.InvariantCulture ),
				2 => pak.ReadString( pak.ReadPointer( pair, 16 ) ),
				_ => null
			};
			if ( value != null ) result.Values[key] = value;
		}
		return result;
	}
}
