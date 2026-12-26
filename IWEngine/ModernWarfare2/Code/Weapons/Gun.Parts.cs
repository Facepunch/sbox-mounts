namespace ModernWarfareTwo;

// Attachments and colours that change while someone has the gun. With each attachment it's a gun of its own in the game
public sealed partial class Gun
{
	/// <summary>What everyone has seen of it so far.</summary>
	string _shownName;

	/// <summary>Its name without attachments, and all that is on it.</summary>
	internal (string Gun, string Extra) Parts => Kit.Split( GunName );

	/// <summary>Ask the host for another attachment and other colours.</summary>
	internal void Fit( string extra, int camo )
	{
		if ( IsKnifing || _shotsLeft > 0 ) return;
		if ( IsReloading ) CancelReload();
		Refit( extra, camo );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Refit( string extra, int camo )
	{
		// The class decides in a match
		if ( Match.HasKeys ) return;
		var (gun, now) = Parts;
		TurnInto( extra != now && Mount?.GetGun( Kit.FullName( gun, Kit.Join( Kit.ExtraList( extra ) ) ) ) is { } kind ? kind.Id : GunName, camo );
	}

	/// <summary>Make another gun of it, on the host. Its ammo stays.</summary>
	internal void TurnInto( string name, int camo )
	{
		if ( Mount?.GetGun( name ) is not { } kind ) return;
		Camo = kind.HasCamo( camo ) ? camo : 0;
		if ( name == GunName ) return;
		if ( IsUnder ) TurnUnder();
		var (bag, old) = (Inventory, PrimaryAmmoType);
		GunName = name;
		Use( kind );
		Clip1 = Math.Min( Clip1, kind.Weapon.ClipSize );
		if ( bag is null || old is null || PrimaryAmmoType is null || old == PrimaryAmmoType ) return;
		// Every variant has its own ammo here. Half of it stays when another gun needs it too
		int all = bag.GetAmmo( old ), moved = bag.Items.OfType<Gun>().Any( x => x != this && x.PrimaryAmmoType == old ) ? all / 2 : all;
		bag.SetAmmo( old, all - moved );
		bag.SetAmmo( PrimaryAmmoType, Math.Min( kind.Weapon.MaxAmmo, bag.GetAmmo( PrimaryAmmoType ) + moved ) );
	}

	/// <summary>Everyone sees the change once the host has made it.</summary>
	void TendParts()
	{
		if ( _shownName == GunName || base.Kind is not { } kind ) return;
		bool first = _shownName is null;
		_shownName = GunName;
		if ( first ) return;
		(_shownUnder, _shownCamo, _aim) = (IsUnder, Camo, 0);
		Use( Kind );
		DisplayName = kind.Title;
		DisplayIcon = kind.Weapon.Icon is null ? null : Texture.Load( kind.IconPath );
		ShowAnew( kind );
		if ( GetComponent<BoxCollider>( true ) is { } box ) (box.Center, box.Scale) = (kind.WorldBounds.Center, kind.WorldBounds.Size);
	}
}
