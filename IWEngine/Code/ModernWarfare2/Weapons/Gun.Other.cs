namespace IWEngine.ModernWarfare2;

// The launcher under a rifle's barrel, which is a gun of its own with ammo of its own
public sealed partial class Gun
{
	const string OtherKey = "B";

	/// <summary>Whether it's the launcher that shoots. The host decides, as the ammo is up to it.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsUnder { get; set; }

	internal override GunKind Kind => base.Kind is not { } own ? null : IsUnder ? Mount.GetGun( own.Other ) ?? own : own;

	/// <summary>What's loaded in the one that isn't used.</summary>
	int? _otherClip;
	bool _shownUnder;
	/// <summary>The launcher's first grenades were handed out.</summary>
	bool _stocked;

	void ReadOtherKey()
	{
		if ( Input.Keyboard.Pressed( OtherKey ) ) TurnOver();
	}

	/// <summary>Change to the launcher under the barrel, or back.</summary>
	internal void TurnOver()
	{
		if ( IsKnifing || _shotsLeft > 0 || base.Kind?.Other is not { } other || Mount.GetGun( other ) is null ) return;
		if ( IsReloading ) CancelReload();
		SwitchOver();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SwitchOver() => TurnUnder();

	void TurnUnder()
	{
		if ( base.Kind?.Other is not { } other || Mount.GetGun( other ) is not { } under ) return;
		int left = Clip1;
		IsUnder = !IsUnder;
		Use( Kind );
		Clip1 = _otherClip ?? under.Weapon.ClipSize;
		_otherClip = left;
		if ( _stocked || Inventory is not { } bag || PrimaryAmmoType is null ) return;
		_stocked = true;
		bag.GiveAmmo( PrimaryAmmoType, under.Weapon.StartAmmo );
	}

	/// <summary>Everyone sees the change once the host has made it.</summary>
	void TendOther()
	{
		if ( _shownUnder == IsUnder || Kind is not { } kind ) return;
		_shownUnder = IsUnder;
		Use( kind );
		_aim = 0;
		if ( !ViewModel.IsValid() ) return;
		DestroyViewModel();
		ShowView( true );
	}
}
