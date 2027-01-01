using System;

namespace Source1.Vtmb;

public sealed partial class Mount
{
	/// <summary>Bloodlines keeps its weapons as inventory items, <c>vdata/items/item_w_*.txt</c>.</summary>
	protected override string WeaponScriptPrefix => "vdata/items/item_w_";

	/// <summary>Each item's magazine: its print name and size, by ammo type.</summary>
	readonly Dictionary<string, (string Title, int Clip)> _ammo = new( StringComparer.OrdinalIgnoreCase );

	private protected override SourceModelWeaponData ReadWeaponScript( VmtNode root, string path, SkillConfig skill )
	{
		var data = WeaponItem.Read( root, path );
		if ( data?.PrimaryAmmo is { } ammo )
		{
			var title = root.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "Magazine", StringComparison.OrdinalIgnoreCase ) )?
				.Values.GetValueOrDefault( "ammoprintname" );
			_ammo[ammo] = (title ?? data.PrintName ?? ammo, data.ClipSize);
		}
		return data;
	}

	/// <summary>
	/// Bloodlines has no reserve limit beyond what the inventory holds; a reserve of ten magazines keeps a found gun usable
	/// without letting ammo grow without bound.
	/// </summary>
	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) =>
		_ammo.TryGetValue( ammo, out var magazine ) ? (magazine.Title, magazine.Clip * 10) : base.AmmoDefaults( ammo );
}
